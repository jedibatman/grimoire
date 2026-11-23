import type { components } from './generated/schema'

export type CatalogState = components['schemas']['CatalogUnavailableStateToken']

/** Why the target collection is unavailable: its shape row is missing, or names another version. */
export type CollectionState = 'absent' | 'incompatible'

interface ProblemBase {
  /** HTTP status, or `null` when no HTTP response was received. */
  status: number | null
  title: string | null
  traceId: string | null
}

/** App-owned classification of RFC 9457 Problem Details returned by target endpoints. */
export type ApiProblem =
  /**
   * The catalog cannot be read. `catalogReason` is the server's machine reason, such as
   * `catalog_shape_incompatible` when the target database's catalog shape row names another version.
   */
  | (ProblemBase & { kind: 'unavailable'; catalogState: CatalogState; catalogReason: string | null })
  /** The target collection cannot be used (`503`); `collectionState` says why. */
  | (ProblemBase & { kind: 'collection-unavailable'; collectionState: CollectionState })
  /** A collection write met a concurrent change and was not applied (`409`); it can be retried. */
  | (ProblemBase & { kind: 'collection-conflict' })
  | (ProblemBase & { kind: 'not-found' })
  | (ProblemBase & { kind: 'validation'; errors: Readonly<Record<string, readonly string[]>> })
  | (ProblemBase & { kind: 'unauthenticated' })
  | (ProblemBase & { kind: 'reauthentication-required' })
  /** `retryAfterSeconds` comes from the `Retry-After` header, or `null` when absent or unreadable. */
  | (ProblemBase & { kind: 'rate-limited'; retryAfterSeconds: number | null })
  /** The identity readiness gate is closed (`503`). */
  | (ProblemBase & { kind: 'identity-unavailable' })
  | (ProblemBase & { kind: 'antiforgery' })
  | (ProblemBase & { kind: 'principal-changed' })
  /** A one-time link that is unknown, used, or expired (`400`). */
  | (ProblemBase & { kind: 'invalid-link' })
  /** A password sign-in that failed, for any reason (`401`); not a session expiry. */
  | (ProblemBase & { kind: 'invalid-credentials' })
  /** Unlink refused: the identity is the account's last sign-in method. */
  | (ProblemBase & { kind: 'last-sign-in-method' })
  /**
   * Approval refused without consuming the link: the external identity belongs to another
   * account, or the account already links that provider.
   */
  | (ProblemBase & { kind: 'external-identity-unavailable' })
  | (ProblemBase & { kind: 'unexpected' })
  | (ProblemBase & { kind: 'network'; status: null })

export type ApiOutcome<T> = { ok: true; data: T } | { ok: false; problem: ApiProblem }

export const problemTypes = {
  validation: 'urn:grimoire:problem:validation',
  unauthenticated: 'urn:grimoire:problem:unauthenticated',
  unavailable: 'urn:grimoire:problem:catalog-unavailable',
  notFound: 'urn:grimoire:problem:catalog-card-not-found',
  printNotFound: 'urn:grimoire:problem:catalog-print-not-found',
  collectionUnavailable: 'urn:grimoire:problem:collection-unavailable',
  collectionConflict: 'urn:grimoire:problem:collection-conflict',
  collectionCardNotFound: 'urn:grimoire:problem:collection-card-not-found',
  reauthenticationRequired: 'urn:grimoire:problem:reauthentication-required',
  rateLimited: 'urn:grimoire:problem:rate-limited',
  identityUnavailable: 'urn:grimoire:problem:identity-unavailable',
  antiforgery: 'urn:grimoire:problem:antiforgery',
  principalChanged: 'urn:grimoire:problem:principal-changed',
  invalidLink: 'urn:grimoire:problem:invalid-link',
  invalidCredentials: 'urn:grimoire:problem:invalid-credentials',
  lastSignInMethod: 'urn:grimoire:problem:last-sign-in-method',
  externalIdentityUnavailable: 'urn:grimoire:problem:external-identity-unavailable',
  externalIdentityNotFound: 'urn:grimoire:problem:external-identity-not-found',
} as const

/** Whole seconds from a `Retry-After` header; an HTTP-date or garbage reads as unknown. */
function retryAfterSeconds(headers: Headers | undefined): number | null {
  const value = headers?.get('Retry-After')?.trim() ?? ''
  return /^\d+$/u.test(value) ? Number(value) : null
}

// Keyed by the generated union so a new contract state fails typecheck until it is handled here.
const catalogStates: Readonly<Record<CatalogState, true>> = {
  absent: true,
  incompatible: true,
  not_ready: true,
}

function isCatalogState(value: string | null): value is CatalogState {
  return value !== null && Object.hasOwn(catalogStates, value)
}

