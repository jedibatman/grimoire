import assert from 'node:assert/strict'
import { describe, it } from 'node:test'

import {
  applicableSanctions,
  castQuantity,
  compareRun,
  compareStep,
  exceedsQuantityBound,
  isMalformedPrintReference,
  isNonJsonMediaType,
  normalizeBody,
  normalizeLocation,
  normalizeState,
  Ordinals,
  overlongFields,
  requestContentType,
  UNSANCTIONED,
  unstorableFields,
} from './lib/compare.mjs'
import { buildRequest, corpusDigest, loadCorpus, resolvePath, resolveSql, responseId, validateCorpus } from './lib/corpus.mjs'
import { judge, limitProblems, requestCount, requestSource, TWO_CPUS, TWO_GIB } from './lib/perf.mjs'

const PRINT = '0000419b-0bba-4488-8f7a-6194544ce91e'
const prints = { nff: { id: PRINT } }
const A = '11111111-1111-4111-8111-111111111111'
const B = '22222222-2222-4222-8222-222222222222'

function group(fields, ids) {
  const sorted = [...ids].sort()
  return {
    game: 'pokemon',
    name: 'Pikachu',
    set_code: null,
    collector_number: null,
    catalog_print_id: null,
    finish: 'nonfoil',
    condition: 'near_mint',
    notes: null,
    quantity: 1,
    copies: ids.length,
    min_id: sorted[0],
    ids: sorted,
    ...fields,
  }
}

function context() {
  return { phoenix: new Ordinals(), target: new Ordinals(), carried: null }
}

describe('corpus', () => {
  it('loads the committed corpus and finds no structural problem', () => {
    const corpus = loadCorpus()
    assert.ok(corpus.scenarios.length > 20)
    assert.deepEqual(validateCorpus(corpus), [])
  })

  it('digests only what changes a request', () => {
    const corpus = { name: 'x', prints: {}, scenarios: [{ id: 's', covers: ['a'], steps: [{ id: 'g', method: 'GET', path: '/api/v1/cards' }] }] }
    const relabelled = { ...corpus, scenarios: [{ ...corpus.scenarios[0], covers: ['b'], steps: [{ ...corpus.scenarios[0].steps[0], sanction: 'media-type' }] }] }
    assert.equal(corpusDigest(relabelled), corpusDigest(corpus))
    const changed = { ...corpus, scenarios: [{ ...corpus.scenarios[0], steps: [{ id: 'g', method: 'GET', path: '/api/v1/cards?sort=name' }] }] }
    assert.notEqual(corpusDigest(changed), corpusDigest(corpus))
    const withBody = (note) => ({ ...corpus, scenarios: [{ ...corpus.scenarios[0], steps: [{ id: 'c', method: 'POST', path: '/api/v1/cards', body: { card: { note } } }] }] })
    assert.notEqual(corpusDigest(withBody('one')), corpusDigest(withBody('two')))
  })

  it('rejects unknown prints, refs to later steps, and SQL without the owner', () => {
    const problems = validateCorpus({
      prints,
      scenarios: [
        {
          id: 's',
          steps: [
            { id: 'one', method: 'GET', path: '/api/v1/cards/{ref:two}' },
            { id: 'two', method: 'POST', path: '/api/v1/cards', body: { card: { catalog_print_id: '{print:missing}' } } },
            { id: 'three', action: 'sql', sql: 'SELECT 1' },
          ],
        },
      ],
    })
    assert.equal(problems.length, 3)
  })

  it('builds the same bytes and headers the reference sends', () => {
    const step = { id: 'c', method: 'POST', path: '/api/v1/cards', body: { card: { catalog_print_id: '{print:nff:upper}', quantity: 1 } } }
    const request = buildRequest(step, { prints, refs: {} })
    assert.equal(request.body, JSON.stringify({ card: { catalog_print_id: PRINT.toUpperCase(), quantity: 1 } }))
    assert.deepEqual(request.headers, { 'content-type': 'application/json', 'accept-language': 'en-US' })
    const bare = buildRequest({ id: 'g', method: 'GET', path: '/api/v1/cards', acceptLanguage: null }, { prints, refs: {} })
    assert.deepEqual(bare.headers, {})
    assert.equal(bare.body, null)
    const headerless = buildRequest({ id: 'n', method: 'POST', path: '/api/v1/cards', body: {}, contentType: null }, { prints, refs: {} })
    assert.deepEqual(headerless.headers, { 'accept-language': 'en-US' })
  })

  it('resolves refs, refuses a missing one, and quotes the owner in SQL', () => {
    assert.equal(resolvePath('/api/v1/cards/{ref:c1:upper}', { c1: 'abc' }), '/api/v1/cards/ABC')
    assert.throws(() => resolvePath('/api/v1/cards/{ref:c2}', {}), /returned no id/u)
    assert.equal(resolveSql("WHERE user_id = :'owner' AND p = '{print:nff}'", A, prints), `WHERE user_id = '${A}' AND p = '${PRINT}'`)
    assert.throws(() => resolveSql(":'owner'", "x'; DROP TABLE cards; --", prints), /not a hyphenated UUID/u)
    assert.equal(responseId({ data: { id: A } }), A)
    assert.equal(responseId({ data: [{ id: A }] }), null)
  })
})

