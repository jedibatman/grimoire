import type { LocationQuery, LocationQueryRaw, RouteLocationRaw } from 'vue-router'

import type { CatalogRulesSupportCardStatus } from '@/api'

import { parsePage } from '../urlState'

/**
 * A format page's card-list state, owned by the URL query. `status` and `blocker` keep the value
 * the address holds, so one the server refuses reaches it and comes back as the invalid-filter
 * state; `''` means the default (not supported, no blocker).
 */
export interface RulesSupportListState {
  status: string
  blocker: string
  page: number
}

export const defaultStatus: CatalogRulesSupportCardStatus = 'not_supported'

/** The status links, in the order the format page lists them. */
export const cardStatuses: readonly CatalogRulesSupportCardStatus[] = ['not_supported', 'covered', 'verified', 'stale', 'not_assessed']

export const statusLabels: Readonly<Record<CatalogRulesSupportCardStatus, string>> = {
  not_supported: 'Not supported',
  covered: 'Covered',
  verified: 'Verified',
  stale: 'Stale',
  not_assessed: 'Not assessed',
}

function first(value: LocationQuery[string] | undefined): string {
  const values = value === undefined || value === null ? [] : Array.isArray(value) ? value : [value]
  return values.find((item): item is string => typeof item === 'string') ?? ''
}

/** Reads the state from a URL query; `not_supported` reads as the default. Unknown keys are ignored. */
export function parseRulesSupportQuery(query: LocationQuery): RulesSupportListState {
  const status = first(query['status'])
  return {
    status: status === defaultStatus ? '' : status,
    blocker: first(query['blocker']),
    page: parsePage(first(query['page']) || null),
  }
}

/** The canonical query: `status` omitted for not supported, `blocker` when none, and `page` for page 1. */
export function toRulesSupportQuery(state: RulesSupportListState): LocationQueryRaw {
  const query: LocationQueryRaw = {}
  if (state.status !== '' && state.status !== defaultStatus) {
    query['status'] = state.status
  }
  if (state.blocker !== '') {
    query['blocker'] = state.blocker
  }
  if (state.page !== 1) {
    query['page'] = String(state.page)
  }
  return query
}

function pairs(query: LocationQuery | LocationQueryRaw): string[] {
  return Object.entries(query)
    .flatMap(([key, value]) => (Array.isArray(value) ? value : [value]).map((item) => `${key}=${String(item)}`))
    .sort()
}

/** True when the query already is the canonical form of the state it parses to. */
export function isCanonicalRulesSupportQuery(query: LocationQuery): boolean {
  const canonical = pairs(toRulesSupportQuery(parseRulesSupportQuery(query)))
  const current = pairs(query)
  return canonical.length === current.length && canonical.every((pair, index) => pair === current[index])
}

/** The status a state shows: its own, or not supported. */
export function effectiveStatus(state: RulesSupportListState): string {
  return state.status === '' ? defaultStatus : state.status
}

export function formatRoute(format: string, state: RulesSupportListState): RouteLocationRaw {
  return { name: 'rules-support-format', params: { format }, query: toRulesSupportQuery(state) }
}

/**
 * A status link: any status but not supported drops the blocker, since the blocker filters only
 * not-supported cards, and every status link starts on page 1.
 */
export function statusRoute(format: string, state: RulesSupportListState, status: CatalogRulesSupportCardStatus): RouteLocationRaw {
  return formatRoute(format, { status, blocker: status === defaultStatus ? state.blocker : '', page: 1 })
}

/** A blocker filter, on the not-supported cards and page 1. */
export function blockerRoute(format: string, blocker: string): RouteLocationRaw {
  return formatRoute(format, { status: '', blocker, page: 1 })
}

/** The state without its blocker, on page 1. */
export function withoutBlockerRoute(format: string, state: RulesSupportListState): RouteLocationRaw {
  return formatRoute(format, { ...state, blocker: '', page: 1 })
}

export function pageRoute(format: string, state: RulesSupportListState, page: number): RouteLocationRaw {
  return formatRoute(format, { ...state, page })
}
