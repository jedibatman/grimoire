import assert from 'node:assert/strict'
import { describe, it } from 'node:test'

import { admitCandidate, bootstrapRule, latencyRule, parseDurations, scanOrSortRule } from './lib/admission.mjs'

const scan = { signature: 'Seq Scan on catalog_prints [x] q:1', background: false }
const sort = { signature: 'Sort on catalog_oracle_cards [y] q:2', background: false }
const noise = { signature: 'Seq Scan on catalog_imports [z] q:3', background: true }

const explain = (workloads) => ({ workloads })
const perf = (byWorkload, errors = 0) => ({
  workloads: Object.entries(byWorkload).map(([id, p95s]) => ({ id, concurrency: { 1: { repetitions: p95s.map((p95, index) => ({ run: index + 1, p95 })), errors } } })),
})

const without = explain([
  { id: 'search-exact', findings: [scan, sort, noise], indexesUsed: [] },
  { id: 'detail', findings: [], indexesUsed: ['catalog_prints_pkey'] },
])
const withIndex = explain([
  { id: 'search-exact', findings: [sort, noise], indexesUsed: ['ix_catalog_prints_name'] },
  { id: 'detail', findings: [], indexesUsed: ['catalog_prints_pkey'] },
])

describe('rule 1: scan or sort removed', () => {
  it('passes when a budgeted workload lost a finding and used the candidate', () => {
    const result = scanOrSortRule({ index: 'ix_catalog_prints_name', workloads: ['search-exact', 'detail'], explainWithout: without, explainWith: withIndex, budgeted: new Set(['search-exact', 'detail']) })
    assert.equal(result.pass, true)
    assert.deepEqual(result.qualifyingWorkloads, ['search-exact'])
    const row = result.workloads[0]
    assert.deepEqual(row.removed, [scan.signature])
    assert.equal(row.findingsWithout, 2)
    assert.equal(row.findingsWith, 1)
  })

  it('fails when the candidate is not used, the workload is not budgeted, or nothing was removed', () => {
    const base = { workloads: ['search-exact'], explainWithout: without, explainWith: withIndex }
    assert.equal(scanOrSortRule({ ...base, index: 'ix_catalog_other', budgeted: new Set(['search-exact']) }).pass, false)
    assert.equal(scanOrSortRule({ ...base, index: 'ix_catalog_prints_name', budgeted: new Set() }).pass, false)
    assert.equal(scanOrSortRule({ ...base, index: 'ix_catalog_prints_name', explainWith: without, budgeted: new Set(['search-exact']) }).pass, false)
  })

  it('ignores background findings', () => {
    const backgroundOnly = explain([{ id: 'search-exact', findings: [noise], indexesUsed: [] }])
    const gone = explain([{ id: 'search-exact', findings: [], indexesUsed: ['ix'] }])
    assert.equal(scanOrSortRule({ index: 'ix', workloads: ['search-exact'], explainWithout: backgroundOnly, explainWith: gone, budgeted: new Set(['search-exact']) }).pass, false)
  })
})

describe('rule 2: median p95', () => {
  it('compares the median of per-repetition concurrency-1 p95s', () => {
    const result = latencyRule({ workloads: ['search-exact'], perfWithout: perf({ 'search-exact': [300, 100, 200] }), perfWith: perf({ 'search-exact': [150, 190, 50] }) })
    assert.equal(result.pass, true)
    assert.equal(result.workloads[0].medianP95Without, 200)
    assert.equal(result.workloads[0].medianP95With, 150)
    assert.equal(result.workloads[0].changeMs, -50)
  })

  it('fails on an equal or higher median, too few repetitions, errors, or no workload', () => {
    assert.equal(latencyRule({ workloads: ['w'], perfWithout: perf({ w: [1, 2, 3] }), perfWith: perf({ w: [3, 2, 1] }) }).pass, false)
    const short = latencyRule({ workloads: ['w'], perfWithout: perf({ w: [9, 9] }), perfWith: perf({ w: [1, 1, 1] }) })
    assert.equal(short.pass, false)
    assert.match(short.workloads[0].problems[0], /needs 3/u)
    assert.equal(latencyRule({ workloads: ['w'], perfWithout: perf({ w: [9, 9, 9] }), perfWith: perf({ w: [1, 1, 1] }, 2) }).pass, false)
    assert.equal(latencyRule({ workloads: ['missing'], perfWithout: perf({}), perfWith: perf({}) }).pass, false)
    assert.equal(latencyRule({ workloads: [], perfWithout: perf({}), perfWith: perf({}) }).pass, false)
  })
})

