// Restart, abuse-partitioning, and reset gates for the target Compose stack (Task 7.3,
// design Decision 18 "Restart and runtime gates" and the Decision 17 rate limits).
// Node only, no dependencies. stack.mjs runs it through `restart-gates`, after `verify`,
// and passes in the Compose operations, so this module never builds a Compose command.
//
// Phases run in a fixed order, each depending on the state the previous one left:
//   idempotency   one active credential per purpose and one documentation client, before
//                 and after a `migrate` rerun, with the credential and client rows unchanged
//   persistence   a session, the newest refresh token, and the JWKS key identifier survive a
//                 target-web restart and a full stop/start --no-build; the mail preview is
//                 non-empty before that restart and empty after it, and a link mailed to a
//                 fresh email before the restart still signs in after it (the link is a
//                 database row; only the preview is in memory)
//   rate-limits   after a fresh target-web restart: the owner's link is requested before any
//                 quota is used; per-email mail cap; per-(IP, email) password refusal; link
//                 sign-in still works while the password limit is exhausted; the per-IP
//                 access-request 429 runs last, regardless of X-Forwarded-For
//   reset         after `target:reset --no-build`: a new key identifier, the old session is
//                 anonymous, the old refresh token gets invalid_grant, the old access token 401
//
// Every client shares one connection address under Compose port publishing, so the gates
// assert behaviour only and never name a client IP.
import { createHash, randomBytes } from 'node:crypto'

export const DOCUMENTATION_CLIENT_ID = '11111111-1111-1111-1111-111111111111'
export const DOCUMENTATION_REDIRECT_PATH = '/api/docs/oauth2-redirect'
export const CREDENTIAL_PURPOSES = ['signing', 'encryption']

/** The shipped defaults (design Decision 17); Compose overrides none of them. */
export const LIMITS = {
  accessRequestsPerMinute: 10,
  mailsPerEmail: 3,
  passwordFailuresPerClientAndEmail: 5,
  passwordSessionsPerMinute: 10,
}

export const PHASES = ['idempotency', 'persistence', 'rate-limits', 'reset']

/**
 * Access requests the persistence phase sends, and mails to any one email: the owner's link and
 * the pre-restart link for a fresh email, one mail each. The rate-limit phase restarts target-web
 * first, so these never share its fixed window, but they must fit one window on their own.
 */
export const PERSISTENCE_BUDGET = { accessRequests: 2, mailsPerEmail: 1 }

const RATE_LIMITED = 'urn:grimoire:problem:rate-limited'
const INVALID_CREDENTIALS = 'urn:grimoire:problem:invalid-credentials'
const SIGN_IN_LINK = /\/users\/log-in\/([A-Za-z0-9_-]{43})(?![A-Za-z0-9_-])/u

// ---------------------------------------------------------------------------
// Pure helpers (unit-tested in restart-gates.test.mjs)
// ---------------------------------------------------------------------------

export function base64Url(buffer) {
  return Buffer.from(buffer).toString('base64url')
}

/** RFC 7636 S256 challenge for a verifier. */
export function s256(verifier) {
  return base64Url(createHash('sha256').update(verifier, 'ascii').digest())
}

export function pkcePair(random = randomBytes) {
  const verifier = base64Url(random(32))
  return { verifier, challenge: s256(verifier) }
}

/** The 43-character token in a mailed sign-in link, or null. */
export function extractSignInToken(text) {
  return SIGN_IN_LINK.exec(String(text ?? ''))?.[1] ?? null
}

/**
 * A single-origin cookie jar. It keeps name=value pairs only, drops a cookie that a
 * response expires, and never prints values.
 */
export class CookieJar {
  #cookies = new Map()