describe('request facts', () => {
  it('recognizes malformed print references, including non-strings and the 16-byte form', () => {
    assert.equal(isMalformedPrintReference({ catalog_print_id: 'not-a-uuid' }), true)
    assert.equal(isMalformedPrintReference({ catalog_print_id: 'abcdefghijklmnop' }), true)
    assert.equal(isMalformedPrintReference({ catalog_print_id: 5 }), true)
    assert.equal(isMalformedPrintReference({ catalog_print_id: ` ${PRINT.toUpperCase()} ` }), false)
    assert.equal(isMalformedPrintReference({ catalog_print_id: '   ' }), false)
    assert.equal(isMalformedPrintReference({ catalog_print_id: null }), false)
    assert.equal(isMalformedPrintReference({}), false)
  })

  it('measures text in code points after trimming', () => {
    assert.deepEqual(overlongFields({ name: 'n'.repeat(256) }), ['name'])
    assert.deepEqual(overlongFields({ notes: ` ${'n'.repeat(255)} ` }), [])
    assert.deepEqual(overlongFields({ notes: '\u{1F600}'.repeat(200) }), [])
  })

  it('casts quantities as Ecto does before the bound', () => {
    assert.equal(castQuantity('+3'), 3)
    assert.equal(castQuantity(' 3'), null)
    assert.equal(castQuantity(3.5), null)
    assert.equal(exceedsQuantityBound({ quantity: '5001' }), true)
    assert.equal(exceedsQuantityBound({ quantity: 5000 }), false)
  })

  it('treats only JSON media types as JSON', () => {
    assert.equal(isNonJsonMediaType('application/json; charset=utf-8'), false)
    assert.equal(isNonJsonMediaType('application/problem+json'), false)
    assert.equal(isNonJsonMediaType('text/plain'), true)
    assert.equal(isNonJsonMediaType(null), false)
    assert.equal(requestContentType({ body: {} }), 'application/json')
    assert.equal(requestContentType({ body: {}, contentType: null }), null)
  })

  it('finds NUL and unpaired surrogates in card strings', () => {
    assert.deepEqual(unstorableFields({ name: 'a\u0000b', notes: 'bad \ud800', set_code: 'ok' }), ['name', 'notes'])
  })

  it('reads raw JSON bodies for the unstorable-text row', () => {
    const step = { method: 'POST', path: '/api/v1/cards', rawBody: '{"card":{"name":"Nul \\u0000"}}' }
    const rows = applicableSanctions(step, prints, { status: 422, body: { errors: { name: ['is invalid'] } } })
    assert.deepEqual(rows, [{ row: 'unstorable-text', targetOk: true }])
  })
})

