// Request sources and budget judgement for the collection performance client (perf.mjs).
// Pure; unit-tested in collection-parity.test.mjs.

export const PUBLIC_CARDS = '/api/v1/cards'
export const WORKLOAD_KINDS = new Set(['get', 'item', 'update-quantity', 'create', 'delete'])
export const TWO_CPUS = 2_000_000_000
export const TWO_GIB = 2 * 1024 * 1024 * 1024

/** Total requests one workload sends: warm-ups plus every repetition at every concurrency. */
export function requestCount(plan) {
  return plan.warmups + plan.repetitions * plan.requestsPerRepetition * plan.concurrency.length
}

/**
 * A request source for one workload: `next()` returns `{ method, path, body }` for the next
 * request, in order. `dataset.groupIds` are the synthetic groups' representative ids, in list
 * order; `dataset.created` collects ids create-one made, which delete consumes. Sources never
 * reuse a group or a created id, so concurrent requests never touch the same group.
 */
export function requestSource(workload, dataset, plan) {
  const needed = requestCount(plan)
  let index = 0
  switch (workload.kind) {
    case 'get':
      return { next: () => ({ method: 'GET', path: workload.path, body: null }) }
    case 'item':
      return {
        next: () => {
          const id = dataset.groupIds[index % dataset.groupIds.length]
          index += 1
          return { method: 'GET', path: `${PUBLIC_CARDS}/${id}`, body: null }
        },
      }
    case 'update-quantity': {
      if (dataset.groupIds.length < needed) {
        throw new Error(`update-quantity needs ${String(needed)} five-copy groups; the fixture has ${String(dataset.groupIds.length)}.`)
      }
      return {
        next: () => {
          const id = dataset.groupIds[index]
          index += 1
          return { method: 'PATCH', path: `${PUBLIC_CARDS}/${id}`, body: JSON.stringify({ card: { quantity: 6 } }) }
        },
      }
    }
    case 'create':
      return {
        next: () => {
          index += 1
          const card = { game: 'other', name: `Perf create ${String(index).padStart(4, '0')}`, set_code: 'PRF', collector_number: String(index), quantity: 1, finish: 'nonfoil' }
          return { method: 'POST', path: PUBLIC_CARDS, body: JSON.stringify({ card }) }
        },
      }
    case 'delete':
      return {
        next: () => {
          const id = dataset.created[index]
          if (id === undefined) {
            throw new Error(`delete ran out of created groups after ${String(index)} requests; run create-one first.`)
          }
          index += 1
          return { method: 'DELETE', path: `${PUBLIC_CARDS}/${id}`, body: null }
        },
      }
    default:
      throw new Error(`Unknown workload kind ${String(workload.kind)} in ${String(workload.id)}.`)
  }
}

/** Container limit problems: each container must have 2 CPUs and 2 GiB without extra swap. */
export function limitProblems(containers) {
  const problems = []
  for (const container of containers) {
    if (container.error) {
      problems.push(`${container.name}: ${container.error}`)
      continue
    }
    if (container.nanoCpus !== TWO_CPUS) {
      problems.push(`${container.name} has NanoCpus ${String(container.nanoCpus)}, expected ${String(TWO_CPUS)}`)
    }
    if (container.memoryBytes !== TWO_GIB) {
      problems.push(`${container.name} has Memory ${String(container.memoryBytes)}, expected ${String(TWO_GIB)}`)
    }
    if (container.memorySwapBytes !== TWO_GIB) {
      problems.push(`${container.name} has MemorySwap ${String(container.memorySwapBytes)}, expected ${String(TWO_GIB)}`)
    }
  }
  return problems
}

/**
 * Judges one workload: it passes when every concurrency-1 repetition's p95 is at or below the
 * budget and no request at any concurrency failed.
 */
export function judge(byConcurrency, budgetMs) {
  const c1 = byConcurrency[1] ?? byConcurrency['1']
  const errors = Object.values(byConcurrency).reduce((sum, result) => sum + result.repetitions.reduce((total, rep) => total + rep.errors, 0), 0)
  const c1P95s = (c1?.repetitions ?? []).map((rep) => rep.p95)
  const everyRepetitionWithinBudget = c1P95s.length > 0 && c1P95s.every((p95) => p95 !== null && p95 <= budgetMs)
  return { c1P95s, c1WorstP95: c1P95s.length > 0 ? Math.max(...c1P95s) : null, errors, pass: everyRepetitionWithinBudget && errors === 0 }
}