  /** Applies every Set-Cookie line of a response (or an array of lines). */
  update(source) {
    const lines = Array.isArray(source) ? source : (source?.headers?.getSetCookie?.() ?? [])
    for (const line of lines) {
      const [pair, ...attributes] = String(line).split(';')
      const separator = pair.indexOf('=')
      if (separator <= 0) {
        continue
      }
      const name = pair.slice(0, separator).trim()
      const value = pair.slice(separator + 1).trim()
      if (value === '' || isExpired(attributes)) {
        this.#cookies.delete(name)
      } else {
        this.#cookies.set(name, value)
      }
    }
  }

  has(name) {
    return this.#cookies.has(name)
  }

  get(name) {
    return this.#cookies.get(name)
  }

  names() {
    return [...this.#cookies.keys()].sort()
  }

  header() {
    return [...this.#cookies].map(([name, value]) => `${name}=${value}`).join('; ')
  }

  clone() {
    const copy = new CookieJar()
    copy.update([...this.#cookies].map(([name, value]) => `${name}=${value}`))
    return copy
  }
}

function isExpired(attributes) {
  for (const attribute of attributes) {
    const separator = attribute.indexOf('=')
    const key = (separator < 0 ? attribute : attribute.slice(0, separator)).trim().toLowerCase()
    const value = separator < 0 ? '' : attribute.slice(separator + 1).trim()
    if (key === 'max-age' && Number(value) <= 0) {
      return true
    }
    if (key === 'expires' && Date.parse(value) <= Date.now()) {
      return true
    }
  }
  return false
}

/**
 * The SQL whose single JSON row `checkProvisioning` reads. Counts and digests only: never
 * key material, Data Protection key XML, or a client secret. `migrate` may write Data
 * Protection keys (it rotates one near expiry), so a rerun must leave their ids unchanged too.
 */
export const PROVISIONING_SQL = `
SELECT json_build_object(
  'credentials', (SELECT count(*) FROM grimoire_identity.credentials),
  'activeCredentials', (
    SELECT coalesce(json_object_agg(purpose, total), '{}'::json)
    FROM (SELECT purpose, count(*) AS total FROM grimoire_identity.credentials
          WHERE status = 'active' GROUP BY purpose) AS active),
  'credentialRows', (
    SELECT md5(coalesce(string_agg(concat_ws('|', id, purpose, key_id, algorithm, status, created_at), ',' ORDER BY id), ''))
    FROM grimoire_identity.credentials),
  'documentationClients', (
    SELECT count(*) FROM grimoire_identity.openiddict_applications WHERE "ClientId" = '${DOCUMENTATION_CLIENT_ID}'),
  'clientRows', (
    SELECT md5(coalesce(string_agg(concat_ws('|', "Id", "ClientId", "ClientType", "ConcurrencyToken", "RedirectUris", "Permissions", "Requirements", "Settings"), ',' ORDER BY "Id"), ''))
    FROM grimoire_identity.openiddict_applications),
  'dataProtectionKeys', (SELECT count(*) FROM grimoire_platform.data_protection_keys),
  'dataProtectionKeyIds', (
    SELECT md5(coalesce(string_agg(id::text, ',' ORDER BY id), '')) FROM grimoire_platform.data_protection_keys)
)`

export function parseProvisioning(text) {
  const facts = JSON.parse(String(text ?? '').trim())
  return {
    credentials: Number(facts.credentials),
    activeCredentials: facts.activeCredentials ?? {},
    credentialRows: facts.credentialRows,
    documentationClients: Number(facts.documentationClients),
    clientRows: facts.clientRows,
    dataProtectionKeys: Number(facts.dataProtectionKeys),
    dataProtectionKeyIds: facts.dataProtectionKeyIds,
  }
}

/** Exactly one active credential per purpose and exactly one documentation client. */
export function checkProvisioning(facts) {
  const problems = []
  for (const purpose of CREDENTIAL_PURPOSES) {
    const count = Number(facts.activeCredentials[purpose] ?? 0)
    if (count !== 1) {
      problems.push(`${count} active ${purpose} credentials, expected 1`)
    }
  }
  const unexpected = Object.keys(facts.activeCredentials).filter((purpose) => !CREDENTIAL_PURPOSES.includes(purpose))
  if (unexpected.length > 0) {
    problems.push(`unexpected active credential purposes ${JSON.stringify(unexpected)}`)
  }
  if (facts.documentationClients !== 1) {
    problems.push(`${facts.documentationClients} documentation clients, expected 1`)
  }
  return problems
}

/** Differences between two provisioning snapshots, by field name only. */
export function diffProvisioning(before, after) {
  return [
    'credentials',
    'credentialRows',
    'clientRows',
    'documentationClients',
    'dataProtectionKeys',
    'dataProtectionKeyIds',
  ]
    .filter((field) => before[field] !== after[field])
    .concat(
      JSON.stringify(sortKeys(before.activeCredentials)) === JSON.stringify(sortKeys(after.activeCredentials))
        ? []
        : ['activeCredentials'],
    )
}

function sortKeys(value) {
  return Object.fromEntries(Object.entries(value).sort(([a], [b]) => a.localeCompare(b)))
}

/** The signing key identifiers JWKS publishes, sorted. */
export function jwksKeyIds(jwks) {
  return (jwks?.keys ?? []).map((key) => key.kid).filter(Boolean).sort()
}

/**
 * Reads the code from an authorization redirect, checking that it lands on the
 * registered redirect URI with the same state and no error.
 */
export function readAuthorizationCode(location, redirectUri, state) {
  if (!location) {
    throw new Error('the authorization response has no Location')
  }
  const url = new URL(location, redirectUri)
  if (`${url.origin}${url.pathname}` !== redirectUri) {
    throw new Error(`the authorization redirect goes to ${url.origin}${url.pathname}, not the registered redirect URI`)
  }
  if (url.searchParams.get('error')) {
    throw new Error(`the authorization redirect carries error ${url.searchParams.get('error')}`)
  }
  if (url.searchParams.get('state') !== state) {
    throw new Error('the authorization redirect changed the state')
  }
  const code = url.searchParams.get('code')
  if (!code) {
    throw new Error('the authorization redirect has no code')
  }
  return code
}

/** Runs named steps, failing fast, and prints each with its duration. */
export function createReporter(log = console.log, now = () => performance.now()) {
  const results = []
  return {
    results,
    async phase(name, body) {
      const started = now()
      log(`\n--- ${name}`)
      try {
        await body()
      } finally {
        const seconds = (now() - started) / 1000
        results.push({ phase: name, seconds })
        log(`--- ${name} took ${seconds.toFixed(1)}s`)
      }
    },
    async check(name, body) {
      const started = now()
      try {
        const detail = await body()
        const seconds = (now() - started) / 1000
        results.push({ check: name, ok: true, seconds })
        log(`PASS ${name} (${seconds.toFixed(1)}s)${detail ? ` - ${detail}` : ''}`)
        return detail
      } catch (error) {
        const seconds = (now() - started) / 1000
        results.push({ check: name, ok: false, seconds })
        const message = error instanceof Error ? error.message : String(error)
        log(`FAIL ${name} (${seconds.toFixed(1)}s) - ${message}`)
        throw new Error(`restart gate failed: ${name}: ${message}`, { cause: error })
      }
    },
  }
}

export function expect(condition, message) {
  if (!condition) {
    throw new Error(message)
  }
}

// ---------------------------------------------------------------------------
// HTTP client: one cookie jar per simulated browser, never printing a value
// ---------------------------------------------------------------------------

export class TargetClient {
  constructor(baseUrl, jar = new CookieJar()) {
    this.baseUrl = baseUrl
    this.jar = jar
  }

  async request(path, { method = 'GET', headers = {}, json, form, accept } = {}) {
    const requestHeaders = { ...headers }
    if (accept) {
      requestHeaders.Accept = accept
    }
    const cookie = this.jar.header()
    if (cookie !== '') {
      requestHeaders.Cookie = cookie
    }
    let body
    if (json !== undefined) {
      requestHeaders['Content-Type'] = 'application/json'
      body = JSON.stringify(json)
    } else if (form !== undefined) {
      requestHeaders['Content-Type'] = 'application/x-www-form-urlencoded'
      body = new URLSearchParams(form).toString()
    }
    const response = await fetch(new URL(path, this.baseUrl), {
      method,
      // No pooled socket may outlive a container restart: Docker Desktop's port proxy can
      // keep the host side of a dead connection open, and a reused one fails the request.
      headers: { ...requestHeaders, Connection: 'close' },
      body,
      redirect: 'manual',
    })
    this.jar.update(response)
    const text = await response.text()
    let parsed = null
    if (/json/u.test(response.headers.get('content-type') ?? '') && text !== '') {
      parsed = JSON.parse(text)
    }
    return { status: response.status, headers: response.headers, body: parsed }
  }

  /** An unsafe account call with a fresh antiforgery token and, when given, the expected user. */
  async unsafe(path, { method = 'POST', json, expectedUser, headers = {} } = {}) {
    const antiforgery = await this.request('/app-api/account/antiforgery', { accept: 'application/json' })
    expect(antiforgery.status === 200, `antiforgery token status ${antiforgery.status}`)
    const protection = { [antiforgery.body.headerName]: antiforgery.body.token }
    if (expectedUser) {
      protection['X-Grimoire-Expected-User'] = expectedUser
    }
    return this.request(path, { method, json, headers: { ...headers, ...protection }, accept: 'application/json' })
  }

  session() {
    return this.request('/app-api/account/session', { accept: 'application/json' })
  }

  requestAccess(email, headers = {}) {
    return this.unsafe('/app-api/account/access-requests', { json: { email }, headers })
  }

  consumeLink(token) {
    return this.unsafe('/app-api/account/magic-links/consume', { json: { token } })
  }

  passwordSignIn(email, password) {
    return this.unsafe('/app-api/account/password-sessions', { json: { email, password } })
  }

  replacePassword(userId, password) {
    return this.unsafe('/app-api/account/password', { json: { password }, expectedUser: userId })
  }
}

// ---------------------------------------------------------------------------
// Gate runner
// ---------------------------------------------------------------------------

/**
 * Runs every phase in order and throws on the first failed check.
 *
 * `ops` carries the Compose operations from stack.mjs:
 *   sql(query)       one read-only psql query on target-db, returning stdout
 *   rerunMigrate()   `compose run --rm --no-deps target-migrate`, returning its exit status
 *   restartWeb()     `compose restart target-web`
 *   stopStack()      `pnpm target:stop`
 *   startStack()     `pnpm target:start --no-build` (waits for readiness)
 *   resetStack()     `pnpm target:reset --no-build` (waits for readiness)
 */
export async function runRestartGates(ops, { baseUrl, log = console.log, readyTimeoutMs = 180_000 } = {}) {
  const reporter = createReporter(log)
  const { check, phase } = reporter
  const started = performance.now()
  const run = base64Url(randomBytes(6)).toLowerCase().replace(/[^a-z0-9]/gu, 'x')
  const ownerEmail = `restart-owner-${run}@example.test`
  const ownerPassword = `Rg-${base64Url(randomBytes(18))}`

  const anonymous = () => new TargetClient(baseUrl)
  const provisioning = () => parseProvisioning(ops.sql(PROVISIONING_SQL))

  const waitReady = async () => {
    const deadline = Date.now() + readyTimeoutMs
    let last = 'unreachable'
    while (Date.now() < deadline) {
      try {
        const response = await fetch(new URL('/health/ready', baseUrl), { headers: { Connection: 'close' } })
        await response.arrayBuffer()
        if (response.status === 200) {
          return
        }
        last = `status ${response.status}`
      } catch {
        last = 'unreachable'
      }
      await delay(250)
    }
    throw new Error(`target-web did not become ready within ${readyTimeoutMs / 1000}s (${last})`)
  }

  const keyIds = async () => {
    const response = await anonymous().request('/openid/jwks', { accept: 'application/json' })
    expect(response.status === 200, `JWKS status ${response.status}`)
    const ids = jwksKeyIds(response.body)
    expect(ids.length === 1, `JWKS publishes ${ids.length} key identifiers, expected 1`)
    return ids[0]
  }

  const mailbox = async () => {
    const response = await anonymous().request('/dev/mailbox', { accept: 'application/json' })
    expect(response.status === 200, `/dev/mailbox status ${response.status}`)
    return response.body.messages ?? []
  }

  const mailTo = async (email) =>
    (await mailbox()).filter((message) => String(message.to).toLowerCase() === email.toLowerCase())

  /** The token of sign-in message number `count` (1-based) mailed to `email`. */
  const signInToken = async (email, count) => {
    const messages = (await mailTo(email)).filter((message) => extractSignInToken(message.text))
    expect(messages.length >= count, `${messages.length} sign-in messages for the address, expected at least ${count}`)
    return extractSignInToken(messages[count - 1].text)
  }

  const expectAccepted = async (client, email, headers) => {
    const response = await client.requestAccess(email, headers)
    expect(response.status === 202, `access request status ${response.status}`)
  }

  const expectRateLimited = (response, label) => {
    expect(response.status === 429, `${label} status ${response.status}, expected 429`)
    expect(response.body?.type === RATE_LIMITED, `${label} problem type ${JSON.stringify(response.body?.type)}`)
    expect(Number(response.headers.get('retry-after')) >= 1, `${label} has no Retry-After`)
  }

  // Discovery names the issuer, and the manifest redirect URI resolves against it.
  let redirectUri = ''
  const discover = async () => {
    const response = await anonymous().request('/.well-known/openid-configuration', { accept: 'application/json' })
    expect(response.status === 200, `discovery status ${response.status}`)
    redirectUri = new URL(DOCUMENTATION_REDIRECT_PATH, response.body.issuer).href
  }

  /** The documentation client's PKCE authorization-code flow for a signed-in browser. */
  const authorize = async (browser) => {
    const { verifier, challenge } = pkcePair()
    const state = base64Url(randomBytes(12))
    const query = new URLSearchParams({
      client_id: DOCUMENTATION_CLIENT_ID,
      redirect_uri: redirectUri,
      response_type: 'code',
      scope: 'openid email',
      state,
      nonce: base64Url(randomBytes(12)),
      code_challenge: challenge,
      code_challenge_method: 'S256',
    })
    const response = await browser.request(`/openid/authorize?${query}`)
    expect(response.status === 302 || response.status === 303, `authorization status ${response.status}`)
    const code = readAuthorizationCode(response.headers.get('location'), redirectUri, state)
    const token = await anonymous().request('/oauth/token', {
      method: 'POST',
      accept: 'application/json',
      form: {
        grant_type: 'authorization_code',
        client_id: DOCUMENTATION_CLIENT_ID,
        code,
        redirect_uri: redirectUri,
        code_verifier: verifier,
      },
    })
    expect(token.status === 200, `code redemption status ${token.status} ${token.body?.error ?? ''}`.trim())
    expect(token.body.access_token && token.body.refresh_token, 'code redemption returned no access or refresh token')
    return token.body
  }

  const refresh = (refreshToken) =>
    anonymous().request('/oauth/token', {
      method: 'POST',
      accept: 'application/json',
      form: { grant_type: 'refresh_token', client_id: DOCUMENTATION_CLIENT_ID, refresh_token: refreshToken },
    })

  const userInfo = (accessToken) =>
    anonymous().request('/openid/userinfo', {
      accept: 'application/json',
      headers: { Authorization: `Bearer ${accessToken}` },
    })

  // State carried across phases.
  const owner = { client: anonymous(), userId: '', keyId: '', refreshToken: '', accessToken: '' }

  /** Session, key identifier, and the newest refresh token all still work; rotates the refresh token. */
  const expectPersisted = async (label) => {
    await check(`${label}: the session cookie is still signed in`, async () => {
      const session = await owner.client.session()
      expect(session.status === 200, `session status ${session.status}`)
      expect(session.body.authenticated === true, 'the session is anonymous')
      expect(session.body.userId === owner.userId, 'the session names another user')
    })
    await check(`${label}: JWKS keeps the key identifier`, async () => {
      expect((await keyIds()) === owner.keyId, 'the key identifier changed')
    })
    await check(`${label}: the newest refresh token redeems and rotates`, async () => {
      const response = await refresh(owner.refreshToken)
      expect(response.status === 200, `refresh status ${response.status} ${response.body?.error ?? ''}`.trim())
      expect(response.body.refresh_token && response.body.refresh_token !== owner.refreshToken, 'refresh did not rotate')
      owner.refreshToken = response.body.refresh_token
      owner.accessToken = response.body.access_token
      const info = await userInfo(owner.accessToken)
      expect(info.status === 200, `UserInfo with the new access token status ${info.status}`)
    })
  }

  for (const name of PHASES) {
    if (name === 'idempotency') {
      await phase('idempotency: migrate rerun', async () => {
        let before
        await check('clean start: one active credential per purpose and one documentation client', () => {
          before = provisioning()
          const problems = checkProvisioning(before)
          expect(problems.length === 0, problems.join('; '))
        })
        await discover()
        owner.keyId = await keyIds()
        await check('migrate rerun exits 0', () => {
          const status = ops.rerunMigrate()
          expect(status === 0, `migrate rerun exited ${status}`)
        })
        await check('after the rerun: same counts, credential, client, and Data Protection key rows, and key identifier', async () => {
          const after = provisioning()
          const problems = checkProvisioning(after)
          expect(problems.length === 0, problems.join('; '))
          const changed = diffProvisioning(before, after)
          expect(changed.length === 0, `changed: ${changed.join(', ')}`)
          expect((await keyIds()) === owner.keyId, 'the key identifier changed')
        })
      })
    }

    if (name === 'persistence') {
      await phase('persistence: target-web restart and full stop/start', async () => {
        await check('owner signs in by link, sets a password, and authorizes the documentation client', async () => {
          await expectAccepted(owner.client, ownerEmail)
          const consumed = await owner.client.consumeLink(await signInToken(ownerEmail, 1))
          expect(consumed.status === 200, `link sign-in status ${consumed.status}`)
          owner.userId = consumed.body.userId
          const replaced = await owner.client.replacePassword(owner.userId, ownerPassword)
          expect(replaced.status === 204, `password replacement status ${replaced.status}`)
          const tokens = await authorize(owner.client)
          const rotated = await refresh(tokens.refresh_token)
          expect(rotated.status === 200, `first refresh status ${rotated.status}`)
          owner.refreshToken = rotated.body.refresh_token
          owner.accessToken = rotated.body.access_token
        })
        // Baseline "Restart the local development mail process": a link sent before the restart
        // still works after it, though the preview that showed it is empty.
        const pending = { client: anonymous(), email: `restart-pending-${run}@example.test`, token: '' }
        await check('a fresh email requests a link and reads it from the preview before the restart', async () => {
          await expectAccepted(pending.client, pending.email)
          pending.token = await signInToken(pending.email, 1)
        })
        await check('mail preview holds messages before the restart', async () => {
          const count = (await mailbox()).length
          expect(count > 0, 'the mail preview is empty')
          return `${count} message(s)`
        })
        await check('docker compose restart target-web', async () => {
          ops.restartWeb()
          await waitReady()
        })
        await check('mail preview is empty after the restart', async () => {
          const count = (await mailbox()).length
          expect(count === 0, `the mail preview still holds ${count} message(s)`)
        })
        await check('the link mailed before the restart still signs in after it', async () => {
          const consumed = await pending.client.consumeLink(pending.token)
          expect(consumed.status === 200, `link sign-in status ${consumed.status}`)
          expect(consumed.body?.userId && consumed.body.userId !== owner.userId, 'the link signed in no user, or the owner')
          const session = await pending.client.session()
          expect(session.status === 200, `session status ${session.status}`)
          expect(
            session.body.authenticated === true && session.body.userId === consumed.body.userId,
            'the link sign-in left no session for its user',
          )
        })
        await expectPersisted('after target-web restart')
        await check('pnpm target:stop, then pnpm target:start --no-build', async () => {
          ops.stopStack()
          await ops.startStack()
          await waitReady()
        })
        await expectPersisted('after full stop/start')
      })
    }

    if (name === 'rate-limits') {
      await phase('rate limits under the shared Compose address', async () => {
        const other = `restart-other-${run}@example.test`
        const browser = anonymous()
        let ownerLink = ''
        let windowStarted = 0
        let accessRequests = 0
        const access = async (email, headers) => {
          if (accessRequests === 0) {
            windowStarted = performance.now()
          }
          accessRequests += 1
          return browser.requestAccess(email, headers)
        }

        await check('docker compose restart target-web (fresh in-memory limits)', async () => {
          ops.restartWeb()
          await waitReady()
        })
        await check("owner's link is requested before any quota is used", async () => {
          const response = await access(ownerEmail)
          expect(response.status === 202, `access request status ${response.status}`)
          ownerLink = await signInToken(ownerEmail, 1)
        })
        await check(`per-email mail cap: ${LIMITS.mailsPerEmail} mails, then silent suppression`, async () => {
          for (let sent = 1; sent <= LIMITS.mailsPerEmail; sent += 1) {
            const response = await access(ownerEmail)
            expect(response.status === 202, `request ${sent + 1} status ${response.status}`)
          }
          const count = (await mailTo(ownerEmail)).length
          expect(count === LIMITS.mailsPerEmail, `${count} mails for the owner, expected ${LIMITS.mailsPerEmail}`)
          return `${LIMITS.mailsPerEmail + 1} accepted requests, ${count} mails`
        })
        await check('per-email partition: another email still gets its mail from the same address', async () => {
          const response = await access(other)
          expect(response.status === 202, `access request status ${response.status}`)
          expect((await mailTo(other)).length === 1, 'the other email got no mail')
        })
        await check(
          `per-(IP, email) password limit: ${LIMITS.passwordFailuresPerClientAndEmail} failures, then 429 even with the correct password`,
          async () => {
            for (let attempt = 1; attempt <= LIMITS.passwordFailuresPerClientAndEmail; attempt += 1) {
              const response = await browser.passwordSignIn(ownerEmail, `${ownerPassword}-wrong`)
              expect(response.status === 401, `failure ${attempt} status ${response.status}`)
              expect(response.body?.type === INVALID_CREDENTIALS, `failure ${attempt} type ${JSON.stringify(response.body?.type)}`)
            }
            expectRateLimited(await browser.passwordSignIn(ownerEmail, ownerPassword), 'correct password')
            const session = await browser.session()
            expect(session.body.authenticated === false, 'a refused password sign-in created a session')
          },
        )
        await check('per-(IP, email) partition: another email from the same address is not refused', async () => {
          const response = await browser.passwordSignIn(other, `${ownerPassword}-wrong`)
          expect(response.status === 401, `status ${response.status}, expected the generic 401`)
        })
        await check("owner's earlier link still signs in while the password limit is exhausted", async () => {
          const consumed = await browser.consumeLink(ownerLink)
          expect(consumed.status === 200, `link sign-in status ${consumed.status}`)
          expect(consumed.body.userId === owner.userId, 'the link signed in another user')
          const session = await browser.session()
          expect(session.body.authenticated === true && session.body.userId === owner.userId, 'no owner session')
          expectRateLimited(await browser.passwordSignIn(ownerEmail, ownerPassword), 'password after link sign-in')
        })
        await check(
          `per-IP access-request limit: ${LIMITS.accessRequestsPerMinute} per minute, regardless of X-Forwarded-For`,
          async () => {
            let spoof = 0
            const forwarded = () => {
              spoof += 1
              return { 'X-Forwarded-For': `198.51.100.${spoof}` }
            }
            while (accessRequests < LIMITS.accessRequestsPerMinute) {
              const response = await access(`restart-fill-${run}-${accessRequests}@example.test`, forwarded())
              expect(response.status === 202, `request ${accessRequests} status ${response.status}`)
            }
            const refused = [`restart-limited-${run}-a@example.test`, `restart-limited-${run}-b@example.test`]
            for (const email of refused) {
              expectRateLimited(await access(email, forwarded()), `request ${accessRequests} with X-Forwarded-For`)
              expect((await mailTo(email)).length === 0, 'a refused access request sent mail')
            }
            const seconds = (performance.now() - windowStarted) / 1000
            expect(seconds < 60, `the phase took ${seconds.toFixed(1)}s, longer than one fixed window`)
            return `${accessRequests} requests in ${seconds.toFixed(1)}s of the window`
          },
        )
      })
    }

    if (name === 'reset') {
      await phase('reset: target:reset --no-build', async () => {
        const old = { ...owner, client: new TargetClient(baseUrl, owner.client.jar.clone()) }
        // Prove the old artifacts work right before the reset, so the checks after it show
        // the reset invalidated them. No refresh here: the old refresh token stays unredeemed.
        await check('before reset: the old session is the owner and the old access token works', async () => {
          const session = await old.client.session()
          expect(session.status === 200, `session status ${session.status}`)
          expect(session.body.authenticated === true && session.body.userId === old.userId, 'the old session is not the owner')
          const info = await userInfo(old.accessToken)
          expect(info.status === 200, `UserInfo status ${info.status}`)
        })
        await check('pnpm target:reset --no-build', async () => {
          await ops.resetStack()
          await waitReady()
        })
        await check('after reset: one active credential per purpose and one documentation client', () => {
          const problems = checkProvisioning(provisioning())
          expect(problems.length === 0, problems.join('; '))
        })
        await check('after reset: JWKS shows a new key identifier', async () => {
          expect((await keyIds()) !== old.keyId, 'the key identifier is unchanged')
        })
        await check('after reset: the old session cookie is anonymous', async () => {
          const session = await old.client.session()
          expect(session.status === 200, `session status ${session.status}`)
          expect(session.body.authenticated === false, 'the old session still signs in')
        })
        await check('after reset: the old refresh token gets invalid_grant', async () => {
          const response = await refresh(old.refreshToken)
          expect(response.status === 400, `refresh status ${response.status}`)
          expect(response.body?.error === 'invalid_grant', `error ${JSON.stringify(response.body?.error)}`)
        })
        await check('after reset: the old access token gets 401 at UserInfo', async () => {
          const response = await userInfo(old.accessToken)
          expect(response.status === 401, `UserInfo status ${response.status}`)
        })
      })
    }
  }

  const checks = reporter.results.filter((result) => result.check)
  log(`\n${checks.length}/${checks.length} restart gate checks passed in ${((performance.now() - started) / 1000).toFixed(1)}s.`)
  return reporter.results
}

function delay(milliseconds) {
  return new Promise((resolve) => setTimeout(resolve, milliseconds))
}
