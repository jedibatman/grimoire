// The allowlists every process the tool starts must pass. All Docker access goes through
// guardRunner, so no step can reach the source container or its volume except as the
// source-access rules allow, and no step can write anything but its own labelled scratch
// containers and volumes and the destination's group tables.
import { PROTECTED_CONTAINER, PROTECTED_VOLUME } from '../../../scripts/stack/stack.mjs'
import { Refusal } from './errors.mjs'
import { MIGRATION_ROLE, TABLE_LIST_SQL } from './sql.mjs'

/** Name prefix of every scratch container and volume the tool creates. */
export const SCRATCH_PREFIX = 'grimoire-import-'
/** The label on every scratch container and volume; cleanup removes only what carries it. */
export const SCRATCH_LABEL_KEY = 'grimoire.import'
export const SCRATCH_LABEL = `${SCRATCH_LABEL_KEY}=disposable`
/** The label naming the run a scratch object belongs to. */
export const RUN_LABEL_KEY = 'grimoire.import.run'

/**
 * Settings every session pins, so text output (and the digests built from it) cannot differ
 * between the restored copy and the destination: ISO dates, UTC, and exact floats.
 */
const SESSION_SETTINGS = '-c DateStyle=ISO -c TimeZone=UTC -c extra_float_digits=3'
/** Environment every source process gets: UTF-8, the pinned settings, and every transaction read-only. */
export const SOURCE_ENCODING = 'PGCLIENTENCODING=UTF8'
export const SOURCE_READ_ONLY = `PGOPTIONS=-c default_transaction_read_only=on ${SESSION_SETTINGS}`
/** Environment of sessions that may write (the destination, and the rehearsal's password change). */
export const SESSION_OPTIONS = `PGOPTIONS=${SESSION_SETTINGS}`

