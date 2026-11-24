// A bearer token from the application over plain HTTP, the way a person gets one: request a sign-in
// link, open it from the Development mail preview (/dev/mailbox), then run the documentation
// client's authorization-code flow with PKCE (manifest client 11111111-…, implicit consent).
// Each call creates a fresh `@example.test` user whose saved locale is seeded at sign-in from
// Accept-Language, so the catalog's display locale is that locale on both resolution paths.
//
// Nothing here prints or persists a token, cookie, sign-in link, or code.
import { createHash, randomBytes } from 'node:crypto'

import { validateOrigin } from './cli.mjs'

export const DOCUMENTATION_CLIENT_ID = '11111111-1111-1111-1111-111111111111'
export const REDIRECT_PATH = '/api/docs/oauth2-redirect'

/** Name/value cookies from Set-Cookie headers. Paths and domains are ignored (one origin). */
export class CookieJar {
  constructor() {
    this.cookies = new Map()
  }

  store(response) {
    for (const line of response.headers.getSetCookie()) {
      const [pair, ...attributes] = line.split(';')
      const separator = pair.indexOf('=')
      if (separator <= 0) {
        continue
      }
      const name = pair.slice(0, separator).trim()
      const value = pair.slice(separator + 1).trim()
      const expired = attributes.some((attribute) => /^\s*max-age=0\s*$/iu.test(attribute) || /^\s*expires=.*1970/iu.test(attribute))
      if (expired || value === '') {
        this.cookies.delete(name)
      } else {
        this.cookies.set(name, value)
      }
    }
  }

  header() {
    return [...this.cookies].map(([name, value]) => `${name}=${value}`).join('; ')
  }
}

function fail(step, response) {
  return new Error(`Token flow failed at ${step}: HTTP ${String(response.status)}.`)
}

async function readSignInToken(baseUrl, email, deadline) {
  const pattern = /\/users\/log-in\/([A-Za-z0-9_-]{43})/u
  while (Date.now() < deadline) {
    const response = await fetch(new URL('/dev/mailbox', baseUrl), { headers: { Accept: 'application/json' } })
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
  throw new Error(`No sign-in message reached the mail preview for the performance user within the deadline.`)
}

/**
 * Signs a fresh user in and returns `{ accessToken, refreshToken, expiresAt, locale, userId }`.
 * The caller must keep the token in memory only.
 */
export async function acquireToken({ baseUrl, locale, label = 'catalog-perf', scope = 'openid catalog:read' }) {
  const origin = validateOrigin(baseUrl)
  const jar = new CookieJar()
  const email = `${label}-${locale.toLowerCase()}-${Date.now().toString(36)}-${randomBytes(4).toString('hex')}@example.test`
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

  response = await fetch(new URL('/app-api/account/settings', origin), { headers: headers({ Accept: 'application/json' }) })
  if (response.status !== 200) {
    throw fail('GET /app-api/account/settings', response)
  }
  const settings = await response.json()
  if (!JSON.stringify(settings.locale ?? null).includes(locale)) {
    throw new Error(`The performance user's saved locale is not ${locale}; catalog reads would use another display locale.`)
  }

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
  const location = response.headers.get('location')
  if (![302, 303].includes(response.status) || location === null) {
    throw fail('GET /openid/authorize', response)
  }
  const callback = new URL(location, origin)
  if (`${callback.origin}${callback.pathname}` !== redirectUri || callback.searchParams.get('state') !== state || !callback.searchParams.get('code')) {
    throw new Error('Token flow failed at GET /openid/authorize: the redirect carried no code for this request.')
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
  if (!String(tokens.scope ?? '').split(' ').includes('catalog:read')) {
    throw new Error('The issued token does not hold catalog:read.')
  }
  return {
    accessToken: tokens.access_token,
    refreshToken: tokens.refresh_token ?? null,
    expiresAt: Date.now() + Number(tokens.expires_in ?? 3600) * 1000,
    locale,
    userId,
  }
}

/** Rotates the token with its refresh token when it has less than `marginMs` left. */
export async function ensureFresh(baseUrl, token, marginMs = 5 * 60_000) {
  if (token.expiresAt - Date.now() > marginMs) {
    return token
  }
  if (!token.refreshToken) {
    return acquireToken({ baseUrl, locale: token.locale })
  }
  const response = await fetch(new URL('/oauth/token', baseUrl), {
    method: 'POST',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded', Accept: 'application/json' },
    body: new URLSearchParams({ grant_type: 'refresh_token', client_id: DOCUMENTATION_CLIENT_ID, refresh_token: token.refreshToken }).toString(),
  })
  if (response.status !== 200) {
    throw fail('POST /oauth/token (refresh)', response)
  }
  const tokens = await response.json()
  return {
    ...token,
    accessToken: tokens.access_token,
    refreshToken: tokens.refresh_token ?? token.refreshToken,
    expiresAt: Date.now() + Number(tokens.expires_in ?? 3600) * 1000,
  }
}

/** One catalog GET with the bearer token; never logs the token. */
export async function catalogGet(baseUrl, path, token) {
  const response = await fetch(new URL(path, baseUrl), {
    headers: { Accept: 'application/json', 'Accept-Language': token.locale, Authorization: `Bearer ${token.accessToken}` },
  })
  const text = await response.text()
  let body
  try {
    body = JSON.parse(text)
  } catch {
    body = undefined
  }
  return body === undefined ? { status: response.status, bodyText: text.slice(0, 500) } : { status: response.status, body }
}