describe('normalization', () => {
  it('maps item ids and Location to first-seen ordinals', () => {
    const ordinals = new Ordinals()
    assert.equal(normalizeLocation(`/api/v1/cards/${A}`, ordinals), '/api/v1/cards/#1')
    assert.deepEqual(normalizeBody({ data: { id: A, name: 'x' } }, ordinals, []), { data: { id: '#1', name: 'x' } })
    assert.deepEqual(normalizeBody({ data: { id: B } }, ordinals, []), { data: { id: '#2' } })
  })

  it('checks a list representative against the same side state', () => {
    const groups = [group({}, [B, A])]
    const representative = normalizeBody({ data: [{ ...group({}, [A]), id: A }] }, new Ordinals(), groups)
    assert.equal(representative.data[0].id, '#rep')
    const other = normalizeBody({ data: [{ ...group({}, [A]), id: B }] }, new Ordinals(), groups)
    assert.equal(other.data[0].id, '#not-rep:#1')
  })

  it('compares state as a multiset of row shapes without ids', () => {
    assert.deepEqual(normalizeState([group({}, [A])]), normalizeState([group({}, [B])]))
    assert.notDeepEqual(normalizeState([group({}, [A])]), normalizeState([group({}, [A, B])]))
  })
})

describe('comparison', () => {
  const create = { id: 'c', method: 'POST', path: '/api/v1/cards', body: { card: { game: 'pokemon', name: 'Pikachu', quantity: 1, finish: 'nonfoil' } } }

  function record(id, status, extra = {}) {
    return { status, location: `/api/v1/cards/${id}`, body: { data: { id, name: 'Pikachu' } }, state: { a: [group({}, [id])], b: [] }, ...extra }
  }

  it('calls equal outcomes with different random ids identical', () => {
    const outcome = compareStep(create, record(A, 201), record(B, 201), { prints, context: context() })
    assert.equal(outcome.result, 'identical')
  })

  it('flags a status, body, or state difference with no row as unsanctioned', () => {
    const outcome = compareStep(create, record(A, 201), { ...record(B, 201), body: { data: { id: B, name: 'Raichu' } } }, { prints, context: context() })
    assert.equal(outcome.result, UNSANCTIONED)
    const state = compareStep(create, record(A, 201), { ...record(B, 201), state: { a: [], b: [] } }, { prints, context: context() })
    assert.equal(state.result, UNSANCTIONED)
    assert.ok(state.differences.some((difference) => difference.kind === 'state'))
  })

  it('sanctions a row only when the request qualifies and the target outcome is the row outcome', () => {
    const step = { ...create, body: { card: { ...create.body.card, quantity: 5001 } }, sanction: 'quantity-bound' }
    const phoenix = record(A, 201)
    const good = { status: 422, location: null, body: { errors: { quantity: ['must be less than or equal to 5000'] } }, state: { a: [], b: [] } }
    assert.equal(compareStep(step, phoenix, good, { prints, context: context() }).sanction, 'quantity-bound')
    const wrong = { ...good, body: { errors: { quantity: ['is invalid'] } } }
    assert.equal(compareStep(step, phoenix, wrong, { prints, context: context() }).result, UNSANCTIONED)
    const unlabelledButSmall = { ...create, sanction: 'quantity-bound' }
    assert.equal(compareStep(unlabelledButSmall, phoenix, good, { prints, context: context() }).result, UNSANCTIONED)
  })

  it('sanctions a body sent without a Content-Type only when the target reads it as JSON', () => {
    const step = { ...create, contentType: null, sanction: 'missing-content-type' }
    const phoenix = { status: 400, location: null, body: { errors: { detail: 'Bad Request' } }, state: { a: [], b: [] } }
    const read = { ...record(A, 201), body: { data: { id: A, game: 'pokemon', name: 'Pikachu', quantity: 1, finish: 'nonfoil' } } }
    assert.equal(compareStep(step, phoenix, read, { prints, context: context() }).sanction, 'missing-content-type')
    const refused = { status: 415, location: null, body: { errors: { detail: 'Unsupported Media Type' } }, state: { a: [], b: [] } }
    assert.equal(compareStep(step, phoenix, refused, { prints, context: context() }).result, UNSANCTIONED)
    const ignored = compareStep(step, phoenix, phoenix, { prints, context: context() })
    assert.equal(ignored.result, UNSANCTIONED)
    const misread = { ...record(A, 201), body: { data: { id: A, name: 'Raichu' } } }
    assert.equal(compareStep(step, phoenix, misread, { prints, context: context() }).result, UNSANCTIONED)
    const withHeader = { ...create, sanction: 'missing-content-type' }
    assert.equal(compareStep(withHeader, phoenix, record(A, 201), { prints, context: context() }).result, UNSANCTIONED)
  })

  it('sanctions only declared rows and never a harness failure', () => {
    const big = { ...create, body: { card: { ...create.body.card, quantity: 9999 } } }
    const good = { status: 422, location: null, body: { errors: { quantity: ['must be less than or equal to 5000'] } }, state: { a: [], b: [] } }
    assert.equal(compareStep(big, record(A, 201), good, { prints, context: context() }).result, UNSANCTIONED)
    const declared = { ...big, sanction: 'quantity-bound' }
    const broken = { status: null, harness_error: 'crashed', location: null, body: null, state: { a: [], b: [] } }
    assert.equal(compareStep(declared, broken, good, { prints, context: context() }).result, UNSANCTIONED)
  })

  it('needs every qualifying row proven and a refusal to leave the target state alone', () => {
    const both = { ...create, body: { card: { ...create.body.card, name: 'x'.repeat(256), quantity: 5001 } }, sanction: 'quantity-bound' }
    const errors = { quantity: ['must be less than or equal to 5000'], name: ['should be at most 255 character(s)'] }
    const full = { status: 422, location: null, body: { errors }, state: { a: [], b: [] } }
    assert.equal(compareStep(both, record(A, 201), full, { prints, context: context() }).sanction, 'quantity-bound')
    const partial = { ...full, body: { errors: { quantity: errors.quantity } } }
    assert.equal(compareStep(both, record(A, 201), partial, { prints, context: context() }).result, UNSANCTIONED)
    const ctx = { ...context(), previousTargetState: { a: [], b: [group({}, [B])] } }
    assert.equal(compareStep(both, record(A, 201), full, { prints, context: ctx }).result, UNSANCTIONED)
  })

  it('reads a body without a Content-Type as JSON only when every sent field comes back', () => {
    const step = { ...create, body: { card: { game: 'pokemon', name: 'Pikachu', quantity: 2, finish: 'nonfoil' } }, contentType: null, sanction: 'missing-content-type' }
    const phoenix = { status: 400, location: null, body: { errors: { detail: 'Bad Request' } }, state: { a: [], b: [] } }
    const good = { ...record(A, 201), body: { data: { id: A, game: 'pokemon', name: 'Pikachu', quantity: 2, finish: 'nonfoil' } } }
    assert.equal(compareStep(step, phoenix, good, { prints, context: context() }).sanction, 'missing-content-type')
    const wrongQuantity = { ...good, body: { data: { ...good.body.data, quantity: 4 } } }
    assert.equal(compareStep(step, phoenix, wrongQuantity, { prints, context: context() }).result, UNSANCTIONED)
    const empty = { ...step, method: 'PATCH', body: { card: {} } }
    assert.equal(compareStep(empty, phoenix, { ...good, status: 200 }, { prints, context: context() }).result, UNSANCTIONED)
  })

  it('accepts an array card only as 400', () => {
    const step = { ...create, body: { card: [] }, sanction: 'array-card' }
    const phoenix = { status: 500, location: null, body: { errors: { detail: 'Internal Server Error' } }, state: { a: [], b: [] } }
    const bad = { status: 400, location: null, body: { errors: { detail: 'Bad Request' } }, state: { a: [], b: [] } }
    assert.equal(compareStep(step, phoenix, bad, { prints, context: context() }).sanction, 'array-card')
    const notFound = { ...bad, status: 404, body: { errors: { detail: 'Not Found' } } }
    assert.equal(compareStep(step, phoenix, notFound, { prints, context: context() }).result, UNSANCTIONED)
  })

  it('carries a sanctioned state divergence only while it stays the same, and never to response differences', () => {
    const ctx = context()
    const step = { id: 'form', method: 'POST', path: '/api/v1/cards', rawBody: 'card%5Bname%5D=x', contentType: 'application/x-www-form-urlencoded', sanction: 'media-type' }
    const target = { status: 415, location: null, body: { errors: { detail: 'Unsupported Media Type' } }, state: { a: [], b: [] } }
    assert.equal(compareStep(step, record(A, 201), target, { prints, context: ctx }).sanction, 'media-type')
    const list = { id: 'l', method: 'GET', path: '/api/v1/cards' }
    const same = compareStep(list, { status: 200, body: { data: [] }, state: { a: [group({}, [A])], b: [] } }, { status: 200, body: { data: [] }, state: { a: [], b: [] } }, { prints, context: ctx })
    assert.equal(same.result, 'sanctioned')
    const wider = compareStep(
      list,
      { status: 200, body: { data: [] }, state: { a: [group({}, [A])], b: [group({}, [B])] } },
      { status: 200, body: { data: [] }, state: { a: [], b: [] } },
      { prints, context: ctx },
    )
    assert.equal(wider.result, UNSANCTIONED)
    const laterResponse = compareStep(list, { status: 200, body: { data: [{ id: A }] }, state: { a: [group({}, [A])], b: [] } }, { status: 200, body: { data: [] }, state: { a: [], b: [] } }, { prints, context: ctx })
    assert.equal(laterResponse.result, UNSANCTIONED)
  })

  it('reports a missing step on either side', () => {
    const corpus = { prints, scenarios: [{ id: 's', steps: [create] }] }
    const { summary } = compareRun(corpus, [{ kind: 'step', scenario: 's', step: 'c', ...record(A, 201) }], [])
    assert.equal(summary.unsanctioned, 1)
  })
})

