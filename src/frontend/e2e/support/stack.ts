// Builds and tears down the real release-mode stack for browser tests: a disposable,
// labelled PostgreSQL container seeded from e2e/fixtures/*.sql, the published target
// (`pnpm run release:prepare`) migrated (including its web-role grant step) and inspected, then
// three web servers whose catalogs are absent, available, and not_ready.
import { spawn, spawnSync, type ChildProcess } from 'node:child_process'
import { randomBytes } from 'node:crypto'
import { closeSync, existsSync, mkdirSync, openSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { createServer } from 'node:net'
import { join, resolve } from 'node:path'
import { setTimeout as delay } from 'node:timers/promises'

export const repositoryRoot = resolve(import.meta.dirname, '..', '..', '..', '..')
export const outputRoot = join(repositoryRoot, '.tmp', 'target-e2e')

const releaseRoot = join(repositoryRoot, '.tmp', 'target-release')
const serverAssembly = 'Grimoire.Server.dll'
const fixturesRoot = resolve(import.meta.dirname, '..', 'fixtures')
const logsRoot = join(outputRoot, 'logs')
const stateFile = join(outputRoot, 'stack.json')

const postgresImage = 'postgres:16.14-alpine'
const containerLabel = 'grimoire.target-e2e=true'
const readinessTimeoutMs = 90_000

export type CatalogState = 'absent' | 'available' | 'not_ready'

export const serverEnvironment = {
  absent: 'GRIMOIRE_E2E_ABSENT_URL',
  available: 'GRIMOIRE_E2E_AVAILABLE_URL',
  not_ready: 'GRIMOIRE_E2E_NOT_READY_URL',
} as const satisfies Record<CatalogState, string>

interface ServerPlan {
  state: CatalogState
  targetDatabase: string
  legacyDatabase: string | null
}

const serverPlans: readonly ServerPlan[] = [
  { state: 'absent', targetDatabase: 'grimoire_target_absent', legacyDatabase: null },
  {
    state: 'available',
    targetDatabase: 'grimoire_target_available',
    legacyDatabase: 'grimoire_legacy_ready',
  },
  {
    state: 'not_ready',
    targetDatabase: 'grimoire_target_not_ready',
    legacyDatabase: 'grimoire_legacy_not_ready',
  },
]

interface Credentials {
  migrator: string
  web: string
  reader: string
}

interface StackState {
  container: string
}

export type Teardown = () => Promise<void>

/** Waits until `/health/ready` is 200 and reports the expected catalog state. */
export async function waitForReadiness(
  baseUrl: string,
  expected: CatalogState,
  exited: () => string | null = () => null,
): Promise<void> {
  const deadline = Date.now() + readinessTimeoutMs
  let last = 'no response'
  while (Date.now() < deadline) {
    const exit = exited()
    if (exit) {
      throw new Error(exit)
    }
    try {
      const response = await fetch(new URL('/health/ready', baseUrl))
      const body = (await response.json()) as { catalog?: { state?: string } }
      last = `HTTP ${response.status}, catalog ${body.catalog?.state ?? 'unknown'}`
      if (response.status === 200 && body.catalog?.state === expected) {
        return
      }
    } catch (error) {
      last = error instanceof Error ? error.message : String(error)
    }
    await delay(250)
  }
  throw new Error(`${baseUrl} never became ready with catalog ${expected} (last: ${last}).`)
}

function secret(): string {
  return randomBytes(24).toString('hex')
}

function docker(args: readonly string[], input?: string): string {
  const result = spawnSync('docker', args, { input, encoding: 'utf8' })
  if (result.error) {
    throw result.error
  }
  if (result.status !== 0) {
    throw new Error(`docker ${args[0]} failed (${result.status}): ${result.stderr.trim()}`)
  }
  return result.stdout.trim()
}

/** Runs SQL through psql inside the container. Variables travel on stdin, not argv. */
function psql(
  container: string,
  database: string,
  sql: string,
  variables: Record<string, string> = {},
): void {
  const preamble = Object.entries(variables)
    .map(([name, value]) => `\\set ${name} '${value}'\n`)
    .join('')
  docker(
    [
      'exec',
      '-i',
      container,
      'psql',
      '-X',
      '-q',
      '-v',
      'ON_ERROR_STOP=1',
      '-U',
      'postgres',
      '-d',
      database,
      '-f',
      '-',
    ],
    preamble + sql,
  )
}

function fixture(name: string): string {
  return readFileSync(join(fixturesRoot, name), 'utf8')
}

/** Force-removes the container. True when it is gone, including when it was already gone. */
function removeContainer(container: string): boolean {
  const result = spawnSync('docker', ['rm', '-f', '-v', container], { encoding: 'utf8' })
  return result.status === 0 || /no such container/i.test(result.stderr ?? '')
}

/** Removes a container left by an interrupted run of this suite (same labelled name only). */
function removeStaleContainer(): void {
  if (!existsSync(stateFile)) {
    return
  }
  let container: string
  try {
    ;({ container } = JSON.parse(readFileSync(stateFile, 'utf8')) as StackState)
  } catch {
    // An unreadable record names no container we can prove is ours; drop it and carry on.
    rmSync(stateFile, { force: true })
    return
  }
  const label = spawnSync(
    'docker',
    ['inspect', '--format', '{{index .Config.Labels "grimoire.target-e2e"}}', container],
    { encoding: 'utf8' },
  )
  // Only a container carrying this suite's label is ours to remove. The record stays until
  // that container is confirmed gone, so a failed removal is retried on the next run.
  if (label.status === 0 && label.stdout.trim() === 'true' && !removeContainer(container)) {
    throw new Error(`Could not remove the stale e2e container ${container}; remove it and retry.`)
  }
  rmSync(stateFile, { force: true })
}

async function waitForPostgres(container: string): Promise<void> {
  // The image's init phase listens on the Unix socket only, so a TCP probe on 127.0.0.1
  // succeeds only once the final server is accepting connections.
  const deadline = Date.now() + readinessTimeoutMs
  while (Date.now() < deadline) {
    const probe = spawnSync(
      'docker',
      ['exec', container, 'pg_isready', '-q', '-h', '127.0.0.1', '-U', 'postgres', '-d', 'postgres'],
      { encoding: 'utf8' },
    )
    if (probe.status === 0) {
      return
    }
    await delay(250)
  }
  throw new Error(`PostgreSQL in ${container} did not become ready.`)
}

function connectionString(
  port: number,
  database: string,
  username: string,
  password: string,
): string {
  return `Host=127.0.0.1;Port=${port};Database=${database};Username=${username};Password=${password}`
}

/** The host environment minus anything that could redirect the target's configuration. */
function targetEnvironment(settings: Record<string, string>): NodeJS.ProcessEnv {
  const inherited = Object.fromEntries(
    Object.entries(process.env).filter(
      ([name]) => !/^(ConnectionStrings__|Target__|ASPNETCORE_|DOTNET_ENVIRONMENT$)/i.test(name),
    ),
  )
  // The bootstrap principal is Development-only, so the release build runs as Development.
  return { ...inherited, ASPNETCORE_ENVIRONMENT: 'Development', ...settings }
}

function runTarget(mode: 'migrate' | 'inspect-legacy', logName: string, env: NodeJS.ProcessEnv) {
  const log = join(logsRoot, `${logName}.log`)
  const result = spawnSync('dotnet', [serverAssembly, mode], {
    cwd: releaseRoot,
    env,
    encoding: 'utf8',
  })
  writeFileSync(log, `${result.stdout ?? ''}${result.stderr ?? ''}`)
  if (result.error) {
    throw result.error
  }
  return { status: result.status, log }
}

async function freePort(): Promise<number> {
  return new Promise((resolvePort, reject) => {
    const server = createServer()
    server.once('error', reject)
    server.listen(0, '127.0.0.1', () => {
      const address = server.address()
      server.close(() => {
        if (address && typeof address === 'object') {
          resolvePort(address.port)
        } else {
          reject(new Error('Could not allocate a free port.'))
        }
      })
    })
  })
}

async function stopServer(child: ChildProcess): Promise<void> {
  if (child.exitCode !== null || child.signalCode !== null) {
    return
  }
  const exited = new Promise<void>((resolveExit) => child.once('exit', () => resolveExit()))
  child.kill('SIGTERM')
  const graceful = await Promise.race([exited.then(() => true), delay(5_000).then(() => false)])
  if (!graceful) {
    child.kill('SIGKILL')
    await exited
  }
}

/** Builds the full stack and returns the teardown. On any failure it cleans up and rethrows. */
export async function startStack(): Promise<Teardown> {
  const assembly = join(releaseRoot, serverAssembly)
  const shell = join(releaseRoot, 'wwwroot', 'index.html')
  if (!existsSync(assembly) || !existsSync(shell)) {
    throw new Error(
      'No staged release in .tmp/target-release; run `pnpm run release:prepare` ' +
        '(or `pnpm run e2e:release`) first.',
    )
  }

  mkdirSync(logsRoot, { recursive: true })
  removeStaleContainer()

  const servers: ChildProcess[] = []
  let container: string | null = null
  const cleanUpSync = () => {
    for (const child of servers) {
      child.kill('SIGKILL')
    }
    if (container) {
      removeContainer(container)
    }
  }
  process.once('exit', cleanUpSync)

  const teardown: Teardown = async () => {
    process.removeListener('exit', cleanUpSync)
    await Promise.all(servers.map(stopServer))
    if (container && !removeContainer(container)) {
      // Keep stack.json so the next run removes the container before starting.
      throw new Error(`Could not remove the e2e container ${container}; it is recorded in ${stateFile}.`)
    }
    rmSync(stateFile, { force: true })
  }

  try {
    const runId = randomBytes(4).toString('hex')
    const credentials: Credentials = { migrator: secret(), web: secret(), reader: secret() }

    container = docker([
      'run',
      '--detach',
      '--rm',
      '--name',
      `grimoire-target-e2e-${runId}`,
      '--label',
      containerLabel,
      '--env',
      `POSTGRES_PASSWORD=${secret()}`,
      '--publish',
      '127.0.0.1::5432',
      postgresImage,
    ])
    writeFileSync(stateFile, JSON.stringify({ container } satisfies StackState))

    await waitForPostgres(container)
    const published = docker(['port', container, '5432/tcp']).split('\n')[0] ?? ''
    const port = Number(published.slice(published.lastIndexOf(':') + 1))
    if (!Number.isInteger(port) || port <= 0) {
      throw new Error(`Could not read the published PostgreSQL port from "${published}".`)
    }

    psql(container, 'postgres', fixture('cluster.sql'), {
      migrator_password: credentials.migrator,
      web_password: credentials.web,
      reader_password: credentials.reader,
    })
    psql(container, 'grimoire_legacy_ready', fixture('legacy-catalog.sql'), {
      latest_set_count: '42',
    })
    psql(container, 'grimoire_legacy_not_ready', fixture('legacy-catalog.sql'), {
      latest_set_count: '0',
    })

    for (const plan of serverPlans) {
      const settings: Record<string, string> = {
        ConnectionStrings__Platform: connectionString(
          port,
          plan.targetDatabase,
          'target_web',
          credentials.web,
        ),
      }
      if (plan.legacyDatabase) {
        settings['ConnectionStrings__LegacyCatalog'] = connectionString(
          port,
          plan.legacyDatabase,
          'legacy_reader',
          credentials.reader,
        )
      }

      const migrate = runTarget(
        'migrate',
        `migrate-${plan.state}`,
        targetEnvironment({
          ...settings,
          ConnectionStrings__PlatformMigrations: connectionString(
            port,
            plan.targetDatabase,
            'target_migrator',
            credentials.migrator,
          ),
          // The real migrate-mode grant step gives the web role its least privileges.
          Target__Platform__WebRole: 'target_web',
        }),
      )
      if (migrate.status !== 0) {
        throw new Error(`migrate for ${plan.state} exited with ${migrate.status}; see ${migrate.log}.`)
      }

      if (plan.legacyDatabase) {
        // inspect-legacy must use exactly the legacy connection the web server uses.
        const inspect = runTarget('inspect-legacy', `inspect-${plan.state}`, targetEnvironment(settings))
        if (inspect.status === 2) {
          throw new Error(
            `inspect-legacy refused ${plan.legacyDatabase}: the fixture no longer matches ` +
              `LegacyCatalogShape.v1.json (see ${inspect.log}).`,
          )
        }
        if (inspect.status !== 0) {
          throw new Error(`inspect-legacy for ${plan.state} exited with ${inspect.status}; see ${inspect.log}.`)
        }
      }

      const baseUrl = `http://127.0.0.1:${await freePort()}`
      const log = join(logsRoot, `web-${plan.state}.log`)
      const output = openSync(log, 'w')
      const child = spawn('dotnet', [serverAssembly, 'web', '--urls', baseUrl], {
        cwd: releaseRoot,
        env: targetEnvironment(settings),
        stdio: ['ignore', output, output],
      })
      closeSync(output)
      servers.push(child)

      await waitForReadiness(baseUrl, plan.state, () =>
        child.exitCode !== null || child.signalCode !== null
          ? `The ${plan.state} server exited (${child.exitCode ?? child.signalCode}); see ${log}.`
          : null,
      )
      process.env[serverEnvironment[plan.state]] = baseUrl
    }
  } catch (error) {
    // Report the setup failure even when cleanup also fails.
    await teardown().catch((cleanupError: unknown) => console.error(cleanupError))
    throw error
  }

  return teardown
}