const collectionStates: Readonly<Record<CollectionState, true>> = {
  absent: true,
  incompatible: true,
}

function isCollectionState(value: string | null): value is CollectionState {
  return value !== null && Object.hasOwn(collectionStates, value)
}

function stringMember(body: Record<string, unknown>, key: string): string | null {
  const value = body[key]
  return typeof value === 'string' && value.length > 0 ? value : null
}

function validationErrors(value: unknown): Record<string, readonly string[]> {
  if (typeof value !== 'object' || value === null) {
    return {}
  }

  const errors: Record<string, readonly string[]> = {}
  for (const [key, messages] of Object.entries(value)) {
    if (Array.isArray(messages)) {
      errors[key] = messages.filter((message): message is string => typeof message === 'string')
    }
  }
  return errors
}

/**
 * Classifies a non-success response. The fixed `type` URN wins; the HTTP status is the fallback so a
 * framework-generated problem (for example a route-constraint 404) still lands in the right state.
 * Bodies that are not Problem Details JSON classify as `unexpected` without leaking their content.
 */
export function classifyProblem(status: number, payload: unknown, headers?: Headers): ApiProblem {
  const body: Record<string, unknown> =
    typeof payload === 'object' && payload !== null && !Array.isArray(payload)
      ? (payload as Record<string, unknown>)
      : {}
  const base: ProblemBase = {
    status,
    title: stringMember(body, 'title'),
    traceId: stringMember(body, 'traceId'),
  }
  const type = stringMember(body, 'type')
  const catalogState = stringMember(body, 'catalogState')
  const collectionState = stringMember(body, 'collectionState')

  // Account problem types come first: the identity gate's 503 is not a catalog state, the
  // antiforgery and invalid-link 400s must not read as validation failures, and the
  // invalid-credentials 401 is a failed password sign-in, not an unauthenticated session.
  switch (type) {
    case problemTypes.identityUnavailable:
      return { ...base, kind: 'identity-unavailable' }
    case problemTypes.antiforgery:
      return { ...base, kind: 'antiforgery' }
    case problemTypes.principalChanged:
      return { ...base, kind: 'principal-changed' }
    case problemTypes.invalidLink:
      return { ...base, kind: 'invalid-link' }
    case problemTypes.invalidCredentials:
      return { ...base, kind: 'invalid-credentials' }
    case problemTypes.lastSignInMethod:
      return { ...base, kind: 'last-sign-in-method' }
    case problemTypes.externalIdentityUnavailable:
      return { ...base, kind: 'external-identity-unavailable' }
    case problemTypes.externalIdentityNotFound:
      return { ...base, kind: 'not-found' }
    case problemTypes.reauthenticationRequired:
      return { ...base, kind: 'reauthentication-required' }
    case problemTypes.rateLimited:
      return { ...base, kind: 'rate-limited', retryAfterSeconds: retryAfterSeconds(headers) }
  }
  if (status === 429) {
    return { ...base, kind: 'rate-limited', retryAfterSeconds: retryAfterSeconds(headers) }
  }

  if (
    (type === problemTypes.unavailable || (type === null && status === 503)) &&
    isCatalogState(catalogState)
  ) {
    return { ...base, kind: 'unavailable', catalogState, catalogReason: stringMember(body, 'catalogReason') }
  }
  if (
    (type === problemTypes.collectionUnavailable || (type === null && status === 503)) &&
    isCollectionState(collectionState)
  ) {
    return { ...base, kind: 'collection-unavailable', collectionState }
  }
  // Only the typed Problem: a bare 409 has no agreed meaning, so it stays unexpected.
  if (type === problemTypes.collectionConflict) {
    return { ...base, kind: 'collection-conflict' }
  }
  if (
    type === problemTypes.notFound ||
    type === problemTypes.printNotFound ||
    type === problemTypes.collectionCardNotFound ||
    (status === 404 && type !== problemTypes.unavailable && type !== problemTypes.collectionUnavailable)
  ) {
    return { ...base, kind: 'not-found' }
  }
  if (type === problemTypes.validation || status === 400) {
    return { ...base, kind: 'validation', errors: validationErrors(body['errors']) }
  }
  if (type === problemTypes.unauthenticated || status === 401) {
    return { ...base, kind: 'unauthenticated' }
  }
  return { ...base, kind: 'unexpected' }
}

/** The request never produced an HTTP response (offline, DNS, connection refused, CORS). */
export const networkProblem: ApiProblem = { kind: 'network', status: null, title: null, traceId: null }

/** A response that claimed success but was not the JSON resource (for example the SPA HTML shell). */
export function unreadableSuccessProblem(status: number | null): ApiProblem {
  return { kind: 'unexpected', status, title: null, traceId: null }
}
