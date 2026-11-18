// Differential comparer: diffs a Phoenix reference result against a target result and classifies
// every difference against the sanctioned list in design Decision 4. Anything that is not
// provably one of those differences is `unsanctioned`; nothing is filtered out before this step.
// Pure; unit-tested in parity.test.mjs.
import { equalNormalized, normalizeResult } from './normalize.mjs'
import {
  exceedsSearchBound,
  hasUnusableText,
  hasWildcardCharacter,
  isHyphenatedUuid,
  isNonCanonicalPage,
  isTokenlessSearch,
  paramValue,
} from './request.mjs'

export const UNSANCTIONED = 'unsanctioned'

/** Decision 4: the six fixes and the target-only differences that can change a response. */
export const SANCTIONS = {
  'fix-1-wildcard-escaping': 'Fix 1: %, _, and \\ are escaped in substring matching.',
  'fix-2-tie-break': 'Fix 2: every ordering ends with the concept id, so equal keys are deterministic.',
  'fix-3-special-print-flag': 'Fix 3: is_special_print uses the full special-print rule that grouping uses.',
  'fix-4-page-parsing': 'Fix 4: page accepts only digits from 1 to 2,147,483,647; anything else selects page 1.',
  'fix-5-tokenless-search': 'Fix 5: a non-blank query with no tokens answers normally instead of failing with 42P10.',
  'fix-6-nul-characters': 'Fix 6: NUL or unpaired-surrogate text matches nothing instead of failing with 22021.',
  'target-search-text-bound': 'Target-only: search text over 200 code points after trimming returns 400.',
  'target-malformed-identifier': 'Target-only: only the 36-character hyphenated UUID form is accepted.',
  'target-purchase-links-object': 'Target-only: purchase_links is {} where Phoenix passes a stored JSON null through.',
}

const PAGING_META = new Set(['meta.total_entries', 'meta.total_pages', 'meta.has_more', 'meta.next_page'])

function isIdentifiedObjectArray(value) {
  return (
    Array.isArray(value) &&
    value.length > 0 &&
    value.every((item) => item !== null && typeof item === 'object' && !Array.isArray(item) && typeof item.id === 'string')
  )
}

function join(path, key) {
  return path === '' ? key : `${path}.${key}`
}

/**
 * Structural differences between two normalized values. Arrays of objects with string `id`s whose
 * id sequences differ produce one `order` difference (with both id and name sequences), then the
 * elements present on both sides are diffed by id.
 */
export function diffValues(phoenix, target, path = '', out = []) {
  if (equalNormalized(phoenix, target)) {
    return out
  }
  if (Array.isArray(phoenix) && Array.isArray(target)) {
    const bothIdentified =
      (isIdentifiedObjectArray(phoenix) || phoenix.length === 0) &&
      (isIdentifiedObjectArray(target) || target.length === 0) &&
      phoenix.length + target.length > 0
    const phoenixIds = bothIdentified ? phoenix.map((item) => item.id) : []
    const targetIds = bothIdentified ? target.map((item) => item.id) : []
    if (bothIdentified && phoenixIds.join('\n') !== targetIds.join('\n')) {
      out.push({
        path,
        kind: 'order',
        phoenix: phoenixIds,
        target: targetIds,
        phoenixNames: phoenix.map((item) => item.name ?? null),
        targetNames: target.map((item) => item.name ?? null),
      })
      const targetById = new Map(target.map((item) => [item.id, item]))
      for (const item of phoenix) {
        if (targetById.has(item.id)) {
          diffValues(item, targetById.get(item.id), `${path}[id=${item.id}]`, out)
        }
      }
      return out
    }
    if (phoenix.length !== target.length) {
      out.push({ path, kind: 'length', phoenix: phoenix.length, target: target.length })
    }
    const shared = Math.min(phoenix.length, target.length)
    for (let index = 0; index < shared; index += 1) {
      diffValues(phoenix[index], target[index], `${path}[${index}]`, out)
    }
    return out
  }
  const phoenixIsObject = phoenix !== null && typeof phoenix === 'object' && !Array.isArray(phoenix)
  const targetIsObject = target !== null && typeof target === 'object' && !Array.isArray(target)
  if (phoenixIsObject && targetIsObject) {
    const keys = [...new Set([...Object.keys(phoenix), ...Object.keys(target)])].sort()
    for (const key of keys) {
      if (!(key in phoenix)) {
        out.push({ path: join(path, key), kind: 'missing-in-phoenix', phoenix: undefined, target: target[key] })
      } else if (!(key in target)) {
        out.push({ path: join(path, key), kind: 'missing-in-target', phoenix: phoenix[key], target: undefined })
      } else {
        diffValues(phoenix[key], target[key], join(path, key), out)
      }
    }
    return out
  }
  out.push({ path, kind: 'value', phoenix, target })
  return out
}

