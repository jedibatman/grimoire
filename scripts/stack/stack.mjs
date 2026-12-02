#!/usr/bin/env node
// Local stack commands for compose.yml. Node only, no dependencies.
//
// Two profiles, each its own Compose project with its own volumes, ports, and image tag:
//   app        grimoire-app: the day-to-day stack, which holds real data (the default)
//   validate   grimoire-validate: validation, restart gates, host runs, perf, and evidence
// `--profile validate` picks the second for start, stop, status, reset, verify, logs,
// catalog-bootstrap, catalog-sync, jobs, and the playtest commands. validate and restart-gates
// always use it.
// Every validate-profile command except status and logs holds one validate-profile lock in the
// repository's common Git directory, shared by all worktrees, so two cannot act on
// grimoire-validate at once; validate's lanes proceed under their parent's lock.
//
//   start [--no-build]   build the image (unless --no-build), migrate, serve web, and start
//                        the worker; creates .tmp/catalog-imports if missing
//   stop                 stop and remove the project's containers; keep its volumes
//   status               show the project's containers, the worker's health, and readiness
//   reset [--no-build] [--discard-data [--no-backup]]
//                        delete only the project's database and catalog cache volumes, then
//                        start clean. In the app profile it first counts users and refuses a
//                        database that has any, unless --discard-data, which writes a
//                        pg_dump backup to .tmp/backups first. --discard-data --no-backup
//                        deletes the data WITHOUT counting users or taking a backup, whether
//                        or not the database can start; it is the escape hatch for a database
//                        that cannot start, and nothing can bring that data back
//   verify               runtime image and same-origin assertions against a started stack
//   logs                 print the project's container logs
//   restart-gates        restart, rate-limit, and reset gates against a started validate stack
//                        (restart-gates.mjs); it ends with a reset, so it DELETES the
//                        grimoire-validate volumes and runs the reset guards first
//   validate             the full gate: a serial prefix (tool restore, format, Release build,
//                        release publish), then three concurrent lanes, each a
//                        `validate-lane` process logging to .tmp/validate/<lane>.log:
//                        dotnet (tests, EF checks), frontend (checks, Playwright), and stack
//                        (script tests, image, clean-volume Compose start/verify/
//                        restart-gates/stop in grimoire-validate); prints step times and the
//                        .NET test report; fails if any lane fails; refuses if the
//                        grimoire-validate stack is up. It never touches grimoire-app.
//   validate-lane <lane> internal: one validate lane (dotnet, frontend, or stack)
//   catalog-bootstrap [--force] [--no-build]
//                        build the image (unless --no-build), then import the image's copy
//                        of the committed seed bundle inline in a one-shot web container
//                        (starting db and migrate first); exits with the container's code:
//                        0 imported or no-op, 1 failed, 2 bad arguments
//   catalog-sync [--force] [--from-file <path>] [--sets-from-file <path>] [--no-build]
//                        build the image (unless --no-build), then enqueue one snapshot
//                        catalog refresh in a one-shot web container; the started worker
//                        runs it. Paths are container paths under /imports, the read-only
//                        mount of .tmp/catalog-imports. Exits with the container's code:
//                        0 queued or reused, 2 bad arguments or invalid values
//   jobs list [--queue <queue>] [--state <state>] | retry <id> | cancel <id>
//        | run-schedule <name> [--no-build]
//                        build the image (unless --no-build), then list, retry, or cancel
//                        jobs, or fire one registered schedule now, in a one-shot web
//                        container; run-schedule needs the started worker to run the fire.
//                        Exits with the container's code: 0 done, 1 not run in time,
//                        2 bad arguments, an ineligible or missing job, or an unknown schedule
//   rules-ingest (--file <name> | --url <https-url>) [--rules-version <v>]
//        [--effective-date <yyyy-mm-dd>] [--no-build]
//                        build the image (unless --no-build), then store one Comprehensive
//                        Rules source in a one-shot web container; files come from /imports,
//                        the read-only mount of .tmp/catalog-imports.
//                        Exits with the container's code: 0 completed, 1 failed provenance,
//                        2 bad input or a duplicate, 3 unavailable
//   banlist-ingest --file <name> [--no-build]
//                        the same for one banlist snapshot file under /imports: 0 stored,
//                        2 bad input or a duplicate, 3 unavailable
//   playtest-coverage (--user-email <e> --human-deck-id <id> --opponent-deck-id <id> x3
//        | --commander-catalog) [--json <path>] [--no-build]
//                        the read-only capability coverage report in a one-shot web
//                        container. With --json the container prints the report JSON on
//                        stdout, and this script writes it to <path> on the host; the
//                        container never writes a file
//
// Every Compose call names the project, file, and an empty env file explicitly, and gets
// the profile's variables (PROFILE_VARIABLES) in its own environment only, so neither
// COMPOSE_* variables nor the repository .env can redirect it. A profile variable already
// set in this process's environment is refused unless a parent stack.mjs set it for the
// same profile. Reset and validate also require the local default Docker context, and
// every start checks that the resolved configuration still names only the profile's
// project, volumes, ports, image, and database. Nothing here deletes or rewrites the host
// import directory.
import { spawn, spawnSync } from 'node:child_process'
import { createHash, randomBytes } from 'node:crypto'
import {
  appendFileSync,
  closeSync,
  existsSync,
  lstatSync,
  mkdirSync,
  openSync,
  readdirSync,
  readFileSync,
  realpathSync,
  renameSync,
  rmSync,
  statSync,
  writeFileSync,
} from 'node:fs'
import { dirname, isAbsolute, join, relative, resolve, sep } from 'node:path'
import { fileURLToPath } from 'node:url'

import { runRestartGates } from './restart-gates.mjs'

const scriptDirectory = dirname(fileURLToPath(import.meta.url))
export const repositoryRoot = resolve(scriptDirectory, '..', '..')

export const COMPOSE_FILE = join(repositoryRoot, 'compose.yml')
export const EMPTY_ENV_FILE = join(scriptDirectory, 'compose.env')
/** The Compose services, in start order. */
export const SERVICES = ['db', 'migrate', 'web', 'worker']
export const DATA_VOLUME_KEY = 'pgdata'
export const CACHE_VOLUME_KEY = 'catalog-cache'
/** The volume label whose value says whether a profile's volumes are disposable ("true") or not ("false"). */
export const DISPOSABLE_LABEL = 'grimoire.disposable'

/** One profile's project, volumes, host ports, and image tag. */
function defineProfile(name, { webPort, dbPort, disposable }) {
  const project = `grimoire-${name}`
  return Object.freeze({
    name,
    project,
    dataVolume: `${project}-pgdata`,
    cacheVolume: `${project}-catalog-cache`,
    webPort,
    dbPort,
    disposable,
    image: `${project}:local`,
    issuer: `http://localhost:${webPort}`,
    baseUrl: `http://127.0.0.1:${webPort}`,
  })
}

/** The only two projects stack.mjs runs. `app` holds the owner's data; `validate` is disposable. */
export const PROFILES = Object.freeze({
  app: defineProfile('app', { webPort: 4100, dbPort: 55433, disposable: false }),
  validate: defineProfile('validate', { webPort: 4110, dbPort: 55434, disposable: true }),
})
export const DEFAULT_PROFILE = PROFILES.app
export const VALIDATE_PROFILE = PROFILES.validate

/** The variables compose.yml requires (`${VAR:?}`), and the profile field each one carries. */
export const PROFILE_VARIABLES = Object.freeze({
  GRIMOIRE_PROJECT: 'project',
  GRIMOIRE_DATA_VOLUME: 'dataVolume',
  GRIMOIRE_CACHE_VOLUME: 'cacheVolume',
  GRIMOIRE_WEB_PORT: 'webPort',
  GRIMOIRE_DB_PORT: 'dbPort',
  GRIMOIRE_ISSUER: 'issuer',
  GRIMOIRE_IMAGE: 'image',
  GRIMOIRE_DISPOSABLE: 'disposable',
})
/** Names the profile a parent stack.mjs set the profile variables for. */
export const PROFILE_MARKER = 'GRIMOIRE_STACK_PROFILE'

/** The profile named `name`; throws for anything else. */
export function profileNamed(name) {
  if (!Object.hasOwn(PROFILES, name)) {
    throw new Error(`unknown profile ${JSON.stringify(name)}; expected ${Object.keys(PROFILES).join(' or ')}`)
  }
  return PROFILES[name]
}

/** The profile variables, as Compose reads them, for one profile. */
export function profileEnvironment(profile) {
  const env = {}
  for (const [variable, field] of Object.entries(PROFILE_VARIABLES)) {
    env[variable] = String(profile[field])
  }
  return env
}

/**
 * Problems with profile variables inherited from this process's environment. Values are
 * accepted only when a parent stack.mjs set the marker to the same profile and every
 * variable matches that profile exactly; any other inherited value could point Compose at
 * another project.
 */
