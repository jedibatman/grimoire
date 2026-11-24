// A user with both a browser session and a bearer token, the way a person gets them: request a
// sign-in link, open it from the Development mail preview (/dev/mailbox), keep the session
// cookies, then run the documentation client's authorization-code flow with PKCE.
//
// This follows the catalog tools' `acquireToken` (../../lib/http-client.mjs, reused for its
// cookie jar and client constants) with two differences the collection tool needs: the token
// holds exactly the requested scope (`acquireToken` insists on `catalog:read`), and the session
// survives, because the browser list (`/app-api/collection/cards`) refuses bearer tokens. Nothing here prints or persists a token, cookie, sign-in link, or code.
import { createHash, randomBytes } from 'node:crypto'

import { validateOrigin } from '../../lib/cli.mjs'
import { CookieJar, DOCUMENTATION_CLIENT_ID, REDIRECT_PATH } from '../../lib/http-client.mjs'

export const COLLECTION_SCOPE = 'openid cards:read cards:write'

function fail(step, response) {
  return new Error(`Sign-in failed at ${step}: HTTP ${String(response.status)}.`)
}

async function readSignInToken(origin, email, deadline) {
  const pattern = /\/users\/log-in\/([A-Za-z0-9_-]{43})/u
  while (Date.now() < deadline) {
    const response = await fetch(new URL('/dev/mailbox', origin), { headers: { Accept: 'application/json' } })
    if (response.status !== 200) {
      throw fail('GET /dev/mailbox (is Identity:MailPreview:Enabled set?)', response)
    }
    const { messages = [] } = await response.json()
    const message = messages.find((candidate) => String(candidate.to).toLowerCase() === email.toLowerCase() && pattern.test(candidate.text))
    if (message) {
      return pattern.exec(message.text)[1]
    }
    await new Promise((resolve) => setTimeout(resolve, 250))
  }
  throw new Error('No sign-in message reached the mail preview within the deadline.')
}

/**
 * Signs a fresh `@example.test` user in and returns `{ origin, jar, userId, locale, token }`,
 * where `token` is `{ accessToken, refreshToken, expiresAt, scope }` for `scope`.
 */
export async function signIn({ baseUrl, locale = 'en-US', label = 'collection-perf', scope = COLLECTION_SCOPE }) {
  const origin = validateOrigin(baseUrl)
  const jar = new CookieJar()
  const email = `${label}-${Date.now().toString(36)}-${randomBytes(4).toString('hex')}@example.test`
  const headers = (extra = {}) => ({ 'Accept-Language': locale, Cookie: jar.header(), ...extra })

  let response = await fetch(new URL('/app-api/account/antiforgery', origin), { headers: headers({ Accept: 'application/json' }) })
  if (response.status !== 200) {
    throw fail('GET /app-api/account/antiforgery', response)
  }
  jar.store(response)
  const antiforgery = await response.json()
  const protectedHeaders = () =>
    headers({ Accept: 'application/json', 'Content-Type': 'application/json', [antiforgery.headerName]: antiforgery.token })

  response = await fetch(new URL('/app-api/account/access-requests', origin), {
    method: 'POST',
    headers: protectedHeaders(),
    body: JSON.stringify({ email }),
  })
  if (response.status !== 202) {
    throw fail('POST /app-api/account/access-requests', response)
  }
  jar.store(response)

  const signInToken = await readSignInToken(origin, email, Date.now() + 15_000)
  response = await fetch(new URL('/app-api/account/magic-links/consume', origin), {
    method: 'POST',
    headers: protectedHeaders(),
    body: JSON.stringify({ token: signInToken, remember: false }),
  })
  if (response.status !== 200) {
    throw fail('POST /app-api/account/magic-links/consume', response)
  }
  jar.store(response)
  const { userId } = await response.json()

  const verifier = randomBytes(32).toString('base64url')
  const state = randomBytes(12).toString('base64url')
  const redirectUri = `${origin}${REDIRECT_PATH}`
  const authorize = new URL('/openid/authorize', origin)
  authorize.search = new URLSearchParams({
    client_id: DOCUMENTATION_CLIENT_ID,
    redirect_uri: redirectUri,
    response_type: 'code',
    scope,
    state,
    nonce: randomBytes(12).toString('base64url'),
    code_challenge: createHash('sha256').update(verifier).digest('base64url'),
    code_challenge_method: 'S256',
  }).toString()
  response = await fetch(authorize, { headers: headers(), redirect: 'manual' })
  jar.store(response)
  const location = response.headers.get('location')
  if (![302, 303].includes(response.status) || location === null) {
    throw fail('GET /openid/authorize', response)
  }
  const callback = new URL(location, origin)
  if (`${callback.origin}${callback.pathname}` !== redirectUri || callback.searchParams.get('state') !== state || !callback.searchParams.get('code')) {
    throw new Error('Sign-in failed at GET /openid/authorize: the redirect carried no code for this request.')
  }

  response = await fetch(new URL('/oauth/token', origin), {
    method: 'POST',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded', Accept: 'application/json' },
    body: new URLSearchParams({
      grant_type: 'authorization_code',
      client_id: DOCUMENTATION_CLIENT_ID,
      code: callback.searchParams.get('code'),
      redirect_uri: redirectUri,
      code_verifier: verifier,
    }).toString(),
  })
  if (response.status !== 200) {
    throw fail('POST /oauth/token', response)
  }
  const tokens = await response.json()
  const granted = String(tokens.scope ?? '').split(' ')
  for (const wanted of scope.split(' ')) {
    if (!granted.includes(wanted)) {
      throw new Error(`The issued token does not hold ${wanted}.`)
    }
  }
  return {
    origin,
    jar,
    userId,
    locale,
    token: {
      accessToken: tokens.access_token,
      refreshToken: tokens.refresh_token ?? null,
      expiresAt: Date.now() + Number(tokens.expires_in ?? 3600) * 1000,
      scope: tokens.scope,
    },
  }
}

