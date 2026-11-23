#!/usr/bin/env node
// Local target (.NET/Vue) stack commands. Node only, no dependencies.
//
//   start [--no-build]   build the image (unless --no-build), migrate, serve :4100, and
//                        start target-worker; creates .tmp/catalog-imports if missing
//   stop                 stop and remove target containers; keep the target volumes
//   status               show target containers, the worker's health, and readiness
//   reset [--no-build]   delete only the disposable target volumes, then start clean
//   verify               runtime image and same-origin assertions against a started stack
//   restart-gates        restart, rate-limit, and reset gates against a started stack
//                        (restart-gates.mjs); it ends with a reset, so it DELETES the
//                        grimoire-target-pgdata and grimoire-target-catalog-cache volumes
//                        and runs the reset guards first
//   validate             the full target gate: a serial prefix (tool restore, format, Release
//                        build, release publish), then three concurrent lanes, each a
//                        `validate-lane` process logging to .tmp/validate/<lane>.log:
//                        dotnet (tests, EF checks), frontend (checks, Playwright), and stack
//                        (script tests, image, clean-volume Compose start/verify/
//                        restart-gates/stop); prints step times and the .NET test report;
//                        fails if any lane fails; refuses if the stack is up
//   validate-lane <lane> internal: one validate lane (dotnet, frontend, or stack)
//   catalog-bootstrap [--force] [--no-build]
//                        build the image (unless --no-build), then import the image's copy
//                        of the committed seed bundle inline in a one-shot target-web
//                        container (starting target-db and migrate first); exits with the
//                        container's code: 0 imported or no-op, 1 failed, 2 bad arguments
//   catalog-sync [--force] [--from-file <path>] [--sets-from-file <path>] [--no-build]
//                        build the image (unless --no-build), then enqueue one snapshot
//                        catalog refresh in a one-shot target-web container; the started
//                        worker runs it. Paths are container paths under /imports, the
//                        read-only mount of .tmp/catalog-imports. Exits with the container's
//                        code: 0 queued or reused, 2 bad arguments or invalid values
//   jobs list [--queue <queue>] [--state <state>] | retry <id> | cancel <id>
//        | run-schedule <name> [--no-build]
//                        build the image (unless --no-build), then list, retry, or cancel
//                        jobs, or fire one registered schedule now, in a one-shot target-web
//                        container; run-schedule needs the started worker to run the fire.
//                        Exits with the container's code: 0 done, 1 not run in time,
//                        2 bad arguments, an ineligible or missing job, or an unknown schedule
//
// Every Compose call names the project, file, and an empty env file explicitly, so
// neither COMPOSE_* variables nor the repository .env can redirect it. Reset and
// validate also require the local default Docker context, and every start checks that
// the resolved connection strings still point at target-db. The Phoenix project
// (docker-compose.yml, volume grimoire_postgres-data) is never touched; verify only
// reads its volume metadata. Nothing here deletes or rewrites the host import directory.
import { spawn, spawnSync } from 'node:child_process'
import { createHash } from 'node:crypto'
import {
  closeSync,
  existsSync,
  lstatSync,
  mkdirSync,
  openSync,
  readdirSync,
  readFileSync,
  realpathSync,
  rmSync,
  writeFileSync,
} from 'node:fs'
import { dirname, isAbsolute, join, relative, resolve, sep } from 'node:path'
import { fileURLToPath } from 'node:url'

import { runRestartGates } from './restart-gates.mjs'

const scriptDirectory = dirname(fileURLToPath(import.meta.url))
export const repositoryRoot = resolve(scriptDirectory, '..', '..')

export const PROJECT = 'grimoire-target'
export const COMPOSE_FILE = join(repositoryRoot, 'compose.target.yml')
export const EMPTY_ENV_FILE = join(scriptDirectory, 'compose.env')
export const TARGET_VOLUME_KEY = 'target-pgdata'
export const TARGET_VOLUME = 'grimoire-target-pgdata'
export const CACHE_VOLUME_KEY = 'target-catalog-cache'
export const CACHE_VOLUME = 'grimoire-target-catalog-cache'
/** Every volume the target project may declare, by Compose key; reset deletes exactly these. */
export const TARGET_VOLUMES = { [TARGET_VOLUME_KEY]: TARGET_VOLUME, [CACHE_VOLUME_KEY]: CACHE_VOLUME }
export const TARGET_VOLUME_LABEL = ['grimoire.target', 'disposable']
/** Host directory, relative to the repository, that web and worker mount read-only. */
export const IMPORT_DIRECTORY = join('.tmp', 'catalog-imports')
export const IMPORT_MOUNT_TARGET = '/imports'
export const PHOENIX_VOLUME = 'grimoire_postgres-data'
export const DEFAULT_IMAGE = 'grimoire-target:local'
export const BASE_URL = 'http://127.0.0.1:4100'
export const RUNTIME_UID = '1654'
/** The committed seed bundle, relative to the repository, and the image's copy of it. */
export const SEED_DIRECTORY = join('src', 'priv', 'catalog', 'mtg')
export const SEED_IMAGE_DIRECTORY = '/app/catalog-seed/mtg'
export const SEED_MANIFEST = 'default_cards_seed_manifest.json'
/** Lists `<sha256>  ./<path>` for every file of the image's seed copy (busybox sha256sum). */
export const SEED_IMAGE_HASH_SCRIPT = `cd ${SEED_IMAGE_DIRECTORY} && find . -type f -exec sha256sum {} +`

/** SHA-256 of every file under `directory`, keyed by its `/`-separated relative path. */
export function hashSeedDirectory(directory) {
  const hashes = new Map()
  const walk = (relativeDirectory) => {
    for (const entry of readdirSync(join(directory, relativeDirectory), { withFileTypes: true })) {
      const path = relativeDirectory ? `${relativeDirectory}/${entry.name}` : entry.name
      if (isExcludedFromImage(entry.name)) {
        continue
      }
      if (entry.isDirectory()) {
        walk(path)
      } else {
        hashes.set(path, createHash('sha256').update(readFileSync(join(directory, path))).digest('hex'))
      }
    }
  }
  walk('')
  return hashes
}

/**
 * Names `Dockerfile.target.dockerignore` re-excludes at any depth inside the seed bundle
 * (`.DS_Store`, `.env`, and `.env.*`), so a stray local copy is not compared.
 */
export function isExcludedFromImage(name) {
  return name === '.DS_Store' || name === '.env' || name.startsWith('.env.')
}

