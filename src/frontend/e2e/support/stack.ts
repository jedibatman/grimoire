// Builds and tears down the real release-mode stack for browser tests: a disposable,
// labelled PostgreSQL container seeded from e2e/fixtures/cluster.sql, the published app
// (`pnpm run release:prepare`) migrated (including its catalog shape and web-role grant steps),
// each catalog state set up from its own database alone by fixture SQL run as the migration
// role (the shared data-only read fixture tests/Fixtures/catalog/catalog.v1.data.sql for
// `available`, followed there by the deck catalog supplement tests/Fixtures/decks/deck-catalog.supplement.sql
// and the collection fixture tests/Fixtures/collection/collection.v1.data.sql
// with its two harness users, then the analytics fixture tests/Fixtures/analytics/analytics.data.sql
// with its four premium harness users), then nine web servers: one per catalog state (absent, available, incompatible,
// not_ready) for read-only catalog checks, one for account journeys with raised rate limits and a
// seeded administrator, one with a low limit for `429`, one that configures a loopback
// upstream provider for the seeded approval journey, and two for playtest journeys, which also
// load the playtest deck supplement and the rules and banlist rows the real ingest modes write:
// `playtest`, never restarted, and `playtest-restart`, which a test can restart (`restartServer`).
import { spawn, spawnSync, type ChildProcess } from 'node:child_process'
import { createHash, randomBytes, randomUUID } from 'node:crypto'
import {
  closeSync,
  existsSync,
  mkdirSync,
  openSync,
  readdirSync,
  readFileSync,
  renameSync,
  rmSync,
  writeFileSync,
} from 'node:fs'
import { createServer } from 'node:net'
import { join, resolve } from 'node:path'
import { setTimeout as delay } from 'node:timers/promises'

import { test } from '@playwright/test'

export const repositoryRoot = resolve(import.meta.dirname, '..', '..', '..', '..')
export const outputRoot = join(repositoryRoot, '.tmp', 'e2e')

const releaseRoot = join(repositoryRoot, '.tmp', 'release')
const serverAssembly = 'Grimoire.Server.dll'
const fixturesRoot = resolve(import.meta.dirname, '..', 'fixtures')
/** The data-only catalog read fixture shared with the .NET PostgreSQL fixture, loaded after `migrate`. */
const catalogDataFixture = join(repositoryRoot, 'tests', 'Fixtures', 'catalog', 'catalog.v1.data.sql')
const deckCatalogSupplement = join(repositoryRoot, 'tests', 'Fixtures', 'decks', 'deck-catalog.supplement.sql')
/**
 * The data-only collection fixture (its harness users and their groups), loaded after `migrate`
 * and the catalog fixture, whose prints its catalog-backed rows reference.
 */
const collectionDataFixture = join(repositoryRoot, 'tests', 'Fixtures', 'collection', 'collection.v1.data.sql')
/**
 * The data-only analytics fixture (its premium harness users, their cards, snapshots, and product
 * events), loaded after the collection fixture; its catalog-backed cards reference the catalog
 * fixture's prints.
 */
const analyticsDataFixture = join(repositoryRoot, 'tests', 'Fixtures', 'analytics', 'analytics.data.sql')
/**
 * The playtest servers' own fixtures: the deck supplement (the synthetic legendary Grizzly Bears
 * that ready decks import), loaded after the shared `available` fixtures, and the import directory
 * the real `rules-ingest` and `banlist-ingest` modes read their files from.
 */
const playtestDecksSupplement = join(repositoryRoot, 'tests', 'Fixtures', 'playtest', 'playtest-decks.supplement.sql')
const playtestImportDirectory = join(repositoryRoot, 'tests', 'Fixtures', 'playtest', 'e2e-ingest')
/**
 * The playtest web servers' seed directory: it holds only the support manifest generated from the
 * Oracle cards those servers' fixtures load, so readiness grants the cards they serve. The server
 * resolves a relative value against its content root, so this is absolute.
 */
