// Corpus entries and the catalog requests they stand for. Pure; unit-tested in request.test.mjs.
//
// An entry is one of:
//   { id, kind: 'index', params: [[key, value], ...], appParams?: [[key, value], ...] }
//   { id, kind: 'show' | 'prints', cardId }   or   { id, kind: 'print', printId }
// `cardId` and `printId` may instead be `{ from: <entry id>, index, field }`, resolved from an
// earlier index result. `appParams`, when present, replaces `params` as the query sent.

export const PUBLIC_PREFIX = '/api/v1/catalog/mtg'

/** `application/x-www-form-urlencoded` query string for ordered key/value pairs. */
export function buildQuery(pairs) {
  return pairs.map(([key, value]) => `${encodeURIComponent(key)}=${encodeURIComponent(value)}`).join('&')
}

/** Resolves a `{ from, index, field }` reference against earlier results; strings pass through. */
export function resolveIdentifier(reference, results) {
  if (typeof reference === 'string') {
    return reference
  }
  const source = results[reference.from]
  const value = source?.body?.data?.[reference.index]?.[reference.field ?? 'id']
  if (typeof value !== 'string' || value === '') {
    throw new Error(`Cannot resolve ${JSON.stringify(reference)}: no such value in ${reference.from}.`)
  }
  return value
}

/** Path and query the application is asked for. */
export function appPath(entry, results = {}) {
  switch (entry.kind) {
    case 'index': {
      const query = buildQuery(entry.appParams ?? entry.params ?? [])
      return `${PUBLIC_PREFIX}/cards${query === '' ? '' : `?${query}`}`
    }
    case 'show':
      return `${PUBLIC_PREFIX}/cards/${encodeURIComponent(resolveIdentifier(entry.cardId, results))}`
    case 'prints':
      return `${PUBLIC_PREFIX}/cards/${encodeURIComponent(resolveIdentifier(entry.cardId, results))}/prints`
    case 'print':
      return `${PUBLIC_PREFIX}/prints/${encodeURIComponent(resolveIdentifier(entry.printId, results))}`
    default:
      throw new Error(`Unknown corpus entry kind ${String(entry.kind)} in ${String(entry.id)}.`)
  }
}