function lastSegment(path) {
  const match = /([A-Za-z0-9_?]+)$/u.exec(path)
  return match ? match[1] : ''
}

/** Paths a different page can change: the page's rows and the paging metadata. */
function isPageContentPath(path) {
  return path === 'data' || path.startsWith('data[') || ['meta.page', 'meta.has_more', 'meta.next_page'].includes(path)
}

/**
 * Fix 6 makes unusable search text or a color match nothing; an unusable set, rarity, or type is
 * only dropped, so the result may still be non-empty.
 */
function matchesNothingRequired(pairs) {
  return (pairs ?? []).some(
    ([key, value]) =>
      ['q', 'colors', 'colors[]'].includes(key) &&
      typeof value === 'string' &&
      (value.includes('\u0000') || !value.isWellFormed()),
  )
}

function identifierOf(entry) {
  return entry.kind === 'print' ? entry.printId : entry.cardId
}

/** Why a status (or raised error) differs, or `unsanctioned`. */
export function classifyStatusDifference(entry, phoenix, target) {
  const query = entry.kind === 'index' ? paramValue(entry.params, 'q') : undefined
  // Classified by the raised PostgreSQL code: Phoenix answers 42P10 with 500, but phoenix_ecto
  // maps 22021 (character_not_in_repertoire) to 400.
  const code = phoenix.error?.postgres_code
  if (entry.kind === 'index' && code === '42P10' && target.status === 200 && isTokenlessSearch(query)) {
    return 'fix-5-tokenless-search'
  }
  if (
    entry.kind === 'index' &&
    code === '22021' &&
    target.status === 200 &&
    hasUnusableText(entry.params) &&
    (!matchesNothingRequired(entry.params) || target.body?.meta?.total_entries === 0)
  ) {
    return 'fix-6-nul-characters'
  }
  if (entry.kind === 'index' && phoenix.status === 200 && target.status === 400 && exceedsSearchBound(query)) {
    return 'target-search-text-bound'
  }
  const identifier = identifierOf(entry)
  if (entry.kind !== 'index' && typeof identifier === 'string' && !isHyphenatedUuid(identifier) && [400, 404].includes(target.status)) {
    return 'target-malformed-identifier'
  }
  return UNSANCTIONED
}

/** Why one body difference exists, or `unsanctioned`. */
export function classifyBodyDifference(entry, difference, target) {
  const query = entry.kind === 'index' ? paramValue(entry.params, 'q') : undefined
  if (
    entry.kind === 'index' &&
    isNonCanonicalPage(entry.params) &&
    target.body?.meta?.page === 1 &&
    isPageContentPath(difference.path)
  ) {
    return 'fix-4-page-parsing'
  }
  if (
    entry.kind === 'index' &&
    hasWildcardCharacter(query) &&
    ((difference.kind === 'order' && difference.path === 'data') || PAGING_META.has(difference.path))
  ) {
    return 'fix-1-wildcard-escaping'
  }
  if (
    entry.kind === 'index' &&
    difference.kind === 'order' &&
    difference.path === 'data' &&
    difference.phoenixNames.length === difference.targetNames.length &&
    difference.phoenixNames.every((name, index) => name !== null && name === difference.targetNames[index])
  ) {
    return 'fix-2-tie-break'
  }
  if (
    entry.kind !== 'index' &&
    lastSegment(difference.path) === 'is_special_print' &&
    difference.phoenix === false &&
    difference.target === true
  ) {
    return 'fix-3-special-print-flag'
  }
  if (
    /(^|\.)purchase_links$/u.test(difference.path) &&
    difference.phoenix === null &&
    difference.target !== null &&
    typeof difference.target === 'object' &&
    Object.keys(difference.target).length === 0
  ) {
    return 'target-purchase-links-object'
  }
  return UNSANCTIONED
}

