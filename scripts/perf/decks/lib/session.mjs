// A browser session for the deck performance client, the way a person gets one: request a
// sign-in link, open it from the Development mail preview (/dev/mailbox), keep the session
// cookies, then fetch an antiforgery token bound to the signed-in user.
//
// This follows the collection client's `signIn` (../../collection/lib/session.mjs) without its
// authorization-code step: `/app-api/decks/**` is session-only, and there is no bearer deck API.
// Unsafe requests carry the two headers the app-api request protection checks, in its order:
// `X-Grimoire-Expected-User` naming the session user, then `X-XSRF-TOKEN`. The token fetched
// before sign-in is bound to the anonymous user, so it is replaced after the magic link is
// consumed. Nothing here prints or persists a cookie, sign-in link, or token.
//
// `fetchImpl` is injectable so decks-perf.test.mjs can drive the flow with a fake.
import { randomBytes } from 'node:crypto'

import { validateOrigin } from '../../lib/cli.mjs'
import { CookieJar } from '../../lib/http-client.mjs'

export const EXPECTED_USER_HEADER = 'X-Grimoire-Expected-User'
export const SAFE_METHODS = new Set(['GET', 'HEAD', 'OPTIONS', 'TRACE'])

function fail(step, response) {
  return new Error(`Sign-in failed at ${step}: HTTP ${String(response.status)}.`)
}

async function readSignInToken(origin, email, deadline, fetchImpl, pollMs) {
  const pattern = /\/users\/log-in\/([A-Za-z0-9_-]{43})/u
  while (Date.now() < deadline) {
    const response = await fetchImpl(new URL('/dev/mailbox', origin), { headers: { Accept: 'application/json' }, redirect: 'manual' })
    if (response.status !== 200) {
      throw fail('GET /dev/mailbox (is Identity:MailPreview:Enabled set?)', response)
    }
    const { messages = [] } = await response.json()
    const message = messages.find((candidate) => String(candidate.to).toLowerCase() === email.toLowerCase() && pattern.test(candidate.text))
    if (message) {
      return pattern.exec(message.text)[1]
    }
    await new Promise((resolve) => setTimeout(resolve, pollMs))
  }
  throw new Error('No sign-in message reached the mail preview within the deadline.')
}

/** `{ headerName, token }` from `GET /app-api/account/antiforgery` for the jar's current user. */
export async function fetchAntiforgery(origin, jar, fetchImpl = fetch) {
  const response = await fetchImpl(new URL('/app-api/account/antiforgery', origin), {
    headers: { Accept: 'application/json', Cookie: jar.header() },
    redirect: 'manual',
  })
  if (response.status !== 200) {
    throw fail('GET /app-api/account/antiforgery', response)
  }
  jar.store(response)
  const body = await response.json()
  if (typeof body?.headerName !== 'string' || typeof body?.token !== 'string' || body.token === '') {
    throw new Error('Sign-in failed at GET /app-api/account/antiforgery: the response carried no token.')
  }
  return { headerName: body.headerName, token: body.token }
}

/**
 * Signs a fresh `@example.test` user in and returns `{ origin, jar, userId, antiforgery, fetchImpl }`,
 * where `antiforgery` is bound to that user.
 */
export async function signIn({ baseUrl, label = 'decks-perf', fetchImpl = fetch, pollMs = 250 }) {
  const origin = validateOrigin(baseUrl)
  const jar = new CookieJar()
  const email = `${label}-${Date.now().toString(36)}-${randomBytes(4).toString('hex')}@example.test`

  const anonymous = await fetchAntiforgery(origin, jar, fetchImpl)
  const anonymousHeaders = () => ({
    Accept: 'application/json',
    'Content-Type': 'application/json',
    Cookie: jar.header(),
    [anonymous.headerName]: anonymous.token,
  })

  let response = await fetchImpl(new URL('/app-api/account/access-requests', origin), {
    method: 'POST',
    headers: anonymousHeaders(),
    body: JSON.stringify({ email }),
    redirect: 'manual',
  })
  if (response.status !== 202) {
    throw fail('POST /app-api/account/access-requests', response)
  }
  jar.store(response)

  const signInToken = await readSignInToken(origin, email, Date.now() + 15_000, fetchImpl, pollMs)
  response = await fetchImpl(new URL('/app-api/account/magic-links/consume', origin), {
    method: 'POST',
    headers: anonymousHeaders(),
    body: JSON.stringify({ token: signInToken, remember: false }),
    redirect: 'manual',
  })
  if (response.status !== 200) {
    throw fail('POST /app-api/account/magic-links/consume', response)
  }
  jar.store(response)
  const { userId } = await response.json()
  if (typeof userId !== 'string' || userId === '') {
    throw new Error('Sign-in failed at POST /app-api/account/magic-links/consume: no user id.')
  }

  // The earlier token is bound to the anonymous user; unsafe deck requests need the user's.
  const antiforgery = await fetchAntiforgery(origin, jar, fetchImpl)
  return { origin, jar, userId, antiforgery, fetchImpl }
}

/** The headers one deck request carries: the cookies, plus both protection headers when unsafe. */
export function requestHeaders(session, method, { json = false } = {}) {
  const headers = { Accept: 'application/json', Cookie: session.jar.header() }
  if (json) {
    headers['Content-Type'] = 'application/json'
  }
  if (!SAFE_METHODS.has(method.toUpperCase())) {
    headers[EXPECTED_USER_HEADER] = session.userId
    headers[session.antiforgery.headerName] = session.antiforgery.token
  }
  return headers
}

/**
 * Sends one deck request and returns `{ status, body }`; `body` is parsed JSON, `null` when
 * empty, or the first 2,000 characters of a non-JSON answer. `body` in the request is a JSON
 * text or `null`.
 */
export async function send(session, { method, path, body = null }) {
  // Bytes, not a string: fetch would add `text/plain` to a string body without a content type.
  const payload = body === null || body === undefined ? undefined : Buffer.from(body, 'utf8')
  const response = await session.fetchImpl(new URL(path, session.origin), {
    method,
    headers: requestHeaders(session, method, { json: payload !== undefined }),
    body: payload,
    redirect: 'manual',
  })
  session.jar.store(response)
  const text = await response.text()
  if (text === '') {
    return { status: response.status, body: null }
  }
  try {
    return { status: response.status, body: JSON.parse(text) }
  } catch {
    return { status: response.status, body: text.slice(0, 2000) }
  }
}
