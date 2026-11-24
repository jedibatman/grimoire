import assert from 'node:assert/strict'
import { join } from 'node:path'
import { describe, it } from 'node:test'

import { CATALOG_PERF_DIRECTORY, expandWorkloadEntries, loadCorpus, loadJson } from './corpus.mjs'
import { appPath, buildQuery, resolveIdentifier } from './request.mjs'
import { median, percentile, summarizeLatencies } from './stats.mjs'

const ok = (body) => ({ status: 200, body })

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

  it('summarizes latencies', () => {
    const summary = summarizeLatencies([10, 20, 30, 40])
    assert.deepEqual([summary.p50, summary.p95, summary.mean, summary.count], [20, 40, 25, 4])
    assert.equal(summarizeLatencies([]).p95, null)
  })
})

describe('request helpers', () => {
  it('encodes ordered pairs, including brackets and NUL', () => {
    assert.equal(buildQuery([['sets[]', 'LEA'], ['q', 'a b\u0000']]), 'sets%5B%5D=LEA&q=a%20b%00')
  })

  it('builds application paths and resolves derived identifiers', () => {
    assert.equal(appPath({ kind: 'index', params: [['q', 'x']], appParams: [['sets', 'A'], ['sets', 'B']] }), '/api/v1/catalog/mtg/cards?sets=A&sets=B')
    assert.equal(appPath({ kind: 'index', params: [] }), '/api/v1/catalog/mtg/cards')
    const results = { browse: ok({ data: [{ id: 'c1', display_print_id: 'p1' }] }) }
    assert.equal(appPath({ kind: 'prints', cardId: { from: 'browse', index: 0 } }, results), '/api/v1/catalog/mtg/cards/c1/prints')
    assert.equal(appPath({ kind: 'print', printId: 'p2' }), '/api/v1/catalog/mtg/prints/p2')
    assert.equal(resolveIdentifier({ from: 'browse', index: 0, field: 'display_print_id' }, results), 'p1')
    assert.throws(() => resolveIdentifier({ from: 'browse', index: 4 }, results))
    assert.throws(() => appPath({ id: 'x', kind: 'other' }), /Unknown corpus entry kind/)
  })
})

describe('checked-in catalog corpus and workloads', () => {
  const plan = loadJson(join(CATALOG_PERF_DIRECTORY, 'workloads.json'))
  const corpus = loadCorpus(join(CATALOG_PERF_DIRECTORY, plan.corpus))

  it('give every workload a positive millisecond budget and only known entries', () => {
    assert.equal(plan.corpus, 'corpus.json')
    assert.deepEqual(plan.concurrency, [1, 5])
    for (const workload of plan.workloads) {
      assert.ok(Number.isInteger(workload.budgetMs) && workload.budgetMs > 0, workload.id)
      assert.ok(expandWorkloadEntries(workload.entries, corpus.entries).length > 0, workload.id)
    }
    assert.equal(new Set(plan.workloads.map((workload) => workload.id)).size, plan.workloads.length)
  })

  it('holds exactly the entries the workloads name', () => {
    const named = new Set(plan.workloads.flatMap((workload) => expandWorkloadEntries(workload.entries, corpus.entries).map((entry) => entry.id)))
    assert.deepEqual([...named].sort(), corpus.entries.map((entry) => entry.id).sort())
    for (const pattern of ['show-*', 'prints-*', 'print-*']) {
      assert.equal(expandWorkloadEntries([pattern], corpus.entries).length, 25, pattern)
    }
  })

  it('refuses an unknown entry', () => {
    assert.throws(() => expandWorkloadEntries(['nope'], corpus.entries), /unknown corpus entry nope/)
  })
})