export function checkInheritedProfile(env, profile) {
  const present = [...Object.keys(PROFILE_VARIABLES), PROFILE_MARKER].filter((name) => env[name] !== undefined)
  if (present.length === 0) {
    return []
  }
  const expected = { ...profileEnvironment(profile), [PROFILE_MARKER]: profile.name }
  const mismatched = Object.keys(expected).filter((name) => env[name] !== expected[name])
  if (env[PROFILE_MARKER] === profile.name && mismatched.length === 0) {
    return []
  }
  return [
    `unset ${present.sort().join(', ')}; stack.mjs sets the ${profile.name} profile's variables itself ` +
      'and passes them only to its own docker compose calls',
  ]
}

/** The volumes one profile's project declares, by Compose key; reset deletes exactly these. */
export function stackVolumes(profile = activeProfile) {
  return { [DATA_VOLUME_KEY]: profile.dataVolume, [CACHE_VOLUME_KEY]: profile.cacheVolume }
}

/** Host directory, relative to the repository, that web and worker mount read-only. */
export const IMPORT_DIRECTORY = join('.tmp', 'catalog-imports')
export const IMPORT_MOUNT_PATH = '/imports'
/** Where `reset --discard-data` writes its pg_dump backups. */
export const BACKUP_DIRECTORY = join('.tmp', 'backups')
export const RUNTIME_UID = '1654'
/** The committed seed bundle, relative to the repository, and the image's copy of it. */
export const SEED_DIRECTORY = join('src', 'catalog-seed', 'mtg')
export const SEED_IMAGE_DIRECTORY = '/app/catalog-seed/mtg'
export const SEED_MANIFEST = 'default_cards_seed_manifest.json'
/** Lists `<sha256>  ./<path>` for every file of the image's seed copy (busybox sha256sum). */
export const SEED_IMAGE_HASH_SCRIPT = `cd ${SEED_IMAGE_DIRECTORY} && find . -type f -exec sha256sum {} +`

/** The profile every command in this process runs against; `main` sets it once. */
let activeProfile = DEFAULT_PROFILE

/** Selects the profile for this process. */
export function useProfile(profile) {
  activeProfile = profile
}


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
 * Names `.dockerignore` re-excludes at any depth inside the seed bundle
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

// ---------------------------------------------------------------------------
// Pure guards (unit-tested in stack.test.mjs)
// ---------------------------------------------------------------------------

/**
 * Volume names a reset must never delete, whatever the configuration says: a missing name
 * always, and in the validate profile every `grimoire-app-` volume, which holds the owner's data.
 */
export function isDeniedVolumeName(name, profile = activeProfile) {
  if (typeof name !== 'string') {
    return true
  }
  return profile.name === VALIDATE_PROFILE.name && name.startsWith(`${PROFILES.app.project}-`)
}