const playtestSeedDirectory = join(repositoryRoot, 'tests', 'Fixtures', 'playtest', 'e2e-seed')
const logsRoot = join(outputRoot, 'logs')
const stateFile = join(outputRoot, 'stack.json')
/** Cross-worker locks (`withLock` in fixtures.ts); `startStack` empties it before any test runs. */
export const locksRoot = join(outputRoot, 'locks')
/** Restart requests from test workers and their answers (`restartServer`); emptied by `startStack`. */
const restartRoot = join(outputRoot, 'restart')
/** Names the process running the restart watcher, while it runs. */
const restartWatcherFile = join(restartRoot, 'watcher.json')

const postgresImage = 'postgres:16.14-alpine'
const containerLabel = 'grimoire.e2e=true'
const readinessTimeoutMs = 90_000
// The worker outwaits the stop (up to 5 s) plus readiness, so a slow restart reports its real error.
const restartTimeoutMs = readinessTimeoutMs + 10_000

export type CatalogState = 'absent' | 'available' | 'incompatible' | 'not_ready'

/**
 * The e2e servers. Four serve read-only catalog checks, one per catalog state. `accounts`
 * serves account journeys with raised rate limits, because every sign-in and sign-out replaces
 * the session a shared `storageState` would hold, and holds the seeded administrator
 * (`administratorEmail`). `rate-limited` has its own low limit for the `429` test. `providers`
 * is the only server with an upstream provider (see `loopbackProvider`), so every other server
 * keeps the default of none. The account servers do not depend on any catalog state. `playtest`
 * and `playtest-restart` serve playtest journeys on the `available` fixtures plus their own;
 * only `playtest-restart` is ever restarted, so a restart ends no session a parallel test on
 * `playtest` holds. Each is a separate origin with its own issuer and its own browser contexts.
 */
export type ServerName = CatalogState | 'accounts' | 'rate-limited' | 'providers' | 'playtest' | 'playtest-restart'

/** The one server a test can restart (`restartServer`). */
export type RestartableServer = 'playtest-restart'

export const serverEnvironment = {
  absent: 'GRIMOIRE_E2E_ABSENT_URL',
  available: 'GRIMOIRE_E2E_AVAILABLE_URL',
  incompatible: 'GRIMOIRE_E2E_INCOMPATIBLE_URL',
  not_ready: 'GRIMOIRE_E2E_NOT_READY_URL',
  accounts: 'GRIMOIRE_E2E_ACCOUNTS_URL',
  'rate-limited': 'GRIMOIRE_E2E_RATE_LIMITED_URL',
  providers: 'GRIMOIRE_E2E_PROVIDERS_URL',
  playtest: 'GRIMOIRE_E2E_PLAYTEST_URL',
  'playtest-restart': 'GRIMOIRE_E2E_PLAYTEST_RESTART_URL',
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
// Several workers sign in from 127.0.0.1, each worker signing in each known address once per
// project, so every server but `rate-limited` raises the per-address and per-email limits.
const raisedAccessRequestLimit = 1000
const raisedAccessRequestMailLimit = 1000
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
  database: string
  administrator: boolean
  accessRequestsPerMinute: number | null
  accessRequestMailsPerEmail: number | null
  approvalPreviewsPerMinute: number | null
  externalProvider: boolean
}

/** The restart-loss journey's server: `playtest`'s setup on its own database. */
const playtestRestartPlan: ServerPlan = {
  name: 'playtest-restart',
  catalog: 'available',
  database: 'grimoire_e2e_playtest_restart',
  administrator: false,
  accessRequestsPerMinute: raisedAccessRequestLimit,
  accessRequestMailsPerEmail: raisedAccessRequestMailLimit,
  approvalPreviewsPerMinute: null,
  externalProvider: false,
}

