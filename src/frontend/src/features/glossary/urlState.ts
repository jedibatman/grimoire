import type { LocationQuery, LocationQueryRaw } from 'vue-router'

import {
  isGlossaryEngineStatus,
  isGlossaryKind,
  maxGlossarySearchCodePoints,
  type GlossaryEngineStatus,
  type GlossaryKind,
} from '@/api'

/**
 * The glossary list's state, owned by the URL query: `q`, `kind`, and `status`. `''` means no
 * filter. An unknown `kind` or `status` reads as none, so it never reaches the server.
 */
export interface GlossaryListState {
  q: string
  kind: GlossaryKind | ''
  status: GlossaryEngineStatus | ''
}

export const emptyGlossaryListState: Readonly<GlossaryListState> = { q: '', kind: '', status: '' }

function first(value: LocationQuery[string] | undefined): string {
  const values = value === undefined || value === null ? [] : Array.isArray(value) ? value : [value]
  return values.find((item): item is string => typeof item === 'string') ?? ''
}

/** Reads the state from a URL query. Unknown keys are ignored. */
export function parseGlossaryQuery(query: LocationQuery): GlossaryListState {
  const kind = first(query['kind'])
  const status = first(query['status'])
  return {
    q: first(query['q']).trim(),
    kind: isGlossaryKind(kind) ? kind : '',
    status: isGlossaryEngineStatus(status) ? status : '',
  }
}

/** The canonical query: blank values omitted. */
export function toGlossaryQuery(state: GlossaryListState): LocationQueryRaw {
  const query: LocationQueryRaw = {}
  if (state.q.trim() !== '') {
    query['q'] = state.q.trim()
  }
  if (state.kind !== '') {
    query['kind'] = state.kind
  }
  if (state.status !== '') {
    query['status'] = state.status
  }
  return query
}

function pairs(query: LocationQuery | LocationQueryRaw): string[] {
  return Object.entries(query)
    .flatMap(([key, value]) => (Array.isArray(value) ? value : [value]).map((item) => `${key}=${String(item)}`))
    .sort()
}

/** True when the query already is the canonical form of the state it parses to. */
export function isCanonicalGlossaryQuery(query: LocationQuery): boolean {
  const canonical = pairs(toGlossaryQuery(parseGlossaryQuery(query)))
  const current = pairs(query)
  return canonical.length === current.length && canonical.every((pair, index) => pair === current[index])
}

/** True when the search text is longer than the server accepts; such a search sends no request. */
export function glossarySearchTooLong(q: string): boolean {
  return [...q.trim()].length > maxGlossarySearchCodePoints
}

/** True when any search text or filter is set. */
export function isFiltered(state: GlossaryListState): boolean {
  return state.q !== '' || state.kind !== '' || state.status !== ''
}