/** Parses `sha256sum` output (`<hex>  ./<path>` per line) into a path-to-hash map. */
export function parseSha256Listing(text) {
  const hashes = new Map()
  for (const line of text.split('\n')) {
    if (!line.trim()) {
      continue
    }
    const match = /^([0-9a-f]{64}) [ *](.+)$/.exec(line.trim())
    if (!match) {
      throw new Error(`unreadable sha256sum line ${JSON.stringify(line)}`)
    }
    hashes.set(match[2].replace(/^\.\//, ''), match[1])
  }
  return hashes
}

/** Problems that keep the image's seed copy from being byte-identical to the committed bundle. */
export function compareSeedBundles(committed, inImage) {
  const problems = []
  for (const [path, hash] of committed) {
    if (!inImage.has(path)) {
      problems.push(`${path} is missing from the image`)
    } else if (inImage.get(path) !== hash) {
      problems.push(`${path} differs (sha256 ${inImage.get(path)} in the image, ${hash} committed)`)
    }
  }
  for (const path of inImage.keys()) {
    if (!committed.has(path)) {
      problems.push(`${path} is in the image but not committed`)
    }
  }
  if (committed.size === 0) {
    problems.push('the committed seed bundle has no files')
  }
  return problems
}
const STATE_DIRECTORY = join(repositoryRoot, '.tmp', 'target-stack')
const PHOENIX_BASELINE = join(STATE_DIRECTORY, 'phoenix-volume-baseline.json')

// ---------------------------------------------------------------------------
// Pure guards (unit-tested in stack.test.mjs)
// ---------------------------------------------------------------------------

/** Volume names reset must never delete, whatever the configuration says. */
export function isDeniedVolumeName(name) {
  return typeof name !== 'string' || name === PHOENIX_VOLUME || name.startsWith('grimoire_')
}

/** COMPOSE_* variables can retarget a Compose project; reset refuses to run with any. */
export function findComposeEnvironment(env) {
  return Object.keys(env)
    .filter((key) => key.toUpperCase().startsWith('COMPOSE_'))
    .sort()
}

/**
 * The mounts each service may have. A volume mount names a Compose volume key; a bind
 * names a repository-relative source. Anything else, on any service, is refused.
 */
export const ALLOWED_MOUNTS = {
  'target-db': {
    volumes: [TARGET_VOLUME_KEY],
    binds: [{ source: join('scripts', 'target', 'postgres-init'), exact: true, readOnly: true }],
  },
  'target-web': { volumes: [], binds: [{ source: IMPORT_DIRECTORY, exact: false, readOnly: true }] },
  'target-worker': {
    volumes: [CACHE_VOLUME_KEY],
    binds: [{ source: IMPORT_DIRECTORY, exact: false, readOnly: true }],
  },
}

/** True when `path` is `base` or lies inside it, after normalising `..` segments. */
function isWithin(base, path) {
  const offset = relative(base, path)
  return offset === '' || (!offset.startsWith('..') && !isAbsolute(offset))
}

/** Checks one rendered service mount against ALLOWED_MOUNTS; returns problems. */
export function checkServiceMount(serviceName, mount, root) {
  const allowed = ALLOWED_MOUNTS[serviceName] ?? { volumes: [], binds: [] }
  if (mount?.type === 'volume') {
    return allowed.volumes.includes(mount.source)
      ? []
      : [`service ${serviceName} mounts volume ${JSON.stringify(mount.source)}`]
  }
  if (mount?.type !== 'bind') {
    return [`service ${serviceName} has a ${JSON.stringify(mount?.type)} mount; only volumes and binds are allowed`]
  }
  const source = typeof mount.source === 'string' ? resolve(root, mount.source) : null
  const rule = allowed.binds.find((bind) => {
    const base = resolve(root, bind.source)
    return source !== null && (bind.exact ? source === base : isWithin(base, source))
  })
  if (!rule) {
    const permitted = allowed.binds.map((bind) => bind.source).join(', ') || 'nothing'
    return [`service ${serviceName} binds ${JSON.stringify(mount.source)}; it may bind only ${permitted}`]
  }
  if (rule.readOnly && mount.read_only !== true) {
    return [`service ${serviceName} binds ${rule.source} writable; it must be read-only`]
  }
  return []
}

/**
 * Checks `docker compose config --format json` before start, verify, or reset trusts it.
 * `root` is the project directory Compose resolved relative bind sources against.
 */
export function checkComposeConfig(config, { root = repositoryRoot } = {}) {
  const problems = []
  if (config?.name !== PROJECT) {
    problems.push(`project name is ${JSON.stringify(config?.name)}, expected ${PROJECT}`)
  }

  const expectedKeys = Object.keys(TARGET_VOLUMES).sort()
  const volumes = Object.entries(config?.volumes ?? {})
  const keys = volumes.map(([key]) => key).sort()
  if (JSON.stringify(keys) !== JSON.stringify(expectedKeys)) {
    problems.push(`volumes are ${JSON.stringify(keys)}, expected only ${expectedKeys.join(' and ')}`)
  }
  for (const [key, volume] of volumes) {
    const expected = TARGET_VOLUMES[key]
    if (expected && volume?.name !== expected) {
      problems.push(`volume ${key} resolves to ${JSON.stringify(volume?.name)}, expected ${expected}`)
    }
    if (volume?.external) {
      problems.push(`volume ${key} is external`)
    }
    if (isDeniedVolumeName(volume?.name)) {
      problems.push(`volume ${key} resolves to denied name ${JSON.stringify(volume?.name)}`)
    }
    if (volume?.labels?.[TARGET_VOLUME_LABEL[0]] !== TARGET_VOLUME_LABEL[1]) {
      problems.push(`volume ${key} lacks label ${TARGET_VOLUME_LABEL[0]}=${TARGET_VOLUME_LABEL[1]}`)
    }
  }

  for (const [serviceName, service] of Object.entries(config?.services ?? {})) {
    for (const mount of service?.volumes ?? []) {
      problems.push(...checkServiceMount(serviceName, mount, root))
      if (typeof mount?.source === 'string' && mount.source.includes(PHOENIX_VOLUME)) {
        problems.push(`service ${serviceName} references ${PHOENIX_VOLUME}`)
      }
    }
    for (const variable of FORBIDDEN_EVERYWHERE) {
      if (Object.hasOwn(service?.environment ?? {}, variable)) {
        problems.push(`${serviceName} ${variable}: must not be set; the catalog lives in the target database`)
      }
    }
  }

  for (const [serviceName, variables] of Object.entries(EXPECTED_CONNECTIONS)) {
    const environment = config?.services?.[serviceName]?.environment ?? {}
    for (const [variable, username] of Object.entries(variables)) {
      for (const problem of checkTargetConnectionString(environment[variable], username)) {
        problems.push(`${serviceName} ${variable}: ${problem}`)
      }
    }
  }

  for (const [serviceName, variables] of Object.entries(FORBIDDEN_CONNECTIONS)) {
    const environment = config?.services?.[serviceName]?.environment ?? {}
    for (const variable of variables) {
      if (Object.hasOwn(environment, variable)) {
        problems.push(`${serviceName} ${variable}: must not be set; only target-migrate carries the migrator credential`)
      }
    }
  }

  return problems
}

/** Connection strings Compose must resolve to the target database, per service. */
export const EXPECTED_CONNECTIONS = {
  'target-migrate': {
    ConnectionStrings__Platform: 'grimoire_web',
    ConnectionStrings__PlatformMigrations: 'grimoire_migrator',
  },
  'target-web': {
    ConnectionStrings__Platform: 'grimoire_web',
  },
  'target-worker': {
    ConnectionStrings__Platform: 'grimoire_web',
  },
}

/** Connection variables a service must not carry at all, even empty. */
export const FORBIDDEN_CONNECTIONS = {
  'target-web': ['ConnectionStrings__PlatformMigrations'],
  'target-worker': ['ConnectionStrings__PlatformMigrations'],
}

/** Variables no service may carry, even empty: the legacy catalog connection is gone. */
export const FORBIDDEN_EVERYWHERE = ['ConnectionStrings__LegacyCatalog']

const ALLOWED_CONNECTION_KEYS = new Set(['host', 'port', 'database', 'username', 'password'])

/**
 * Parses a target connection string strictly: only Host/Port/Database/Username/Password
 * (so Npgsql aliases such as Server or DB cannot override them), no repeated keys, and
 * no quoting. Never includes values in problems.
 */
export function parseTargetConnectionString(text) {
  const values = {}
  const problems = []
  if (typeof text !== 'string' || text.trim() === '') {
    return { values, problems: ['is missing'] }
  }
  if (/["'{}]/.test(text)) {
    problems.push('contains quoting or braces')
  }
  for (const segment of text.split(';')) {
    if (segment.trim() === '') {
      continue
    }
    const separator = segment.indexOf('=')
    if (separator <= 0) {
      problems.push('has a segment without key=value')
      continue
    }
    const key = segment.slice(0, separator).trim().toLowerCase()
    if (!ALLOWED_CONNECTION_KEYS.has(key)) {
      problems.push(`has unexpected key ${JSON.stringify(key)}`)
      continue
    }
    if (Object.hasOwn(values, key)) {
      problems.push(`repeats key ${JSON.stringify(key)}`)
      continue
    }
    values[key] = segment.slice(separator + 1)
  }
  return { values, problems }
}

export function checkTargetConnectionString(text, expectedUsername) {
  const { values, problems } = parseTargetConnectionString(text)
  const expected = { host: 'target-db', port: '5432', database: 'grimoire_target', username: expectedUsername }
  for (const [key, value] of Object.entries(expected)) {
    if (Object.hasOwn(values, key) && values[key] !== value) {
      problems.push(`${key} is not ${value}`)
    } else if (!Object.hasOwn(values, key) && problems[0] !== 'is missing') {
      problems.push(`${key} is missing`)
    }
  }
  return problems
}

/** Password variables that Compose interpolates into connection strings and init SQL. */
export const PASSWORD_VARIABLES = [
  'GRIMOIRE_TARGET_DB_ADMIN_PASSWORD',
  'GRIMOIRE_TARGET_MIGRATOR_PASSWORD',
  'GRIMOIRE_TARGET_WEB_PASSWORD',
]

/** A password containing ; = quotes, braces, or whitespace could rewrite a connection string. */
export function checkPasswordEnvironment(env) {
  return PASSWORD_VARIABLES.filter((name) => typeof env[name] === 'string' && /[;="'{}\s]/.test(env[name])).map(
    (name) => `${name} must not contain ';', '=', quotes, braces, or whitespace`,
  )
}

export const LOCAL_DOCKER_CONTEXTS = ['default', 'desktop-linux']

/** Destructive commands run only against the default local Docker daemon. */
export function checkDockerEndpoint(env, activeContext) {
  const problems = []
  if (typeof env.DOCKER_HOST === 'string' && env.DOCKER_HOST !== '') {
    problems.push('unset DOCKER_HOST; destructive target commands only use the local default daemon')
  }
  if (typeof env.DOCKER_CONTEXT === 'string' && env.DOCKER_CONTEXT !== '' && !LOCAL_DOCKER_CONTEXTS.includes(env.DOCKER_CONTEXT)) {
    problems.push(`DOCKER_CONTEXT is ${JSON.stringify(env.DOCKER_CONTEXT)}, expected ${LOCAL_DOCKER_CONTEXTS.join(' or ')}`)
  }
  if (!LOCAL_DOCKER_CONTEXTS.includes(activeContext)) {
    problems.push(`active Docker context is ${JSON.stringify(activeContext)}, expected ${LOCAL_DOCKER_CONTEXTS.join(' or ')}`)
  }
  return problems
}

/** Checks `docker volume inspect` output for a target volume reset is about to delete. */
export function checkVolumeInspect(inspect, key = TARGET_VOLUME_KEY) {
  const problems = []
  if (!Array.isArray(inspect) || inspect.length !== 1) {
    return ['volume inspect did not return exactly one volume']
  }

  const [volume] = inspect
  const labels = volume.Labels ?? {}
  const expected = TARGET_VOLUMES[key]
  if (!expected) {
    return [`${JSON.stringify(key)} is not a target volume key`]
  }
  if (volume.Name !== expected) {
    problems.push(`volume is ${JSON.stringify(volume.Name)}, expected ${expected}`)
  }
  if (isDeniedVolumeName(volume.Name)) {
    problems.push(`volume ${JSON.stringify(volume.Name)} is on the denylist`)
  }
  if (labels['com.docker.compose.project'] !== PROJECT) {
    problems.push(
      `volume project label is ${JSON.stringify(labels['com.docker.compose.project'])}, expected ${PROJECT}`,
    )
  }
  if (labels['com.docker.compose.volume'] !== key) {
    problems.push(`volume key label is ${JSON.stringify(labels['com.docker.compose.volume'])}, expected ${key}`)
  }
  if (labels[TARGET_VOLUME_LABEL[0]] !== TARGET_VOLUME_LABEL[1]) {
    problems.push(`volume lacks label ${TARGET_VOLUME_LABEL[0]}=${TARGET_VOLUME_LABEL[1]}`)
  }

  return problems
}

/**
 * Checks containers (`docker ps -a --filter volume=… --format '{{json .}}'`) that use
 * the volume. Any container outside the target project is a reason to refuse; with
 * `allowTarget: false` (after `down`) any remaining container is.
 */
export function checkVolumeUsers(containers, { allowTarget }) {
  return containers
    .filter((container) => !allowTarget || parseLabels(container.Labels)['com.docker.compose.project'] !== PROJECT)
    .map((container) => `volume is used by container ${container.Names ?? container.ID}`)
}

export function parseLabels(labels) {
  if (labels && typeof labels === 'object') {
    return labels
  }
  const result = {}
  for (const pair of String(labels ?? '').split(',')) {
    const separator = pair.indexOf('=')
    if (separator > 0) {
      result[pair.slice(0, separator)] = pair.slice(separator + 1)
    }
  }
  return result
}

/** Docker CLI JSON output is either one array or one object per line. */
export function parseJsonLines(text) {
  const trimmed = String(text ?? '').trim()
  if (trimmed === '') {
    return []
  }
  if (trimmed.startsWith('[')) {
    return JSON.parse(trimmed)
  }
  return trimmed.split('\n').filter(Boolean).map((line) => JSON.parse(line))
}

/** The fields that identify a volume instance; any change means it was recreated. */
export function volumeIdentity(inspect) {
  if (!Array.isArray(inspect) || inspect.length !== 1) {
    return null
  }
  const [volume] = inspect
  return { Name: volume.Name, CreatedAt: volume.CreatedAt, Mountpoint: volume.Mountpoint }
}

/** The commands whose arguments, apart from --no-build, are the mode's own and are forwarded unchecked. */
export const FORWARDING_COMMANDS = new Set(['catalog-sync', 'jobs'])

export function parseArguments(argv) {
  const [command, ...rest] = argv
  if (FORWARDING_COMMANDS.has(command)) {
    // The mode validates its own arguments and exits 2 on a bad one.
    const forward = rest.filter((argument) => argument !== '--no-build')
    return { command, noBuild: rest.includes('--no-build'), force: false, unknown: [], extra: [], forward }
  }
  const flags = new Set(rest.filter((argument) => argument.startsWith('--')))
  const extra = rest.filter((argument) => !argument.startsWith('--'))
  // --force belongs to catalog-bootstrap alone; every other command treats it as unknown.
  const known = new Set(command === 'catalog-bootstrap' ? ['--no-build', '--force'] : ['--no-build'])
  const unknown = [...flags].filter((flag) => !known.has(flag))
  return { command, noBuild: flags.has('--no-build'), force: known.has('--force') && flags.has('--force'), unknown, extra }
}

/**
 * The Compose arguments of a catalog-bootstrap run (design Decision 12): a one-shot,
 * removed target-web container with its mode overridden. `run` publishes no ports and
 * starts target-db and target-migrate first through target-web's dependencies. Only
 * --force is forwarded to the mode.
 */
export function catalogBootstrapComposeArgs({ force }) {
  return ['run', '--rm', 'target-web', 'catalog-bootstrap', ...(force ? ['--force'] : [])]
}

/**
 * The Compose arguments of a catalog-sync or jobs run (design Decision 12): like
 * catalog-bootstrap, a one-shot, removed target-web container with its mode overridden and
 * no published port, followed by the mode's own arguments.
 */
export function oneShotComposeArgs(mode, forward) {
  if (!FORWARDING_COMMANDS.has(mode)) {
    throw new Error(`${mode} is not a forwarding one-shot mode`)
  }
  return ['run', '--rm', 'target-web', mode, ...forward]
}

// ---------------------------------------------------------------------------
// Process helpers
// ---------------------------------------------------------------------------

function childEnvironment() {
  const env = { ...process.env }
  for (const key of findComposeEnvironment(env)) {
    delete env[key]
  }
  return env
}

function run(command, args, { capture = false, allowFailure = false, env } = {}) {
  const result = spawnSync(command, args, {
    cwd: repositoryRoot,
    env: env ?? childEnvironment(),
    encoding: 'utf8',
    stdio: capture ? ['ignore', 'pipe', 'pipe'] : 'inherit',
    maxBuffer: 64 * 1024 * 1024,
  })
  if (result.error) {
    throw result.error
  }
  if (result.status !== 0 && !allowFailure) {
    const detail = capture ? `\n${result.stderr ?? ''}`.trimEnd() : ''
    throw new Error(`${command} ${args.join(' ')} exited with ${result.status ?? result.signal}${detail}`)
  }
  return { status: result.status, stdout: result.stdout ?? '', stderr: result.stderr ?? '' }
}

const composeBase = [
  'compose',
  '--project-name',
  PROJECT,
  '--project-directory',
  repositoryRoot,
  '--file',
  COMPOSE_FILE,
  '--env-file',
  EMPTY_ENV_FILE,
]

function compose(args, options) {
  return run('docker', [...composeBase, ...args], options)
}

function docker(args, options) {
  return run('docker', args, options)
}

function targetImage() {
  return process.env.GRIMOIRE_TARGET_IMAGE || DEFAULT_IMAGE
}

function inspectVolume(name) {
  const result = docker(['volume', 'inspect', name], { capture: true, allowFailure: true })
  return result.status === 0 ? JSON.parse(result.stdout) : null
}

function containerId(service, { all = false } = {}) {
  const args = ['ps', '-q', ...(all ? ['-a'] : []), service]
  return compose(args, { capture: true }).stdout.trim().split('\n').filter(Boolean)[0] ?? null
}

async function readiness() {
  const response = await fetch(`${BASE_URL}/health/ready`)
  return { status: response.status, body: await response.json() }
}

/**
 * Readiness right after `up --wait`. The container healthcheck runs inside the container,
 * so the published port can still drop a connection for a moment; retry network errors.
 */
async function readinessAfterStart() {
  for (let attempt = 1; ; attempt += 1) {
    try {
      return await readiness()
    } catch (error) {
      if (attempt >= 20) {
        throw error
      }
      await new Promise((resolve) => setTimeout(resolve, 500))
    }
  }
}

// ---------------------------------------------------------------------------
// Commands
// ---------------------------------------------------------------------------

// Read-only snapshot of the Phoenix volume's identity at each start, so verify can
// prove the target start/verify window left it alone.
function recordPhoenixBaseline() {
  const identity = volumeIdentity(inspectVolume(PHOENIX_VOLUME))
  mkdirSync(STATE_DIRECTORY, { recursive: true })
  writeFileSync(PHOENIX_BASELINE, `${JSON.stringify(identity, null, 2)}\n`)
}

/**
 * Creates the host import directory before Compose binds it, so it exists and stays owned
 * by the developer (Docker would otherwise create it as root). Refuses a symbolic link
 * anywhere on the path, which would let the read-only bind expose another directory.
 * Never deletes or rewrites anything inside it.
 */
export function ensureImportDirectory(root = repositoryRoot) {
  const directory = join(root, IMPORT_DIRECTORY)
  // Check each existing component before mkdir, which would otherwise follow a link and
  // create directories wherever it points.
  let component = root
  for (const part of IMPORT_DIRECTORY.split(sep)) {
    component = join(component, part)
    const stats = lstatSync(component, { throwIfNoEntry: false })
    if (stats && (stats.isSymbolicLink() || !stats.isDirectory())) {
      refuse([`${IMPORT_DIRECTORY} must be a real directory inside the repository, not a symbolic link`])
    }
  }
  mkdirSync(directory, { recursive: true })
  if (!lstatSync(directory).isDirectory() || realpathSync(directory) !== join(realpathSync(root), IMPORT_DIRECTORY)) {
    refuse([`${IMPORT_DIRECTORY} must be a real directory inside the repository, not a symbolic link`])
  }
  return directory
}

export async function start({ noBuild }) {
  guardConfiguration()
  ensureImportDirectory()
  recordPhoenixBaseline()
  if (!noBuild) {
    compose(['build', 'target-web'])
  }
  // Waiting on target-web and target-worker also waits for target-db health and a
  // successful migrate. Both run the image target-web builds.
  compose(['up', '--detach', '--no-build', '--wait', '--wait-timeout', '180', 'target-web', 'target-worker'])
  const ready = await readinessAfterStart()
  console.log(`Target ready at http://localhost:4100 (${ready.status}): ${JSON.stringify(ready.body)}`)
  console.log(`target-worker: ${workerState() ?? 'not running'}`)
}

export function catalogBootstrap({ force, noBuild }) {
  guardConfiguration()
  // target-web binds the import directory, so it must exist before Compose runs it.
  ensureImportDirectory()
  if (!noBuild) {
    compose(['build', 'target-web'])
  }
  const result = compose(catalogBootstrapComposeArgs({ force }), { allowFailure: true })
  process.exitCode = result.status ?? 1
}

/** catalog-sync and jobs: catalog-bootstrap's guards and image build, then the one-shot run. */
export function oneShot(mode, { forward, noBuild }) {
  guardConfiguration()
  // target-web binds the import directory, so it must exist before Compose runs it.
  ensureImportDirectory()
  if (!noBuild) {
    compose(['build', 'target-web'])
  }
  const result = compose(oneShotComposeArgs(mode, forward), { allowFailure: true })
  process.exitCode = result.status ?? 1
}

export function stop() {
  // Stops web, worker, and every other target container. No --volumes: the target
  // database and catalog cache survive a stop. Reset is the only deleter.
  compose(['down', '--remove-orphans'])
}

/** `running healthy`, `exited none`, and so on, or null when the worker has no container. */
function workerState() {
  const worker = containerId('target-worker', { all: true })
  if (!worker) {
    return null
  }
  return docker(
    ['inspect', worker, '--format', '{{.State.Status}} {{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}'],
    { capture: true },
  ).stdout.trim()
}

export async function status() {
  compose(['ps', '--all'])
  console.log(`target-worker: ${workerState() ?? 'no container'}`)
  try {
    const ready = await readiness()
    console.log(`readiness ${ready.status}: ${JSON.stringify(ready.body)}`)
  } catch {
    console.log('readiness: target-web is not reachable on :4100')
  }
}

function refuse(problems) {
  throw new Error(`Refusing:\n  - ${problems.join('\n  - ')}`)
}

function listVolumeUsers(name) {
  return parseJsonLines(
    docker(['ps', '--all', '--filter', `volume=${name}`, '--format', '{{json .}}'], {
      capture: true,
    }).stdout,
  )
}

/** Password and Compose-config guards every stack-starting command runs. */
function guardConfiguration() {
  const problems = checkPasswordEnvironment(process.env)
  if (problems.length > 0) {
    refuse(problems)
  }
  const config = JSON.parse(compose(['config', '--format', 'json'], { capture: true }).stdout)
  const configProblems = checkComposeConfig(config)
  if (configProblems.length > 0) {
    refuse(configProblems)
  }
}

/** Extra guards before anything that can delete the target volume. */
function guardDestructive() {
  const composeEnvironment = findComposeEnvironment(process.env)
  if (composeEnvironment.length > 0) {
    refuse([`unset ${composeEnvironment.join(', ')} first; only the default target project may be reset`])
  }
  const activeContext = docker(['context', 'show'], { capture: true }).stdout.trim()
  console.log(`Docker context: ${activeContext}`)
  const endpointProblems = checkDockerEndpoint(process.env, activeContext)
  if (endpointProblems.length > 0) {
    refuse(endpointProblems)
  }
  guardConfiguration()
}

/**
 * Stops the target project and deletes only the disposable target volumes: the database
 * and the catalog cache. The host import directory is a bind, not a volume, and is never
 * touched.
 */
function wipeTargetVolumes() {
  guardDestructive()

  const existing = {}
  const before = []
  for (const [key, name] of Object.entries(TARGET_VOLUMES)) {
    existing[key] = inspectVolume(name)
    if (existing[key]) {
      before.push(...checkVolumeInspect(existing[key], key), ...checkVolumeUsers(listVolumeUsers(name), { allowTarget: true }))
    }
  }
  if (before.length > 0) {
    refuse(before)
  }

  stop()

  // Re-check after `down`: the same volumes, still labelled as ours, and nothing using them.
  const after = []
  const removable = []
  for (const [key, name] of Object.entries(TARGET_VOLUMES)) {
    if (!existing[key]) {
      console.log(`${name} does not exist; nothing to delete.`)
      continue
    }
    const current = inspectVolume(name)
    if (!current) {
      continue
    }
    after.push(...checkVolumeInspect(current, key), ...checkVolumeUsers(listVolumeUsers(name), { allowTarget: false }))
    if (JSON.stringify(volumeIdentity(current)) !== JSON.stringify(volumeIdentity(existing[key]))) {
      after.push(`${name} changed identity while stopping`)
    }
    removable.push(current[0].Name)
  }
  if (after.length > 0) {
    refuse(after)
  }
  for (const name of removable) {
    docker(['volume', 'rm', name])
    console.log(`Removed ${name}.`)
  }
}

export async function reset({ noBuild }) {
  wipeTargetVolumes()
  await start({ noBuild })
}

/** A well-formed identifier for the anonymous catalog probes; no catalog is read for them. */
const CATALOG_PROBE_ID = '00000000-0000-4000-8000-000000000001'

/**
 * The collection routes verify probes anonymously (migrate-collection design Decision 14):
 * every browser and public operation, each refused with 401 before the collection gate,
 * so an anonymous probe never reads a row or learns the collection state.
 */
export const COLLECTION_BROWSER_PROBES = [
  ['GET', '/app-api/collection/cards'],
  ['POST', '/app-api/collection/cards'],
  ['GET', `/app-api/collection/cards/${CATALOG_PROBE_ID}`],
  ['PATCH', `/app-api/collection/cards/${CATALOG_PROBE_ID}`],
  ['DELETE', `/app-api/collection/cards/${CATALOG_PROBE_ID}`],
]

export const COLLECTION_PUBLIC_PROBES = [
  ['GET', '/api/v1/cards'],
  ['POST', '/api/v1/cards'],
  ['GET', `/api/v1/cards/${CATALOG_PROBE_ID}`],
  ['PATCH', `/api/v1/cards/${CATALOG_PROBE_ID}`],
  ['PUT', `/api/v1/cards/${CATALOG_PROBE_ID}`],
  ['DELETE', `/api/v1/cards/${CATALOG_PROBE_ID}`],
]

/** A well-formed write body for the anonymous collection probes; none is ever read. */
export const COLLECTION_PROBE_BODY = '{"card":{}}'

/** The fetch options of one anonymous collection probe: a JSON body on POST, PATCH, and PUT only. */
export function collectionProbeRequest(method) {
  const hasBody = method === 'POST' || method === 'PATCH' || method === 'PUT'
  return hasBody
    ? { method, headers: { 'Content-Type': 'application/json' }, body: COLLECTION_PROBE_BODY }
    : { method }
}

/**
 * The shape rows the collection gate needs (design Decision 2): `collection` names the
 * collection manifest and `catalog` the catalog manifest this build expects. With the
 * marker verified, which /health/ready proves, the gate is open, so no collection route
 * answers 503 on a migrated stack.
 */
export const EXPECTED_COLLECTION_GATE_SHAPES = { catalog: 'v3', collection: 'v1' }

export const COLLECTION_GATE_SQL = [
  "SELECT shape || '|' || manifest_version FROM grimoire_platform.target_shape_versions",
  "WHERE shape IN ('catalog', 'collection')",
  'ORDER BY shape',
].join('\n')

/** Compares `psql -tAX` output of COLLECTION_GATE_SQL with the expected shapes; answers the problems. */
export function checkCollectionGateShapes(text, expected = EXPECTED_COLLECTION_GATE_SHAPES) {
  const found = new Map()
  for (const line of String(text).split('\n').map((entry) => entry.trim()).filter(Boolean)) {
    const [shape, version, ...rest] = line.split('|')
    if (!shape || !version || rest.length > 0 || found.has(shape)) {
      return [`unexpected shape row ${JSON.stringify(line)}`]
    }
    found.set(shape, version)
  }
  const problems = []
  for (const [shape, version] of Object.entries(expected)) {
    if (!found.has(shape)) {
      problems.push(`no ${shape} shape row`)
    } else if (found.get(shape) !== version) {
      problems.push(`${shape} shape is ${JSON.stringify(found.get(shape))}, expected ${JSON.stringify(version)}`)
    }
  }
  for (const shape of found.keys()) {
    if (!Object.hasOwn(expected, shape)) {
      problems.push(`unexpected ${shape} shape row`)
    }
  }
  return problems
}

/** The documentation page's policy (design Decision 8). */
const DOCS_CSP =
  "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
  "connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'"

/**
 * Counts scheduler instances with a current check-in: Quartz.NET's `last_checkin_time` (UTC
 * ticks) plus the instance's `checkin_interval` (milliseconds) plus its default 7.5-second
 * misfire slack is not yet past. Only the worker ever starts a scheduler, so web and migrate
 * never check in, and a current row is the worker's.
 */
export const WORKER_CHECKIN_SQL = [
  'SELECT count(*) FROM grimoire_operations.qrtz_scheduler_state',
  "WHERE sched_name = 'grimoire'",
  '  AND last_checkin_time + checkin_interval * 10000 + 75000000',
  '      >= (extract(epoch FROM clock_timestamp()) * 10000000)::bigint + 621355968000000000',
].join('\n')

/** How long verify waits for the worker's first scheduler check-in. */
export const WORKER_CHECKIN_WAIT_MS = 60_000

export async function verify() {
  const results = []
  const check = async (name, assertion, owner) => {
    try {
      const detail = await assertion()
      results.push({ name, ok: true, owner })
      console.log(`PASS ${name}${detail ? ` - ${detail}` : ''}`)
    } catch (error) {
      results.push({ name, ok: false, owner })
      const message = error instanceof Error ? error.message : String(error)
      console.log(`FAIL ${name}${owner ? ` [${owner}]` : ''} - ${message}`)
    }
  }
  const expect = (condition, message) => {
    if (!condition) {
      throw new Error(message)
    }
  }

  guardConfiguration()
  const phoenixBefore = volumeIdentity(inspectVolume(PHOENIX_VOLUME))
  const image = targetImage()
  const web = containerId('target-web')
  const worker = containerId('target-worker')
  const migrate = containerId('target-migrate', { all: true })
  if (!web || !migrate) {
    throw new Error('The target stack is not running; run `pnpm target:start` first.')
  }

  const execWeb = (script) => docker(['exec', web, 'sh', '-c', script], { capture: true }).stdout.trim()

  await check('image user is non-root uid 1654', () => {
    const configured = docker(['image', 'inspect', image, '--format', '{{.Config.User}}'], {
      capture: true,
    }).stdout.trim()
    const running = execWeb('id -u')
    expect(configured === RUNTIME_UID, `image USER is ${JSON.stringify(configured)}`)
    expect(running === RUNTIME_UID, `target-web runs as uid ${running}`)
    return `image USER ${configured}, running uid ${running}`
  })

  await check('no node, npm, npx, pnpm, corepack, yarn, or dotnet SDK in the image', () => {
    const found = execWeb(
      'for tool in node npm npx pnpm corepack yarn; do command -v "$tool" || true; done; ' +
        'test -e /usr/share/dotnet/sdk && echo /usr/share/dotnet/sdk; dotnet --list-sdks',
    )
    expect(found === '', `found: ${found.replace(/\n/g, ', ')}`)
  })

  await check('the image carries the committed catalog seed bundle for catalog-bootstrap', () => {
    const committed = hashSeedDirectory(join(repositoryRoot, SEED_DIRECTORY))
    const problems = compareSeedBundles(committed, parseSha256Listing(execWeb(SEED_IMAGE_HASH_SCRIPT)))
    expect(problems.length === 0, `${SEED_IMAGE_DIRECTORY} differs from ${SEED_DIRECTORY}: ${problems.join('; ')}`)
    return `${committed.size} files byte-identical by SHA-256`
  })

  let shell = ''
  await check('GET / serves the Vue shell same-origin', async () => {
    const response = await fetch(`${BASE_URL}/`, { redirect: 'manual' })
    shell = await response.text()
    expect(response.status === 200, `status ${response.status}`)
    expect(response.headers.get('content-type')?.startsWith('text/html'), 'not text/html')
    expect(shell.includes('/app-assets/'), 'shell does not reference /app-assets/')
  })

  await check(
    'GET / shell is not cacheable as immutable (Cache-Control: no-cache)',
    async () => {
      const response = await fetch(`${BASE_URL}/`, { redirect: 'manual' })
      const cacheControl = response.headers.get('cache-control') ?? ''
      expect(/no-cache/.test(cacheControl), `Cache-Control is ${JSON.stringify(cacheControl)}`)
      return cacheControl
    },
    'Task 4.5',
  )

  await check('GET /catalog direct refresh serves the shell', async () => {
    const response = await fetch(`${BASE_URL}/catalog`, { redirect: 'manual' })
    const body = await response.text()
    expect(response.status === 200, `status ${response.status}`)
    expect(body === shell, 'body differs from the / shell')
  })

  const asset = /(?:src|href)="(\/app-assets\/assets\/[^"]+\.js)"/.exec(shell)?.[1]
  await check('GET the shell entry script under /app-assets/', async () => {
    expect(asset, 'no /app-assets/assets/*.js reference in the shell')
    const response = await fetch(`${BASE_URL}${asset}`)
    await response.arrayBuffer()
    expect(response.status === 200, `status ${response.status}`)
    expect(/javascript/.test(response.headers.get('content-type') ?? ''), 'not JavaScript')
    return asset
  })

  await check(
    'fingerprinted asset is immutable for a year',
    async () => {
      expect(asset, 'no asset to check')
      const response = await fetch(`${BASE_URL}${asset}`)
      await response.arrayBuffer()
      const cacheControl = response.headers.get('cache-control') ?? ''
      expect(
        /public/.test(cacheControl) && /max-age=31536000/.test(cacheControl) && /immutable/.test(cacheControl),
        `Cache-Control is ${JSON.stringify(cacheControl)}`,
      )
      return cacheControl
    },
    'Task 4.5',
  )

  await check(
    'missing /app-assets/ file is 404, not the shell',
    async () => {
      const response = await fetch(`${BASE_URL}/app-assets/assets/does-not-exist.js`, { redirect: 'manual' })
      await response.arrayBuffer()
      expect(response.status === 404, `status ${response.status}`)
    },
    'Task 4.5',
  )

  await check('shell responses forbid framing, admit only Scryfall images, and send no referrer', async () => {
    const seen = []
    for (const path of ['/', '/catalog', '/catalog/mtg/cards', '/users/log-in']) {
      const response = await fetch(`${BASE_URL}${path}`, { redirect: 'manual' })
      await response.arrayBuffer()
      const csp = response.headers.get('content-security-policy') ?? ''
      const referrer = response.headers.get('referrer-policy') ?? ''
      expect(/(?:^|;)\s*frame-ancestors 'none'\s*(?:;|$)/.test(csp), `${path} Content-Security-Policy is ${JSON.stringify(csp)}`)
      expect(
        /(?:^|;)\s*img-src 'self' data: https:\/\/cards\.scryfall\.io https:\/\/svgs\.scryfall\.io\s*(?:;|$)/.test(csp),
        `${path} Content-Security-Policy is ${JSON.stringify(csp)}`,
      )
      expect(referrer === 'no-referrer', `${path} Referrer-Policy is ${JSON.stringify(referrer)}`)
      seen.push(path)
    }
    return seen.join(', ')
  })

  await check('account responses forbid framing and caching', async () => {
    const response = await fetch(`${BASE_URL}/app-api/account/session`, { headers: { Accept: 'application/json' } })
    await response.arrayBuffer()
    const csp = response.headers.get('content-security-policy') ?? ''
    const cacheControl = response.headers.get('cache-control') ?? ''
    expect(response.status === 200, `status ${response.status}`)
    expect(/(?:^|;)\s*frame-ancestors 'none'\s*(?:;|$)/.test(csp), `Content-Security-Policy is ${JSON.stringify(csp)}`)
    expect(/no-store/.test(cacheControl), `Cache-Control is ${JSON.stringify(cacheControl)}`)
  })

  await check('anonymous browser catalog routes are 401 unauthenticated problems', async () => {
    const seen = []
    for (const path of [
      '/app-api/catalog/mtg/cards',
      `/app-api/catalog/mtg/cards/${CATALOG_PROBE_ID}`,
      `/app-api/catalog/mtg/cards/${CATALOG_PROBE_ID}/prints`,
      `/app-api/catalog/mtg/prints/${CATALOG_PROBE_ID}`,
      '/app-api/catalog/mtg/filter-options',
    ]) {
      const response = await fetch(`${BASE_URL}${path}`)
      const body = await response.json()
      expect(response.status === 401, `${path} status ${response.status}`)
      expect(response.headers.get('content-type')?.startsWith('application/problem+json'), `${path} is not a problem`)
      expect(body.type === 'urn:grimoire:problem:unauthenticated', `${path} type ${JSON.stringify(body.type)}`)
      expect(!JSON.stringify(body).includes('catalogState'), `${path} reveals catalog state to an anonymous caller`)
      seen.push(path)
    }
    return seen.join(', ')
  })

  await check('tokenless public catalog routes are 401 errors envelopes', async () => {
    const seen = []
    for (const path of [
      '/api/v1/catalog/mtg/cards',
      `/api/v1/catalog/mtg/cards/${CATALOG_PROBE_ID}`,
      `/api/v1/catalog/mtg/cards/${CATALOG_PROBE_ID}/prints`,
      `/api/v1/catalog/mtg/prints/${CATALOG_PROBE_ID}`,
    ]) {
      const response = await fetch(`${BASE_URL}${path}`)
      const body = await response.json()
      expect(response.status === 401, `${path} status ${response.status}`)
      expect(response.headers.get('content-type')?.startsWith('application/json'), `${path} is not JSON`)
      expect(typeof body.errors?.detail === 'string', `${path} body ${JSON.stringify(body)}`)
      seen.push(path)
    }
    return seen.join(', ')
  })

  await check('anonymous browser collection routes are 401 unauthenticated problems', async () => {
    const seen = []
    for (const [method, path] of COLLECTION_BROWSER_PROBES) {
      const response = await fetch(`${BASE_URL}${path}`, collectionProbeRequest(method))
      const body = await response.json()
      expect(response.status === 401, `${method} ${path} status ${response.status}`)
      expect(response.headers.get('content-type')?.startsWith('application/problem+json'), `${method} ${path} is not a problem`)
      expect(body.type === 'urn:grimoire:problem:unauthenticated', `${method} ${path} type ${JSON.stringify(body.type)}`)
      expect(!JSON.stringify(body).includes('collectionState'), `${method} ${path} reveals collection state to an anonymous caller`)
      seen.push(`${method} ${path}`)
    }
    return seen.join(', ')
  })

  await check('tokenless public collection routes are 401 errors envelopes with X-Trace-Id', async () => {
    const seen = []
    for (const [method, path] of COLLECTION_PUBLIC_PROBES) {
      const response = await fetch(`${BASE_URL}${path}`, collectionProbeRequest(method))
      const body = await response.json()
      expect(response.status === 401, `${method} ${path} status ${response.status}`)
      expect(response.headers.get('content-type')?.startsWith('application/json'), `${method} ${path} is not JSON`)
      expect(typeof body.errors?.detail === 'string', `${method} ${path} body ${JSON.stringify(body)}`)
      expect((response.headers.get('x-trace-id') ?? '') !== '', `${method} ${path} has no X-Trace-Id header`)
      seen.push(`${method} ${path}`)
    }
    return seen.join(', ')
  })

  await check('the migrated stack stamps the catalog and collection shape versions the collection gate requires (the marker is proven by the readiness check)', () => {
    const rows = compose(
      ['exec', '-T', 'target-db', 'psql', '-U', 'postgres', '-d', 'grimoire_target', '-tAX', '-v', 'ON_ERROR_STOP=1', '-c', COLLECTION_GATE_SQL],
      { capture: true },
    ).stdout
    const problems = checkCollectionGateShapes(rows)
    expect(problems.length === 0, problems.join('; '))
    return Object.entries(EXPECTED_COLLECTION_GATE_SHAPES)
      .map(([shape, version]) => `${shape} ${version}`)
      .join(', ')
  })

  await check('GET /api/health answers the fixed body', async () => {
    const response = await fetch(`${BASE_URL}/api/health`)
    const body = await response.text()
    expect(response.status === 200, `status ${response.status}`)
    expect(body === '{"status":"ok","service":"grimoire"}', `body ${JSON.stringify(body)}`)
    const traceId = response.headers.get('x-trace-id') ?? ''
    expect(traceId !== '', 'no X-Trace-Id header')
    return `X-Trace-Id ${traceId}`
  })

  await check('GET /api/openapi serves the public document', async () => {
    const response = await fetch(`${BASE_URL}/api/openapi`)
    const document = await response.json()
    const paths = Object.keys(document.paths ?? {})
    expect(response.status === 200, `status ${response.status}`)
    expect(/^3\.1\./.test(document.openapi ?? ''), `openapi ${JSON.stringify(document.openapi)}`)
    expect(paths.includes('/api/v1/catalog/mtg/cards'), 'no catalog search operation')
    expect(paths.includes('/api/v1/cards') && paths.includes('/api/v1/cards/{id}'), 'no collection card operations')
    expect(paths.every((path) => path === '/api/health' || path.startsWith('/api/v1/')), `paths ${paths.join(', ')}`)
    expect(document.components?.securitySchemes?.oauth2?.type === 'oauth2', 'no oauth2 security scheme')
    return `${paths.length} paths`
  })

  await check('GET /api/docs serves the documentation page, callback, and guard with the docs CSP', async () => {
    const redirect = await fetch(`${BASE_URL}/api/docs`, { redirect: 'manual' })
    await redirect.arrayBuffer()
    const location = new URL(redirect.headers.get('location') ?? '', `${BASE_URL}/api/docs`).pathname
    expect(redirect.status === 301 && location === '/api/docs/index.html', `/api/docs is ${redirect.status} to ${location}`)
    const seen = []
    for (const [path, type] of [
      ['/api/docs/index.html', 'text/html'],
      ['/api/docs/oauth2-redirect', 'text/html'],
      ['/api/docs/oauth2-redirect-guard.js', 'text/javascript'],
    ]) {
      const response = await fetch(`${BASE_URL}${path}`, { redirect: 'manual' })
      const body = await response.text()
      const csp = response.headers.get('content-security-policy') ?? ''
      expect(response.status === 200, `${path} status ${response.status}`)
      expect(response.headers.get('content-type')?.startsWith(type), `${path} is not ${type}`)
      expect(body !== shell, `${path} is the Vue shell`)
      expect(csp === DOCS_CSP, `${path} Content-Security-Policy is ${JSON.stringify(csp)}`)
      expect(response.headers.get('referrer-policy') === 'no-referrer', `${path} sends a referrer`)
      expect(response.headers.get('cache-control') === 'no-cache', `${path} Cache-Control is ${JSON.stringify(response.headers.get('cache-control'))}`)
      expect(response.headers.get('x-content-type-options') === 'nosniff', `${path} does not send nosniff`)
      expect(!response.headers.has('cross-origin-opener-policy'), `${path} sends Cross-Origin-Opener-Policy`)
      seen.push(path)
    }
    // The pinned, unguarded callback page is not on the allowlist.
    const unguarded = await fetch(`${BASE_URL}/api/docs/oauth2-redirect.html`, { redirect: 'manual' })
    const unguardedBody = await unguarded.text()
    expect(unguarded.status === 404, `/api/docs/oauth2-redirect.html status ${unguarded.status}`)
    expect(
      unguarded.headers.get('content-type')?.startsWith('application/problem+json'),
      '/api/docs/oauth2-redirect.html is not a problem',
    )
    expect(unguardedBody !== shell, '/api/docs/oauth2-redirect.html is the Vue shell')
    expect(
      unguarded.headers.get('content-security-policy') === DOCS_CSP,
      '/api/docs/oauth2-redirect.html lacks the docs Content-Security-Policy',
    )
    seen.push('404 /api/docs/oauth2-redirect.html')
    return seen.join(', ')
  })

  await check('GET /api/nope is a 404 problem, not the shell', async () => {
    const response = await fetch(`${BASE_URL}/api/nope`)
    const body = await response.json()
    expect(response.status === 404, `status ${response.status}`)
    expect(response.headers.get('content-type')?.startsWith('application/problem+json'), 'not a problem')
    expect(body.status === 404, `problem status ${body.status}`)
  })

  await check('GET /app-api/nope is a 404 problem, not the shell', async () => {
    const response = await fetch(`${BASE_URL}/app-api/nope`)
    const body = await response.json()
    expect(response.status === 404, `status ${response.status}`)
    expect(response.headers.get('content-type')?.startsWith('application/problem+json'), 'not a problem')
    expect(body.status === 404, `problem status ${body.status}`)
  })

  await check('GET /health/ready is ready with catalog not_ready', async () => {
    const ready = await readiness()
    expect(ready.status === 200, `status ${ready.status}`)
    expect(ready.body.status === 'ready', `status ${JSON.stringify(ready.body.status)}`)
    expect(ready.body.catalog?.state === 'not_ready', `catalog ${JSON.stringify(ready.body.catalog)}`)
    return JSON.stringify(ready.body)
  })

  await check('target-worker is running and healthy', () => {
    const state = workerState()
    expect(worker && state === 'running healthy', `target-worker is ${state ?? 'not running'}`)
    return state
  })

  await check('target-worker scheduler has a current check-in in qrtz_scheduler_state', async () => {
    expect(worker, 'target-worker is not running')
    const deadline = Date.now() + WORKER_CHECKIN_WAIT_MS
    for (;;) {
      const current = Number(
        compose(
          ['exec', '-T', 'target-db', 'psql', '-U', 'postgres', '-d', 'grimoire_target', '-tAX', '-v', 'ON_ERROR_STOP=1', '-c', WORKER_CHECKIN_SQL],
          { capture: true },
        ).stdout.trim(),
      )
      if (current >= 1) {
        return `${current} current check-in(s)`
      }
      expect(Date.now() < deadline, `no current scheduler check-in after ${WORKER_CHECKIN_WAIT_MS / 1000}s`)
      await new Promise((settle) => setTimeout(settle, 1000))
    }
  })

  await check('web and worker mount /imports read-only; only the worker mounts the catalog cache', () => {
    const mounts = (container) =>
      JSON.parse(docker(['inspect', container, '--format', '{{json .Mounts}}'], { capture: true }).stdout)
    expect(worker, 'target-worker is not running')
    const seen = []
    for (const [service, container, cache] of [
      ['target-web', web, false],
      ['target-worker', worker, true],
    ]) {
      const list = mounts(container)
      const imports = list.find((mount) => mount.Destination === IMPORT_MOUNT_TARGET)
      expect(imports?.Type === 'bind' && imports.RW === false, `${service} /imports is ${JSON.stringify(imports ?? null)}`)
      const hasCache = list.some((mount) => mount.Type === 'volume' && mount.Name === CACHE_VOLUME)
      expect(hasCache === cache, `${service} ${cache ? 'lacks' : 'mounts'} ${CACHE_VOLUME}`)
      seen.push(service)
    }
    return seen.join(', ')
  })

  await check('no inspect-legacy command exists', () => {
    const manifest = JSON.parse(readFileSync(join(repositoryRoot, 'package.json'), 'utf8'))
    const offered = [usage, ...Object.keys(manifest.scripts ?? {}), ...Object.values(manifest.scripts ?? {})].filter((text) =>
      /\binspect-legacy\b(?!-)/.test(text),
    )
    expect(offered.length === 0, `still offered by: ${offered.join(', ')}`)
  })

  await check('migrate, web, and worker run the same image digest', () => {
    expect(worker, 'target-worker is not running')
    const imageId = docker(['image', 'inspect', image, '--format', '{{.Id}}'], { capture: true }).stdout.trim()
    const images = docker(['inspect', web, migrate, worker, '--format', '{{.Image}}'], { capture: true }).stdout.trim()
    const commands = docker(['inspect', web, migrate, worker, '--format', '{{json .Config.Cmd}}'], {
      capture: true,
    }).stdout.trim()
    expect(
      images.split('\n').every((id) => id === imageId),
      `web, migrate, worker ${images.replace(/\n/g, ', ')}, image ${imageId}`,
    )
    expect(commands === '["web"]\n["migrate"]\n["worker"]', `commands ${commands.replace(/\n/g, ' ')}`)
    return imageId
  })

  await check('one-shot migrate exited 0 and a rerun is idempotent', () => {
    const exitCode = docker(['inspect', migrate, '--format', '{{.State.ExitCode}}'], {
      capture: true,
    }).stdout.trim()
    expect(exitCode === '0', `first migrate exited ${exitCode}`)
    const rerun = compose(['run', '--rm', '--no-deps', 'target-migrate'], { capture: true, allowFailure: true })
    expect(rerun.status === 0, `rerun exited ${rerun.status}`)
  })

  await check(
    'Phoenix volume grimoire_postgres-data keeps its name, mountpoint, and CreatedAt, and no target container mounts it (metadata only)',
    () => {
    const after = volumeIdentity(inspectVolume(PHOENIX_VOLUME))
    if (!phoenixBefore && !after) {
      return 'not present on this machine'
    }
    expect(JSON.stringify(after) === JSON.stringify(phoenixBefore), 'changed during verify')
    if (existsSync(PHOENIX_BASELINE)) {
      const baseline = JSON.parse(readFileSync(PHOENIX_BASELINE, 'utf8'))
      expect(JSON.stringify(after) === JSON.stringify(baseline), 'changed since target:start recorded it')
    }
    const users = parseJsonLines(
      docker(['ps', '--all', '--filter', `volume=${PHOENIX_VOLUME}`, '--format', '{{json .}}'], {
        capture: true,
      }).stdout,
    ).filter((container) => parseLabels(container.Labels)['com.docker.compose.project'] === PROJECT)
    expect(users.length === 0, 'a target container mounts the Phoenix volume')
    return `CreatedAt ${after.CreatedAt}`
    },
  )

  const failed = results.filter((result) => !result.ok)
  console.log(`\n${results.length - failed.length}/${results.length} checks passed.`)
  if (failed.length > 0) {
    const deferred = failed.filter((result) => result.owner)
    if (deferred.length > 0) {
      console.log(`${deferred.length} failing check(s) belong to ${[...new Set(deferred.map((r) => r.owner))].join(', ')}.`)
    }
    process.exitCode = 1
  }
}

/**
 * Task 7.3 restart gates against a started stack. They end with a reset, so the reset
 * guards run first, before anything changes, and the stack is left running on a fresh
 * volume.
 */
export async function restartGates() {
  guardDestructive()
  if (!containerId('target-web')) {
    throw new Error('The target stack is not running; run `pnpm target:start` first.')
  }
  console.log(
    `restart-gates restarts target-web, stops and starts the stack, and finishes with a reset that deletes ${Object.values(TARGET_VOLUMES).join(' and ')}.`,
  )
  await runRestartGates(
    {
      sql: (query) =>
        compose(
          ['exec', '-T', 'target-db', 'psql', '-U', 'postgres', '-d', 'grimoire_target', '-tAX', '-v', 'ON_ERROR_STOP=1', '-c', query],
          { capture: true },
        ).stdout,
      rerunMigrate: () => compose(['run', '--rm', '--no-deps', 'target-migrate'], { capture: true, allowFailure: true }).status,
      restartWeb: () => compose(['restart', 'target-web']),
      stopStack: () => stop(),
      startStack: () => start({ noBuild: true }),
      resetStack: () => reset({ noBuild: true }),
    },
    { baseUrl: BASE_URL },
  )
}

/** Variables that would make the gate test something other than the clean default. */
export const VALIDATE_STRIPPED_VARIABLES = ['GRIMOIRE_E2E_BASE_URL']

/** Where validate writes its lane logs, lane results, and test reports; emptied at the start of every run. */
export const VALIDATE_OUTPUT_DIRECTORY = join('.tmp', 'validate')
const validateOutput = join(repositoryRoot, VALIDATE_OUTPUT_DIRECTORY)
const testResultsDirectory = join(VALIDATE_OUTPUT_DIRECTORY, 'test-results')
export const XUNIT_REPORT_FILE = 'xunit.xml'
/** The test projects `dotnet test --solution` runs; each must leave one xUnit report. */
export const TEST_PROJECTS = ['Grimoire.Server.Tests', 'Grimoire.Server.IntegrationTests']
export const EF_CONTEXTS = ['PlatformDbContext', 'AccountsDbContext', 'OperationsDbContext', 'CatalogDbContext']
const SOLUTION = 'src/backend/Grimoire.slnx'
/** Log lines a failed lane shows in the gate's own output. */
const FAILED_LANE_TAIL_LINES = 60

/** `42s` or `3m07s`. */
export function formatDuration(milliseconds) {
  const total = Math.round(milliseconds / 1000)
  const minutes = Math.floor(total / 60)
  const seconds = total % 60
  return minutes > 0 ? `${minutes}m${String(seconds).padStart(2, '0')}s` : `${seconds}s`
}

const XML_ENTITIES = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'" }

function xmlAttributes(text) {
  const attributes = {}
  for (const [, name, value] of text.matchAll(/([\w:-]+)="([^"]*)"/g)) {
    attributes[name] = value.replace(/&(amp|lt|gt|quot|apos);/g, (_, entity) => XML_ENTITIES[entity])
  }
  return attributes
}

function counts(attributes) {
  return {
    total: Number(attributes.total ?? 0),
    passed: Number(attributes.passed ?? 0),
    failed: Number(attributes.failed ?? 0),
    skipped: Number(attributes.skipped ?? 0),
    errors: Number(attributes.errors ?? 0),
    time: Number(attributes.time ?? 0),
  }
}

/**
 * Per-assembly totals and every collection, slowest first, from xUnit v2 XML reports
 * (`--report-xunit`). Reads only the `assembly` and `collection` attributes; an implicit
 * per-class collection's name is shortened to its class.
 */
export function summarizeXunitReports(texts) {
  const assemblies = []
  const collections = []
  for (const text of texts) {
    for (const [, assemblyAttributes, body] of text.matchAll(/<assembly\b([^>]*)>([\s\S]*?)<\/assembly>/g)) {
      const attributes = xmlAttributes(assemblyAttributes)
      const name = (attributes.name ?? '').split(/[\\/]/).pop()
      assemblies.push({ name, ...counts(attributes) })
      for (const [, collectionAttributes] of body.matchAll(/<collection\b([^>]*?)\/?>/g)) {
        const collection = xmlAttributes(collectionAttributes)
        const label = (collection.name ?? '').replace(/^Test collection for (\S+?)(?: \(id: [0-9a-f]+\))?$/, '$1')
        collections.push({ assembly: name, name: label, ...counts(collection) })
      }
    }
  }
  collections.sort((left, right) => right.time - left.time)
  return { assemblies, collections }
}

function commandStep(command, args) {
  return { label: `${command} ${args.join(' ')}`, action: () => run(command, args) }
}

/** The serial prefix: everything the lanes read is built here, once. */
export function validatePrefix() {
  return [
    commandStep('dotnet', ['tool', 'restore']),
    commandStep('dotnet', ['format', SOLUTION, '--verify-no-changes']),
    commandStep('dotnet', ['build', SOLUTION, '-c', 'Release']),
    // The frontend's unit and component tests wait on short timeouts, so they run here, before
    // the lanes load the machine; under the parallel .NET collections they timed out.
    commandStep('pnpm', ['run', 'frontend:check']),
    // Vite build, `dotnet publish`, and staging into .tmp/target-release. Publishing here, not
    // in the frontend lane, keeps it from rebuilding bin/Release while the dotnet lane reads it.
    commandStep('pnpm', ['--filter', '@grimoire/frontend', 'run', 'release:prepare']),
  ]
}

/** The concurrent lanes after the prefix. Each runs in order and stops at its first failure. */
export function validateLanes() {
  return {
    dotnet: [
      commandStep('dotnet', [
        'test',
        '--solution',
        SOLUTION,
        '-c',
        'Release',
        '--no-build',
        '--report-xunit',
        '--report-xunit-filename',
        XUNIT_REPORT_FILE,
        '--results-directory',
        testResultsDirectory,
        '--results-directory-layout',
        'per-module',
      ]),
      ...EF_CONTEXTS.map((context) =>
        commandStep('dotnet', [
          'tool',
          'run',
          'dotnet-ef',
          'migrations',
          'has-pending-model-changes',
          '--project',
          'src/backend/Grimoire.Server/Grimoire.Server.csproj',
          '--context',
          context,
          '--configuration',
          'Release',
          '--no-build',
        ]),
      ),
    ],
    frontend: [
      // Playwright only: the prefix staged the release from this tree.
      commandStep('pnpm', ['--filter', '@grimoire/frontend', 'run', 'e2e']),
    ],
    stack: [
      commandStep('pnpm', ['run', 'test:target-scripts']),
      commandStep('docker', ['build', '--file', 'Dockerfile.target', '--tag', targetImage(), '.']),
      { label: 'compose stack: clean volume, start, verify, restart gates, stop', action: () => stackGate() },
    ],
  }
}

export const VALIDATE_LANES = Object.keys(validateLanes())

/** The Compose phase of the gate, on clean volumes. */
export async function stackGate() {
  try {
    wipeTargetVolumes()
    await start({ noBuild: true })
    await verify()
    if (process.exitCode) {
      throw new Error('target verify failed')
    }
    await restartGates()
  } finally {
    stop()
  }
}

/**
 * validate wipes the disposable target volumes, so it refuses to tear down a stack the
 * developer is using and checks every reset guard first.
 */
function refuseRunningStack() {
  if (compose(['ps', '--all', '-q'], { capture: true }).stdout.trim() !== '') {
    refuse([
      'the target stack has containers (it may be your dev stack); run `pnpm target:stop` first. ' +
        'validate starts from clean grimoire-target-pgdata and grimoire-target-catalog-cache volumes.',
    ])
  }
  guardDestructive()
}

/** Runs one step, printing its start, outcome, and time, and records it. Rethrows a failure. */
async function timedStep(results, lane, step, onRecord = () => {}) {
  console.log(`\n==> ${step.label}`)
  const started = Date.now()
  const record = (outcome) => {
    const milliseconds = Date.now() - started
    results.push({ lane, label: step.label, outcome, milliseconds })
    console.log(`<== ${step.label} ${outcome} in ${formatDuration(milliseconds)}`)
    onRecord()
  }
  try {
    await step.action()
  } catch (error) {
    record('failed')
    throw error
  }
  record('passed')
}

/** One lane, run by `validate` as its own process with its output in the lane log. */
export async function validateLane(lane) {
  const steps = validateLanes()[lane]
  if (!steps) {
    throw new Error(`unknown validate lane ${JSON.stringify(lane)}; expected one of ${VALIDATE_LANES.join(', ')}`)
  }
  stripValidateVariables()
  mkdirSync(validateOutput, { recursive: true })
  const resultsFile = join(validateOutput, `${lane}.json`)
  const results = []
  // Rewritten after every step, so a lane killed mid-run still reports what it finished.
  const save = () => writeFileSync(resultsFile, JSON.stringify(results, null, 2))
  save()
  if (lane === 'stack') {
    // The gate checked these before the lanes; a direct run of this lane gets them too.
    refuseRunningStack()
  }
  for (const step of steps) {
    await timedStep(results, lane, step, save)
  }
}

function readLaneResults(lane, directory = validateOutput) {
  try {
    const results = JSON.parse(readFileSync(join(directory, `${lane}.json`), 'utf8'))
    return Array.isArray(results) ? results : null
  } catch {
    return null
  }
}

/**
 * Adds each finished lane's step results to `results`. A lane whose results file is missing or
 * unreadable fails, whatever its exit code. Returns the names of the failed lanes.
 */
export function collectLaneResults(lanes, results, directory = validateOutput) {
  for (const lane of lanes) {
    const laneResults = readLaneResults(lane.lane, directory)
    if (laneResults === null) {
      lane.passed = false
      results.push({ lane: lane.lane, label: '(no results file)', outcome: 'failed', milliseconds: 0 })
    } else {
      results.push(...laneResults)
    }
  }
  return lanes.filter((lane) => !lane.passed).map((lane) => lane.lane)
}

function logTail(path, lines) {
  try {
    return readFileSync(path, 'utf8').trimEnd().split('\n').slice(-lines).join('\n')
  } catch {
    return '(no log)'
  }
}

/**
 * Starts one lane process; resolves with its outcome, decided by exit code and signal only.
 * Never rejects. Tests pass `argv` (the child's Node arguments) and `directory`.
 */
export function runLane(lane, { argv = [fileURLToPath(import.meta.url), 'validate-lane', lane], directory = validateOutput } = {}) {
  mkdirSync(directory, { recursive: true })
  const log = join(directory, `${lane}.log`)
  const output = openSync(log, 'w')
  const started = Date.now()
  console.log(`--> lane ${lane} started; log: ${relative(repositoryRoot, log)}`)
  const child = spawn(process.execPath, argv, {
    cwd: repositoryRoot,
    env: childEnvironment(),
    stdio: ['ignore', output, output],
  })
  closeSync(output)
  return new Promise((resolveLane) => {
    let settled = false
    const finish = (passed, detail) => {
      if (settled) {
        return
      }
      settled = true
      const milliseconds = Date.now() - started
      if (passed) {
        console.log(`<-- lane ${lane} passed in ${formatDuration(milliseconds)}`)
      } else {
        console.log(
          `<-- lane ${lane} FAILED (${detail}) in ${formatDuration(milliseconds)}; log: ${relative(repositoryRoot, log)}\n` +
            `--- last ${FAILED_LANE_TAIL_LINES} lines of the ${lane} log ---\n${logTail(log, FAILED_LANE_TAIL_LINES)}\n--- end of the ${lane} log ---`,
        )
      }
      resolveLane({ lane, passed, milliseconds, log })
    }
    child.once('error', (error) => finish(false, error.message))
    child.once('exit', (code, signal) => finish(code === 0 && signal === null, signal ? `signal ${signal}` : `exit ${code}`))
  })
}

function printSummary(results, lanes, milliseconds) {
  const rows = results.map((result) => [result.lane, result.outcome, formatDuration(result.milliseconds), result.label])
  for (const lane of lanes) {
    rows.push([lane.lane, lane.passed ? 'passed' : 'failed', formatDuration(lane.milliseconds), '(whole lane)'])
  }
  const widths = [0, 1, 2].map((column) => Math.max(...rows.map((row) => row[column].length), 7))
  console.log('\n==> validate summary')
  for (const row of rows) {
    console.log(`${row[0].padEnd(widths[0])}  ${row[1].padEnd(widths[1])}  ${row[2].padStart(widths[2])}  ${row[3]}`)
  }
  console.log(`total wall-clock time: ${formatDuration(milliseconds)}`)
}

function printTestReport() {
  const root = join(repositoryRoot, testResultsDirectory)
  if (!existsSync(root)) {
    return
  }
  const reports = readdirSync(root, { recursive: true })
    .map(String)
    .filter((path) => path.split(sep).pop() === XUNIT_REPORT_FILE)
  const missing = TEST_PROJECTS.filter((project) => !reports.some((path) => path.split(sep)[0] === project))
  const { assemblies, collections } = summarizeXunitReports(reports.map((path) => readFileSync(join(root, path), 'utf8')))
  console.log('\n==> .NET test report')
  for (const assembly of assemblies) {
    console.log(
      `${assembly.name}: ${assembly.total} tests, ${assembly.passed} passed, ${assembly.failed} failed, ` +
        `${assembly.skipped} skipped, ${assembly.errors} errors, ${formatDuration(assembly.time * 1000)}`,
    )
  }
  for (const project of missing) {
    console.log(`${project}: no xUnit report (expected ${relative(repositoryRoot, join(root, project))}/**/${XUNIT_REPORT_FILE})`)
  }
  console.log('slowest collections:')
  for (const collection of collections.slice(0, 10)) {
    console.log(`  ${formatDuration(collection.time * 1000).padStart(6)}  ${String(collection.total).padStart(4)} tests  ${collection.name}`)
  }
}

function stripValidateVariables() {
  for (const name of VALIDATE_STRIPPED_VARIABLES) {
    if (process.env[name] !== undefined) {
      console.log(`validate ignores ${name} and runs the clean default.`)
      delete process.env[name]
    }
  }
}

export async function validate() {
  stripValidateVariables()

  // Fail fast, before the long steps.
  refuseRunningStack()

  rmSync(validateOutput, { recursive: true, force: true })
  mkdirSync(validateOutput, { recursive: true })

  const started = Date.now()
  const results = []
  let lanes = []
  try {
    for (const step of validatePrefix()) {
      await timedStep(results, 'prefix', step)
    }

    console.log(`\n==> lanes ${VALIDATE_LANES.join(', ')} run concurrently; logs in ${VALIDATE_OUTPUT_DIRECTORY}`)
    lanes = await Promise.all(VALIDATE_LANES.map((lane) => runLane(lane)))
    const failed = collectLaneResults(lanes, results)
    if (failed.length > 0) {
      throw new Error(`validate failed in lane ${failed.join(', ')}; see ${VALIDATE_OUTPUT_DIRECTORY}/<lane>.log`)
    }
  } finally {
    try {
      printTestReport()
    } catch (error) {
      // The report is diagnostic; it must not hide the gate's own outcome.
      console.log(`(the .NET test report could not be read: ${error instanceof Error ? error.message : error})`)
    }
    printSummary(results, lanes, Date.now() - started)
  }
}

// ---------------------------------------------------------------------------

export const usage = [
  'Usage: stack.mjs start [--no-build] | stop | status | reset [--no-build] | verify | restart-gates | validate',
  '                 | validate-lane dotnet|frontend|stack (internal: one lane of validate)',
  '                 | catalog-bootstrap [--force] [--no-build]',
  '                 | catalog-sync [--force] [--from-file <path>] [--sets-from-file <path>] [--no-build]',
  '                 | jobs list [--queue <queue>] [--state <state>] | retry <id> | cancel <id> | run-schedule <name> [--no-build]',
  '  restart-gates resets the target volumes: it ends with `reset --no-build`, deleting grimoire-target-pgdata',
  '  and grimoire-target-catalog-cache.',
].join('\n')

export async function main(argv) {
  const { command, noBuild, force, unknown, extra, forward } = parseArguments(argv)
  if (command === 'validate-lane' && unknown.length === 0 && extra.length === 1 && !noBuild) {
    return validateLane(extra[0])
  }
  if (unknown.length > 0 || extra.length > 0) {
    console.error(usage)
    process.exitCode = 2
    return
  }
  switch (command) {
    case 'start':
      return start({ noBuild })
    case 'stop':
      return stop()
    case 'status':
      return status()
    case 'reset':
      return reset({ noBuild })
    case 'verify':
      return verify()
    case 'restart-gates':
      return restartGates()
    case 'validate':
      return validate()
    case 'catalog-bootstrap':
      return catalogBootstrap({ force, noBuild })
    case 'catalog-sync':
    case 'jobs':
      return oneShot(command, { forward, noBuild })
    default:
      console.error(usage)
      process.exitCode = 2
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main(process.argv.slice(2)).catch((error) => {
    console.error(error instanceof Error ? error.message : error)
    process.exitCode = 1
  })
}
