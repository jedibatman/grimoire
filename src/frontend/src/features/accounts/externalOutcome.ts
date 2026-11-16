import type { RouteLocationNormalizedLoaded, Router } from 'vue-router'

/** A message for the outcome of an external sign-in or link, and the live region it belongs in. */
export interface ExternalOutcome {
  text: string
  tone: 'status' | 'alert'
}

/**
 * Outcomes the external sign-in start (`POST /auth/{slug}`, when it refuses) and
 * `/auth/{slug}/complete` report on the sign-in page, by `reason`. The redirect names
 * no provider, so neither do the messages.
 */
export const signInOutcomes: Readonly<Record<string, ExternalOutcome>> = {
  'external-approval-sent': {
    tone: 'status',
    text: 'A Grimoire account already uses that email address. Check your email to approve this sign-in.',
  },
  'external-email-missing': {
    tone: 'alert',
    text: 'The provider did not return an email address, so the account was not created.',
  },
  'external-email-unverified': {
    tone: 'alert',
    text: 'The provider did not return a verified email address, so the account was not created.',
  },
  'external-failed': { tone: 'alert', text: 'The external identity could not be used to sign in.' },
  'external-rate-limited': {
    tone: 'alert',
    text: 'Too many sign-in attempts. Wait a minute, then try again.',
  },
  'external-unavailable': {
    tone: 'alert',
    text: 'That sign-in provider is unavailable right now. Try again in a moment.',
  },
}

/**
 * Outcomes the link start (`POST /auth/{slug}/link`, when it refuses) and `/auth/{slug}/complete`
 * report on the settings page, by `reason`. A link start refused for a missing or stale session
 * goes to sign-in with the existing `sign-in-required` or `reauthentication-required` reason.
 */
export const settingsOutcomes: Readonly<Record<string, ExternalOutcome>> = {
  'external-linked': { tone: 'status', text: 'The external identity was linked to your account.' },
  'external-already-linked': { tone: 'status', text: 'That identity is already linked to your account.' },
  'external-identity-taken': { tone: 'alert', text: 'That identity is already linked to another account.' },
  'external-link-failed': { tone: 'alert', text: 'That identity could not be linked to your account.' },
  'external-rate-limited': {
    tone: 'alert',
    text: 'Too many attempts to link a provider. Wait a minute, then try again.',
  },
}

/**
 * Reads an external outcome from the route's `reason`, then replaces the address without
 * `reason`, so a refresh, Back, or a later return path never shows the message again. Resolves
 * null, changing nothing, for any other `reason`.
 */
export async function takeExternalOutcome(
  route: RouteLocationNormalizedLoaded,
  router: Router,
  outcomes: Readonly<Record<string, ExternalOutcome>>,
): Promise<ExternalOutcome | null> {
  const reason = route.query['reason']
  if (typeof reason !== 'string' || !Object.hasOwn(outcomes, reason)) {
    return null
  }
  const query = { ...route.query }
  delete query['reason']
  await router.replace({ path: route.path, query, hash: route.hash })
  return outcomes[reason] ?? null
}
