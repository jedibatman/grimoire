// Shared harness plumbing: argument parsing, the documented stack commands (always run against
// the `validate` profile), the server-local import files, and the context each scenario script
// runs with.
import { copyFileSync, existsSync, lstatSync, mkdirSync, renameSync, statSync, writeFileSync } from 'node:fs'
import { isAbsolute, join, posix, relative, resolve, sep } from 'node:path'

import { IMPORT_DIRECTORY, IMPORT_MOUNT_PATH, SEED_DIRECTORY, ensureImportDirectory, repositoryRoot, VALIDATE_PROFILE } from '../../stack/stack.mjs'
import { createContainers } from './containers.mjs'
import { createDb } from './db.mjs'
import { assertion, createEvidence, defaultRunId } from './evidence.mjs'
import { createExec, sleep } from './exec.mjs'

/** The harness's own subdirectory of the host import directory (mounted at /imports/operations-evidence). */
export const INPUT_SUBDIRECTORY = 'operations-evidence'
export const SEED_CARDS = 'default_cards_seed.json.gz'
export const SEED_SETS = 'sets_seed.json'
export const DEFAULT_CARDS_INPUT = join(IMPORT_DIRECTORY, INPUT_SUBDIRECTORY, 'cards.json.gz')
export const DEFAULT_SETS_INPUT = join(IMPORT_DIRECTORY, INPUT_SUBDIRECTORY, 'sets.json')
export const CATALOG_QUEUE = 'catalog_refresh'
export const CATALOG_KIND = 'catalog.refresh'
/** Web caches the catalog state this long (CatalogReadiness.CacheLifetime in the backend). */
export const READINESS_CACHE_MS = 5000

// ---------------------------------------------------------------------------
// Readiness
// ---------------------------------------------------------------------------

/**
 * One `GET /health/ready` against the started web process: `{ status, body }`, where `body`
 * is the parsed JSON or null. Network errors throw.
 */
export async function fetchReadiness({ baseUrl = VALIDATE_PROFILE.baseUrl, fetchImpl = fetch } = {}) {
  const response = await fetchImpl(`${baseUrl}/health/ready`)
  const text = await response.text()
  let body = null
  try {
    body = JSON.parse(text)
  } catch {
    body = null
  }
  return { status: response.status, body }
}

/** The catalog state one readiness read reports, or null. */
export const catalogState = (ready) => ready?.body?.catalog?.state ?? null

// ---------------------------------------------------------------------------
// Arguments
// ---------------------------------------------------------------------------

/**
 * Parses `argv` against `spec`: `{ scenarios: [...], flags: { name: 'boolean' | 'string' |
 * 'number' | [choices] } }`. Positional arguments must be scenario ids (case-insensitive);
 * none means every scenario in order. Returns `{ scenarios, options }` or `{ error }`.
 */
export function parseOptions(argv, spec) {
  const options = {}
  const scenarios = []
  for (let index = 0; index < argv.length; index++) {
    const argument = argv[index]
    if (argument.startsWith('--')) {
      const [rawName, inline] = argument.slice(2).split(/=(.*)/s, 2)
      const kind = spec.flags[rawName]
      if (!kind) return { error: `unknown option --${rawName}` }
      if (kind === 'boolean') {
        if (inline !== undefined) return { error: `--${rawName} takes no value` }
        options[rawName] = true
        continue
      }
      const value = inline ?? argv[++index]
      if (value === undefined || (inline === undefined && value.startsWith('--'))) {
        return { error: `--${rawName} needs a value` }
      }
      if (kind === 'number') {
        const number = Number(value)
        if (!Number.isFinite(number) || number <= 0) return { error: `--${rawName} must be a positive number` }
        options[rawName] = number
      } else if (Array.isArray(kind)) {
        if (!kind.includes(value)) return { error: `--${rawName} must be one of ${kind.join(', ')}` }
        options[rawName] = value
      } else {
        options[rawName] = value
      }
      continue
    }
    const id = argument.toUpperCase()
    if (id === 'ALL') {
      scenarios.push(...spec.scenarios)
      continue
    }
    if (!spec.scenarios.includes(id)) return { error: `unknown scenario ${argument}` }
    scenarios.push(id)
  }
  const unique = [...new Set(scenarios.length > 0 ? scenarios : spec.scenarios)]
  return { scenarios: spec.scenarios.filter((id) => unique.includes(id)), options }
}

