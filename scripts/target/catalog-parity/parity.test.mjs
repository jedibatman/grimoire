import assert from 'node:assert/strict'
import { describe, it } from 'node:test'

import { compareEntry, diffValues, summarize, UNSANCTIONED } from './lib/compare.mjs'
import { expandWorkloadEntries, loadCorpus } from './lib/corpus.mjs'
import { canonicalJson, equalNormalized, normalize } from './lib/normalize.mjs'
import { collectUrlHosts, recordSummary } from './lib/record.mjs'
import {
  buildQuery,
  exceedsSearchBound,
  hasUnusableText,
  hasWildcardCharacter,
  isHyphenatedUuid,
  isNonCanonicalPage,
  isTokenlessSearch,
  queryTokens,
  resolveIdentifier,
  targetPath,
} from './lib/request.mjs'
import { median, percentile, relativeBudget, summarizeLatencies } from './lib/stats.mjs'

const ok = (body) => ({ status: 200, body })
const card = (id, name, extra = {}) => ({ id, name, ...extra })
const index = (data, meta = {}) => ok({ data, meta: { page: 1, total_entries: data.length, ...meta } })

describe('normalize', () => {
  it('orders keys recursively and keeps array order', () => {
    assert.equal(canonicalJson({ b: 1, a: { d: [2, 1], c: null } }), '{"a":{"c":null,"d":[2,1]},"b":1}')
  })

  it('compares numbers by value and strings exactly', () => {
    assert.ok(equalNormalized({ cmc: 3.0 }, JSON.parse('{"cmc":3}')))
    assert.ok(equalNormalized({ zero: -0 }, { zero: 0 }))
    assert.ok(!equalNormalized({ price: '1.50' }, { price: '1.5' }))
    assert.ok(!equalNormalized({ name: 'S\u00e9ance' }, { name: 'Se\u0301ance' }))
  })

  it('does not rewrite values', () => {
    const value = { links: null, list: [], text: ' x ' }
    assert.deepEqual(normalize(value), value)
  })
})

describe('request helpers', () => {
  it('encodes ordered pairs, including brackets and NUL', () => {
    assert.equal(buildQuery([['sets[]', 'LEA'], ['q', 'a b\u0000']]), 'sets%5B%5D=LEA&q=a%20b%00')
  })

  it('builds target paths and resolves derived identifiers', () => {
    assert.equal(targetPath({ kind: 'index', params: [['q', 'x']], targetParams: [['sets', 'A'], ['sets', 'B']] }), '/api/v1/catalog/mtg/cards?sets=A&sets=B')
    const results = { browse: ok({ data: [{ id: 'c1', display_print_id: 'p1' }] }) }
    assert.equal(targetPath({ kind: 'prints', cardId: { from: 'browse', index: 0 } }, results), '/api/v1/catalog/mtg/cards/c1/prints')
    assert.equal(resolveIdentifier({ from: 'browse', index: 0, field: 'display_print_id' }, results), 'p1')
    assert.throws(() => resolveIdentifier({ from: 'browse', index: 4 }, results))
  })

  it('tokenizes like Phoenix query_tokens/1', () => {
    assert.deepEqual(queryTokens('Dragon of THE  Dragon'), ['dragon'])
    assert.deepEqual(queryTokens('lim-dûl'), ['lim', 'dûl'])
    assert.ok(isTokenlessSearch('the'))
    assert.ok(isTokenlessSearch('%'))
    assert.ok(!isTokenlessSearch('*'))
    assert.ok(!isTokenlessSearch('   '))
    assert.ok(!isTokenlessSearch('bolt'))
  })

  it('detects the inputs behind fixes 1, 4, and 6 and the target-only bounds', () => {
    assert.ok(hasWildcardCharacter('50%') && hasWildcardCharacter('a_b') && hasWildcardCharacter('a\\'))
    assert.ok(!hasWildcardCharacter('bolt'))
    assert.ok(isNonCanonicalPage([['page', '2junk']]))
    assert.ok(isNonCanonicalPage([['page', '2147483648']]))
    assert.ok(isNonCanonicalPage([['page', '0']]))
    assert.ok(!isNonCanonicalPage([['page', '2147483647']]))
    assert.ok(!isNonCanonicalPage([]))
    assert.ok(hasUnusableText([['q', 'a\u0000']]) && hasUnusableText([['q', '\ud800']]))
    assert.ok(!hasUnusableText([['q', 'ok']]))
    assert.ok(exceedsSearchBound(` ${'😀'.repeat(201)} `) && !exceedsSearchBound('😀'.repeat(200)))
    assert.ok(isHyphenatedUuid('4457ed35-7c10-48c8-9776-456485fdf070'))
    assert.ok(!isHyphenatedUuid('4457ed357c1048c89776456485fdf070'))
  })
})