describe('performance helpers', () => {
  const plan = { warmups: 10, repetitions: 3, requestsPerRepetition: 50, concurrency: [1, 5] }

  it('counts every request a workload sends', () => {
    assert.equal(requestCount(plan), 310)
  })

  it('never reuses a group for updates and consumes created ids for deletes', () => {
    const dataset = { groupIds: Array.from({ length: 400 }, (_, index) => `g${String(index)}`), created: ['x', 'y'] }
    const updates = requestSource({ id: 'u', kind: 'update-quantity' }, dataset, plan)
    assert.equal(updates.next().path, '/api/v1/cards/g0')
    assert.equal(updates.next().path, '/api/v1/cards/g1')
    assert.throws(() => requestSource({ id: 'u', kind: 'update-quantity' }, { groupIds: ['g'], created: [] }, plan), /needs 310/u)
    const deletes = requestSource({ id: 'd', kind: 'delete' }, dataset, plan)
    assert.equal(deletes.next().path, '/api/v1/cards/x')
    deletes.next()
    assert.throws(() => deletes.next(), /ran out/u)
    const creates = requestSource({ id: 'c', kind: 'create' }, dataset, plan)
    assert.notEqual(creates.next().body, creates.next().body)
  })

  it('requires 2 CPUs and 2 GiB on every container', () => {
    assert.deepEqual(limitProblems([{ name: 'web', nanoCpus: TWO_CPUS, memoryBytes: TWO_GIB, memorySwapBytes: TWO_GIB }]), [])
    assert.equal(limitProblems([{ name: 'db', nanoCpus: 0, memoryBytes: 0, memorySwapBytes: 0 }]).length, 3)
  })

  it('passes only when every concurrency-1 repetition is within budget and nothing failed', () => {
    const rep = (p95, errors = 0) => ({ p95, errors })
    assert.equal(judge({ 1: { repetitions: [rep(100), rep(240)] }, 5: { repetitions: [rep(900)] } }, 250).pass, true)
    assert.equal(judge({ 1: { repetitions: [rep(100), rep(251)] } }, 250).pass, false)
    assert.equal(judge({ 1: { repetitions: [rep(100)] }, 5: { repetitions: [rep(100, 1)] } }, 250).pass, false)
  })
})