/** Rotates the session's token with its refresh token when it has less than `marginMs` left. */
export async function ensureFreshToken(session, marginMs = 5 * 60_000) {
  if (session.token.expiresAt - Date.now() > marginMs) {
    return session
  }
  if (!session.token.refreshToken) {
    throw new Error('The token is about to expire and has no refresh token.')
  }
  const response = await fetch(new URL('/oauth/token', session.origin), {
    method: 'POST',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded', Accept: 'application/json' },
    body: new URLSearchParams({ grant_type: 'refresh_token', client_id: DOCUMENTATION_CLIENT_ID, refresh_token: session.token.refreshToken }).toString(),
  })
  if (response.status !== 200) {
    throw fail('POST /oauth/token (refresh)', response)
  }
  const tokens = await response.json()
  session.token = {
    ...session.token,
    accessToken: tokens.access_token,
    refreshToken: tokens.refresh_token ?? session.token.refreshToken,
    expiresAt: Date.now() + Number(tokens.expires_in ?? 3600) * 1000,
  }
  return session
}

/**
 * Sends one request and returns `{ status, location, contentType, body, bodyText? }`. `auth` is
 * `bearer` (the token) or `session` (the cookies). `headers` are the step's own headers.
 */
export async function send(session, { method, path, headers = {}, body = null, auth = 'bearer' }) {
  const requestHeaders = { Accept: 'application/json', ...headers }
  if (auth === 'bearer') {
    requestHeaders.Authorization = `Bearer ${session.token.accessToken}`
  } else {
    requestHeaders.Cookie = session.jar.header()
  }
  // Bytes, not a string: fetch would add `text/plain` to a string body that has no content-type.
  const payload = body === null || body === undefined ? undefined : Buffer.from(body, 'utf8')
  const response = await fetch(new URL(path, session.origin), { method, headers: requestHeaders, body: payload, redirect: 'manual' })
  const text = await response.text()
  let parsed = null
  if (text !== '') {
    try {
      parsed = JSON.parse(text)
    } catch {
      return { status: response.status, location: response.headers.get('location'), contentType: response.headers.get('content-type'), body: text.slice(0, 2000) }
    }
  }
  return { status: response.status, location: response.headers.get('location'), contentType: response.headers.get('content-type'), body: parsed }
}