// ---------------------------------------------------------------------------
// Import files
// ---------------------------------------------------------------------------

/**
 * The path web and worker see for a host file under the import directory: `/imports/<rel>`.
 * Throws for anything outside `.tmp/catalog-imports`.
 */
export function containerImportPath(hostPath, { root = repositoryRoot } = {}) {
  const base = resolve(root, IMPORT_DIRECTORY)
  const absolute = resolve(root, hostPath)
  const offset = relative(base, absolute)
  if (offset === '' || offset.startsWith('..') || isAbsolute(offset)) {
    throw new Error(`${hostPath} must be a file inside ${IMPORT_DIRECTORY}`)
  }
  return posix.join(IMPORT_MOUNT_PATH, ...offset.split(sep))
}

function copyIfChanged(source, destination) {
  const wanted = statSync(source).size
  const present = existsSync(destination) ? lstatSync(destination) : null
  if (present && (present.isSymbolicLink() || !present.isFile())) {
    throw new Error(`${relative(repositoryRoot, destination)} must be a regular file`)
  }
  if (!present || present.size !== wanted) {
    const temporary = `${destination}.part`
    copyFileSync(source, temporary)
    renameSync(temporary, destination)
  }
}

/**
 * Copies the committed seed bundle's card and set files into
 * `.tmp/catalog-imports/operations-evidence/` (as cards.json.gz and sets.json) unless already
 * there, and returns the host and container paths of the card and set inputs to use.
 */
export function prepareInputs({ cardsFile, setsFile, root = repositoryRoot, ensure = ensureImportDirectory } = {}) {
  ensure(root)
  const directory = join(root, IMPORT_DIRECTORY, INPUT_SUBDIRECTORY)
  mkdirSync(directory, { recursive: true })
  const seed = join(root, SEED_DIRECTORY)
  if (!cardsFile) copyIfChanged(join(seed, SEED_CARDS), join(root, DEFAULT_CARDS_INPUT))
  if (!setsFile) copyIfChanged(join(seed, SEED_SETS), join(root, DEFAULT_SETS_INPUT))
  const cards = cardsFile ?? DEFAULT_CARDS_INPUT
  const sets = setsFile ?? DEFAULT_SETS_INPUT
  for (const file of [cards, sets]) {
    const stats = lstatSync(resolve(root, file), { throwIfNoEntry: false })
    if (!stats?.isFile()) throw new Error(`${file} must be an existing regular file`)
  }
  return {
    cardsHost: relative(root, resolve(root, cards)),
    setsHost: relative(root, resolve(root, sets)),
    cards: containerImportPath(cards, { root }),
    sets: containerImportPath(sets, { root }),
  }
}

/** Writes `content` to a file under the harness input directory atomically; returns both paths. */
export function writeInputFile(name, content, { root = repositoryRoot } = {}) {
  if (!/^[a-z0-9][a-z0-9._-]*$/.test(name)) throw new Error(`bad input file name ${name}`)
  const host = join(IMPORT_DIRECTORY, INPUT_SUBDIRECTORY, name)
  mkdirSync(join(root, IMPORT_DIRECTORY, INPUT_SUBDIRECTORY), { recursive: true })
  const temporary = join(root, `${host}.part`)
  writeFileSync(temporary, content)
  renameSync(temporary, join(root, host))
  return { host, container: containerImportPath(host, { root }) }
}

/** Atomically replaces a harness input file with a copy of `source`. */
export function replaceInputFile(name, source, { root = repositoryRoot } = {}) {
  const host = join(IMPORT_DIRECTORY, INPUT_SUBDIRECTORY, name)
  const temporary = join(root, `${host}.part`)
  copyFileSync(join(root, source), temporary)
  renameSync(temporary, join(root, host))
  return { host, container: containerImportPath(host, { root }) }
}