describe('diffValues', () => {
  it('reports value, missing-key, and length differences with paths', () => {
    const differences = diffValues({ a: 1, b: [1, 2], c: { d: 'x' } }, { a: 2, b: [1], c: {}, e: true })
    assert.deepEqual(
      differences.map((difference) => [difference.path, difference.kind]),
      [
        ['a', 'value'],
        ['b', 'length'],
        ['c.d', 'missing-in-target'],
        ['e', 'missing-in-phoenix'],
      ],
    )
  })

  it('aligns identified arrays by id and records one order difference', () => {
    const differences = diffValues([card('1', 'A'), card('2', 'B', { x: 1 })], [card('2', 'B', { x: 2 }), card('1', 'A')], 'data')
    assert.equal(differences[0].kind, 'order')
    assert.deepEqual(differences[0].phoenix, ['1', '2'])
    assert.deepEqual(differences[1], { path: 'data[id=2].x', kind: 'value', phoenix: 1, target: 2 })
  })
})

describe('compareEntry classification', () => {
  const search = (q, extra = []) => ({ id: 'e', kind: 'index', params: [['q', q], ...extra] })

  it('passes identical results', () => {
    const outcome = compareEntry(search('bolt'), index([card('1', 'A')]), index([card('1', 'A')]))
    assert.equal(outcome.result, 'identical')
  })

  it('sanctions a same-name reorder as the tie-break fix, including across a page edge', () => {
    const outcome = compareEntry(search('elemental'), index([card('1', 'Elemental'), card('2', 'Elemental')]), index([card('3', 'Elemental'), card('1', 'Elemental')]))
    assert.equal(outcome.result, 'sanctioned')
    assert.equal(outcome.differences[0].sanction, 'fix-2-tie-break')
  })

  it('does not sanction a reorder of different names', () => {
    const outcome = compareEntry(search('bolt'), index([card('1', 'A'), card('2', 'B')]), index([card('2', 'B'), card('1', 'A')]))
    assert.equal(outcome.result, 'unsanctioned')
  })

  it('sanctions wildcard membership and totals, but not field changes on shared cards', () => {
    const phoenix = index([card('1', 'A'), card('2', 'B')], { total_entries: 2 })
    const target = index([card('2', 'B')], { total_entries: 1 })
    assert.equal(compareEntry(search('50%'), phoenix, target).result, 'sanctioned')
    const changed = index([card('2', 'B', { type_line: 'x' })], { total_entries: 1 })
    assert.equal(compareEntry(search('50%'), phoenix, changed).result, 'unsanctioned')
  })

  it('sanctions Phoenix 42P10 on a tokenless query and 22021 on NUL text, by PostgreSQL code', () => {
    const failed = (code, status) => ({ status, error: { exception: 'Postgrex.Error', postgres_code: code } })
    assert.equal(compareEntry(search('the'), failed('42P10', 500), index([])).differences[0].sanction, 'fix-5-tokenless-search')
    assert.equal(compareEntry(search('bolt\u0000'), failed('22021', 400), index([])).differences[0].sanction, 'fix-6-nul-characters')
    assert.equal(compareEntry(search('bolt'), failed('42P10', 500), index([])).differences[0].sanction, UNSANCTIONED)
    // Unusable search text must match nothing on the target; an unusable type is only dropped.
    assert.equal(compareEntry(search('bolt\u0000'), failed('22021', 400), index([card('1', 'A')])).result, 'unsanctioned')
    const typeEntry = { id: 't', kind: 'index', params: [['types[]', 'creature\u0000']] }
    assert.equal(compareEntry(typeEntry, failed('22021', 400), index([card('1', 'A')])).result, 'sanctioned')
  })

  it('sanctions the page-parsing fix only when the target answered page 1', () => {
    const entry = { id: 'p', kind: 'index', params: [['page', '2junk']] }
    assert.equal(compareEntry(entry, index([card('2', 'B')], { page: 2 }), index([card('1', 'A')], { page: 1 })).result, 'sanctioned')
    assert.equal(compareEntry(entry, index([card('2', 'B')], { page: 2 }), index([card('1', 'A')], { page: 3 })).result, 'unsanctioned')
    // Only the page's rows and paging metadata may differ.
    assert.equal(compareEntry(entry, index([], { page: 2, mode: 'browse' }), index([], { page: 1, mode: 'search' })).result, 'unsanctioned')
  })

  it('sanctions the special-print flag only from false to true', () => {
    const entry = { id: 'x', kind: 'print', printId: '4457ed35-7c10-48c8-9776-456485fdf070' }
    assert.equal(compareEntry(entry, ok({ data: { is_special_print: false } }), ok({ data: { is_special_print: true } })).result, 'sanctioned')
    assert.equal(compareEntry(entry, ok({ data: { is_special_print: true } }), ok({ data: { is_special_print: false } })).result, 'unsanctioned')
  })

  it('sanctions purchase_links {} for a stored null, the search bound, and malformed identifiers', () => {
    const print = { id: 'x', kind: 'print', printId: '4457ed35-7c10-48c8-9776-456485fdf070' }
    assert.equal(compareEntry(print, ok({ data: { purchase_links: null } }), ok({ data: { purchase_links: {} } })).result, 'sanctioned')
    assert.equal(compareEntry(print, ok({ data: { purchase_links: null } }), ok({ data: { purchase_links: { a: 'b' } } })).result, 'unsanctioned')
    assert.equal(compareEntry(search('a'.repeat(201)), index([]), { status: 400, body: {} }).differences[0].sanction, 'target-search-text-bound')
    assert.equal(compareEntry(search('a'.repeat(200)), index([]), { status: 400, body: {} }).result, 'unsanctioned')
    const malformed = { id: 'm', kind: 'show', cardId: 'not-a-uuid' }
    assert.equal(compareEntry(malformed, { status: 400, error: { exception: 'Ecto.Query.CastError' } }, { status: 404, body: {} }).result, 'sanctioned')
  })

  it('treats a missing result as unsanctioned', () => {
    assert.equal(compareEntry(search('bolt'), undefined, index([])).result, 'unsanctioned')
  })

  it('summarizes counts and one example per sanction', () => {
    const outcomes = {
      'en-US': [
        compareEntry(search('bolt'), index([card('1', 'A')]), index([card('1', 'A')])),
        compareEntry(search('elemental'), index([card('1', 'E'), card('2', 'E')]), index([card('2', 'E'), card('1', 'E')])),
        compareEntry(search('bolt'), index([card('1', 'A')]), index([card('1', 'B')])),
      ],
    }
    const summary = summarize(outcomes)
    assert.equal(summary.comparisons, 3)
    assert.equal(summary.identical, 1)
    assert.equal(summary.sanctionedOnly, 1)
    assert.equal(summary.unsanctioned, 1)
    assert.equal(summary.bySanction['fix-2-tie-break'].entries, 1)
    assert.equal(summary.unsanctionedDifferences[0].path, 'data[0].name')
  })
})