/** COMPOSE_* variables can redirect a Compose project; reset refuses to run with any. */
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
  db: {
    volumes: [DATA_VOLUME_KEY],
    binds: [{ source: join('scripts', 'postgres-init'), exact: true, readOnly: true }],
  },
  web: { volumes: [], binds: [{ source: IMPORT_DIRECTORY, exact: false, readOnly: true }] },
  worker: {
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

/** The host port Compose publishes for `containerPort` on one service, or null. */
function publishedPort(service, containerPort) {
  const port = (service?.ports ?? []).find((entry) => Number(entry?.target) === containerPort)
  return port ? { hostIp: port.host_ip, published: String(port.published) } : null
}

/** Services that run the stack's own image. */
const IMAGE_SERVICES = ['migrate', 'web', 'worker']
/** Services that carry Identity__Issuer. */
const ISSUER_SERVICES = ['migrate', 'web', 'worker']

/**
 * Checks `docker compose config --format json` before start, verify, or reset trusts it.
 * `root` is the project directory Compose resolved relative bind sources against; `profile`
 * is the profile whose project, volumes, ports, image, and issuer the configuration must name.
 */
export function checkComposeConfig(config, { root = repositoryRoot, profile = activeProfile } = {}) {
  const problems = []
  if (config?.name !== profile.project) {
    problems.push(`project name is ${JSON.stringify(config?.name)}, expected ${profile.project}`)
  }

  const volumesByKey = stackVolumes(profile)
  const expectedKeys = Object.keys(volumesByKey).sort()
  const volumes = Object.entries(config?.volumes ?? {})
  const keys = volumes.map(([key]) => key).sort()
  if (JSON.stringify(keys) !== JSON.stringify(expectedKeys)) {
    problems.push(`volumes are ${JSON.stringify(keys)}, expected only ${expectedKeys.join(' and ')}`)
  }
  for (const [key, volume] of volumes) {
    const expected = volumesByKey[key]
    if (expected && volume?.name !== expected) {
      problems.push(`volume ${key} resolves to ${JSON.stringify(volume?.name)}, expected ${expected}`)
    }
    if (volume?.external) {
      problems.push(`volume ${key} is external`)
    }
    if (isDeniedVolumeName(volume?.name, profile)) {
      problems.push(`volume ${key} resolves to denied name ${JSON.stringify(volume?.name)}`)
    }
    if (volume?.labels?.[DISPOSABLE_LABEL] !== String(profile.disposable)) {
      problems.push(`volume ${key} lacks label ${DISPOSABLE_LABEL}=${profile.disposable}`)
    }
  }

  for (const [serviceName, service] of Object.entries(config?.services ?? {})) {
    for (const mount of service?.volumes ?? []) {
      problems.push(...checkServiceMount(serviceName, mount, root))
    }
  }

  for (const [serviceName, containerPort, expected] of [
    ['web', 8080, profile.webPort],
    ['db', 5432, profile.dbPort],
  ]) {
    const port = publishedPort(config?.services?.[serviceName], containerPort)
    if (port?.published !== String(expected) || port?.hostIp !== '127.0.0.1') {
      problems.push(`${serviceName} publishes ${JSON.stringify(port)}, expected 127.0.0.1:${expected}`)
    }
  }
  for (const serviceName of IMAGE_SERVICES) {
    const image = config?.services?.[serviceName]?.image
    if (image !== profile.image) {
      problems.push(`${serviceName} image is ${JSON.stringify(image)}, expected ${profile.image}`)
    }
  }
  for (const serviceName of ISSUER_SERVICES) {
    const issuer = config?.services?.[serviceName]?.environment?.Identity__Issuer
    if (issuer !== profile.issuer) {
      problems.push(`${serviceName} Identity__Issuer is ${JSON.stringify(issuer)}, expected ${profile.issuer}`)
    }
  }

  for (const [serviceName, variables] of Object.entries(EXPECTED_CONNECTIONS)) {
    const environment = config?.services?.[serviceName]?.environment ?? {}
    for (const [variable, username] of Object.entries(variables)) {
      for (const problem of checkConnectionString(environment[variable], username)) {
        problems.push(`${serviceName} ${variable}: ${problem}`)
      }
    }
  }

  problems.push(...checkTopology(config))

  for (const [serviceName, variables] of Object.entries(FORBIDDEN_CONNECTIONS)) {
    const environment = config?.services?.[serviceName]?.environment ?? {}
    for (const variable of variables) {
      if (Object.hasOwn(environment, variable)) {
        problems.push(`${serviceName} ${variable}: must not be set; only migrate carries the migrator credential`)
      }
    }
  }

  return problems
}

/**
 * Playtest sessions live in the one `web` process's memory, so `web` runs exactly one
 * instance and `worker` runs only the `worker` mode, which never hosts the session store.
 */
export function checkTopology(config) {
  const problems = []
  const web = config?.services?.web
  for (const [field, value] of [['deploy.replicas', web?.deploy?.replicas], ['scale', web?.scale]]) {
    if (value !== undefined && value !== null && Number(value) !== 1) {
      problems.push(`service web declares ${field} ${JSON.stringify(value)}; playtest sessions need exactly one web instance`)
    }
  }
  const workerCommand = config?.services?.worker?.command
  if (config?.services?.worker && JSON.stringify(workerCommand) !== JSON.stringify(['worker'])) {
    problems.push(`service worker runs ${JSON.stringify(workerCommand ?? null)}, expected only the worker mode`)
  }
  return problems
}

/** Connection strings Compose must resolve to the stack's own database, per service. */
export const EXPECTED_CONNECTIONS = {
  migrate: {
    ConnectionStrings__Platform: 'grimoire_web',
    ConnectionStrings__PlatformMigrations: 'grimoire_migrator',
  },
  web: {
    ConnectionStrings__Platform: 'grimoire_web',
  },
  worker: {
    ConnectionStrings__Platform: 'grimoire_web',
  },
}

/** Connection variables a service must not carry at all, even empty. */
export const FORBIDDEN_CONNECTIONS = {
  web: ['ConnectionStrings__PlatformMigrations'],
  worker: ['ConnectionStrings__PlatformMigrations'],
}

const ALLOWED_CONNECTION_KEYS = new Set(['host', 'port', 'database', 'username', 'password'])

/**
 * Parses a stack connection string strictly: only Host/Port/Database/Username/Password
 * (so Npgsql aliases such as Server or DB cannot override them), no repeated keys, and
 * no quoting. Never includes values in problems.
 */
export function parseConnectionString(text) {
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

export function checkConnectionString(text, expectedUsername) {
  const { values, problems } = parseConnectionString(text)
  const expected = { host: 'db', port: '5432', database: 'grimoire', username: expectedUsername }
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
export const PASSWORD_VARIABLES = ['GRIMOIRE_DB_ADMIN_PASSWORD', 'GRIMOIRE_MIGRATOR_PASSWORD', 'GRIMOIRE_WEB_PASSWORD']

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
    problems.push('unset DOCKER_HOST; destructive stack commands only use the local default daemon')
  }
  if (typeof env.DOCKER_CONTEXT === 'string' && env.DOCKER_CONTEXT !== '' && !LOCAL_DOCKER_CONTEXTS.includes(env.DOCKER_CONTEXT)) {
    problems.push(`DOCKER_CONTEXT is ${JSON.stringify(env.DOCKER_CONTEXT)}, expected ${LOCAL_DOCKER_CONTEXTS.join(' or ')}`)
  }
  if (!LOCAL_DOCKER_CONTEXTS.includes(activeContext)) {
    problems.push(`active Docker context is ${JSON.stringify(activeContext)}, expected ${LOCAL_DOCKER_CONTEXTS.join(' or ')}`)
  }
  return problems
}

/** Checks `docker volume inspect` output for a stack volume reset is about to delete. */
export function checkVolumeInspect(inspect, key = DATA_VOLUME_KEY, profile = activeProfile) {
  const problems = []
  if (!Array.isArray(inspect) || inspect.length !== 1) {
    return ['volume inspect did not return exactly one volume']
  }

  const [volume] = inspect
  const labels = volume.Labels ?? {}
  const expected = stackVolumes(profile)[key]
  if (!expected) {
    return [`${JSON.stringify(key)} is not a stack volume key`]
  }
  if (volume.Name !== expected) {
    problems.push(`volume is ${JSON.stringify(volume.Name)}, expected ${expected}`)
  }
  if (isDeniedVolumeName(volume.Name, profile)) {
    problems.push(`volume ${JSON.stringify(volume.Name)} is on the denylist`)
  }
  if (labels['com.docker.compose.project'] !== profile.project) {
    problems.push(
      `volume project label is ${JSON.stringify(labels['com.docker.compose.project'])}, expected ${profile.project}`,
    )
  }
  if (labels['com.docker.compose.volume'] !== key) {
    problems.push(`volume key label is ${JSON.stringify(labels['com.docker.compose.volume'])}, expected ${key}`)
  }
  if (labels[DISPOSABLE_LABEL] !== String(profile.disposable)) {
    problems.push(`volume lacks label ${DISPOSABLE_LABEL}=${profile.disposable}`)
  }

  return problems
}

/**
 * Checks containers (`docker ps -a --filter volume=… --format '{{json .}}'`) that use
 * the volume. Any container outside the profile's project is a reason to refuse; with
 * `allowOwnProject: false` (after `down`) any remaining container is.
 */
export function checkVolumeUsers(containers, { allowOwnProject, profile = activeProfile }) {
  return containers
    .filter(
      (container) => !allowOwnProject || parseLabels(container.Labels)['com.docker.compose.project'] !== profile.project,
    )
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

/**
 * How reset treats existing data, from the users count and the flags (app profile only).
 * `count` is a number, or null when the database could not start or the count failed.
 * Returns `{ action: 'wipe' | 'backup' | 'refuse', reason }`.
 */
export function decideReset({ count, discardData, noBackup }) {
  if (noBackup && !discardData) {
    return { action: 'refuse', reason: '--no-backup needs --discard-data' }
  }
  if (count === null) {
    return discardData && noBackup
      ? {
          action: 'wipe',
          reason: 'discarding the data WITHOUT a backup and without counting users (--discard-data --no-backup); it cannot be recovered',
        }
      : {
          action: 'refuse',
          reason:
            'could not count users in the database; nothing was deleted. ' +
            '`pnpm reset --discard-data --no-backup` deletes it WITHOUT a backup, whether or not the database can start, ' +
            'and the data cannot be recovered',
        }
  }
  if (count === 0) {
    return { action: 'wipe', reason: 'the database has no users' }
  }
  if (!discardData) {
    return {
      action: 'refuse',
      reason: `the database has ${count} user(s); run \`pnpm reset --discard-data\` to back it up to ${BACKUP_DIRECTORY} and discard it`,
    }
  }
  return noBackup
    ? { action: 'wipe', reason: `discarding ${count} user(s) WITHOUT a backup (--discard-data --no-backup); they cannot be recovered` }
    : { action: 'backup', reason: `backing up ${count} user(s) before discarding them` }
}

/**
 * The users count, in three read-only queries: no `grimoire` database, or no `public.users`
 * table in it, means no users.
 */
export const USERS_DATABASE_SQL = "SELECT count(*) FROM pg_database WHERE datname = 'grimoire'"
export const USERS_TABLE_SQL = "SELECT count(*) FROM pg_class WHERE oid = to_regclass('public.users')"
export const USERS_COUNT_SQL = 'SELECT count(*) FROM public.users'

/** A strict non-negative integer from `psql -tAX` output, or null. */
export function parseCount(text) {
  const value = String(text ?? '').trim()
  return /^[0-9]+$/.test(value) ? Number(value) : null
}

/** The backup file name for a UTC instant: `20261123T171500Z.dump`. */
export function backupFileName(date = new Date()) {
  return `${date.toISOString().replace(/[-:]/g, '').replace(/\.\d{3}Z$/, 'Z')}.dump`
}

/** The commands whose arguments, apart from --no-build and --profile, are the mode's own and are forwarded unchecked. */
export const FORWARDING_COMMANDS = new Set(['catalog-sync', 'jobs', 'rules-ingest', 'banlist-ingest', 'playtest-coverage'])
/** Forwarding commands that take `--json <host path>` for themselves and forward a bare `--json`. */
export const JSON_REPORT_COMMANDS = new Set(['playtest-coverage'])
/** Commands that always run the validate profile. */
export const VALIDATE_ONLY_COMMANDS = new Set(['validate', 'validate-lane', 'restart-gates'])

/** Removes `--profile <name>` or `--profile=<name>`; answers the remaining arguments and the name. */
export function takeProfile(args) {
  const rest = []
  let profile
  let error = null
  for (let index = 0; index < args.length; index += 1) {
    const argument = args[index]
    if (argument === '--profile' || argument.startsWith('--profile=')) {
      const value = argument === '--profile' ? args[++index] : argument.slice('--profile='.length)
      if (value === undefined || value === '' || value.startsWith('--')) {
        error = '--profile needs app or validate'
      } else if (profile !== undefined && profile !== value) {
        error = '--profile is given twice'
      } else if (!Object.hasOwn(PROFILES, value)) {
        error = `unknown profile ${JSON.stringify(value)}`
      } else {
        profile = value
      }
      continue
    }
    rest.push(argument)
  }
  return { rest, profile, error }
}

/**
 * Removes `--json <path>` or `--json=<path>`; answers the remaining arguments, the host path,
 * and an error. The mode itself gets a bare `--json` in the same place.
 */
export function takeJsonPath(args) {
  const rest = []
  let jsonPath
  let error = null
  for (let index = 0; index < args.length; index += 1) {
    const argument = args[index]
    if (argument === '--json' || argument.startsWith('--json=')) {
      const value = argument === '--json' ? args[++index] : argument.slice('--json='.length)
      if (value === undefined || value === '' || value.startsWith('--')) {
        error = '--json needs a host path'
      } else if (jsonPath !== undefined) {
        error = '--json may appear once'
      } else {
        jsonPath = value
        rest.push('--json')
      }
      continue
    }
    rest.push(argument)
  }
  return { rest, jsonPath, error }
}

export function parseArguments(argv) {
  const [command, ...all] = argv
  const { rest, profile: profileName, error } = takeProfile(all)
  const profile = VALIDATE_ONLY_COMMANDS.has(command) ? VALIDATE_PROFILE : PROFILES[profileName ?? DEFAULT_PROFILE.name]
  const base = { command, profile, profileError: error }
  if (VALIDATE_ONLY_COMMANDS.has(command) && profileName !== undefined && profileName !== VALIDATE_PROFILE.name) {
    base.profileError = `${command} runs only the validate profile`
  }
  if (FORWARDING_COMMANDS.has(command)) {
    // The mode validates its own arguments and exits 2 on a bad one.
    const forward = rest.filter((argument) => argument !== '--no-build')
    const fields = { noBuild: rest.includes('--no-build'), force: false, discardData: false, noBackup: false, unknown: [], extra: [] }
    if (JSON_REPORT_COMMANDS.has(command)) {
      const json = takeJsonPath(forward)
      return { ...base, profileError: base.profileError ?? json.error, ...fields, forward: json.rest, jsonPath: json.jsonPath }
    }
    return { ...base, ...fields, forward }
  }
  const flags = new Set(rest.filter((argument) => argument.startsWith('--')))
  const extra = rest.filter((argument) => !argument.startsWith('--'))
  const known = new Set(['--no-build'])
  // --force belongs to catalog-bootstrap alone, and the data flags to reset alone.
  if (command === 'catalog-bootstrap') {
    known.add('--force')
  }
  if (command === 'reset') {
    known.add('--discard-data')
    known.add('--no-backup')
  }
  const unknown = [...flags].filter((flag) => !known.has(flag))
  const has = (flag) => known.has(flag) && flags.has(flag)
  return {
    ...base,
    noBuild: flags.has('--no-build'),
    force: has('--force'),
    discardData: has('--discard-data'),
    noBackup: has('--no-backup'),
    unknown,
    extra,
  }
}

/**
 * The Compose arguments of a catalog-bootstrap run: a one-shot, removed web container with
 * its mode overridden. `run` publishes no ports and starts db and migrate first through
 * web's dependencies. Only --force is forwarded to the mode.
 */
export function catalogBootstrapComposeArgs({ force }) {
  return ['run', '--rm', 'web', 'catalog-bootstrap', ...(force ? ['--force'] : [])]
}

/**
 * The Compose arguments of a forwarding one-shot run (catalog-sync, jobs, and the playtest
 * commands): like catalog-bootstrap, a one-shot, removed web container with its mode
 * overridden and no published port, followed by the mode's own arguments. A run whose
 * stdout is captured gets no TTY (`-T`), so the report arrives byte for byte on stdout.
 */
export function oneShotComposeArgs(mode, forward, { captureStdout = false } = {}) {
  if (!FORWARDING_COMMANDS.has(mode)) {
    throw new Error(`${mode} is not a forwarding one-shot mode`)
  }
  return ['run', '--rm', ...(captureStdout ? ['-T'] : []), 'web', mode, ...forward]
}

// ---------------------------------------------------------------------------
// Process helpers
// ---------------------------------------------------------------------------

/**
 * The environment of every child process: no COMPOSE_* variable and no profile variable,
 * so only `compose` hands a profile to Docker, and only for its own call.
 */
export function childEnvironment() {
  const env = { ...process.env }
  for (const key of [...findComposeEnvironment(env), ...Object.keys(PROFILE_VARIABLES), PROFILE_MARKER, VALIDATE_LOCK_VARIABLE]) {
    delete env[key]
  }
  if (heldValidateLockToken !== undefined) {
    env[VALIDATE_LOCK_VARIABLE] = heldValidateLockToken
  }
  return env
}

function run(command, args, { capture = false, allowFailure = false, env, binary = false } = {}) {
  const result = spawnSync(command, args, {
    cwd: repositoryRoot,
    env: env ?? childEnvironment(),
    encoding: binary ? 'buffer' : 'utf8',
    stdio: capture ? ['ignore', 'pipe', 'pipe'] : 'inherit',
    maxBuffer: binary ? 16 * 1024 * 1024 * 1024 : 64 * 1024 * 1024,
  })
  if (result.error) {
    throw result.error
  }
  if (result.status !== 0 && !allowFailure) {
    const detail = capture ? `\n${String(result.stderr ?? '')}`.trimEnd() : ''
    throw new Error(`${command} ${args.join(' ')} exited with ${result.status ?? result.signal}${detail}`)
  }
  return { status: result.status, stdout: result.stdout ?? '', stderr: result.stderr ?? '' }
}

/** The fixed arguments of every Compose call for one profile. */
export function composeBase(profile = activeProfile) {
  return [
    'compose',
    '--project-name',
    profile.project,
    '--project-directory',
    repositoryRoot,
    '--file',
    COMPOSE_FILE,
    '--env-file',
    EMPTY_ENV_FILE,
  ]
}

/** One Compose call, with the active profile's variables in its environment only. */
function compose(args, options = {}) {
  return run('docker', [...composeBase(activeProfile), ...args], {
    ...options,
    env: { ...childEnvironment(), ...profileEnvironment(activeProfile) },
  })
}

function docker(args, options) {
  return run('docker', args, options)
}

function inspectVolume(name) {
  return volumeState(name).inspect
}

/**
 * One `docker volume inspect`: `{ inspect }` when the volume exists, `{ inspect: null }` when
 * Docker says it does not, and `{ inspect: null, error }` for any other failure.
 */
function volumeState(name) {
  const result = docker(['volume', 'inspect', name], { capture: true, allowFailure: true })
  return classifyVolumeInspect(result)
}

/** Classifies a captured `docker volume inspect` result; see volumeState. */
export function classifyVolumeInspect({ status, stdout, stderr }) {
  if (status === 0) {
    try {
      return { inspect: JSON.parse(stdout), error: null }
    } catch {
      return { inspect: null, error: 'docker volume inspect printed unreadable output' }
    }
  }
  if (/no such volume/i.test(String(stderr))) {
    return { inspect: null, error: null }
  }
  return { inspect: null, error: `docker volume inspect exited ${status}: ${String(stderr).trim() || 'no detail'}` }
}

function containerId(service, { all = false } = {}) {
  const args = ['ps', '-q', ...(all ? ['-a'] : []), service]
  return compose(args, { capture: true }).stdout.trim().split('\n').filter(Boolean)[0] ?? null
}

async function readiness() {
  const response = await fetch(`${activeProfile.baseUrl}/health/ready`)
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

/** One read-only `psql -tAX` query in the db container. */
function psql(database, query, options = {}) {
  return compose(
    ['exec', '-T', 'db', 'psql', '-U', 'postgres', '-d', database, '-tAX', '-v', 'ON_ERROR_STOP=1', '-c', query],
    { capture: true, ...options },
  )
}

// ---------------------------------------------------------------------------
// Commands
// ---------------------------------------------------------------------------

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
  if (!noBuild) {
    compose(['build', 'web'])
  }
  // Waiting on web and worker also waits for db health and a successful migrate. Both run
  // the image web builds.
  compose(['up', '--detach', '--no-build', '--wait', '--wait-timeout', '180', 'web', 'worker'])
  const ready = await readinessAfterStart()
  console.log(`${activeProfile.project} ready at ${activeProfile.issuer} (${ready.status}): ${JSON.stringify(ready.body)}`)
  console.log(`worker: ${workerState() ?? 'not running'}`)
}

export function catalogBootstrap({ force, noBuild }) {
  guardConfiguration()
  // web binds the import directory, so it must exist before Compose runs it.
  ensureImportDirectory()
  if (!noBuild) {
    compose(['build', 'web'])
  }
  const result = compose(catalogBootstrapComposeArgs({ force }), { allowFailure: true })
  process.exitCode = result.status ?? 1
}

/**
 * catalog-sync, jobs, and the playtest commands: catalog-bootstrap's guards and image build,
 * then the one-shot run. With a JSON report path, the container's stdout is streamed into a file
 * beside that host path and kept when the run succeeds; the container itself never writes a file.
 */
export function oneShot(mode, { forward, noBuild, jsonPath }) {
  guardConfiguration()
  // web binds the import directory, so it must exist before Compose runs it.
  ensureImportDirectory()
  if (!noBuild) {
    compose(['build', 'web'])
  }
  if (jsonPath === undefined) {
    const result = compose(oneShotComposeArgs(mode, forward), { allowFailure: true })
    process.exitCode = result.status ?? 1
    return
  }
  process.exitCode = runToJsonReport(
    'docker',
    [...composeBase(activeProfile), ...oneShotComposeArgs(mode, forward, { captureStdout: true })],
    jsonPath,
    { env: { ...childEnvironment(), ...profileEnvironment(activeProfile) } },
  )
}

/**
 * Runs a command whose stdout is a JSON report, streaming that stdout into a temporary file beside
 * the host path instead of holding it in memory, so a report larger than any capture buffer arrives
 * whole. A relative
 * path resolves against the directory pnpm was run from. When the directory or the temporary file
 * cannot be created, it prints why, runs nothing, and answers 1. Otherwise it answers
 * `finishJsonReport`'s code.
 */
export function runToJsonReport(
  command,
  args,
  jsonPath,
  {
    env = childEnvironment(),
    spawn = spawnSync,
    mkdir = mkdirSync,
    open = openSync,
    close = closeSync,
    remove = (path) => rmSync(path, { force: true }),
    cwd = process.env.INIT_CWD || process.cwd(),
    finish = finishJsonReport,
  } = {},
) {
  const target = resolve(cwd, jsonPath)
  const temporary = `${target}.${process.pid}.tmp`
  let descriptor
  try {
    mkdir(dirname(target), { recursive: true })
    descriptor = open(temporary, 'w')
  } catch (error) {
    console.error(`the report could not be written to ${target}: ${error.code ?? error.message}`)
    return 1
  }
  let result
  try {
    result = spawn(command, args, { cwd: repositoryRoot, env, stdio: ['ignore', descriptor, 'inherit'] })
    if (result.error) {
      throw result.error
    }
  } catch (error) {
    close(descriptor)
    remove(temporary)
    throw error
  }
  close(descriptor)
  return finish(target, temporary, result.status)
}

/**
 * Keeps or discards a streamed one-shot report and answers the exit code: the container's code,
 * or 1 when it succeeded but printed no JSON or the file could not be written. A successful
 * report gains a final LF if it lacks one and is renamed over the host path, so a reader never sees
 * a partial report. A failed run keeps no file and passes its stdout through. The report is read
 * once as a string to check that it is JSON, so one too large for a string (about 512 MiB) is
 * refused as unwritable.
 */
export function finishJsonReport(
  target,
  temporary,
  status,
  {
    read = (path) => readFileSync(path, 'utf8'),
    append = appendFileSync,
    rename = renameSync,
    remove = (path) => rmSync(path, { force: true }),
    print = (text) => process.stdout.write(text),
  } = {},
) {
  let kept = false
  try {
    if (status !== 0) {
      let output = ''
      try {
        output = read(temporary)
      } catch {
        // A failed run's output is passed through when it can be read; its code still stands.
      }
      if (output) {
        print(output)
      }
      return status ?? 1
    }
    const text = read(temporary)
    try {
      JSON.parse(text)
    } catch {
      console.error('the report was not JSON; no file was written')
      return 1
    }
    if (!text.endsWith('\n')) {
      append(temporary, '\n')
    }
    rename(temporary, target)
    kept = true
  } catch (error) {
    console.error(`the report could not be written to ${target}: ${error.code ?? error.message}`)
    return 1
  } finally {
    if (!kept) {
      remove(temporary)
    }
  }
  console.error(`report written to ${target}`)
  return 0
}

export function stop() {
  // Stops web, worker, and every other container of the project. No --volumes: the
  // database and catalog cache survive a stop. Reset is the only deleter.
  compose(['down', '--remove-orphans'])
}

/** Prints the project's container logs (CI uses it after a failure). */
export function logs() {
  compose(['logs', '--no-color', '--timestamps'])
}

/** `running healthy`, `exited none`, and so on, or null when the worker has no container. */
function workerState() {
  const worker = containerId('worker', { all: true })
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
  console.log(`worker: ${workerState() ?? 'no container'}`)
  try {
    const ready = await readiness()
    console.log(`readiness ${ready.status}: ${JSON.stringify(ready.body)}`)
  } catch {
    console.log(`readiness: web is not reachable on :${activeProfile.webPort}`)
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

/** Profile, password, and Compose-config guards every stack command runs. */
function guardConfiguration() {
  const problems = [...checkInheritedProfile(process.env, activeProfile), ...checkPasswordEnvironment(process.env)]
  if (problems.length > 0) {
    refuse(problems)
  }
  const config = JSON.parse(compose(['config', '--format', 'json'], { capture: true }).stdout)
  const configProblems = checkComposeConfig(config)
  if (configProblems.length > 0) {
    refuse(configProblems)
  }
}

/** Extra guards before anything that can delete a stack volume. */
function guardDestructive() {
  const composeEnvironment = findComposeEnvironment(process.env)
  if (composeEnvironment.length > 0) {
    refuse([`unset ${composeEnvironment.join(', ')} first; only the profile's own project may be reset`])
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
 * Users in the existing database volume, or null when db cannot start or a query fails.
 * Starts only db, on the existing volume, whether or not the stack was running.
 */
function countUsers() {
  const up = compose(['up', '--detach', '--no-build', '--no-deps', '--wait', '--wait-timeout', '120', 'db'], {
    allowFailure: true,
  })
  if (up.status !== 0) {
    return null
  }
  const query = (database, sql) => {
    const result = psql(database, sql, { allowFailure: true })
    return result.status === 0 ? parseCount(result.stdout) : null
  }
  const databases = query('postgres', USERS_DATABASE_SQL)
  if (databases === null || databases === 0) {
    return databases
  }
  const tables = query('grimoire', USERS_TABLE_SQL)
  if (tables === null || tables === 0) {
    return tables
  }
  return query('grimoire', USERS_COUNT_SQL)
}

/** Writes a `pg_dump -Fc` of the grimoire database under .tmp/backups; answers its path. */
function backupDatabase() {
  const result = compose(['exec', '-T', 'db', 'pg_dump', '-U', 'postgres', '-Fc', 'grimoire'], {
    capture: true,
    allowFailure: true,
    binary: true,
  })
  if (result.status !== 0 || result.stdout.length === 0) {
    refuse([`the backup failed (pg_dump exited ${result.status}); nothing was deleted`])
  }
  const directory = join(repositoryRoot, BACKUP_DIRECTORY)
  mkdirSync(directory, { recursive: true })
  const path = join(directory, backupFileName())
  writeFileSync(path, result.stdout, { flag: 'wx' })
  if (statSync(path).size === 0) {
    refuse([`the backup ${relative(repositoryRoot, path)} is empty; nothing was deleted`])
  }
  console.log(`Backed up the database to ${relative(repositoryRoot, path)} (${statSync(path).size} bytes).`)
  return path
}

/**
 * How the users guard learns the count from the wipe's one inspect of the data volume:
 * 'none' when Docker says the volume does not exist (no users), 'unknown' when the inspect
 * failed or --discard-data --no-backup skips counting, and 'count' to start db and count.
 */
export function usersCountPlan(dataVolume, { discardData, noBackup }) {
  if (dataVolume?.error || dataVolume === undefined) {
    return 'unknown'
  }
  if (!dataVolume.inspect) {
    return 'none'
  }
  return discardData && noBackup ? 'unknown' : 'count'
}

/**
 * The app profile's users guard: a database with users is deleted only with --discard-data,
 * after a backup, or with --discard-data --no-backup, which discards it without a backup whether
 * or not the database can start. `dataVolume` is the wipe's own inspect of the data volume, so
 * the guard and the deletion judge the same volume.
 */
function guardUsers({ discardData, noBackup, dataVolume }) {
  if (activeProfile.name !== PROFILES.app.name) {
    return
  }
  const plan = usersCountPlan(dataVolume, { discardData, noBackup })
  const count = plan === 'none' ? 0 : plan === 'count' ? countUsers() : null
  const decision = decideReset({ count, discardData, noBackup })
  if (decision.action === 'refuse') {
    refuse([decision.reason])
  }
  console.log(`${activeProfile.dataVolume}: ${decision.reason}.`)
  if (decision.action === 'backup') {
    backupDatabase()
  }
}

/**
 * Stops the project and deletes only its database and catalog cache volumes. The host
 * import directory is a bind, not a volume, and is never touched.
 */
function wipeStackVolumes({ discardData = false, noBackup = false } = {}) {
  guardDestructive()

  const existing = {}
  const states = {}
  const before = []
  for (const [key, name] of Object.entries(stackVolumes())) {
    states[key] = volumeState(name)
    existing[key] = states[key].inspect
    if (states[key].error) {
      before.push(`could not inspect ${name} (${states[key].error}); nothing was deleted`)
    }
    if (existing[key]) {
      before.push(...checkVolumeInspect(existing[key], key), ...checkVolumeUsers(listVolumeUsers(name), { allowOwnProject: true }))
    }
  }
  if (before.length > 0) {
    refuse(before)
  }

  guardUsers({ discardData, noBackup, dataVolume: states[DATA_VOLUME_KEY] })

  stop()

  // Re-check after `down`: the same volumes, still labelled as ours, and nothing using them.
  const after = []
  const removable = []
  for (const [key, name] of Object.entries(stackVolumes())) {
    if (!existing[key]) {
      console.log(`${name} does not exist; nothing to delete.`)
      continue
    }
    const current = inspectVolume(name)
    if (!current) {
      continue
    }
    after.push(...checkVolumeInspect(current, key), ...checkVolumeUsers(listVolumeUsers(name), { allowOwnProject: false }))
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

export async function reset({ noBuild, discardData = false, noBackup = false }) {
  wipeStackVolumes({ discardData, noBackup })
  await start({ noBuild })
}

/** A well-formed identifier for the anonymous catalog probes; no catalog is read for them. */
const CATALOG_PROBE_ID = '00000000-0000-4000-8000-000000000001'

/** A legality key for the anonymous rules support format probes; no snapshot is read for them. */
const CATALOG_PROBE_FORMAT = 'commander'

/**
 * The catalog routes verify probes anonymously: every browser and public catalog read,
 * rules support included, each refused with 401 before catalog readiness, so an anonymous
 * probe never reads the catalog or learns its state.
 */
export const CATALOG_BROWSER_PROBES = [
  '/app-api/catalog/mtg/cards',
  `/app-api/catalog/mtg/cards/${CATALOG_PROBE_ID}`,
  `/app-api/catalog/mtg/cards/${CATALOG_PROBE_ID}/prints`,
  `/app-api/catalog/mtg/cards/${CATALOG_PROBE_ID}/rules-support`,
  `/app-api/catalog/mtg/prints/${CATALOG_PROBE_ID}`,
  '/app-api/catalog/mtg/filter-options',
  '/app-api/catalog/mtg/rules-support/formats',
  `/app-api/catalog/mtg/rules-support/formats/${CATALOG_PROBE_FORMAT}`,
  `/app-api/catalog/mtg/rules-support/formats/${CATALOG_PROBE_FORMAT}/cards`,
]

export const CATALOG_PUBLIC_PROBES = [
  '/api/v1/catalog/mtg/cards',
  `/api/v1/catalog/mtg/cards/${CATALOG_PROBE_ID}`,
  `/api/v1/catalog/mtg/cards/${CATALOG_PROBE_ID}/prints`,
  `/api/v1/catalog/mtg/cards/${CATALOG_PROBE_ID}/rules-support`,
  `/api/v1/catalog/mtg/prints/${CATALOG_PROBE_ID}`,
  '/api/v1/catalog/mtg/rules-support/formats',
  `/api/v1/catalog/mtg/rules-support/formats/${CATALOG_PROBE_FORMAT}`,
  `/api/v1/catalog/mtg/rules-support/formats/${CATALOG_PROBE_FORMAT}/cards`,
]

/**
 * The collection routes verify probes anonymously:
 * every browser and public operation, each refused with 401 before the collection gate,
 * so an anonymous probe never reads a row or learns the collection state.
 */
export const COLLECTION_BROWSER_PROBES = [
  ['GET', '/app-api/collection/cards'],
  ['POST', '/app-api/collection/cards'],
  ['GET', `/app-api/collection/cards/${CATALOG_PROBE_ID}`],
  ['PATCH', `/app-api/collection/cards/${CATALOG_PROBE_ID}`],
  ['DELETE', `/app-api/collection/cards/${CATALOG_PROBE_ID}`],
  ['POST', '/app-api/collection/import/preview'],
  ['POST', '/app-api/collection/import/apply'],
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
 * The shape rows the collection gate needs: `collection` names the
 * collection manifest and `catalog` the catalog manifest this build expects. With the
 * marker verified, which /health/ready proves, the gate is open, so no collection route
 * answers 503 on a migrated stack.
 */
export const EXPECTED_COLLECTION_GATE_SHAPES = { catalog: 'v1', collection: 'v1' }

export const COLLECTION_GATE_SQL = [
  "SELECT shape || '|' || manifest_version FROM grimoire_platform.shape_versions",
  "WHERE shape IN ('catalog', 'collection')",
  'ORDER BY shape',
].join('\n')

/** Compares `psql -tAX` output of COLLECTION_GATE_SQL with the expected shapes; answers the problems. */
export function checkCollectionGateShapes(text, expected = EXPECTED_COLLECTION_GATE_SHAPES) {
  return checkShapeRows(text, expected)
}

/**
 * The shape row the analytics gate needs: `analytics` names the analytics manifest this build
 * expects. With the marker verified, which /health/ready proves, the gate is open, so the
 * dashboard, events, and usage routes never answer 503 on a migrated stack.
 */
export const EXPECTED_ANALYTICS_GATE_SHAPES = { analytics: 'v1' }

export const ANALYTICS_GATE_SQL = [
  "SELECT shape || '|' || manifest_version FROM grimoire_platform.shape_versions",
  "WHERE shape = 'analytics'",
].join('\n')

/** Compares `psql -tAX` output of ANALYTICS_GATE_SQL with the expected shape; answers the problems. */
export function checkAnalyticsGateShapes(text, expected = EXPECTED_ANALYTICS_GATE_SHAPES) {
  return checkShapeRows(text, expected)
}

/**
 * The analytics dashboard route verify probes anonymously. Its capability policy refuses an
 * anonymous caller with 401 before the request protection and the analytics gate, so the probe
 * never captures a snapshot or learns the analytics state.
 */
export const ANALYTICS_DASHBOARD_PROBE = ['POST', '/app-api/analytics/dashboard']

/**
 * Compares `shape|version` lines with the expected shapes: each expected shape once with its
 * version, and no other row. Answers the problems.
 */
function checkShapeRows(text, expected) {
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

/** The documentation page's Content-Security-Policy. */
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
  const check = async (name, assertion) => {
    try {
      const detail = await assertion()
      results.push({ name, ok: true })
      console.log(`PASS ${name}${detail ? ` - ${detail}` : ''}`)
    } catch (error) {
      results.push({ name, ok: false })
      const message = error instanceof Error ? error.message : String(error)
      console.log(`FAIL ${name} - ${message}`)
    }
  }
  const expect = (condition, message) => {
    if (!condition) {
      throw new Error(message)
    }
  }

  guardConfiguration()
  const { baseUrl, image, cacheVolume } = activeProfile
  const web = containerId('web')
  const worker = containerId('worker')
  const migrate = containerId('migrate', { all: true })
  if (!web || !migrate) {
    throw new Error(`The ${activeProfile.project} stack is not running; run \`${startCommand()}\` first.`)
  }

  const execWeb = (script) => docker(['exec', web, 'sh', '-c', script], { capture: true }).stdout.trim()

  await check('image user is non-root uid 1654', () => {
    const configured = docker(['image', 'inspect', image, '--format', '{{.Config.User}}'], {
      capture: true,
    }).stdout.trim()
    const running = execWeb('id -u')
    expect(configured === RUNTIME_UID, `image USER is ${JSON.stringify(configured)}`)
    expect(running === RUNTIME_UID, `web runs as uid ${running}`)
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
    const response = await fetch(`${baseUrl}/`, { redirect: 'manual' })
    shell = await response.text()
    expect(response.status === 200, `status ${response.status}`)
    expect(response.headers.get('content-type')?.startsWith('text/html'), 'not text/html')
    expect(shell.includes('/app-assets/'), 'shell does not reference /app-assets/')
  })

  await check(
    'GET / shell is not cacheable as immutable (Cache-Control: no-cache)',
    async () => {
      const response = await fetch(`${baseUrl}/`, { redirect: 'manual' })
      const cacheControl = response.headers.get('cache-control') ?? ''
      expect(/no-cache/.test(cacheControl), `Cache-Control is ${JSON.stringify(cacheControl)}`)
      return cacheControl
    },
  )

  await check('GET /catalog direct refresh serves the shell', async () => {
    const response = await fetch(`${baseUrl}/catalog`, { redirect: 'manual' })
    const body = await response.text()
    expect(response.status === 200, `status ${response.status}`)
    expect(body === shell, 'body differs from the / shell')
  })

  const asset = /(?:src|href)="(\/app-assets\/assets\/[^"]+\.js)"/.exec(shell)?.[1]
  await check('GET the shell entry script under /app-assets/', async () => {
    expect(asset, 'no /app-assets/assets/*.js reference in the shell')
    const response = await fetch(`${baseUrl}${asset}`)
    await response.arrayBuffer()
    expect(response.status === 200, `status ${response.status}`)
    expect(/javascript/.test(response.headers.get('content-type') ?? ''), 'not JavaScript')
    return asset
  })

  await check(
    'fingerprinted asset is immutable for a year',
    async () => {
      expect(asset, 'no asset to check')
      const response = await fetch(`${baseUrl}${asset}`)
      await response.arrayBuffer()
      const cacheControl = response.headers.get('cache-control') ?? ''
      expect(
        /public/.test(cacheControl) && /max-age=31536000/.test(cacheControl) && /immutable/.test(cacheControl),
        `Cache-Control is ${JSON.stringify(cacheControl)}`,
      )
      return cacheControl
    },
  )

  await check(
    'missing /app-assets/ file is 404, not the shell',
    async () => {
      const response = await fetch(`${baseUrl}/app-assets/assets/does-not-exist.js`, { redirect: 'manual' })
      await response.arrayBuffer()
      expect(response.status === 404, `status ${response.status}`)
    },
  )

  await check('shell responses forbid framing, admit only Scryfall images, and send no referrer', async () => {
    const seen = []
    for (const path of ['/', '/catalog', '/catalog/mtg/cards', '/users/log-in']) {
      const response = await fetch(`${baseUrl}${path}`, { redirect: 'manual' })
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
    const response = await fetch(`${baseUrl}/app-api/account/session`, { headers: { Accept: 'application/json' } })
    await response.arrayBuffer()
    const csp = response.headers.get('content-security-policy') ?? ''
    const cacheControl = response.headers.get('cache-control') ?? ''
    expect(response.status === 200, `status ${response.status}`)
    expect(/(?:^|;)\s*frame-ancestors 'none'\s*(?:;|$)/.test(csp), `Content-Security-Policy is ${JSON.stringify(csp)}`)
    expect(/no-store/.test(cacheControl), `Cache-Control is ${JSON.stringify(cacheControl)}`)
  })

  await check('anonymous browser catalog routes are 401 unauthenticated problems', async () => {
    const seen = []
    for (const path of CATALOG_BROWSER_PROBES) {
      const response = await fetch(`${baseUrl}${path}`)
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
    for (const path of CATALOG_PUBLIC_PROBES) {
      const response = await fetch(`${baseUrl}${path}`)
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
      const response = await fetch(`${baseUrl}${path}`, collectionProbeRequest(method))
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
      const response = await fetch(`${baseUrl}${path}`, collectionProbeRequest(method))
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
    const rows = psql('grimoire', COLLECTION_GATE_SQL).stdout
    const problems = checkCollectionGateShapes(rows)
    expect(problems.length === 0, problems.join('; '))
    return Object.entries(EXPECTED_COLLECTION_GATE_SHAPES)
      .map(([shape, version]) => `${shape} ${version}`)
      .join(', ')
  })

  await check('the anonymous analytics dashboard route is a 401 unauthenticated problem', async () => {
    const [method, path] = ANALYTICS_DASHBOARD_PROBE
    const response = await fetch(`${baseUrl}${path}`, { method })
    const body = await response.json()
    expect(response.status === 401, `${method} ${path} status ${response.status}`)
    expect(response.headers.get('content-type')?.startsWith('application/problem+json'), `${method} ${path} is not a problem`)
    expect(body.type === 'urn:grimoire:problem:unauthenticated', `${method} ${path} type ${JSON.stringify(body.type)}`)
    expect(!JSON.stringify(body).includes('analyticsState'), `${method} ${path} reveals analytics state to an anonymous caller`)
    return `${method} ${path}`
  })

  await check('the migrated stack stamps the analytics shape version the analytics gate requires (the marker is proven by the readiness check)', () => {
    const rows = psql('grimoire', ANALYTICS_GATE_SQL).stdout
    const problems = checkAnalyticsGateShapes(rows)
    expect(problems.length === 0, problems.join('; '))
    return Object.entries(EXPECTED_ANALYTICS_GATE_SHAPES)
      .map(([shape, version]) => `${shape} ${version}`)
      .join(', ')
  })

  await check('GET /api/health answers the fixed body', async () => {
    const response = await fetch(`${baseUrl}/api/health`)
    const body = await response.text()
    expect(response.status === 200, `status ${response.status}`)
    expect(body === '{"status":"ok","service":"grimoire"}', `body ${JSON.stringify(body)}`)
    const traceId = response.headers.get('x-trace-id') ?? ''
    expect(traceId !== '', 'no X-Trace-Id header')
    return `X-Trace-Id ${traceId}`
  })

  await check('GET /api/openapi serves the public document', async () => {
    const response = await fetch(`${baseUrl}/api/openapi`)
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
    const redirect = await fetch(`${baseUrl}/api/docs`, { redirect: 'manual' })
    await redirect.arrayBuffer()
    const location = new URL(redirect.headers.get('location') ?? '', `${baseUrl}/api/docs`).pathname
    expect(redirect.status === 301 && location === '/api/docs/index.html', `/api/docs is ${redirect.status} to ${location}`)
    const seen = []
    for (const [path, type] of [
      ['/api/docs/index.html', 'text/html'],
      ['/api/docs/oauth2-redirect', 'text/html'],
      ['/api/docs/oauth2-redirect-guard.js', 'text/javascript'],
    ]) {
      const response = await fetch(`${baseUrl}${path}`, { redirect: 'manual' })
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
    const unguarded = await fetch(`${baseUrl}/api/docs/oauth2-redirect.html`, { redirect: 'manual' })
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
    const response = await fetch(`${baseUrl}/api/nope`)
    const body = await response.json()
    expect(response.status === 404, `status ${response.status}`)
    expect(response.headers.get('content-type')?.startsWith('application/problem+json'), 'not a problem')
    expect(body.status === 404, `problem status ${body.status}`)
  })

  await check('GET /app-api/nope is a 404 problem, not the shell', async () => {
    const response = await fetch(`${baseUrl}/app-api/nope`)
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

  await check('worker is running and healthy', () => {
    const state = workerState()
    expect(worker && state === 'running healthy', `worker is ${state ?? 'not running'}`)
    return state
  })

  await check('worker scheduler has a current check-in in qrtz_scheduler_state', async () => {
    expect(worker, 'worker is not running')
    const deadline = Date.now() + WORKER_CHECKIN_WAIT_MS
    for (;;) {
      const current = Number(psql('grimoire', WORKER_CHECKIN_SQL).stdout.trim())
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
    expect(worker, 'worker is not running')
    const seen = []
    for (const [service, container, cache] of [
      ['web', web, false],
      ['worker', worker, true],
    ]) {
      const list = mounts(container)
      const imports = list.find((mount) => mount.Destination === IMPORT_MOUNT_PATH)
      expect(imports?.Type === 'bind' && imports.RW === false, `${service} /imports is ${JSON.stringify(imports ?? null)}`)
      const hasCache = list.some((mount) => mount.Type === 'volume' && mount.Name === cacheVolume)
      expect(hasCache === cache, `${service} ${cache ? 'lacks' : 'mounts'} ${cacheVolume}`)
      seen.push(service)
    }
    return seen.join(', ')
  })

  await check('migrate, web, and worker run the same image digest', () => {
    expect(worker, 'worker is not running')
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
    const rerun = compose(['run', '--rm', '--no-deps', 'migrate'], { capture: true, allowFailure: true })
    expect(rerun.status === 0, `rerun exited ${rerun.status}`)
  })

  const failed = results.filter((result) => !result.ok)
  console.log(`\n${results.length - failed.length}/${results.length} checks passed.`)
  if (failed.length > 0) {
    process.exitCode = 1
  }
}

/** The start command for the active profile, as a person would type it. */
function startCommand() {
  return activeProfile.name === DEFAULT_PROFILE.name ? 'pnpm start' : `pnpm start --profile ${activeProfile.name}`
}

/**
 * Restart gates against a started validate stack. They end with a reset, so the reset
 * guards run first, before anything changes, and the stack is left running on a fresh
 * volume. They create users, so they never run in the app profile.
 */
export async function restartGates() {
  if (activeProfile.name !== VALIDATE_PROFILE.name) {
    refuse(['restart-gates runs only the validate profile'])
  }
  guardDestructive()
  if (!containerId('web')) {
    throw new Error(`The ${activeProfile.project} stack is not running; run \`${startCommand()}\` first.`)
  }
  console.log(
    `restart-gates restarts web, stops and starts the stack, and finishes with a reset that deletes ${Object.values(stackVolumes()).join(' and ')}.`,
  )
  await runRestartGates(
    {
      sql: (query) => psql('grimoire', query).stdout,
      rerunMigrate: () => compose(['run', '--rm', '--no-deps', 'migrate'], { capture: true, allowFailure: true }).status,
      restartWeb: () => compose(['restart', 'web']),
      stopStack: () => stop(),
      startStack: () => start({ noBuild: true }),
      resetStack: () => reset({ noBuild: true }),
    },
    { baseUrl: activeProfile.baseUrl },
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
export const TEST_PROJECTS = ['Grimoire.GameRules.Tests', 'Grimoire.Server.Tests', 'Grimoire.Server.IntegrationTests']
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
    // Vite build, `dotnet publish`, and staging into .tmp/release. Publishing here, not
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
      commandStep('pnpm', ['run', 'test:scripts']),
      commandStep('docker', ['build', '--file', 'Dockerfile', '--tag', VALIDATE_PROFILE.image, '.']),
      { label: 'compose stack: clean volume, start, verify, restart gates, stop', action: () => stackGate() },
    ],
  }
}

export const VALIDATE_LANES = Object.keys(validateLanes())

/** The Compose phase of the gate, on clean volumes. */
export async function stackGate() {
  try {
    wipeStackVolumes()
    await start({ noBuild: true })
    await verify()
    if (process.exitCode) {
      throw new Error('verify failed')
    }
    await restartGates()
  } finally {
    stop()
  }
}

/**
 * validate wipes the grimoire-validate volumes, so it refuses to tear down a validate stack
 * someone is using and checks every reset guard first. It never looks at grimoire-app.
 */
function refuseRunningStack() {
  if (activeProfile.name !== VALIDATE_PROFILE.name) {
    refuse(['validate runs only the validate profile'])
  }
  if (compose(['ps', '--all', '-q'], { capture: true }).stdout.trim() !== '') {
    refuse([
      `the ${activeProfile.project} stack has containers; run \`pnpm stop --profile validate\` first. ` +
        `validate starts from clean ${Object.values(stackVolumes()).join(' and ')} volumes.`,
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
  // A lane must not outlive the gate that started it, or it would keep the validate lock held.
  const stopChild = () => child.kill()
  process.once('exit', stopChild)
  return new Promise((resolveLane) => {
    let settled = false
    const finish = (passed, detail) => {
      if (settled) {
        return
      }
      settled = true
      process.off('exit', stopChild)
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
// Validate-profile lock
// ---------------------------------------------------------------------------
//
// Every worktree shares the grimoire-validate stack, so one command at a time may act on it. The
// lock is a directory in the repository's common Git directory holding holder.json (process id,
// worktree, command, and a random token) and pids/<pid> for each process working under it. The
// holder hands the token to its children through childEnvironment(), so validate's lanes
// proceed under its lock while any other command refuses.

/** The variable that carries the validate-profile lock token to child processes. */
export const VALIDATE_LOCK_VARIABLE = 'GRIMOIRE_VALIDATE_LOCK_TOKEN'
export const VALIDATE_LOCK_NAME = 'grimoire-validate-profile.lock'
/** Tests point the lock at a scratch directory, so they never take or meet the real one. */
export const VALIDATE_LOCK_DIRECTORY_VARIABLE = 'GRIMOIRE_VALIDATE_LOCK_DIR'
/** Validate-profile commands that only read, and so never take the lock. */
const LOCK_FREE_COMMANDS = new Set(['status', 'logs'])
const LOCKED_COMMANDS = new Set(['start', 'stop', 'reset', 'verify', 'catalog-bootstrap', ...VALIDATE_ONLY_COMMANDS, ...FORWARDING_COMMANDS])

let heldValidateLockToken

/** Whether a command acts on the validate profile and so must hold the validate-profile lock. */
export function commandTakesValidateLock(command, profileName) {
  return profileName === VALIDATE_PROFILE.name && LOCKED_COMMANDS.has(command) && !LOCK_FREE_COMMANDS.has(command)
}

/** The lock directory: in the common Git directory, which every worktree of this clone shares. */
export function validateLockDirectory(root = repositoryRoot, env = process.env) {
  if (env[VALIDATE_LOCK_DIRECTORY_VARIABLE]) {
    return resolve(env[VALIDATE_LOCK_DIRECTORY_VARIABLE])
  }
  const result = spawnSync('git', ['rev-parse', '--path-format=absolute', '--git-common-dir'], { cwd: root, encoding: 'utf8' })
  const common = result.status === 0 ? result.stdout.trim() : ''
  return join(common || join(root, '.tmp'), VALIDATE_LOCK_NAME)
}

function processAlive(pid) {
  if (!Number.isSafeInteger(pid) || pid <= 0) {
    return false
  }
  try {
    process.kill(pid, 0)
    return true
  } catch (error) {
    return error?.code === 'EPERM'
  }
}

function readLockHolder(lockDir) {
  try {
    const holder = JSON.parse(readFileSync(join(lockDir, 'holder.json'), 'utf8'))
    return holder && typeof holder.token === 'string' ? holder : null
  } catch {
    return null
  }
}

function registeredPids(lockDir) {
  try {
    return readdirSync(join(lockDir, 'pids')).map(Number).filter(Number.isSafeInteger)
  } catch {
    return []
  }
}

function describeHolder(holder) {
  return `\`${holder.command}\` (process ${holder.pid}) in worktree ${holder.worktree}`
}

/**
 * Takes the validate-profile lock, or proceeds under it when `env` carries the holder's token.
 * Throws a refusal naming the holder while any other live command holds it. Answers the token
 * and a release function.
 */
export function acquireValidateLock({
  lockDir = validateLockDirectory(),
  env = process.env,
  pid = process.pid,
  worktree = repositoryRoot,
  command,
  alive = processAlive,
} = {}) {
  const inherited = env[VALIDATE_LOCK_VARIABLE]
  if (inherited) {
    const holder = readLockHolder(lockDir)
    if (holder?.token === inherited) {
      const entry = join(lockDir, 'pids', String(pid))
      writeFileSync(entry, '')
      return { token: inherited, reentered: true, release: () => rmSync(entry, { force: true }) }
    }
  }

  const token = randomBytes(16).toString('hex')
  for (let attempt = 0; attempt < 3; attempt += 1) {
    // Build the lock beside its final name and rename it into place, so no reader ever sees a
    // lock without its holder.
    const staging = `${lockDir}.${pid}.${token}`
    mkdirSync(join(staging, 'pids'), { recursive: true })
    writeFileSync(join(staging, 'holder.json'), `${JSON.stringify({ pid, worktree, command, token })}\n`)
    writeFileSync(join(staging, 'pids', String(pid)), '')
    try {
      renameSync(staging, lockDir)
      const release = () => {
        if (readLockHolder(lockDir)?.token === token) {
          rmSync(lockDir, { recursive: true, force: true })
        }
      }
      return { token, reentered: false, release }
    } catch (error) {
      rmSync(staging, { recursive: true, force: true })
      if (!['EEXIST', 'ENOTEMPTY', 'EPERM'].includes(error?.code)) {
        throw error
      }
    }

    const holder = readLockHolder(lockDir)
    if (holder === null) {
      if (!existsSync(lockDir)) {
        continue
      }
      refuse([`the validate-profile lock ${lockDir} has no readable holder; remove it if no stack command is running`])
    }
    const live = [holder.pid, ...registeredPids(lockDir)].filter((candidate) => alive(candidate))
    if (live.length > 0) {
      refuse([
        `the ${VALIDATE_PROFILE.project} stack is in use by ${describeHolder(holder)}; ` +
          `wait for it to finish (lock: ${lockDir})`,
      ])
    }
    // Every process under the lock has ended: move it aside, and put it back if it changed hands.
    const tombstone = `${lockDir}.stale.${pid}.${token}`
    try {
      renameSync(lockDir, tombstone)
    } catch (error) {
      if (error?.code === 'ENOENT') {
        continue
      }
      throw error
    }
    if (readLockHolder(tombstone)?.token !== holder.token) {
      try {
        renameSync(tombstone, lockDir)
      } catch {
        // Another command took the lock meanwhile; leave the moved lock for it to settle.
      }
      refuse([`the ${VALIDATE_PROFILE.project} lock changed hands while it was being reclaimed; try again`])
    }
    rmSync(tombstone, { recursive: true, force: true })
    console.log(`reclaimed the validate-profile lock left by ${describeHolder(holder)}`)
  }
  refuse([`could not take the ${VALIDATE_PROFILE.project} lock (${lockDir}); try again`])
}

/**
 * Runs `action` under the validate-profile lock when the command needs it, handing the token to
 * every child through childEnvironment(), and releases the lock however the action ends.
 */
export async function withValidateLock(command, profileName, action, lockOptions = {}) {
  if (!commandTakesValidateLock(command, profileName)) {
    return action()
  }
  const lock = acquireValidateLock({ command, ...lockOptions })
  heldValidateLockToken = lock.token
  try {
    return await action()
  } finally {
    lock.release()
    heldValidateLockToken = undefined
  }
}

// ---------------------------------------------------------------------------

export const usage = [
  'Usage: stack.mjs start [--no-build] | stop | status | logs | verify [--profile app|validate]',
  '                 | reset [--no-build] [--discard-data [--no-backup]] [--profile app|validate]',
  '                 | catalog-bootstrap [--force] [--no-build] [--profile app|validate]',
  '                 | catalog-sync [--force] [--from-file <path>] [--sets-from-file <path>] [--no-build] [--profile app|validate]',
  '                 | jobs list [--queue <queue>] [--state <state>] | retry <id> | cancel <id> | run-schedule <name> [--no-build]',
  '                   [--profile app|validate]',
  '                 | rules-ingest (--file <name> | --url <https-url>) [--rules-version <v>] [--effective-date <yyyy-mm-dd>]',
  '                   [--no-build] [--profile app|validate]',
  '                 | banlist-ingest --file <name> [--no-build] [--profile app|validate]',
  '                 | playtest-coverage (--user-email <e> --human-deck-id <id> --opponent-deck-id <id> x3 | --commander-catalog)',
  '                   [--json <path>] [--no-build] [--profile app|validate]',
  '                 | restart-gates | validate (validate profile only)',
  '                 | validate-lane dotnet|frontend|stack (internal: one lane of validate)',
  '  The default profile is app (grimoire-app, which holds real data); --profile validate uses grimoire-validate.',
  '  reset in the app profile refuses a database with users unless --discard-data, which backs it up to .tmp/backups first;',
  '  --discard-data --no-backup deletes the data WITHOUT a backup, whether or not the database can start.',
  `  restart-gates resets the validate volumes: it ends with \`reset --no-build\`, deleting ${VALIDATE_PROFILE.dataVolume}`,
  `  and ${VALIDATE_PROFILE.cacheVolume}.`,
].join('\n')

export async function main(argv) {
  const { command, profile, profileError, noBuild, force, discardData, noBackup, unknown, extra, forward, jsonPath } = parseArguments(argv)
  if (profileError) {
    console.error(`${profileError}\n${usage}`)
    process.exitCode = 2
    return
  }
  useProfile(profile)
  const inherited = checkInheritedProfile(process.env, profile)
  if (inherited.length > 0) {
    refuse(inherited)
  }
  const lane = command === 'validate-lane' && unknown.length === 0 && extra.length === 1 && !noBuild
  if (!lane && (unknown.length > 0 || extra.length > 0)) {
    console.error(usage)
    process.exitCode = 2
    return
  }
  return withValidateLock(command, profile.name, async () => {
    if (lane) {
      return validateLane(extra[0])
    }
    switch (command) {
      case 'start':
        return start({ noBuild })
      case 'stop':
        return stop()
      case 'status':
        return status()
      case 'logs':
        return logs()
      case 'reset':
        return reset({ noBuild, discardData, noBackup })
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
      case 'rules-ingest':
      case 'banlist-ingest':
      case 'playtest-coverage':
        return oneShot(command, { forward, noBuild, jsonPath })
      default:
        console.error(usage)
        process.exitCode = 2
    }
  })
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main(process.argv.slice(2)).catch((error) => {
    console.error(error instanceof Error ? error.message : error)
    process.exitCode = 1
  })
}