describe('rule 3: bootstrap growth', () => {
  it('allows up to 10% growth of the median of three', () => {
    const result = bootstrapRule({ bootstrapWithout: [100, 90, 110], bootstrapWith: [130, 110, 105] })
    assert.equal(result.medianWithout, 100)
    assert.equal(result.medianWith, 110)
    assert.equal(result.growthPercent, 10)
    assert.equal(result.pass, true)
    assert.equal(bootstrapRule({ bootstrapWithout: [100, 100, 100], bootstrapWith: [80, 90, 95] }).pass, true)
  })

  it('fails above 10%, with fewer than three, or with a non-positive duration', () => {
    assert.equal(bootstrapRule({ bootstrapWithout: [100, 100, 100], bootstrapWith: [111, 111, 111] }).pass, false)
    assert.match(bootstrapRule({ bootstrapWithout: [100, 100], bootstrapWith: [100, 100, 100] }).problems[0], /needs 3/u)
    assert.equal(bootstrapRule({ bootstrapWithout: [0, 100, 100], bootstrapWith: [100, 100, 100] }).pass, false)
    assert.equal(bootstrapRule({ bootstrapWithout: [], bootstrapWith: [] }).pass, false)
  })
})

describe('verdict', () => {
  const candidate = {
    index: 'ix_catalog_prints_name',
    explainWithout: without,
    explainWith: withIndex,
    perfWithout: perf({ 'search-exact': [200, 210, 220], detail: [20, 20, 20] }),
    perfWith: perf({ 'search-exact': [150, 160, 170], detail: [25, 25, 25] }),
    bootstrapWithout: [40_000, 41_000, 42_000],
    bootstrapWith: [42_000, 43_000, 44_000],
  }
  const budgetedWorkloads = ['search-exact', 'detail']

  it('admits when all three rules pass, judging latency on the workloads rule 1 qualified', () => {
    const verdict = admitCandidate(candidate, { budgetedWorkloads })
    assert.equal(verdict.verdict, 'admit')
    assert.deepEqual(verdict.rules.latency.workloads.map((row) => row.workload), ['search-exact'])
  })

  it('judges the named workloads when given', () => {
    const verdict = admitCandidate({ ...candidate, workloads: ['search-exact', 'detail'] }, { budgetedWorkloads })
    assert.equal(verdict.verdict, 'reject')
    assert.equal(verdict.rules.scanOrSort.pass, true)
    assert.equal(verdict.rules.latency.pass, false)
  })

  it('rejects on the bootstrap rule alone', () => {
    const verdict = admitCandidate({ ...candidate, bootstrapWith: [50_000, 50_000, 50_000] }, { budgetedWorkloads })
    assert.equal(verdict.verdict, 'reject')
    assert.equal(verdict.rules.bootstrap.pass, false)
    assert.equal(verdict.rules.latency.pass, true)
  })

  it('parses duration lists', () => {
    assert.deepEqual(parseDurations('41.2, 40.8,41.9'), [41.2, 40.8, 41.9])
    assert.deepEqual(parseDurations('[1, "2"]'), [1, 2])
    assert.throws(() => parseDurations('1,x'), /not a number/u)
  })
})
