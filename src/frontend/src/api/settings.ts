import { transport } from './client'
import type { components } from './generated/schema'
import { settle, type RequestOptions } from './outcome'
import { unreadableSuccessProblem, type ApiOutcome } from './problem'

type Schemas = components['schemas']

/** The display locales an account may save. Keyed by the generated enum, so both stay in step. */
export type AccountLocale = Schemas['AccountLocale']
const localeSet: Readonly<Record<AccountLocale, true>> = { 'en-US': true, 'en-GB': true }
export const accountLocales = Object.keys(localeSet) as readonly AccountLocale[]

/**
 * App-owned settings read: the account's current email and its resolved display locale. Linked
 * identities and linkable providers arrive with the identities region (Slice 5).
 */
export interface AccountSettings {
  email: string
  locale: AccountLocale
}

function isLocale(value: unknown): value is AccountLocale {
  return typeof value === 'string' && Object.hasOwn(localeSet, value)
}

/** Reads the signed-in account's settings. Needs a sign-in from the last ten minutes. */
export async function getAccountSettings(options: RequestOptions = {}): Promise<ApiOutcome<AccountSettings>> {
  const outcome = await settle(() => transport.GET('/app-api/account/settings', { ...options }), options.signal)
  if (!outcome.ok) {
    return outcome
  }
  const { email, locale } = outcome.data
  if (typeof email !== 'string' || email === '') {
    return { ok: false, problem: unreadableSuccessProblem(200) }
  }
  // The server resolves the locale (saved, session, request, then `en-US`); anything else reads
  // as that final default.
  return { ok: true, data: { email, locale: isLocale(locale) ? locale : 'en-US' } }
}

/**
 * Asks for an email change (`202`). The server mails a confirmation link to the new address and
 * leaves the account email unchanged until that link is confirmed.
 */
export async function requestEmailChange(
  request: { email: string },
  options: RequestOptions = {},
): Promise<ApiOutcome<void>> {
  const body: Schemas['AccountEmailChangeRequest'] = { email: request.email }
  return settle(() => transport.POST('/app-api/account/email-changes', { body, ...options }), options.signal, {
    expectBody: false,
  })
}

/** Confirms an email change with the token from the mailed link (`204`). */
export async function confirmEmailChange(
  request: { token: string },
  options: RequestOptions = {},
): Promise<ApiOutcome<void>> {
  const body: Schemas['AccountEmailChangeConsumption'] = { token: request.token }
  return settle(
    () => transport.POST('/app-api/account/email-changes/consume', { body, ...options }),
    options.signal,
    { expectBody: false },
  )
}

/** Saves the account's display locale (`204`). */
export async function updateLocale(
  request: { locale: AccountLocale },
  options: RequestOptions = {},
): Promise<ApiOutcome<void>> {
  const body: Schemas['AccountLocalePreference'] = { locale: request.locale }
  return settle(() => transport.PUT('/app-api/account/locale', { body, ...options }), options.signal, {
    expectBody: false,
  })
}