// ---------------------------------------------------------------------------
// The documented commands
// ---------------------------------------------------------------------------

/**
 * The harness runs every stack command against the disposable `validate` profile, never the
 * day-to-day `app` profile, because its scenarios kill containers, reset volumes, and force
 * catalog imports.
 */
export const PROFILE_ARGS = ['--profile', VALIDATE_PROFILE.name]

export const STACK_SCRIPTS = [
  'start',
  'stop',
  'reset',
  'catalog:bootstrap',
  'catalog:sync',
  'jobs',
]

/** `catalog-sync` arguments, in the order the command documents them. */
export function catalogSyncArgs({ force = false, fromFile, setsFromFile } = {}) {
  return [
    ...(force ? ['--force'] : []),
    ...(fromFile ? ['--from-file', fromFile] : []),
    ...(setsFromFile ? ['--sets-from-file', setsFromFile] : []),
  ]
}

export function createContext({
  script,
  run,
  root,
  exec = createExec(),
  log = console.log,
  clock = () => new Date(),
  readiness = () => fetchReadiness(),
} = {}) {
  const containers = createContainers({ exec })
  const db = createDb({ exec, containers })
  const evidence = createEvidence({ run: run ?? defaultRunId(script, clock()), ...(root ? { root } : {}), clock, log })
  return {
    exec,
    containers,
    db,
    evidence,
    log,
    clock,
    sleep,
    /** `GET /health/ready` against the started web process: `{ status, body }`. */
    readiness,
    /**
     * Runs `pnpm <script> --profile validate ...args` from the repository root, records it,
     * and returns the result. Only the exit code is judged; output is kept in commands.jsonl.
     */
    async stack(scenarioId, name, args = [], { timeoutMs = 60 * 60 * 1000 } = {}) {
      if (!STACK_SCRIPTS.includes(name)) throw new Error(`not a documented stack command: ${name}`)
      const argv = [name, ...PROFILE_ARGS, ...args]
      log(`-- ${scenarioId} pnpm ${argv.join(' ')}`)
      const result = await exec('pnpm', argv, { timeoutMs })
      evidence.command(scenarioId, 'pnpm', argv, result)
      // Any stack command can stop or recreate db; guard its container again.
      db.invalidate()
      return result
    },
  }
}

/** The single new job a command enqueued: read from the database, never from CLI output. */
export async function newJobAfter(db, maxId, { queue = CATALOG_QUEUE } = {}) {
  const jobs = await db.jobsAfter(maxId, { queue })
  if (jobs.length !== 1) {
    throw new Error(`expected one new ${queue} job after id ${maxId}, found ${jobs.length}`)
  }
  return jobs[0]
}

/** What a scenario needs to know before it starts: worker state, catalog size, open catalog jobs. */
export async function readPreconditions(ctx) {
  const worker = await ctx.containers.inspect('worker')
  const [counts, incomplete] = await Promise.all([ctx.db.catalogCounts(), ctx.db.incompleteJobs({ queue: CATALOG_QUEUE })])
  return { workerRunning: worker.State?.Running === true, prints: counts?.prints ?? 0, incompleteCatalogJobs: incomplete.map((job) => job.id) }
}

/**
 * The shared starting state: a running worker, a bootstrapped catalog (so "unchanged" means
 * something), and no incomplete catalog_refresh job (so a new enqueue is not a reuse).
 */
export function checkPreconditions(facts, { requireWorker = true, requireCatalog = true } = {}) {
  return [
    ...(requireWorker ? [assertion('precondition: worker running', facts.workerRunning, true)] : []),
    ...(requireCatalog ? [assertion('precondition: catalog imported', facts.prints > 0, true)] : []),
    assertion('precondition: no incomplete catalog_refresh job', facts.incompleteCatalogJobs, []),
  ]
}

/** Prints usage and sets exit code 2. */
export function usageError(message, usage) {
  console.error(message)
  console.error(usage)
  process.exitCode = 2
}

export const isFinal = (job) => ['completed', 'discarded', 'cancelled'].includes(job?.state)
