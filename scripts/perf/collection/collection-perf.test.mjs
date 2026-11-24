import assert from 'node:assert/strict'
import { join } from 'node:path'
import { describe, it } from 'node:test'

import { COLLECTION_PERF_DIRECTORY, loadJson } from './lib/corpus.mjs'
import { limitProblems, TWO_CPUS, TWO_GIB } from '../lib/limits.mjs'
import { judge, requestCount, requestSource, WORKLOAD_KINDS } from './lib/perf.mjs'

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

  it('the committed workloads use known kinds, positive budgets, and the fixture size', () => {
    const committed = loadJson(join(COLLECTION_PERF_DIRECTORY, 'workloads.json'))
    assert.deepEqual(committed.fixture, { groups: 1000, copies: 5000, catalogBackedGroups: 333 })
    for (const workload of committed.workloads) {
      assert.ok(WORKLOAD_KINDS.has(workload.kind), workload.id)
      assert.ok(Number.isInteger(workload.budgetMs) && workload.budgetMs > 0, workload.id)
    }
  })
})
