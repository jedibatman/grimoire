// Builds and tears down the real release-mode stack for browser tests: a disposable,
// labelled PostgreSQL container seeded from e2e/fixtures/cluster.sql, the published target
// (`pnpm run release:prepare`) migrated (including its catalog shape and web-role grant steps),
// each catalog state set up from the target database alone by fixture SQL run as the migration
// role (the shared data-only read fixture tests/Fixtures/catalog/catalog.v3.data.sql for
// `available`, followed there by the collection fixture tests/Fixtures/collection/collection.v1.data.sql
// with its two harness users), then seven web servers: one per catalog state (absent, available, incompatible,
// not_ready) for read-only catalog checks, one for account journeys with raised rate limits and a
// seeded administrator, one with a low limit for `429`, and one that configures a loopback
// upstream provider for the seeded approval journey.
import { spawn, spawnSync, type ChildProcess } from 'node:child_process'
import { createHash, randomBytes, randomUUID } from 'node:crypto'
import { closeSync, existsSync, mkdirSync, openSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { createServer } from 'node:net'
import { join, resolve } from 'node:path'
import { setTimeout as delay } from 'node:timers/promises'

export const repositoryRoot = resolve(import.meta.dirname, '..', '..', '..', '..')
export const outputRoot = join(repositoryRoot, '.tmp', 'target-e2e')

const releaseRoot = join(repositoryRoot, '.tmp', 'target-release')
const serverAssembly = 'Grimoire.Server.dll'
const fixturesRoot = resolve(import.meta.dirname, '..', 'fixtures')
/** The data-only catalog read fixture shared with the .NET PostgreSQL fixture, loaded after `migrate`. */
const catalogDataFixture = join(repositoryRoot, 'tests', 'Fixtures', 'catalog', 'catalog.v3.data.sql')
/**
 * The data-only collection fixture (its harness users and their groups), loaded after `migrate`
 * and the catalog fixture, whose prints its catalog-backed rows reference.
 */
const collectionDataFixture = join(repositoryRoot, 'tests', 'Fixtures', 'collection', 'collection.v1.data.sql')
const logsRoot = join(outputRoot, 'logs')
const stateFile = join(outputRoot, 'stack.json')

const postgresImage = 'postgres:16.14-alpine'
const containerLabel = 'grimoire.target-e2e=true'
const readinessTimeoutMs = 90_000

export type CatalogState = 'absent' | 'available' | 'incompatible' | 'not_ready'

/**
 * The e2e servers. Four serve read-only catalog checks, one per catalog state. `accounts`
 * serves account journeys with raised rate limits, because every sign-in and sign-out replaces
 * the session a shared `storageState` would hold, and holds the seeded administrator
 * (`administratorEmail`). `rate-limited` has its own low limit for the `429` test. `providers`
 * is the only server with an upstream provider (see `loopbackProvider`), so every other server
 * keeps the default of none. The account servers do not depend on any catalog state. Each is a
 * separate origin with its own issuer and its own browser contexts.
 */
export type ServerName = CatalogState | 'accounts' | 'rate-limited' | 'providers'

export const serverEnvironment = {
  absent: 'GRIMOIRE_E2E_ABSENT_URL',
  available: 'GRIMOIRE_E2E_AVAILABLE_URL',
  incompatible: 'GRIMOIRE_E2E_INCOMPATIBLE_URL',
  not_ready: 'GRIMOIRE_E2E_NOT_READY_URL',
  accounts: 'GRIMOIRE_E2E_ACCOUNTS_URL',
  'rate-limited': 'GRIMOIRE_E2E_RATE_LIMITED_URL',
  providers: 'GRIMOIRE_E2E_PROVIDERS_URL',
} as const satisfies Record<ServerName, string>

/**
 * The confirmed account harness setup makes an internal administrator on the `accounts` server,
 * through the real `promote-admin` mode.
 */
export const administratorEmail = 'administrator@grimoire-e2e.test'

/** The manifest version the `incompatible` server's `catalog` shape-version row names instead of the current one. */
export const incompatibleManifestVersion = 'v2'

/** Access requests per minute per client address on the `rate-limited` server. */
export const lowAccessRequestLimit = 2
const raisedAccessRequestLimit = 1000
const raisedApprovalPreviewLimit = 1000

/**
 * The upstream provider the `providers` server configures under
 * `Identity:ExternalProviders:loopback`: a public client whose loopback authority has nothing
 * listening, so a start fails at discovery and no upstream issuer runs in e2e. The provider is
 * still configured, which is all an approval's preview and consumption need.
 */
export const loopbackProvider = {
  slug: 'loopback',
  label: 'Loopback Provider',
  clientId: 'grimoire-e2e',
  // Port 1 on loopback: privileged and unused, so discovery is refused at once and the port can
  // never be this server's own. Plain http is allowed because the host is loopback.
  authority: 'http://127.0.0.1:1/',
} as const

interface ServerPlan {
  name: ServerName
  catalog: CatalogState
  targetDatabase: string
  administrator: boolean
  accessRequestsPerMinute: number | null
  approvalPreviewsPerMinute: number | null
  externalProvider: boolean
}

const serverPlans: readonly ServerPlan[] = [
  {
    name: 'absent',
    catalog: 'absent',
    targetDatabase: 'grimoire_target_absent',
    administrator: false,
    accessRequestsPerMinute: null,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  {
    name: 'available',
    catalog: 'available',
    targetDatabase: 'grimoire_target_available',
    administrator: false,
    accessRequestsPerMinute: null,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  {
    name: 'incompatible',
    catalog: 'incompatible',
    targetDatabase: 'grimoire_target_incompatible',
    administrator: false,
    accessRequestsPerMinute: null,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  {
    name: 'not_ready',
    catalog: 'not_ready',
    targetDatabase: 'grimoire_target_not_ready',
    administrator: false,
    accessRequestsPerMinute: null,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  {
    name: 'accounts',
    catalog: 'available',
    targetDatabase: 'grimoire_target_accounts',
    administrator: true,
    accessRequestsPerMinute: raisedAccessRequestLimit,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  {
    name: 'rate-limited',
    catalog: 'not_ready',
    targetDatabase: 'grimoire_target_rate_limited',
    administrator: false,
    accessRequestsPerMinute: lowAccessRequestLimit,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  {
    name: 'providers',
    catalog: 'not_ready',
    targetDatabase: 'grimoire_target_providers',
    administrator: false,
    accessRequestsPerMinute: raisedAccessRequestLimit,
    approvalPreviewsPerMinute: raisedApprovalPreviewLimit,
    externalProvider: true,
  },
]

interface Credentials {
  migrator: string
  web: string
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

/**
 * A value for a single-quoted psql meta-command argument. psql applies C-like escapes there, so
 * a backslash is doubled, a quote is doubled, and a line break, which would end the `\set` line,
 * is written as its escape.
 */
function psqlQuoted(value: string): string {
  return value.replaceAll('\\', '\\\\').replaceAll("'", "''").replaceAll('\n', '\\n').replaceAll('\r', '\\r')
}

/** Runs SQL through psql inside the container. Variables travel on stdin, not argv. */
function psql(
  container: string,
  database: string,
  sql: string,
  variables: Record<string, string> = {},
): void {
  const preamble = Object.entries(variables)
    .map(([name, value]) => `\\set ${name} '${psqlQuoted(value)}'\n`)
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

/**
 * The fixture SQL that gives a freshly migrated target database its catalog state, run as the
 * migration role. `migrate` leaves the v3 shape with no imports, which is `not_ready`; the data
 * fixture makes it `available`; deleting the `catalog` shape-version row makes it `absent`; and
 * naming another manifest version there makes it `incompatible`.
 */
function catalogStateSql(state: CatalogState): string {
  const asMigrator = 'SET ROLE target_migrator;\n'
  switch (state) {
    case 'not_ready':
      return ''
    case 'available':
      return asMigrator + readFileSync(catalogDataFixture, 'utf8')
    case 'absent':
      return asMigrator + "DELETE FROM grimoire_platform.target_shape_versions WHERE shape = 'catalog';\n"
    case 'incompatible':
      return (
        asMigrator +
        `UPDATE grimoire_platform.target_shape_versions SET manifest_version = '${incompatibleManifestVersion}' WHERE shape = 'catalog';\n`
      )
  }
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

/**
 * The host environment minus anything that could redirect the target's configuration: no
 * inherited connection strings, `Target__` keys (a `Target:BootstrapPrincipal` key would fail
 * startup), `Identity__` keys (each server gets its own issuer), or hosting environment.
 */
function targetEnvironment(settings: Record<string, string>): NodeJS.ProcessEnv {
  const inherited = Object.fromEntries(
    Object.entries(process.env).filter(
      ([name]) => !/^(ConnectionStrings__|Target__|Identity__|ASPNETCORE_|DOTNET_ENVIRONMENT$)/i.test(name),
    ),
  )
  // The mail preview at /dev/mailbox is Development-only, so the release build runs as Development.
  return { ...inherited, ASPNETCORE_ENVIRONMENT: 'Development', ...settings }
}

function runTarget(
  mode: 'migrate' | 'promote-admin',
  logName: string,
  env: NodeJS.ProcessEnv,
  args: readonly string[] = [],
) {
  const log = join(logsRoot, `${logName}.log`)
  const result = spawnSync('dotnet', [serverAssembly, mode, ...args], {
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

/** The suite's own disposable container and the named server's database, from the state file. */
function suiteDatabase(server: ServerName, helper: string): { container: string; database: string } {
  const plan = serverPlans.find((candidate) => candidate.name === server)
  if (plan === undefined || !existsSync(stateFile)) {
    throw new Error(`No disposable e2e database for the ${server} server; ${helper} needs the suite's own stack.`)
  }
  const { container } = JSON.parse(readFileSync(stateFile, 'utf8')) as StackState
  return { container, database: plan.targetDatabase }
}

/**
 * Links an external identity to the account `email` holds on the named server, as a completed
 * external sign-in would have, so unlink runs against a real row. A provider slug no server
 * configures shows with the slug as its label. Fails, inserting nothing, when no such account
 * exists. Only for this suite's own disposable container.
 */
export function seedExternalIdentity(
  server: ServerName,
  email: string,
  identity: { id: string; provider: string; issuer: string; subject: string; email: string | null },
): void {
  const { container, database } = suiteDatabase(server, 'seedExternalIdentity')
  psql(
    container,
    database,
    // The scalar user lookup is NULL for an unknown account, which the NOT NULL user_id refuses.
    `INSERT INTO public.external_identities
       (id, user_id, provider, issuer, subject, email, email_verified, claims, inserted_at, updated_at, last_used_at)
     VALUES (
       :'id'::uuid,
       (SELECT id FROM public.users WHERE email = :'email'),
       :'provider',
       :'issuer',
       :'subject',
       NULLIF(:'identity_email', ''),
       true,
       '{}'::jsonb,
       timezone('utc', now()),
       timezone('utc', now()),
       timezone('utc', now())
     );\n`,
    {
      id: identity.id,
      email,
      provider: identity.provider,
      issuer: identity.issuer,
      subject: identity.subject,
      identity_email: identity.email ?? '',
    },
  )
}

/**
 * Moves the authentication time of every session `email` holds on the named server back by
 * `minutes`, so the ten-minute settings recency check sees an old sign-in. Only for this suite's
 * own disposable container, named in the state file; external mode runs no account journeys.
 */
export function ageAuthentication(server: ServerName, email: string, minutes: number): void {
  const { container, database } = suiteDatabase(server, 'ageAuthentication')
  if (!Number.isInteger(minutes) || minutes <= 0) {
    throw new Error(`ageAuthentication takes a positive whole number of minutes (got ${String(minutes)}).`)
  }
  psql(
    container,
    database,
    `UPDATE grimoire_identity.browser_sessions
        SET authenticated_at = authenticated_at - make_interval(mins => ${String(minutes)})
      WHERE user_id = (SELECT id FROM public.users WHERE email = :'email');\n`,
    { email },
  )
}

/**
 * Registers a public, implicit-consent, PKCE-only OpenIddict client on the named server, as the
 * client manifest will once `migrate` reconciles it: the authorization-code grant, the code
 * response type, and the given scopes, with exactly one redirect URI. Use a client ID no other
 * test uses: OpenIddict caches the clients it has looked up. Only for this suite's own disposable
 * container.
 */
export function seedAuthorizationClient(
  server: ServerName,
  client: { clientId: string; redirectUri: string; scopes: readonly string[] },
): void {
  const { container, database } = suiteDatabase(server, 'seedAuthorizationClient')
  const permissions = [
    'ept:authorization',
    'ept:token',
    'gt:authorization_code',
    'rst:code',
    ...client.scopes.filter((scope) => scope !== 'openid').map((scope) => `scp:${scope}`),
  ]
  psql(
    container,
    database,
    `INSERT INTO grimoire_identity.openiddict_applications
       ("Id", "ClientId", "ClientType", "ConsentType", "ConcurrencyToken", "DisplayName",
        "Permissions", "RedirectUris", "Requirements")
     VALUES (
       gen_random_uuid()::text,
       :'client_id',
       'public',
       'implicit',
       gen_random_uuid()::text,
       'Browser test client',
       :'permissions',
       :'redirect_uris',
       '["ft:pkce"]'
     );\n`,
    {
      client_id: client.clientId,
      permissions: JSON.stringify(permissions),
      redirect_uris: JSON.stringify([client.redirectUri]),
    },
  )
}

/**
 * Inserts a confirmed account for `email` on the named server, as a completed magic-link sign-in
 * would have left it, and returns its ID. Only for this suite's own disposable container.
 */
export function seedConfirmedUser(server: ServerName, email: string): string {
  const { container, database } = suiteDatabase(server, 'seedConfirmedUser')
  const id = randomUUID()
  psql(
    container,
    database,
    `INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
     VALUES (:'id'::uuid, :'email', timezone('utc', now()), timezone('utc', now()), timezone('utc', now()));\n`,
    { id, email },
  )
  return id
}

/**
 * The application's own one-time-token constants (`OneTimeTokens` in the Accounts feature): 32
 * random bytes, mailed as unpadded base64url, stored only as the SHA-256 digest of those bytes,
 * under the external-approval purpose, for 15 minutes.
 */
export const approvalToken = {
  bytes: 32,
  purpose: 'external_approval',
  lifetimeMinutes: 15,
  digest: (token: Buffer): Buffer => createHash('sha256').update(token).digest(),
} as const

/**
 * Seeds the approval link an external sign-in whose verified email belongs to an existing account
 * would have mailed (design Decision 21's approval journey), and returns the token the mail would
 * carry. The row is bound to that account's ID and its current email, and its payload names the
 * provider slug (`loopback` unless given), issuer, subject, email, verification flag, and return
 * path, in the application's JSON names. Fails, inserting nothing, when no account uses `email`.
 * Only for this suite's own disposable container.
 */
export function seedExternalApproval(
  server: ServerName,
  email: string,
  approval: {
    issuer: string
    subject: string
    email: string | null
    emailVerified: boolean
    returnUrl: string
    provider?: string
  },
): string {
  const { container, database } = suiteDatabase(server, 'seedExternalApproval')
  const token = randomBytes(approvalToken.bytes)
  const payload = JSON.stringify({
    provider: approval.provider ?? loopbackProvider.slug,
    issuer: approval.issuer,
    subject: approval.subject,
    email: approval.email,
    emailVerified: approval.emailVerified,
    returnUrl: approval.returnUrl,
  })
  psql(
    container,
    database,
    // The scalar lookups are NULL for an unknown account, which the NOT NULL columns refuse.
    `INSERT INTO grimoire_identity.one_time_tokens
       (id, token_digest, purpose, user_id, bound_email, created_at, expires_at, consumed_at, payload)
     VALUES (
       gen_random_uuid(),
       decode(:'digest', 'hex'),
       :'purpose',
       (SELECT id FROM public.users WHERE email = :'email'),
       (SELECT email FROM public.users WHERE email = :'email'),
       now(),
       now() + make_interval(mins => ${String(approvalToken.lifetimeMinutes)}),
       NULL,
       :'payload'::jsonb
     );\n`,
    {
      digest: approvalToken.digest(token).toString('hex'),
      purpose: approvalToken.purpose,
      email,
      payload,
    },
  )
  return token.toString('base64url')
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
    const credentials: Credentials = { migrator: secret(), web: secret() }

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
    })

    for (const plan of serverPlans) {
      // The port is chosen first so every mode runs with this server's own issuer origin, which
      // is also the origin mailed links point at.
      const baseUrl = `http://127.0.0.1:${await freePort()}`
      const settings: Record<string, string> = {
        ConnectionStrings__Platform: connectionString(
          port,
          plan.targetDatabase,
          'target_web',
          credentials.web,
        ),
        Identity__Issuer: baseUrl,
      }
      const migrate = runTarget(
        'migrate',
        `migrate-${plan.name}`,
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
        throw new Error(`migrate for ${plan.name} exited with ${migrate.status}; see ${migrate.log}.`)
      }

      const catalogSql = catalogStateSql(plan.catalog)
      if (catalogSql) {
        psql(container, plan.targetDatabase, catalogSql)
      }

      // The collection fixture's catalog-backed rows need the catalog fixture's prints, so it
      // loads only where that fixture did, as the migration role in the same way.
      if (plan.catalog === 'available') {
        psql(container, plan.targetDatabase, 'SET ROLE target_migrator;\n' + readFileSync(collectionDataFixture, 'utf8'))
      }

      if (plan.administrator) {
        // A confirmed account, as a completed magic-link sign-in would leave it, promoted by the
        // real one-shot mode as the web role behind the target-database guard.
        psql(
          container,
          plan.targetDatabase,
          `SET ROLE target_migrator;
           INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
           VALUES (gen_random_uuid(), :'email', timezone('utc', now()), timezone('utc', now()), timezone('utc', now()));\n`,
          { email: administratorEmail },
        )
        const promote = runTarget('promote-admin', `promote-admin-${plan.name}`, targetEnvironment(settings), [
          '--email',
          administratorEmail,
        ])
        if (promote.status !== 0) {
          throw new Error(`promote-admin for ${plan.name} exited with ${promote.status}; see ${promote.log}.`)
        }
      }

      const webSettings: Record<string, string> = {
        ...settings,
        // Tests read sign-in links from the Development mail preview.
        Identity__MailPreview__Enabled: 'true',
      }
      if (plan.accessRequestsPerMinute !== null) {
        webSettings['Identity__RateLimits__AccessRequestsPerMinute'] = String(plan.accessRequestsPerMinute)
      }
      if (plan.approvalPreviewsPerMinute !== null) {
        webSettings['Identity__RateLimits__ExternalApprovalPreviewsPerMinute'] = String(plan.approvalPreviewsPerMinute)
      }
      if (plan.externalProvider) {
        const provider = `Identity__ExternalProviders__${loopbackProvider.slug}__`
        webSettings[`${provider}Authority`] = loopbackProvider.authority
        webSettings[`${provider}ClientId`] = loopbackProvider.clientId
        webSettings[`${provider}Label`] = loopbackProvider.label
      }
      const log = join(logsRoot, `web-${plan.name}.log`)
      const output = openSync(log, 'w')
      const child = spawn('dotnet', [serverAssembly, 'web', '--urls', baseUrl], {
        cwd: releaseRoot,
        env: targetEnvironment(webSettings),
        stdio: ['ignore', output, output],
      })
      closeSync(output)
      servers.push(child)

      await waitForReadiness(baseUrl, plan.catalog, () =>
        child.exitCode !== null || child.signalCode !== null
          ? `The ${plan.name} server exited (${child.exitCode ?? child.signalCode}); see ${log}.`
          : null,
      )
      process.env[serverEnvironment[plan.name]] = baseUrl
    }
  } catch (error) {
    // Report the setup failure even when cleanup also fails.
    await teardown().catch((cleanupError: unknown) => console.error(cleanupError))
    throw error
  }

  return teardown
}
