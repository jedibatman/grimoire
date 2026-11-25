import { antiforgeryToken, transport } from './client'
import type { components } from './generated/schema'
import { settle, type RequestOptions } from './outcome'
import { unreadableSuccessProblem, type ApiOutcome } from './problem'
import { isSafeReturnPath } from './returnPath'

type Schemas = components['schemas']

export type AccountProvider = Schemas['AccountExternalProvider']
export type AccountSignIn = Schemas['AccountSignIn']

/** App-owned session status: the user members exist exactly when the browser is signed in. */
export type AccountSession =
  | { authenticated: false; providers: readonly AccountProvider[] }
  | {
      authenticated: true
      userId: string
      /** The user's own current email, for the read-only reauthentication field. */
      email: string | null
      /**
       * When the ten-minute recency window closes, in this browser's own clock (epoch ms). It is
       * the server's remaining time (its expiry minus its own `Date` header) added to the moment
       * the response arrived, so a skewed browser clock cannot misjudge it. `null` when the
       * server sent no expiry or no readable `Date`: the server's own check then decides.
       */
      recentAuthenticationDeadline: number | null
      /**
       * The persisted user's administrator status when the status was read. It only routes the
       * user (the Admin link, the admin route guard); the server authorizes every admin call.
       */
      isAdministrator: boolean
      /**
       * Whether the user's product tier included premium analytics when the status was read. It
       * only routes the user (the analytics route guard, the header link, the collection panel);
       * the server authorizes every analytics call.
       */
      hasAnalyticsCapability: boolean
      providers: readonly AccountProvider[]
    }

/** The recency deadline in browser time; see `AccountSession`. */
function recencyDeadline(expiresAt: string | null | undefined, serverDate: string | null, receivedAt: number): number | null {
  const expires = expiresAt ? Date.parse(expiresAt) : Number.NaN
  const serverNow = serverDate ? Date.parse(serverDate) : Number.NaN
  if (Number.isNaN(expires) || Number.isNaN(serverNow)) {
    return null
  }
  return receivedAt + (expires - serverNow)
}

function toSession(
  status: Schemas['AccountSessionStatus'],
  serverDate: string | null,
  receivedAt: number,
): ApiOutcome<AccountSession> {
  const providers = status.providers.map(({ slug, label }) => ({ slug, label }))
  if (!status.authenticated) {
    return { ok: true, data: { authenticated: false, providers } }
  }
  // A signed-in status without a user id cannot drive the expected-user header; treat it as broken.
  if (typeof status.userId !== 'string' || status.userId === '') {
    return { ok: false, problem: unreadableSuccessProblem(200) }
  }
  return {
    ok: true,
    data: {
      authenticated: true,
      userId: status.userId,
      email: status.email ?? null,
      recentAuthenticationDeadline: recencyDeadline(status.recentAuthenticationExpiresAt, serverDate, receivedAt),
      // Anything but `true` is not an administrator.
      isAdministrator: status.isAdministrator === true,
      // Likewise, anything but `true` is no analytics capability.
      hasAnalyticsCapability: status.hasAnalyticsCapability === true,
      providers,
    },
  }
}

/** Reads the browser session status. Same outcome rules as the catalog adapter. */
export async function getAccountSession(options: RequestOptions = {}): Promise<ApiOutcome<AccountSession>> {
  let serverDate: string | null = null
  let receivedAt = 0
  const outcome = await settle(async () => {
    const result = await transport.GET('/app-api/account/session', { ...options })
    serverDate = result.response.headers.get('Date')
    receivedAt = Date.now()
    return result
  }, options.signal)
  return outcome.ok ? toSession(outcome.data, serverDate, receivedAt) : outcome
}

export interface AccessRequest {
  email: string
  /** Sent only when it is a safe local return path; the server validates it again. */
  returnUrl?: string | null
}

/**
 * Requests a sign-in link. Success (`202`) is the same whether or not the email has an account.
 */
export async function requestAccess(request: AccessRequest, options: RequestOptions = {}): Promise<ApiOutcome<void>> {
  const body: Schemas['AccountAccessRequest'] = { email: request.email }
  if (isSafeReturnPath(request.returnUrl)) {
    body.returnUrl = request.returnUrl
  }
  return settle(
    () => transport.POST('/app-api/account/access-requests', { body, ...options }),
    options.signal,
    { expectBody: false },
  )
}

/** Consumes a magic link. On success the browser holds a new session and `next` says where to go. */
export async function consumeMagicLink(
  request: { token: string; remember: boolean },
  options: RequestOptions = {},
): Promise<ApiOutcome<AccountSignIn>> {
  return settle(
    () => transport.POST('/app-api/account/magic-links/consume', { body: request, ...options }),
    options.signal,
  )
}

/**
 * Signs in with an email and password (the compatibility endpoint). The browser has no password
 * form (design Decision 7); this adapter exists so the contract is covered end to end. Every
 * failure is the same `invalid-credentials` problem, which is not a session expiry.
 */
export async function signInWithPassword(
  request: { email: string; password: string; remember: boolean; returnUrl?: string | null },
  options: RequestOptions = {},
): Promise<ApiOutcome<AccountSignIn>> {
  const body: Schemas['AccountPasswordSessionRequest'] = {
    email: request.email,
    password: request.password,
    remember: request.remember,
  }
  if (isSafeReturnPath(request.returnUrl)) {
    body.returnUrl = request.returnUrl
  }
  return settle(() => transport.POST('/app-api/account/password-sessions', { body, ...options }), options.signal)
}

/** Signs this browser out. Works for an anonymous browser too. */
export async function signOutSession(options: RequestOptions = {}): Promise<ApiOutcome<void>> {
  return settle(() => transport.DELETE('/app-api/account/session', { ...options }), options.signal, {
    expectBody: false,
  })
}

/**
 * Form-post helpers for the external sign-in and link starts, which are top-level form posts,
 * not fetches. They add no `Origin` check: with `Referrer-Policy: no-referrer` those posts send
 * `Origin: null`.
 *
 * A sign-in start made while the sign-in page continues an authorization posts to
 * `/auth/{slug}?continue=authorize`, so a start the server refuses before reading the form (the
 * rate limit, a closed identity gate) still returns to that mode. A link start never carries it.
 */
export function externalStartAction(
  slug: string,
  intent: 'sign-in' | 'link' = 'sign-in',
  options: { continueAuthorization?: boolean } = {},
): string {
  const start = `/auth/${encodeURIComponent(slug)}`
  if (intent === 'link') {
    return `${start}/link`
  }
  return options.continueAuthorization === true ? `${start}?continue=authorize` : start
}

/** The antiforgery form field for an external start, or `null` when no token could be fetched. */
export async function antiforgeryFormField(): Promise<{ name: string; value: string } | null> {
  const token = await antiforgeryToken()
  return token ? { name: token.formFieldName, value: token.token } : null
}