const serverPlans: readonly ServerPlan[] = [
  {
    name: 'absent',
    catalog: 'absent',
    database: 'grimoire_e2e_absent',
    administrator: false,
    accessRequestsPerMinute: raisedAccessRequestLimit,
    accessRequestMailsPerEmail: raisedAccessRequestMailLimit,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  {
    name: 'available',
    catalog: 'available',
    database: 'grimoire_e2e_available',
    administrator: false,
    accessRequestsPerMinute: raisedAccessRequestLimit,
    accessRequestMailsPerEmail: raisedAccessRequestMailLimit,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  {
    name: 'incompatible',
    catalog: 'incompatible',
    database: 'grimoire_e2e_incompatible',
    administrator: false,
    accessRequestsPerMinute: raisedAccessRequestLimit,
    accessRequestMailsPerEmail: raisedAccessRequestMailLimit,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  {
    name: 'not_ready',
    catalog: 'not_ready',
    database: 'grimoire_e2e_not_ready',
    administrator: false,
    accessRequestsPerMinute: raisedAccessRequestLimit,
    accessRequestMailsPerEmail: raisedAccessRequestMailLimit,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  {
    name: 'accounts',
    catalog: 'available',
    database: 'grimoire_e2e_accounts',
    administrator: true,
    accessRequestsPerMinute: raisedAccessRequestLimit,
    accessRequestMailsPerEmail: raisedAccessRequestMailLimit,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  {
    name: 'rate-limited',
    catalog: 'not_ready',
    database: 'grimoire_e2e_rate_limited',
    administrator: false,
    accessRequestsPerMinute: lowAccessRequestLimit,
    accessRequestMailsPerEmail: null,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  {
    name: 'providers',
    catalog: 'not_ready',
    database: 'grimoire_e2e_providers',
    administrator: false,
    accessRequestsPerMinute: raisedAccessRequestLimit,
    accessRequestMailsPerEmail: raisedAccessRequestMailLimit,
    approvalPreviewsPerMinute: raisedApprovalPreviewLimit,
    externalProvider: true,
  },
  {
    name: 'playtest',
    catalog: 'available',
    database: 'grimoire_e2e_playtest',
    administrator: false,
    accessRequestsPerMinute: raisedAccessRequestLimit,
    accessRequestMailsPerEmail: raisedAccessRequestMailLimit,
    approvalPreviewsPerMinute: null,
    externalProvider: false,
  },
  playtestRestartPlan,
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

/** The `docker exec` arguments that run psql on stdin inside the container. */
function psqlArgs(container: string, database: string): string[] {
  return ['exec', '-i', container, 'psql', '-X', '-q', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres', '-d', database, '-f', '-']
}

/** The SQL psql reads, after one `\set` line per variable. */
function psqlInput(sql: string, variables: Record<string, string>): string {
  const preamble = Object.entries(variables)
    .map(([name, value]) => `\\set ${name} '${psqlQuoted(value)}'\n`)
    .join('')
  return preamble + sql
}

/** Runs SQL through psql inside the container. Variables travel on stdin, not argv. */
function psql(
  container: string,
  database: string,
  sql: string,
  variables: Record<string, string> = {},
): void {
  docker(psqlArgs(container, database), psqlInput(sql, variables))
}

/** Runs a command and collects its output, so several can run at once. */
function spawnCollected(
  command: string,
  args: readonly string[],
  options: { cwd?: string; env?: NodeJS.ProcessEnv; input?: string } = {},
): Promise<{ status: number | null; stdout: string; stderr: string }> {
  return new Promise((resolveRun, reject) => {
    const child = spawn(command, args, { cwd: options.cwd, env: options.env, stdio: ['pipe', 'pipe', 'pipe'] })
    let stdout = ''
    let stderr = ''
    child.stdout.setEncoding('utf8').on('data', (chunk: string) => (stdout += chunk))
    child.stderr.setEncoding('utf8').on('data', (chunk: string) => (stderr += chunk))
    child.once('error', reject)
    // A command that exits before reading all its input breaks the pipe; its status and stderr
    // report the failure, so the write error is not a second one.
    child.stdin.on('error', () => undefined)
    child.once('close', (status) => resolveRun({ status, stdout, stderr }))
    child.stdin.end(options.input ?? '')
  })
}

/** As `psql`, without blocking, for the concurrent server setup in `startStack`. */
async function psqlAsync(
  container: string,
  database: string,
  sql: string,
  variables: Record<string, string> = {},
): Promise<void> {
  const result = await spawnCollected('docker', psqlArgs(container, database), { input: psqlInput(sql, variables) })
  if (result.status !== 0) {
    throw new Error(`docker exec failed (${String(result.status)}): ${result.stderr.trim()}`)
  }
}

function fixture(name: string): string {
  return readFileSync(join(fixturesRoot, name), 'utf8')
}

/**
 * The fixture SQL that gives a freshly migrated database its catalog state, run as the
 * migration role. `migrate` leaves the v1 shape with no imports, which is `not_ready`; the data
 * fixture makes it `available`; deleting the `catalog` shape-version row makes it `absent`; and
 * naming another manifest version there makes it `incompatible`.
 */
function catalogStateSql(state: CatalogState): string {
  const asMigrator = 'SET ROLE e2e_migrator;\n'
  switch (state) {
    case 'not_ready':
      return ''
    case 'available':
      return asMigrator + readFileSync(catalogDataFixture, 'utf8')
    case 'absent':
      return asMigrator + "DELETE FROM grimoire_platform.shape_versions WHERE shape = 'catalog';\n"
    case 'incompatible':
      return (
        asMigrator +
        `UPDATE grimoire_platform.shape_versions SET manifest_version = '${incompatibleManifestVersion}' WHERE shape = 'catalog';\n`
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
    ['inspect', '--format', '{{index .Config.Labels "grimoire.e2e"}}', container],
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
 * The host environment minus anything that could redirect the server's configuration: no
 * inherited connection strings, `Platform__` keys (the web role and readiness poll),
 * `Catalog__` keys, `Identity__` keys (each server gets its own issuer), `Playtesting__` keys
 * (the import directory and session limits), or hosting environment.
 */
function processEnvironment(settings: Record<string, string>): NodeJS.ProcessEnv {
  const inherited = Object.fromEntries(
    Object.entries(process.env).filter(
      ([name]) => !/^(ConnectionStrings__|Platform__|Catalog__|Identity__|Playtesting__|ASPNETCORE_|DOTNET_ENVIRONMENT$)/i.test(name),
    ),
  )
  // The mail preview at /dev/mailbox is Development-only, so the release build runs as Development.
  return { ...inherited, ASPNETCORE_ENVIRONMENT: 'Development', ...settings }
}

async function runServer(
  mode: 'migrate' | 'promote-admin' | 'rules-ingest' | 'banlist-ingest',
  logName: string,
  env: NodeJS.ProcessEnv,
  args: readonly string[] = [],
): Promise<{ status: number | null; log: string }> {
  const log = join(logsRoot, `${logName}.log`)
  const result = await spawnCollected('dotnet', [serverAssembly, mode, ...args], { cwd: releaseRoot, env })
  writeFileSync(log, `${result.stdout}${result.stderr}`)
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
  return { container, database: plan.database }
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
 * Re-dates the analytics fixture (tests/Fixtures/analytics/analytics.data.sql) on the named server
 * to the current UTC day. The fixture dates its snapshots from the day it loads, and the
 * dashboard captures a snapshot on the first load of a new UTC day, so a run that crosses
 * midnight UTC would otherwise change every fixture user's history. This removes any snapshot a
 * fixture user gained since the load (only such a capture adds one; fixture snapshot ids start
 * `74000000-`) and moves the fixture's snapshots forward by the days since it loaded, keeping their
 * spacing. Nothing changes on the day the fixture loaded. One worker re-dates at a time. Only for
 * this suite's own disposable container.
 */
export function redateAnalyticsFixture(server: ServerName): void {
  const { container, database } = suiteDatabase(server, 'redateAnalyticsFixture')
  psql(
    container,
    database,
    // The unique (user_id, snapshot_date) index is checked row by row, so the dates move out of
    // the way first and then to their place.
    `DO $redate$
     DECLARE
       days integer;
     BEGIN
       PERFORM pg_advisory_xact_lock(hashtext('grimoire-e2e-redate-analytics-fixture'));
       SELECT timezone('utc', now())::date - snapshot_date INTO days
         FROM public.collection_value_snapshots
        WHERE id = '74000000-0000-4000-8000-000000000004';
       IF days IS NULL THEN
         RAISE EXCEPTION 'the analytics fixture is not loaded';
       END IF;
       DELETE FROM public.collection_value_snapshots
        WHERE user_id::text LIKE '72000000-%' AND id::text NOT LIKE '74000000-%';
       IF days <> 0 THEN
         UPDATE public.collection_value_snapshots
            SET snapshot_date = snapshot_date + 100000
          WHERE id::text LIKE '74000000-%';
         UPDATE public.collection_value_snapshots
            SET snapshot_date = snapshot_date - 100000 + days,
                inserted_at = inserted_at + make_interval(days => days),
                updated_at = updated_at + make_interval(days => days)
          WHERE id::text LIKE '74000000-%';
       END IF;
     END
     $redate$;\n`,
  )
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

/** The log the named server's web process writes; a restart appends to it. */
function webLog(name: ServerName): string {
  return join(logsRoot, `web-${name}.log`)
}

/** The settings every mode of the named server runs with: its own database as the web role, and its issuer. */
function serverSettings(plan: ServerPlan, baseUrl: string, port: number, credentials: Credentials): Record<string, string> {
  return {
    ConnectionStrings__Platform: connectionString(
      port,
      plan.database,
      'e2e_web',
      credentials.web,
    ),
    Identity__Issuer: baseUrl,
  }
}

/**
 * The web process's settings: the server's settings plus its mail preview, rate limits, provider,
 * and, on the playtest servers, the fixture seed directory.
 */
function webSettings(plan: ServerPlan, settings: Record<string, string>): Record<string, string> {
  const web: Record<string, string> = {
    ...settings,
    // Tests read sign-in links from the Development mail preview.
    Identity__MailPreview__Enabled: 'true',
  }
  if (plan.accessRequestsPerMinute !== null) {
    web['Identity__RateLimits__AccessRequestsPerMinute'] = String(plan.accessRequestsPerMinute)
  }
  if (plan.accessRequestMailsPerEmail !== null) {
    web['Identity__RateLimits__AccessRequestMailsPerEmail'] = String(plan.accessRequestMailsPerEmail)
  }
  if (plan.approvalPreviewsPerMinute !== null) {
    web['Identity__RateLimits__ExternalApprovalPreviewsPerMinute'] = String(plan.approvalPreviewsPerMinute)
  }
  if (plan.externalProvider) {
    const provider = `Identity__ExternalProviders__${loopbackProvider.slug}__`
    web[`${provider}Authority`] = loopbackProvider.authority
    web[`${provider}ClientId`] = loopbackProvider.clientId
    web[`${provider}Label`] = loopbackProvider.label
  }
  if (plan.name === 'playtest' || plan.name === 'playtest-restart') {
    web['Catalog__SeedDirectory'] = playtestSeedDirectory
  }
  return web
}

/**
 * Spawns the named server's web process and waits for readiness. The process takes the server's
 * entry in `servers` at once, replacing a stopped one on a restart, so teardown stops it on any
 * failure. A restart appends to the server's log.
 */
async function launchWeb(
  plan: ServerPlan,
  baseUrl: string,
  settings: Record<string, string>,
  servers: Map<ServerName, ChildProcess>,
): Promise<void> {
  const log = webLog(plan.name)
  const output = openSync(log, servers.has(plan.name) ? 'a' : 'w')
  const child = spawn('dotnet', [serverAssembly, 'web', '--urls', baseUrl], {
    cwd: releaseRoot,
    env: processEnvironment(webSettings(plan, settings)),
    stdio: ['ignore', output, output],
  })
  closeSync(output)
  servers.set(plan.name, child)

  await waitForReadiness(baseUrl, plan.catalog, () =>
    child.exitCode !== null || child.signalCode !== null
      ? `The ${plan.name} server exited (${child.exitCode ?? child.signalCode}); see ${log}.`
      : null,
  )
}

/**
 * Loads a playtest server's own data after the shared `available` fixtures: the playtest deck
 * supplement as the migration role, then rules and banlist rows through the real one-shot modes.
 * Those run as the web role, as `promote-admin` does: each runs the database guard first, and
 * the migrate-mode rules step grants the web role its inserts on the ruleset and banlist tables.
 */
async function loadPlaytestData(
  plan: ServerPlan,
  container: string,
  settings: Record<string, string>,
): Promise<void> {
  await psqlAsync(container, plan.database, 'SET ROLE e2e_migrator;\n' + readFileSync(playtestDecksSupplement, 'utf8'))
  const env = processEnvironment({ ...settings, Playtesting__ImportDirectory: playtestImportDirectory })
  const ingests = [
    ['rules-ingest', ['--file', 'rules.txt', '--rules-version', 'e2e-1', '--effective-date', '2026-01-01']],
    ['banlist-ingest', ['--file', 'banlist.json']],
  ] as const
  for (const [mode, args] of ingests) {
    const ingest = await runServer(mode, `${mode}-${plan.name}`, env, args)
    if (ingest.status !== 0) {
      throw new Error(`${mode} for ${plan.name} exited with ${ingest.status}; see ${ingest.log}.`)
    }
  }
}

/**
 * Prepares one server on its own database and starts it: `migrate`, the catalog-state,
 * collection, and analytics fixture SQL, the playtest data on the playtest servers,
 * `promote-admin` where planned, then the web server, waiting for readiness. The spawned server
 * joins `servers` at once, so teardown stops it on any failure.
 */
async function startServer(
  plan: ServerPlan,
  baseUrl: string,
  container: string,
  port: number,
  credentials: Credentials,
  servers: Map<ServerName, ChildProcess>,
): Promise<void> {
  const settings = serverSettings(plan, baseUrl, port, credentials)
  const migrate = await runServer(
    'migrate',
    `migrate-${plan.name}`,
    processEnvironment({
      ...settings,
      ConnectionStrings__PlatformMigrations: connectionString(
        port,
        plan.database,
        'e2e_migrator',
        credentials.migrator,
      ),
      // The real migrate-mode grant step gives the web role its least privileges.
      Platform__WebRole: 'e2e_web',
    }),
  )
  if (migrate.status !== 0) {
    throw new Error(`migrate for ${plan.name} exited with ${migrate.status}; see ${migrate.log}.`)
  }

  const catalogSql = catalogStateSql(plan.catalog)
  if (catalogSql) {
    await psqlAsync(container, plan.database, catalogSql)
  }

  // The deck catalog supplement and the collection and analytics fixtures' catalog-backed rows
  // need the catalog fixture's prints, so they load only where that fixture did, as the migration
  // role in the same way.
  if (plan.catalog === 'available') {
    await psqlAsync(container, plan.database, 'SET ROLE e2e_migrator;\n' + readFileSync(deckCatalogSupplement, 'utf8'))
    await psqlAsync(container, plan.database, 'SET ROLE e2e_migrator;\n' + readFileSync(collectionDataFixture, 'utf8'))
    await psqlAsync(container, plan.database, 'SET ROLE e2e_migrator;\n' + readFileSync(analyticsDataFixture, 'utf8'))
  }

  if (plan.name === 'playtest' || plan.name === 'playtest-restart') {
    await loadPlaytestData(plan, container, settings)
  }

  if (plan.administrator) {
    // A confirmed account, as a completed magic-link sign-in would leave it, promoted by the
    // real one-shot mode as the web role behind the database guard.
    await psqlAsync(
      container,
      plan.database,
      `SET ROLE e2e_migrator;
       INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
       VALUES (gen_random_uuid(), :'email', timezone('utc', now()), timezone('utc', now()), timezone('utc', now()));\n`,
      { email: administratorEmail },
    )
    const promote = await runServer('promote-admin', `promote-admin-${plan.name}`, processEnvironment(settings), [
      '--email',
      administratorEmail,
    ])
    if (promote.status !== 0) {
      throw new Error(`promote-admin for ${plan.name} exited with ${promote.status}; see ${promote.log}.`)
    }
  }

  await launchWeb(plan, baseUrl, settings, servers)
}

interface RestartOutcome {
  ok: boolean
  message: string
}

interface RestartWatcher {
  /** Stops polling and waits for a restart in progress, which then fails any queued request. */
  stop: () => Promise<void>
}

/**
 * Runs in global setup, which owns the server processes: polls `restartRoot` for the
 * `<nonce>.request` files `restartServer` writes, runs `restart` for each, one at a time, and
 * answers each with a `<nonce>.done` file holding a `RestartOutcome`. While it runs,
 * `restartWatcherFile` names its process, so a request with no live watcher fails at once.
 */
function watchRestarts(server: RestartableServer, restart: () => Promise<void>): RestartWatcher {
  let queue = Promise.resolve()
  let stopping = false
  const answer = (nonce: string, outcome: RestartOutcome) => {
    const done = join(restartRoot, `${nonce}.done`)
    writeFileSync(`${done}.part`, JSON.stringify(outcome))
    renameSync(`${done}.part`, done)
  }
  const handle = async (nonce: string, requested: string) => {
    if (stopping) {
      answer(nonce, { ok: false, message: 'the stack is stopping' })
    } else if (requested !== server) {
      answer(nonce, { ok: false, message: `only the ${server} server can restart (asked for "${requested}")` })
    } else {
      try {
        await restart()
        answer(nonce, { ok: true, message: `restarted ${server}` })
      } catch (error) {
        answer(nonce, { ok: false, message: error instanceof Error ? error.message : String(error) })
      }
    }
  }
  const poll = () => {
    let names: string[]
    try {
      names = readdirSync(restartRoot)
    } catch {
      return
    }
    for (const name of names.filter((candidate) => candidate.endsWith('.request')).sort()) {
      const path = join(restartRoot, name)
      let requested: string
      try {
        requested = readFileSync(path, 'utf8').trim()
        rmSync(path)
      } catch {
        continue
      }
      const nonce = name.slice(0, -'.request'.length)
      queue = queue.then(() => handle(nonce, requested))
    }
  }
  mkdirSync(restartRoot, { recursive: true })
  writeFileSync(restartWatcherFile, JSON.stringify({ pid: process.pid }))
  const timer = setInterval(poll, 200)
  timer.unref()
  return {
    stop: async () => {
      stopping = true
      clearInterval(timer)
      rmSync(restartWatcherFile, { force: true })
      await queue
    },
  }
}

/** True when this run's restart watcher is running: its file exists and names a live process. */
function restartWatcherRunning(): boolean {
  try {
    const { pid } = JSON.parse(readFileSync(restartWatcherFile, 'utf8')) as { pid: number }
    // Signal 0 checks only that the process exists.
    process.kill(pid, 0)
    return true
  } catch {
    return false
  }
}

/**
 * Restarts the named server from a test worker, for the restart-loss journey: global setup stops
 * its web process and starts a fresh one with the same settings, port, and database, then waits
 * for readiness. Every in-process playtest session on it is lost; the database, and so the
 * browser's sign-in, is kept. Requests from several workers run one at a time. Call it only inside
 * a test: it raises the test's timeout by the longest a restart may take, as `withLock` does for
 * its wait. Fails at once without this suite's own running stack (external mode, or a stale one).
 */
export async function restartServer(name: RestartableServer): Promise<void> {
  if (!process.env[serverEnvironment[name]] || !restartWatcherRunning()) {
    throw new Error(`No running e2e stack with a ${name} server; restartServer needs the suite's own stack.`)
  }
  const info = test.info()
  if (info.timeout > 0) {
    info.setTimeout(info.timeout + restartTimeoutMs)
  }

  const nonce = randomUUID()
  const request = join(restartRoot, `${nonce}.request`)
  const done = join(restartRoot, `${nonce}.done`)
  // Written beside the request name and renamed, so the watcher never reads a partial file.
  writeFileSync(`${request}.part`, name)
  renameSync(`${request}.part`, request)

  const deadline = Date.now() + restartTimeoutMs
  while (Date.now() < deadline) {
    if (existsSync(done)) {
      const outcome = JSON.parse(readFileSync(done, 'utf8')) as RestartOutcome
      rmSync(done, { force: true })
      if (!outcome.ok) {
        throw new Error(`Restarting the ${name} server failed: ${outcome.message}; see ${webLog(name)}.`)
      }
      return
    }
    await delay(250)
  }
  rmSync(request, { force: true })
  throw new Error(`The ${name} server did not restart within ${String(restartTimeoutMs / 1000)} s; see ${webLog(name)}.`)
}

/** Builds the full stack and returns the teardown. On any failure it cleans up and rethrows. */
export async function startStack(): Promise<Teardown> {
  const assembly = join(releaseRoot, serverAssembly)
  const shell = join(releaseRoot, 'wwwroot', 'index.html')
  if (!existsSync(assembly) || !existsSync(shell)) {
    throw new Error(
      'No staged release in .tmp/release; run `pnpm run release:prepare` ' +
        '(or `pnpm run e2e:release`) first.',
    )
  }

  mkdirSync(logsRoot, { recursive: true })
  rmSync(locksRoot, { recursive: true, force: true })
  rmSync(restartRoot, { recursive: true, force: true })
  removeStaleContainer()

  const servers = new Map<ServerName, ChildProcess>()
  let container: string | null = null
  let watcher: RestartWatcher | null = null
  const cleanUpSync = () => {
    for (const child of servers.values()) {
      child.kill('SIGKILL')
    }
    if (container) {
      removeContainer(container)
    }
  }
  process.once('exit', cleanUpSync)

  const teardown: Teardown = async () => {
    process.removeListener('exit', cleanUpSync)
    // First, so no restart spawns a server after the others are stopped.
    await watcher?.stop()
    await Promise.all([...servers.values()].map(stopServer))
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
      `grimoire-e2e-${runId}`,
      '--label',
      containerLabel,
      '--env',
      `POSTGRES_PASSWORD=${secret()}`,
      '--publish',
      '127.0.0.1::5432',
      postgresImage,
      // A disposable container: durability only matters for crash recovery, which no test
      // exercises (the integration-test containers run the same way).
      '-c',
      'fsync=off',
      '-c',
      'synchronous_commit=off',
      '-c',
      'full_page_writes=off',
    ])
    writeFileSync(stateFile, JSON.stringify({ container } satisfies StackState))

    await waitForPostgres(container)
    const published = docker(['port', container, '5432/tcp']).split('\n')[0] ?? ''
    const port = Number(published.slice(published.lastIndexOf(':') + 1))
    if (!Number.isInteger(port) || port <= 0) {
      throw new Error(`Could not read the published PostgreSQL port from "${published}".`)
    }

    const running = container
    psql(running, 'postgres', fixture('cluster.sql'), {
      migrator_password: credentials.migrator,
      web_password: credentials.web,
    })

    // The ports are chosen first, one at a time, so every server has its own and every mode runs
    // with that server's issuer origin, which is also the origin mailed links point at.
    const baseUrls = new Map<ServerName, string>()
    for (const plan of serverPlans) {
      let baseUrl = `http://127.0.0.1:${String(await freePort())}`
      while ([...baseUrls.values()].includes(baseUrl)) {
        baseUrl = `http://127.0.0.1:${String(await freePort())}`
      }
      baseUrls.set(plan.name, baseUrl)
    }

    // Each server has its own database, so the nine set up and start at once. Every task runs
    // to its end before the first failure is rethrown, so none spawns a server after teardown.
    const started = await Promise.allSettled(
      serverPlans.map((plan) => startServer(plan, baseUrls.get(plan.name) ?? '', running, port, credentials, servers)),
    )
    const failures = started.flatMap((outcome) => (outcome.status === 'rejected' ? [outcome.reason as unknown] : []))
    if (failures.length === 1) {
      throw failures[0]
    }
    if (failures.length > 1) {
      throw new AggregateError(failures, failures.map((failure) => String(failure)).join('\n'))
    }
    for (const plan of serverPlans) {
      process.env[serverEnvironment[plan.name]] = baseUrls.get(plan.name)
    }

    // The restart-loss journey's server: stop its process, then start a fresh one in its place.
    const restartUrl = baseUrls.get(playtestRestartPlan.name) ?? ''
    const restartSettings = serverSettings(playtestRestartPlan, restartUrl, port, credentials)
    watcher = watchRestarts('playtest-restart', async () => {
      const previous = servers.get(playtestRestartPlan.name)
      if (previous !== undefined) {
        await stopServer(previous)
      }
      await launchWeb(playtestRestartPlan, restartUrl, restartSettings, servers)
    })
  } catch (error) {
    // Report the setup failure even when cleanup also fails.
    await teardown().catch((cleanupError: unknown) => console.error(cleanupError))
    throw error
  }

  return teardown
}