/** Compares one corpus entry's two recorded results. */
export function compareEntry(entry, phoenixResult, targetResult) {
  const phoenix = normalizeResult(phoenixResult)
  const target = normalizeResult(targetResult)
  const outcome = { id: entry.id, kind: entry.kind, status: { phoenix: phoenix.status, target: target.status }, differences: [] }
  if (phoenix.missing || target.missing) {
    outcome.differences.push({ path: '(result)', kind: 'missing', phoenix: !phoenix.missing, target: !target.missing, sanction: UNSANCTIONED })
  } else if (phoenix.status !== target.status || phoenix.error !== undefined || target.error !== undefined) {
    outcome.differences.push({
      path: '(status)',
      kind: 'status',
      phoenix: phoenix.error ? { status: phoenix.status, error: phoenix.error } : phoenix.status,
      target: target.error ? { status: target.status, error: target.error } : target.status,
      sanction: classifyStatusDifference(entry, phoenix, target),
    })
  } else {
    for (const difference of diffValues(phoenix.body, target.body)) {
      outcome.differences.push({ ...difference, sanction: classifyBodyDifference(entry, difference, target) })
    }
  }
  outcome.result =
    outcome.differences.length === 0
      ? 'identical'
      : outcome.differences.every((difference) => difference.sanction !== UNSANCTIONED)
        ? 'sanctioned'
        : 'unsanctioned'
  return outcome
}

function preview(value) {
  if (value === undefined) {
    return '(absent)'
  }
  const text = JSON.stringify(value)
  return text.length > 240 ? `${text.slice(0, 237)}...` : text
}

/** Totals, per-sanction counts with one example each, and every unsanctioned difference. */
export function summarize(outcomesByLocale) {
  const summary = {
    comparisons: 0,
    identical: 0,
    sanctionedOnly: 0,
    unsanctioned: 0,
    bySanction: {},
    unsanctionedDifferences: [],
  }
  for (const [locale, outcomes] of Object.entries(outcomesByLocale)) {
    for (const outcome of outcomes) {
      summary.comparisons += 1
      if (outcome.result === 'identical') {
        summary.identical += 1
      } else if (outcome.result === 'sanctioned') {
        summary.sanctionedOnly += 1
      } else {
        summary.unsanctioned += 1
      }
      const seenInEntry = new Set()
      for (const difference of outcome.differences) {
        if (difference.sanction === UNSANCTIONED) {
          summary.unsanctionedDifferences.push({
            locale,
            entry: outcome.id,
            path: difference.path,
            kind: difference.kind,
            phoenix: preview(difference.phoenix),
            target: preview(difference.target),
          })
          continue
        }
        const bucket = (summary.bySanction[difference.sanction] ??= {
          description: SANCTIONS[difference.sanction],
          differences: 0,
          entries: 0,
          example: null,
        })
        bucket.differences += 1
        if (!seenInEntry.has(difference.sanction)) {
          bucket.entries += 1
          seenInEntry.add(difference.sanction)
        }
        bucket.example ??= {
          locale,
          entry: outcome.id,
          path: difference.path,
          kind: difference.kind,
          phoenix: preview(difference.phoenix),
          target: preview(difference.target),
        }
      }
    }
  }
  return summary
}