const COUNT_STATEMENT = /^SELECT count\(\*\) FROM "(?:[^"]|"")+"\."(?:[^"]|"")+"$/

/**
 * The statements a running source may receive, all inside one read-only snapshot
 * transaction: open it, export its snapshot, list the tables, count each, and roll back.
 * Returns null when allowed, or the problem.
 */
export function checkSourceStatement(sql) {
  const text = String(sql ?? '').trim().replace(/;$/, '')
  const allowed =
    text === 'BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY' ||
    text === 'SELECT pg_export_snapshot()' ||
    text === TABLE_LIST_SQL ||
    COUNT_STATEMENT.test(text) ||
    text === 'ROLLBACK'
  return allowed ? null : `statement not allowed against the source: ${JSON.stringify(text.slice(0, 120))}`
}

/** The source names to watch for: the configured source plus the owner's protected container and volume. */
function sourceNames(ctx) {
  const source = ctx.source ?? {}
  return {
    containers: [source.name, PROTECTED_CONTAINER].filter(Boolean),
    ids: [source.id].filter(Boolean),
    volumes: [source.volume, PROTECTED_VOLUME].filter(Boolean),
  }
}

function isContainerRef(arg, names) {
  const value = String(arg).replace(/^\//, '')
  if (names.containers.includes(value)) {
    return true
  }
  return names.ids.some((id) => /^[0-9a-f]{12,64}$/.test(value) && id.replace(/^sha256:/, '').startsWith(value))
}

// Every option each allowed Docker command may carry, spelled exactly as the tool builds it;
// `true` means the option takes the next argument as its value. Anything else is refused:
// another option, an `=` form (`-v=…`, `--volume=…`), a joined short form (`-vname:/d`),
// `--volumes-from`, `--mount`, `--restart`, a publish flag, and so on.
const COMMAND_OPTIONS = {
  run: { '--rm': false, '--detach': false, '--name': true, '--label': true, '--network': true, '--user': true, '-e': true, '-v': true, '--entrypoint': true },
  exec: { '-i': false, '-e': true },
  inspect: { '--type': true },
  ps: { '--all': false, '--filter': true, '--format': true },
  rm: { '--force': false, '--volumes': false },
  cp: {},
  'volume create': { '--label': true },
  'volume ls': { '--filter': true, '--format': true },
  'volume rm': {},
  'context show': {},
}

/**
 * Parses `docker <command> [options] [operands…]` against COMMAND_OPTIONS. For `run` and
 * `exec`, everything after the image or container is the program and is returned unparsed.
 * Returns `{ command, options: [{ flag, value }], operands }` or `{ problem }`.
 */
export function parseDockerCommand(args) {
  const [verb, sub] = args.map(String)
  const command = verb === 'volume' || verb === 'context' ? `${verb} ${sub}` : verb
  const spec = Object.hasOwn(COMMAND_OPTIONS, command) ? COMMAND_OPTIONS[command] : null
  if (!spec) {
    return { problem: `docker ${[verb, sub].filter((part) => part !== undefined).join(' ')} is not allowed` }
  }
  const options = []
  let index = command.includes(' ') ? 2 : 1
  while (index < args.length && String(args[index]).startsWith('-')) {
    const flag = String(args[index])
    if (!Object.hasOwn(spec, flag)) {
      return { problem: `docker ${command} option ${JSON.stringify(flag)} is not allowed` }
    }
    if (spec[flag]) {
      if (typeof args[index + 1] !== 'string') {
        return { problem: `docker ${command} option ${flag} needs a value` }
      }
      options.push({ flag, value: args[index + 1] })
      index += 2
    } else {
      options.push({ flag, value: true })
      index += 1
    }
  }
  const operands = args.slice(index).map(String)
  if (command !== 'run' && command !== 'exec' && operands.some((operand) => operand.startsWith('-'))) {
    return { problem: `docker ${command} takes its options before its operands` }
  }
  return { command, options, operands }
}

const optionValues = (parsed, flag) => parsed.options.filter((option) => option.flag === flag).map((option) => option.value)
const hasOption = (parsed, flag, value) => parsed.options.some((option) => option.flag === flag && (value === undefined || option.value === value))

/** Each `-v source:destination[:mode]`, split. */
function mounts(parsed) {
  return optionValues(parsed, '-v').map((spec) => {
    const [source, destination, mode, ...extra] = spec.split(':')
    return { source, destination, mode, extra }
  })
}

function touchesSource(args, names) {
  if (args.some((arg) => isContainerRef(arg, names) || names.volumes.includes(arg))) {
    return true
  }
  // An argument that names the source volume as a mount source, in any spelling.
  return args.some((arg) => names.volumes.some((volume) => String(arg).includes(`${volume}:`) || String(arg).includes(`=${volume}`)))
}

const PSQL_FLAGS = new Set(['-X', '-q', '-t', '-A'])

/** psql arguments that read SQL only from stdin: no -c, -f, -o, or other options. */
function readsOnlyStdin(program, { user } = {}) {
  for (let index = 0; index < program.length; index += 1) {
    const arg = program[index]
    if (PSQL_FLAGS.has(arg)) {
      continue
    }
    if (arg === '-v' && program[index + 1] === 'ON_ERROR_STOP=1') {
      index += 1
      continue
    }
    if ((arg === '-U' || arg === '-d') && typeof program[index + 1] === 'string' && !program[index + 1].startsWith('-')) {
      if (arg === '-U' && user && program[index + 1] !== user) {
        return false
      }
      index += 1
      continue
    }
    return false
  }
  return true
}

const PG_DUMP_ARG = /^--(?:format=custom|no-password|snapshot=[0-9A-F]+-[0-9A-F]+-[0-9]+|username=[^\s=]+|dbname=[A-Za-z0-9_]+)$/

/** Splits `docker exec [options] <container> <program…>` into its parts; null when it does not parse. */
export function parseExec(args) {
  const parsed = parseDockerCommand(args)
  if (parsed.problem || parsed.command !== 'exec' || parsed.operands.length === 0) {
    return null
  }
  return {
    interactive: hasOption(parsed, '-i'),
    env: optionValues(parsed, '-e'),
    container: parsed.operands[0],
    program: parsed.operands.slice(1),
  }
}

function checkSourceExec(args, ctx, names) {
  if (!ctx.source?.running) {
    return 'docker exec into a stopped source is never allowed'
  }
  const exec = parseExec(args)
  if (!exec || !isContainerRef(exec.container, names)) {
    return 'docker exec on the source must name the source container directly'
  }
  if (exec.env.some((value) => value !== SOURCE_ENCODING && value !== SOURCE_READ_ONLY) || !exec.env.includes(SOURCE_READ_ONLY)) {
    return 'docker exec on the source must set exactly the read-only session options'
  }
  const [binary, ...rest] = exec.program
  if (binary === 'psql' && exec.interactive && readsOnlyStdin(rest)) {
    return null
  }
  if (
    binary === 'pg_dump' &&
    !exec.interactive &&
    rest.every((arg) => PG_DUMP_ARG.test(arg)) &&
    rest.some((arg) => arg.startsWith('--snapshot=')) &&
    rest.includes('--format=custom')
  ) {
    return null
  }
  return `only psql over stdin and pg_dump of the exported snapshot may run in the source, not ${JSON.stringify(exec.program.join(' '))}`
}

/** Rules every `docker run` shares: one scratch name, the scratch label, no network, an image. */
function checkRunBasics(parsed) {
  const names = optionValues(parsed, '--name')
  if (names.length !== 1 || !names[0].startsWith(SCRATCH_PREFIX)) {
    return 'every container the tool runs must have one scratch name'
  }
  const networks = optionValues(parsed, '--network')
  if (!hasOption(parsed, '--label', SCRATCH_LABEL) || networks.length !== 1 || networks[0] !== 'none') {
    return 'every container the tool runs must be labelled and unnetworked'
  }
  if (parsed.operands.length === 0) {
    return 'docker run needs an image'
  }
  return null
}

function checkSourceRun(parsed, ctx, names) {
  if (ctx.source?.running) {
    return 'the source volume is copied only while the source container is stopped'
  }
  if (parsed.operands.some((operand) => isContainerRef(operand, names))) {
    return 'docker run may reach the source only through a read-only mount of its volume'
  }
  const all = mounts(parsed)
  for (const mount of all) {
    if (names.volumes.includes(mount.source)) {
      if (mount.mode !== 'ro' || mount.extra.length > 0 || !mount.destination) {
        return 'the source volume may be mounted only read-only'
      }
    } else if (!mount.source.startsWith(SCRATCH_PREFIX)) {
      return `docker run may mount only the source volume read-only and scratch volumes, not ${JSON.stringify(mount.source)}`
    }
  }
  if (!all.some((mount) => names.volumes.includes(mount.source))) {
    return 'docker run may reach the source volume only as a read-only -v mount'
  }
  const entrypoints = optionValues(parsed, '--entrypoint')
  if (!hasOption(parsed, '--rm') || hasOption(parsed, '--detach') || entrypoints.length !== 1 || entrypoints[0] !== 'cp') {
    return 'the volume copy must be a removed, unnetworked, labelled cp container'
  }
  return checkRunBasics(parsed)
}

function checkScratchRun(parsed) {
  const basics = checkRunBasics(parsed)
  if (basics) {
    return basics
  }
  for (const mount of mounts(parsed)) {
    if (!mount.source.startsWith(SCRATCH_PREFIX) || !mount.destination) {
      return `scratch containers may mount only scratch volumes, not ${JSON.stringify(mount.source)}`
    }
  }
  return null
}

function checkOtherExec(args, ctx) {
  const exec = parseExec(args)
  if (!exec) {
    return 'unreadable docker exec'
  }
  if (String(exec.container).startsWith(SCRATCH_PREFIX)) {
    return null
  }
  if (ctx.destinations?.has(exec.container)) {
    const [binary, ...rest] = exec.program
    return binary === 'psql' && readsOnlyStdin(rest, { user: MIGRATION_ROLE }) && rest.includes('-U')
      ? null
      : `the destination is reached only through psql as ${MIGRATION_ROLE} over stdin`
  }
  return `docker exec into ${JSON.stringify(exec.container)} is not allowed`
}

function checkListing(parsed) {
  if (parsed.operands.length > 0 || !optionValues(parsed, '--filter').every((value) => value.startsWith('label='))) {
    return `docker ${parsed.command} may only list by label`
  }
  return null
}

/**
 * Null when the Docker command is allowed, otherwise the problem. `ctx` is
 * `{ source: { name, id, volume, running } | null, destinations: Set<id>, removable: Set<id or name> }`.
 */
export function checkDockerCommand(args, ctx = {}) {
  const names = sourceNames(ctx)
  if (args[0] === 'compose') {
    return 'the import never runs docker compose'
  }
  const sourceTouched = touchesSource(args, names)
  const parsed = parseDockerCommand(args)
  if (parsed.problem) {
    return sourceTouched ? `${parsed.problem}; nothing reaches the source container or its volume this way` : parsed.problem
  }
  const { command, operands } = parsed
  if (command === 'inspect') {
    const exact = args.length === 4 && args[1] === '--type' && args[2] === 'container'
    if (sourceTouched) {
      return exact && isContainerRef(args[3], names) ? null : 'only `docker inspect --type container <source>` may inspect the source'
    }
    return exact ? null : 'docker inspect is allowed only as `inspect --type container <name>`'
  }
  if (sourceTouched) {
    if (command === 'exec') {
      return checkSourceExec(args, ctx, names)
    }
    if (command === 'run') {
      return checkSourceRun(parsed, ctx, names)
    }
    return `docker ${command} may not touch the source container or its volume`
  }
  switch (command) {
    case 'context show':
      return operands.length === 0 ? null : 'docker context show takes no operands'
    case 'ps':
    case 'volume ls':
      return checkListing(parsed)
    case 'exec':
      return checkOtherExec(args, ctx)
    case 'run':
      return checkScratchRun(parsed)
    case 'cp':
      return operands.length === 2 && !operands[0].includes(':') && operands[1].startsWith(SCRATCH_PREFIX) && operands[1].includes(':')
        ? null
        : 'docker cp may only copy a local file into a scratch container'
    case 'rm':
      return operands.length > 0 && operands.every((target) => ctx.removable?.has(target))
        ? null
        : 'docker rm may remove only scratch containers found by their label'
    case 'volume create':
      if (operands.length !== 1 || !operands[0].startsWith(SCRATCH_PREFIX)) {
        return 'docker volume create may create only one scratch volume'
      }
      return hasOption(parsed, '--label', SCRATCH_LABEL) ? null : 'every scratch volume must carry the scratch label'
    case 'volume rm':
      if (operands.length === 0 || !operands.every((name) => name.startsWith(SCRATCH_PREFIX))) {
        return 'docker volume rm may touch only scratch volumes'
      }
      return operands.every((name) => ctx.removable?.has(name)) ? null : 'docker volume rm may remove only scratch volumes found by their label'
    default:
      return `docker ${command} is not allowed`
  }
}

function guardCommand(command, args, ctx) {
  if (command !== 'docker') {
    throw new Refusal('process_not_allowed', [`the import runs only docker, not ${command}`])
  }
  const problem = checkDockerCommand(args, ctx)
  if (problem) {
    throw new Refusal('docker_not_allowed', [problem])
  }
}

/**
 * Wraps a runner so every process passes checkDockerCommand, and every statement sent to a
 * source session passes checkSourceStatement. `ctx` is read on each call, so a step can
 * record the source and destination it found.
 */
export function guardRunner(runner, ctx) {
  return {
    async exec(command, args, options) {
      guardCommand(command, args, ctx)
      return runner.exec(command, args, options)
    },
    openSession(command, args) {
      guardCommand(command, args, ctx)
      const session = runner.openSession(command, args)
      if (!touchesSource(args, sourceNames(ctx))) {
        return session
      }
      return {
        query(sql) {
          const problem = checkSourceStatement(sql)
          if (problem) {
            return Promise.reject(new Refusal('statement_not_allowed', [problem]))
          }
          return session.query(sql)
        },
        close: () => session.close(),
      }
    },
    async stream(command, args, parts) {
      guardCommand(command, args, ctx)
      for (const part of parts) {
        if (typeof part !== 'string') {
          guardCommand(part.command, part.args, ctx)
        }
      }
      return runner.stream(command, args, parts)
    },
  }
}
