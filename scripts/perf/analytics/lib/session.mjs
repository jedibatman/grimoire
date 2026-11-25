// The browser session for the analytics performance client. Every route it times is
// session-only (`/app-api/collection/cards`, `/app-api/analytics/dashboard`, and
// `/app-api/analytics/events`), so it signs in as the deck client does
// (../../decks/lib/session.mjs: a magic link from the Development mail preview, then a
// user-bound antiforgery token) and sends the same cookies and protection headers. Unlike the
// deck client it returns the address it created, so premium is granted to that exact user, and
// `send` adds the step's own headers, which carry each timed request's `traceparent`. Nothing
// here prints or persists a cookie, sign-in link, or token.
import { randomBytes } from 'node:crypto'

import { validateOrigin } from '../../lib/cli.mjs'
import { CookieJar } from '../../lib/http-client.mjs'
import { fetchAntiforgery, requestHeaders } from '../../decks/lib/session.mjs'

export const SESSION_LABEL = 'analytics-perf'
export const UUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/iu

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

/**
 * Signs a fresh `analytics-perf-…@example.test` user in and returns
 * `{ origin, jar, userId, email, antiforgery, fetchImpl }`, where `antiforgery` is bound to that
 * user and `userId` is a UUID.
 */
export async function signIn({ baseUrl, fetchImpl = fetch, pollMs = 250 }) {
  const origin = validateOrigin(baseUrl)
  const jar = new CookieJar()
  const email = `${SESSION_LABEL}-${Date.now().toString(36)}-${randomBytes(4).toString('hex')}@example.test`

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
  if (typeof userId !== 'string' || !UUID_PATTERN.test(userId)) {
    throw new Error('Sign-in failed at POST /app-api/account/magic-links/consume: the user id is not a UUID.')
  }

  // The earlier token is bound to the anonymous user; unsafe requests need the user's.
  const antiforgery = await fetchAntiforgery(origin, jar, fetchImpl)
  return { origin, jar, userId, email, antiforgery, fetchImpl }
}

/**
 * Sends one request and returns `{ status, body }`; `body` is parsed JSON, `null` when empty,
 * or the first 2,000 characters of a non-JSON answer. `body` in the request is a JSON text or
 * `null`; `headers` are added after the session's own.
 */
export async function send(session, { method, path, body = null, headers = {} }) {
  // Bytes, not a string: fetch would add `text/plain` to a string body without a content type.
  const payload = body === null || body === undefined ? undefined : Buffer.from(body, 'utf8')
  const response = await session.fetchImpl(new URL(path, session.origin), {
    method,
    headers: { ...requestHeaders(session, method, { json: payload !== undefined }), ...headers },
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
