import type { components } from './generated/schema'

export type CatalogState = components['schemas']['CatalogUnavailableState']

interface ProblemBase {
  /** HTTP status, or `null` when no HTTP response was received. */
  status: number | null
  title: string | null
  traceId: string | null
}

/** App-owned classification of RFC 9457 Problem Details returned by target endpoints. */
export type ApiProblem =
  | (ProblemBase & { kind: 'unavailable'; catalogState: CatalogState })
  | (ProblemBase & { kind: 'not-found' })
  | (ProblemBase & { kind: 'validation'; errors: Readonly<Record<string, readonly string[]>> })
  | (ProblemBase & { kind: 'unauthenticated' })
  | (ProblemBase & { kind: 'unexpected' })
  | (ProblemBase & { kind: 'network'; status: null })

export type ApiOutcome<T> = { ok: true; data: T } | { ok: false; problem: ApiProblem }

const problemTypes = {
  validation: 'urn:grimoire:problem:validation',
  unauthenticated: 'urn:grimoire:problem:unauthenticated',
  unavailable: 'urn:grimoire:problem:catalog-unavailable',
  notFound: 'urn:grimoire:problem:catalog-card-not-found',
} as const

// Keyed by the generated union so a new contract state fails typecheck until it is handled here.
const catalogStates: Readonly<Record<CatalogState, true>> = {
  absent: true,
  incompatible: true,
  not_ready: true,
}

function isCatalogState(value: string | null): value is CatalogState {
  return value !== null && Object.hasOwn(catalogStates, value)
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
export function classifyProblem(status: number, payload: unknown): ApiProblem {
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

  if (
    (type === problemTypes.unavailable || (type === null && status === 503)) &&
    isCatalogState(catalogState)
  ) {
    return { ...base, kind: 'unavailable', catalogState }
  }
  if (type === problemTypes.notFound || (status === 404 && type !== problemTypes.unavailable)) {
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