describe('stats', () => {
  it('uses nearest-rank percentiles', () => {
    const samples = Array.from({ length: 50 }, (_, index) => index + 1)
    assert.equal(percentile(samples, 50), 25)
    assert.equal(percentile(samples, 95), 48)
    assert.equal(percentile(samples, 99), 50)
    assert.equal(percentile([7], 99), 7)
    assert.equal(percentile([], 50), null)
    assert.throws(() => percentile([1], 0))
  })

  it('takes the median of odd and even counts', () => {
    assert.equal(median([3, 1, 2]), 2)
    assert.equal(median([4, 1, 3, 2]), 2.5)
  })

  it('summarizes latencies and computes the relative budget', () => {
    const summary = summarizeLatencies([10, 20, 30, 40])
    assert.deepEqual([summary.p50, summary.p95, summary.mean, summary.count], [20, 40, 25, 4])
    assert.equal(relativeBudget(800, { factor: 1.25, plusMs: 100 }), 1100)
  })
})

describe('record summary', () => {
  it('collects URL hosts by field and separates image hosts', () => {
    const hosts = collectUrlHosts({ image_uri: 'https://cards.scryfall.io/a.jpg', scryfall_uri: 'https://scryfall.com/x', text: 'no' })
    assert.deepEqual([...hosts.get('image_uri')], ['cards.scryfall.io'])
    const summary = recordSummary(
      [{ id: 'b', kind: 'index', params: [] }],
      { b: ok({ data: [{ image_uri: 'https://cards.scryfall.io/a.jpg', scryfall_uri: 'https://scryfall.com/x' }], meta: { total_entries: 9, total_pages: 1, mode: 'browse' } }) },
    )
    assert.deepEqual(summary.imageHosts, ['cards.scryfall.io'])
    assert.equal(summary.totals.b.total_entries, 9)
  })
})

describe('checked-in corpora and workloads', () => {
  it('have unique ids, cover both locales, and name only known entries', () => {
    const full = loadCorpus('full')
    assert.deepEqual(full.locales, ['en-US', 'en-GB'])
    const searches = full.entries.filter((entry) => entry.kind === 'index' && entry.params.some(([key]) => key === 'q'))
    assert.ok(searches.length >= 30)
    for (const kind of ['show', 'prints', 'print']) {
      assert.ok(full.entries.filter((entry) => entry.kind === kind && isHyphenatedUuid(entry.cardId ?? entry.printId) && !entry.id.endsWith('-not-found')).length >= 25)
    }
    assert.equal(expandWorkloadEntries(['show-*'], full.entries).length, 25)
    const canonical = loadCorpus('canonical')
    assert.equal(canonical.entries.filter((entry) => entry.kind === 'index').length, 11)
  })
})
