// Corpus entries and the requests they stand for. Pure; unit-tested in parity.test.mjs.
//
// An entry is one of:
//   { id, kind: 'index', params: [[key, value], ...], targetParams?: [[key, value], ...] }
//   { id, kind: 'show' | 'prints', cardId }   or   { id, kind: 'print', printId }
// `cardId` and `printId` may instead be `{ from: <entry id>, index, field }`, resolved from an
// earlier index result (the canonical corpus uses this, because it runs against an unknown
// database). `targetParams` lets a target-only binding form (plain repeated keys) be sent to the
// target while Phoenix receives its own equivalent form.

export const PUBLIC_PREFIX = '/api/v1/catalog/mtg'

// Phoenix `@search_stop_words` in src/lib/grimoire/catalog.ex.
export const STOP_WORDS = new Set(['a', 'an', 'and', 'for', 'from', 'in', 'of', 'on', 'or', 'the', 'to', 'with'])

export const MAX_PAGE = 2_147_483_647

/** `application/x-www-form-urlencoded` query string for ordered key/value pairs. */
export function buildQuery(pairs) {
  return pairs.map(([key, value]) => `${encodeURIComponent(key)}=${encodeURIComponent(value)}`).join('&')
}

/** The last value of `key` in `pairs`, as Plug and the target both read a scalar key. */
export function paramValue(pairs, key) {
  let found
  for (const [name, value] of pairs ?? []) {
    if (name === key) {
      found = value
    }
  }
  return found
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

/** Path and query the target is asked for. */
export function targetPath(entry, results = {}) {
  switch (entry.kind) {
    case 'index': {
      const query = buildQuery(entry.targetParams ?? entry.params ?? [])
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

/** Phoenix `normalize_search/1` then `query_tokens/1`, near enough to classify a query. */
export function queryTokens(query) {
  if (typeof query !== 'string') {
    return []
  }
  const normalized = query.trim().toLowerCase()
  if (normalized === '' || normalized === '*') {
    return []
  }
  const tokens = normalized.match(/[\p{L}\p{N}]+/gu) ?? []
  return [...new Set(tokens.filter((token) => token !== '' && !STOP_WORDS.has(token)))]
}

/** A non-blank, non-`*` query with no token after stop-word removal (Decision 4 fix 5). */
export function isTokenlessSearch(query) {
  if (typeof query !== 'string') {
    return false
  }
  const normalized = query.trim()
  return normalized !== '' && normalized !== '*' && queryTokens(normalized).length === 0
}

/** `%`, `_`, or `\` in search text, which Phoenix leaves unescaped (Decision 4 fix 1). */
export function hasWildcardCharacter(query) {
  return typeof query === 'string' && /[%_\\]/u.test(query)
}

/** U+0000 or an unpaired surrogate anywhere in the parameters (Decision 4 fix 6). */
export function hasUnusableText(pairs) {
  return (pairs ?? []).some(([, value]) => typeof value === 'string' && (value.includes('\u0000') || !value.isWellFormed()))
}

/** True when the target would read `page` differently from Phoenix's prefix parse (fix 4). */
export function isNonCanonicalPage(pairs) {
  const page = paramValue(pairs, 'page')
  if (page === undefined) {
    return false
  }
  const trimmed = page.trim()
  if (!/^[0-9]+$/u.test(trimmed)) {
    return true
  }
  const value = Number(trimmed)
  return value < 1 || value > MAX_PAGE
}

/** Search text longer than the target's 200-code-point bound, after trimming. */
export function exceedsSearchBound(query) {
  return typeof query === 'string' && [...query.trim()].length > 200
}

/** Only the 36-character hyphenated UUID form is a well-formed target identifier. */
export function isHyphenatedUuid(value) {
  return typeof value === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/iu.test(value)
}
