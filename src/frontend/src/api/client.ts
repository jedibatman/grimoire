import createClient from 'openapi-fetch'

import type { paths } from './generated/schema'
import { problemTypes } from './problem'

/**
 * Request protection for `/app-api/**`, applied to every transport call:
 *
 * - unsafe methods carry the antiforgery header, with the token fetched lazily on the first
 *   unsafe call so anonymous browsing sets no cookie;
 * - unsafe methods also carry `X-Grimoire-Expected-User` with the session user the app saw when
 *   the request was made (read before any await, so a switch while the token loads cannot
 *   retarget it), except on the seven endpoints the server exempts;
 * - each unsafe request is cloned before its first send; an antiforgery rejection refetches the
 *   token once and resends that identical clone, with the same expected user, once, and a second
 *   rejection is returned as is;
 * - a `principal-changed` problem is never retried, and signals a principal change;
 * - a `401` from any `/app-api/**` endpoint other than session status signals session expiry,
 *   except `invalid-credentials`, a failed password sign-in that says nothing about the session.
 *
 * Failures stay values: the adapters fold them into outcomes, so session expiry and principal
 * changes travel through signals rather than through a query-cache error handler.
 */

const appApiPrefix = '/app-api/'
const sessionStatusPath = '/app-api/account/session'
/**
 * Fire-and-forget product events: a refusal must never change or announce anything on the page,
 * so their answers raise neither the principal-changed nor the session-expired signal.
 */
const quietPath = '/app-api/analytics/events'
const antiforgeryPath = '/app-api/account/antiforgery'
const unsafeMethods = new Set(['POST', 'PUT', 'PATCH', 'DELETE'])

export const expectedUserHeader = 'X-Grimoire-Expected-User'

/** Endpoints the server exempts from the expected-user check (design Decision 5). */
export const expectedUserExemptions: ReadonlySet<string> = new Set([
  'POST /app-api/account/access-requests',
  'POST /app-api/account/password-sessions',
  'POST /app-api/account/magic-links/consume',
  'POST /app-api/account/external-approvals/consume',
  'POST /app-api/account/email-changes/consume',
  'POST /app-api/account/external-approvals/preview',
  'DELETE /app-api/account/session',
])

export interface AntiforgeryToken {
  token: string
  headerName: string
  formFieldName: string
}

let antiforgery: Promise<AntiforgeryToken | null> | null = null
let expectedUserId: string | null = null
const sessionExpiredListeners = new Set<() => void>()
const principalChangedListeners = new Set<() => void>()

/** Records the session user the next unsafe requests expect; `null` when anonymous. */
export function setExpectedUser(userId: string | null): void {
  expectedUserId = userId
}

/** Drops the in-memory antiforgery token; the next unsafe call fetches one bound to the new user. */
export function forgetAntiforgeryToken(): void {
  antiforgery = null
}

/** Subscribes to session expiry; returns the unsubscribe function. */
export function onSessionExpired(listener: () => void): () => void {
  sessionExpiredListeners.add(listener)
  return () => sessionExpiredListeners.delete(listener)
}

/** Subscribes to `principal-changed` responses; returns the unsubscribe function. */
export function onPrincipalChanged(listener: () => void): () => void {
  principalChangedListeners.add(listener)
  return () => principalChangedListeners.delete(listener)
}

function isAntiforgeryToken(value: unknown): value is AntiforgeryToken {
  if (typeof value !== 'object' || value === null) {
    return false
  }
  const candidate = value as Record<string, unknown>
  return ['token', 'headerName', 'formFieldName'].every(
    (key) => typeof candidate[key] === 'string' && candidate[key] !== '',
  )
}

async function requestAntiforgeryToken(): Promise<AntiforgeryToken | null> {
  // Shared by concurrent callers, so it takes no caller's abort signal.
  const response = await globalThis.fetch(new URL(antiforgeryPath, globalThis.location.origin), {
    headers: { Accept: 'application/json' },
  })
  if (!response.ok) {
    return null
  }
  const body: unknown = await response.json().catch(() => null)
  return isAntiforgeryToken(body) ? body : null
}

/**
 * The current antiforgery token, fetched once and shared. A failed fetch is not cached, and the
 * request then goes out without a token for the server to refuse.
 */
export function antiforgeryToken(): Promise<AntiforgeryToken | null> {
  const pending = (antiforgery ??= requestAntiforgeryToken())
  return pending.then(
    (token) => {
      if (token === null && antiforgery === pending) {
        antiforgery = null
      }
      return token
    },
    (error: unknown) => {
      if (antiforgery === pending) {
        antiforgery = null
      }
      throw error
    },
  )
}

/** Adds the antiforgery header and the expected user captured when the request was made. */
async function protect(request: Request, expectedUser: string | null): Promise<Request> {
  const headers = new Headers(request.headers)
  const token = await antiforgeryToken()
  if (token) {
    headers.set(token.headerName, token.token)
  }
  headers.delete(expectedUserHeader)
  if (expectedUser !== null) {
    headers.set(expectedUserHeader, expectedUser)
  }
  return new Request(request, { headers })
}

async function isProblemOfType(response: Response, type: string): Promise<boolean> {
  if (!(response.headers.get('Content-Type') ?? '').includes('json')) {
    return false
  }
  const body: unknown = await response
    .clone()
    .json()
    .catch(() => null)
  return typeof body === 'object' && body !== null && (body as Record<string, unknown>)['type'] === type
}

function signal(listeners: ReadonlySet<() => void>): void {
  for (const listener of [...listeners]) {
    try {
      listener()
    } catch {
      // A listener failure must not turn a data outcome into a rejection.
    }
  }
}

/**
 * The transport's fetch: request protection, and the session-expiry and principal-changed
 * signals, for `/app-api/**`.
 */
export async function sessionFetch(request: Request): Promise<Response> {
  const url = new URL(request.url)
  if (url.origin !== globalThis.location.origin || !url.pathname.startsWith(appApiPrefix)) {
    return globalThis.fetch(request)
  }

  let response: Response
  if (unsafeMethods.has(request.method)) {
    const endpoint = `${request.method} ${url.pathname}`
    // Captured before any await: the user this request was made for, on both sends.
    const expectedUser = expectedUserExemptions.has(endpoint) ? null : expectedUserId
    // The clone keeps an untouched copy of the body for the single antiforgery resend.
    const pristine = request.clone()
    response = await globalThis.fetch(await protect(request, expectedUser))
    if (response.status === 400 && (await isProblemOfType(response, problemTypes.antiforgery))) {
      forgetAntiforgeryToken()
      response = await globalThis.fetch(await protect(pristine, expectedUser))
    }
    if (
      response.status === 409 &&
      url.pathname !== quietPath &&
      (await isProblemOfType(response, problemTypes.principalChanged))
    ) {
      signal(principalChangedListeners)
    }
  } else {
    response = await globalThis.fetch(request)
  }

  if (
    response.status === 401 &&
    url.pathname !== sessionStatusPath &&
    url.pathname !== quietPath &&
    !(await isProblemOfType(response, problemTypes.invalidCredentials))
  ) {
    signal(sessionExpiredListeners)
  }
  return response
}

/**
 * Same-origin transport for the app endpoints. The origin comes from the page itself, so release
 * builds hit ASP.NET Core directly and the Vite dev server proxies `/app-api/**` and `/health/**`.
 */
export const transport = createClient<paths>({
  baseUrl: globalThis.location.origin,
  // Resolve fetch per request rather than capturing it at module load.
  fetch: (request) => sessionFetch(request),
})
