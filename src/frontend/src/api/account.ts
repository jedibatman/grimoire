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
      recentAuthenticationExpiresAt: string | null
      providers: readonly AccountProvider[]
    }

function toSession(status: Schemas['AccountSessionStatus']): ApiOutcome<AccountSession> {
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
      recentAuthenticationExpiresAt: status.recentAuthenticationExpiresAt ?? null,
      providers,
    },
  }
}

/** Reads the browser session status. Same outcome rules as the catalog adapter. */
export async function getAccountSession(options: RequestOptions = {}): Promise<ApiOutcome<AccountSession>> {
  const outcome = await settle(() => transport.GET('/app-api/account/session', { ...options }), options.signal)
  return outcome.ok ? toSession(outcome.data) : outcome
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
 */
export function externalStartAction(slug: string, intent: 'sign-in' | 'link' = 'sign-in'): string {
  const start = `/auth/${encodeURIComponent(slug)}`
  return intent === 'link' ? `${start}/link` : start
}

/** The antiforgery form field for an external start, or `null` when no token could be fetched. */
export async function antiforgeryFormField(): Promise<{ name: string; value: string } | null> {
  const token = await antiforgeryToken()
  return token ? { name: token.formFieldName, value: token.token } : null
}
