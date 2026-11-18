#!/usr/bin/env node
// Local target (.NET/Vue) stack commands. Node only, no dependencies.
//
//   start [--no-build]   build the image (unless --no-build), migrate, serve :4100
//   stop                 stop and remove target containers; keep the target volume
//   status               show target containers and readiness
//   inspect-legacy       verify GRIMOIRE_TARGET_LEGACY_CATALOG_CONNECTION with the web identity
//                        (needs target-db up; re-run start afterwards if the variable changed)
//   reset [--no-build]   delete only the disposable target volume, then start clean
//   verify               runtime image and same-origin assertions against a started stack
//   restart-gates        restart, rate-limit, and reset gates against a started stack
//                        (restart-gates.mjs); it ends with a reset, so it DELETES the
//                        grimoire-target-pgdata volume and runs the reset guards first
//   validate             the full target gate: backend, frontend, browser, image, and a
//                        clean-volume Compose start/verify/restart-gates/stop; refuses if
//                        the stack is up
//
// Every Compose call names the project, file, and an empty env file explicitly, so
// neither COMPOSE_* variables nor the repository .env can redirect it. Reset and
// validate also require the local default Docker context, and every start checks that
// the resolved connection strings still point at target-db. The Phoenix project
// (docker-compose.yml, volume grimoire_postgres-data) is never touched; verify only
// reads its volume metadata.
import { spawnSync } from 'node:child_process'
import { mkdirSync, readFileSync, writeFileSync, existsSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

import { runRestartGates } from './restart-gates.mjs'

const scriptDirectory = dirname(fileURLToPath(import.meta.url))
export const repositoryRoot = resolve(scriptDirectory, '..', '..')

export const PROJECT = 'grimoire-target'
export const COMPOSE_FILE = join(repositoryRoot, 'compose.target.yml')
export const EMPTY_ENV_FILE = join(scriptDirectory, 'compose.env')
export const TARGET_VOLUME_KEY = 'target-pgdata'
export const TARGET_VOLUME = 'grimoire-target-pgdata'
export const TARGET_VOLUME_LABEL = ['grimoire.target', 'disposable']
export const PHOENIX_VOLUME = 'grimoire_postgres-data'
export const DEFAULT_IMAGE = 'grimoire-target:local'
export const BASE_URL = 'http://127.0.0.1:4100'
export const RUNTIME_UID = '1654'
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

/** Checks `docker compose config --format json` before reset trusts it. */
export function checkComposeConfig(config) {
  const problems = []
  if (config?.name !== PROJECT) {
    problems.push(`project name is ${JSON.stringify(config?.name)}, expected ${PROJECT}`)
  }

  const volumes = Object.entries(config?.volumes ?? {})
  if (volumes.length !== 1 || volumes[0][0] !== TARGET_VOLUME_KEY) {
    problems.push(
      `volumes are ${JSON.stringify(volumes.map(([key]) => key))}, expected only ${TARGET_VOLUME_KEY}`,
    )
  }
  for (const [key, volume] of volumes) {
    if (volume?.name !== TARGET_VOLUME) {
      problems.push(`volume ${key} resolves to ${JSON.stringify(volume?.name)}, expected ${TARGET_VOLUME}`)
    }
    if (volume?.external) {
      problems.push(`volume ${key} is external`)
    }
    if (isDeniedVolumeName(volume?.name)) {
      problems.push(`volume ${key} resolves to denied name ${JSON.stringify(volume?.name)}`)
    }
  }

  for (const [serviceName, service] of Object.entries(config?.services ?? {})) {
    for (const mount of service?.volumes ?? []) {
      if (mount?.type === 'volume' && mount.source !== TARGET_VOLUME_KEY) {
        problems.push(`service ${serviceName} mounts volume ${JSON.stringify(mount.source)}`)
      }
      if (typeof mount?.source === 'string' && mount.source.includes(PHOENIX_VOLUME)) {
        problems.push(`service ${serviceName} references ${PHOENIX_VOLUME}`)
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
}

/** Connection variables a service must not carry at all, even empty. */
export const FORBIDDEN_CONNECTIONS = {
  'target-web': ['ConnectionStrings__PlatformMigrations'],
}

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

/** Checks `docker volume inspect` output for the volume reset is about to delete. */
export function checkVolumeInspect(inspect) {
  const problems = []
  if (!Array.isArray(inspect) || inspect.length !== 1) {
    return ['volume inspect did not return exactly one volume']
  }

  const [volume] = inspect
  const labels = volume.Labels ?? {}
  if (volume.Name !== TARGET_VOLUME) {
    problems.push(`volume is ${JSON.stringify(volume.Name)}, expected ${TARGET_VOLUME}`)
  }
  if (isDeniedVolumeName(volume.Name)) {
    problems.push(`volume ${JSON.stringify(volume.Name)} is on the denylist`)
  }
  if (labels['com.docker.compose.project'] !== PROJECT) {
    problems.push(
      `volume project label is ${JSON.stringify(labels['com.docker.compose.project'])}, expected ${PROJECT}`,
    )
  }
  if (labels['com.docker.compose.volume'] !== TARGET_VOLUME_KEY) {
    problems.push(
      `volume key label is ${JSON.stringify(labels['com.docker.compose.volume'])}, expected ${TARGET_VOLUME_KEY}`,
    )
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

export function parseArguments(argv) {
  const [command, ...rest] = argv
  const flags = new Set(rest.filter((argument) => argument.startsWith('--')))
  const extra = rest.filter((argument) => !argument.startsWith('--'))
  const known = new Set(['--no-build'])
  const unknown = [...flags].filter((flag) => !known.has(flag))
  return { command, noBuild: flags.has('--no-build'), unknown, extra }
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

export async function start({ noBuild }) {
  guardConfiguration()
  recordPhoenixBaseline()
  if (!noBuild) {
    compose(['build', 'target-web'])
  }
  // Waiting on target-web also waits for target-db health and a successful migrate.
  compose(['up', '--detach', '--no-build', '--wait', '--wait-timeout', '180', 'target-web'])
  const ready = await readinessAfterStart()
  console.log(`Target ready at http://localhost:4100 (${ready.status}): ${JSON.stringify(ready.body)}`)
}

export function stop() {
  // No --volumes: the target database survives a stop. Reset is the only deleter.
  compose(['down', '--remove-orphans'])
}

export async function status() {
  compose(['ps', '--all'])
  try {
    const ready = await readiness()
    console.log(`readiness ${ready.status}: ${JSON.stringify(ready.body)}`)
  } catch {
    console.log('readiness: target-web is not reachable on :4100')
  }
}

function serviceIsRunning(service) {
  return compose(['ps', '--status', 'running', '-q', service], { capture: true }).stdout.trim() !== ''
}

export function inspectLegacy() {
  // Inspection writes its verification through target-web's platform connection,
  // so the same connection-string guards as start apply.
  guardConfiguration()
  const legacy = process.env.GRIMOIRE_TARGET_LEGACY_CATALOG_CONNECTION ?? ''
  console.log(
    [
      'inspect-legacy prerequisites:',
      '  - target-db must be up (pnpm target:start); inspection records its result there.',
      '  - It runs with target-web\'s configuration, so the verified identity is the one target-web uses.',
      '  - After changing GRIMOIRE_TARGET_LEGACY_CATALOG_CONNECTION, re-run pnpm target:start so the',
      '    running target-web picks up the same connection.',
    ].join('\n'),
  )
  if (!serviceIsRunning('target-db')) {
    throw new Error('target-db is not running; run `pnpm target:start` first.')
  }
  if (legacy === '') {
    console.warn('GRIMOIRE_TARGET_LEGACY_CATALOG_CONNECTION is not set; inspection will report the catalog as absent.')
  }

  const web = containerId('target-web')
  if (web) {
    // Compared in memory only; neither value is printed.
    const environment = JSON.parse(
      docker(['inspect', web, '--format', '{{json .Config.Env}}'], { capture: true }).stdout,
    )
    const running =
      environment.find((entry) => entry.startsWith('ConnectionStrings__LegacyCatalog='))?.slice(
        'ConnectionStrings__LegacyCatalog='.length,
      ) ?? ''
    if (running !== legacy) {
      console.warn(
        'The running target-web uses a different legacy connection than this shell; re-run `pnpm target:start` after inspection.',
      )
    }
  }

  const result = compose(['run', '--rm', '--no-deps', 'target-web', 'inspect-legacy'], {
    allowFailure: true,
  })
  process.exitCode = result.status ?? 1
}

function refuse(problems) {
  throw new Error(`Refusing:\n  - ${problems.join('\n  - ')}`)
}

function listVolumeUsers() {
  return parseJsonLines(
    docker(['ps', '--all', '--filter', `volume=${TARGET_VOLUME}`, '--format', '{{json .}}'], {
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

/** Stops the target project and deletes only the disposable target volume. */
function wipeTargetVolume() {
  guardDestructive()

  const existing = inspectVolume(TARGET_VOLUME)
  if (existing) {
    const problems = [...checkVolumeInspect(existing), ...checkVolumeUsers(listVolumeUsers(), { allowTarget: true })]
    if (problems.length > 0) {
      refuse(problems)
    }
  }

  stop()

  if (!existing) {
    console.log(`${TARGET_VOLUME} does not exist; nothing to delete.`)
    return
  }

  // Re-check after `down`: the same volume, still labelled as ours, and nothing using it.
  const current = inspectVolume(TARGET_VOLUME)
  const problems = [
    ...(current ? checkVolumeInspect(current) : []),
    ...checkVolumeUsers(listVolumeUsers(), { allowTarget: false }),
  ]
  if (current && JSON.stringify(volumeIdentity(current)) !== JSON.stringify(volumeIdentity(existing))) {
    problems.push(`${TARGET_VOLUME} changed identity while stopping`)
  }
  if (problems.length > 0) {
    refuse(problems)
  }
  if (current) {
    docker(['volume', 'rm', current[0].Name])
    console.log(`Removed ${current[0].Name}.`)
  }
}

export async function reset({ noBuild }) {
  wipeTargetVolume()
  await start({ noBuild })
}

/** A well-formed identifier for the anonymous catalog probes; no catalog is read for them. */
const CATALOG_PROBE_ID = '00000000-0000-4000-8000-000000000001'

/** The documentation page's policy (design Decision 8). */
const DOCS_CSP =
  "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
  "connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'"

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

  await check('GET /health/ready is ready with catalog absent', async () => {
    const ready = await readiness()
    expect(ready.status === 200, `status ${ready.status}`)
    expect(ready.body.status === 'ready', `status ${JSON.stringify(ready.body.status)}`)
    expect(ready.body.catalog?.state === 'absent', `catalog ${JSON.stringify(ready.body.catalog)}`)
    return JSON.stringify(ready.body)
  })

  await check('migrate and web run the same image digest', () => {
    const imageId = docker(['image', 'inspect', image, '--format', '{{.Id}}'], { capture: true }).stdout.trim()
    const webImage = docker(['inspect', web, '--format', '{{.Image}}'], { capture: true }).stdout.trim()
    const migrateImage = docker(['inspect', migrate, '--format', '{{.Image}}'], { capture: true }).stdout.trim()
    const commands = docker(['inspect', web, migrate, '--format', '{{json .Config.Cmd}}'], {
      capture: true,
    }).stdout.trim()
    expect(webImage === imageId && migrateImage === imageId, `web ${webImage}, migrate ${migrateImage}, image ${imageId}`)
    expect(commands === '["web"]\n["migrate"]', `commands ${commands.replace(/\n/g, ' ')}`)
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
  console.log('restart-gates restarts target-web, stops and starts the stack, and finishes with a reset that deletes grimoire-target-pgdata.')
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
export const VALIDATE_STRIPPED_VARIABLES = ['GRIMOIRE_TARGET_LEGACY_CATALOG_CONNECTION', 'GRIMOIRE_E2E_BASE_URL']

export async function validate() {
  for (const name of VALIDATE_STRIPPED_VARIABLES) {
    if (process.env[name] !== undefined) {
      console.log(`validate ignores ${name} and runs the clean default.`)
      delete process.env[name]
    }
  }

  // Fail fast, before the long steps: validate wipes the disposable target volume, so it
  // refuses to tear down a stack the developer is using and checks every reset guard.
  if (compose(['ps', '--all', '-q'], { capture: true }).stdout.trim() !== '') {
    refuse([
      'the target stack has containers (it may be your dev stack); run `pnpm target:stop` first. ' +
        'validate starts from a clean grimoire-target-pgdata volume.',
    ])
  }
  guardDestructive()

  const steps = [
    ['dotnet', ['tool', 'restore']],
    ['dotnet', ['format', 'src/backend/Grimoire.slnx', '--verify-no-changes']],
    ['dotnet', ['build', 'src/backend/Grimoire.slnx', '-c', 'Release']],
    ['dotnet', ['test', '--solution', 'src/backend/Grimoire.slnx', '-c', 'Release', '--no-build']],
    ...['PlatformDbContext', 'AccountsDbContext', 'OperationsDbContext'].map((context) => [
      'dotnet',
      [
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
      ],
    ]),
    ['pnpm', ['run', 'frontend:check']],
    ['pnpm', ['run', 'frontend:e2e']],
    ['pnpm', ['run', 'test:target-scripts']],
    ['docker', ['build', '--file', 'Dockerfile.target', '--tag', targetImage(), '.']],
  ]
  for (const [command, args] of steps) {
    console.log(`\n==> ${command} ${args.join(' ')}`)
    run(command, args)
  }

  console.log('\n==> target stack: clean volume, start, verify, restart gates, stop')
  try {
    wipeTargetVolume()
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

// ---------------------------------------------------------------------------

export const usage = [
  'Usage: stack.mjs start [--no-build] | stop | status | inspect-legacy | reset [--no-build] | verify | restart-gates | validate',
  '  restart-gates resets the target volume: it ends with `reset --no-build`, deleting grimoire-target-pgdata.',
].join('\n')

export async function main(argv) {
  const { command, noBuild, unknown, extra } = parseArguments(argv)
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
    case 'inspect-legacy':
      return inspectLegacy()
    case 'reset':
      return reset({ noBuild })
    case 'verify':
      return verify()
    case 'restart-gates':
      return restartGates()
    case 'validate':
      return validate()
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
