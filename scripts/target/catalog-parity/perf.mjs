#!/usr/bin/env node
// Decision 10 performance client (Task 4.2), Gate-0 shape: per workload, 10 sequential warm-ups,
// then 3 repetitions of 50 requests at each concurrency (1 and 5) over keep-alive HTTP/1.1.
// Percentiles are per repetition (Gate-0 does not pool repetitions), and a workload passes only
// when every repetition's p95 is within budget; raw samples are not kept. A request is an error when it fails or its status is not 200.
//
//   node scripts/target/catalog-parity/perf.mjs --baseline .tmp/catalog-parity/run/explain.json \
//     --out .tmp/catalog-parity/run/perf.json [--containers name,name] [--only id,id] [--concurrency 1,5]
//
// --only limits the run to the named workloads (unknown ids are refused) and --concurrency
// replaces the plan's concurrency list (default: workloads.json, 1 and 5). The report shape is
// the same either way; `shape.concurrency` records the list used. Budgets are judged at
// concurrency 1, so a list without 1 records latencies but cannot pass.
//
// Budgets: `relative` workloads pass when every concurrency-1 repetition p95 is at or below
// factor × the Phoenix statements' summed median execution time + plusMs (from --baseline);
// `absolute` workloads at or below absoluteBudgetMs. Zero errors at both concurrencies.
// A miss is recorded, never tuned away; the exit code is 1.
import { spawnSync } from 'node:child_process'
import { writeFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { parseArgs } from 'node:util'

import { parsePositiveIntegers, selectWorkloads } from './lib/cli.mjs'
import { expandWorkloadEntries, loadCorpus, loadJson, PARITY_DIRECTORY } from './lib/corpus.mjs'
import { targetPath } from './lib/request.mjs'
import { relativeBudget, round3, summarizeLatencies } from './lib/stats.mjs'
import { acquireToken, ensureFresh } from './lib/target-client.mjs'

const { values } = parseArgs({
  options: {
    workloads: { type: 'string', default: join(PARITY_DIRECTORY, 'workloads.json') },
    baseline: { type: 'string' },
    out: { type: 'string' },
    'base-url': { type: 'string', default: 'http://localhost:4100' },
    containers: { type: 'string' },
    only: { type: 'string' },
    concurrency: { type: 'string' },
  },
})
if (!values.out) {
  console.error('usage: perf.mjs --out <file> [--baseline explain.json] [--workloads workloads.json] [--containers a,b] [--only id,id] [--concurrency 1,5]')
  process.exit(64)
}

const workloadsPath = resolve(values.workloads)
const plan = loadJson(workloadsPath)
const corpus = loadCorpus(join(dirname(workloadsPath), plan.corpus))
const baseline = values.baseline ? loadJson(resolve(values.baseline)) : null
const baseUrl = values['base-url']
let selectedWorkloads
let concurrencyLevels
try {
  selectedWorkloads = selectWorkloads(plan.workloads, values.only)
  concurrencyLevels = values.concurrency === undefined ? plan.concurrency : parsePositiveIntegers(values.concurrency, '--concurrency')
} catch (error) {
  console.error(error.message)
  process.exit(64)
}

function containerLimits(names) {
  return names.map((name) => {
    const result = spawnSync('docker', ['inspect', name, '--format', '{{json .HostConfig}}'], { encoding: 'utf8' })
    if (result.status !== 0) {
      return { name, error: result.stderr.trim() }
    }
    const host = JSON.parse(result.stdout)
    return { name, nanoCpus: host.NanoCpus, cpus: host.NanoCpus / 1e9, memoryBytes: host.Memory, memorySwapBytes: host.MemorySwap, pidsLimit: host.PidsLimit }
  })
}

let token = await acquireToken({ baseUrl, locale: plan.locale })

async function timedGet(path) {
  token = await ensureFresh(baseUrl, token)
  const started = performance.now()
  try {
    const response = await fetch(new URL(path, baseUrl), {
      headers: { Accept: 'application/json', 'Accept-Language': token.locale, Authorization: `Bearer ${token.accessToken}` },
    })
    await response.arrayBuffer()
    return { ms: performance.now() - started, status: response.status }
  } catch (error) {
    return { ms: performance.now() - started, status: null, error: String(error.cause?.code ?? error.message) }
  }
}

async function repetition(paths, count, concurrency) {
  let next = 0
  const samples = []
  const errors = []
  const started = performance.now()
  async function worker() {
    while (next < count) {
      const index = next
      next += 1
      const sample = await timedGet(paths[index % paths.length])
      samples.push(sample.ms)
      if (sample.status !== 200) {
        errors.push({ path: paths[index % paths.length], status: sample.status, error: sample.error })
      }
    }
  }
  await Promise.all(Array.from({ length: concurrency }, worker))
  const seconds = (performance.now() - started) / 1000
  return { ...summarizeLatencies(samples), errors: errors.length, errorSamples: errors.slice(0, 5), durationSeconds: round3(seconds), requestsPerSecond: round3(count / seconds) }
}

const report = {
  measuredAt: new Date().toISOString(),
  utcDate: new Date().toISOString().slice(0, 10),
  baseUrl,
  client: { tool: `node ${process.version} fetch (undici)`, transport: 'HTTP/1.1 keep-alive over loopback', percentileRule: 'nearest rank per repetition; every repetition must pass' },
  shape: { warmups: plan.warmups, repetitions: plan.repetitions, requestsPerRepetition: plan.requestsPerRepetition, concurrency: concurrencyLevels },
  containers: values.containers ? containerLimits(values.containers.split(',')) : [],
  workloads: [],
}

for (const workload of selectedWorkloads) {
  const paths = expandWorkloadEntries(workload.entries, corpus.entries).map((entry) => targetPath(entry))
  for (let index = 0; index < plan.warmups; index += 1) {
    await timedGet(paths[index % paths.length])
  }
  const byConcurrency = {}
  for (const concurrency of concurrencyLevels) {
    const repetitions = []
    for (let run = 1; run <= plan.repetitions; run += 1) {
      repetitions.push({ run, ...(await repetition(paths, plan.requestsPerRepetition, concurrency)) })
    }
    byConcurrency[concurrency] = { repetitions, worstP95: Math.max(...repetitions.map((rep) => rep.p95)), errors: repetitions.reduce((sum, rep) => sum + rep.errors, 0) }
  }

  let budgetMs = null
  let phoenixSummedMedianMs = null
  if (workload.budget === 'absolute') {
    budgetMs = plan.absoluteBudgetMs
  } else if (baseline) {
    const timed = baseline.workloads.find((candidate) => candidate.id === workload.id)
    phoenixSummedMedianMs = timed?.summed_median_execution_ms ?? null
    budgetMs = phoenixSummedMedianMs === null ? null : relativeBudget(phoenixSummedMedianMs, plan.relativeBudget)
  }
  const c1 = byConcurrency[1]
  const errors = Object.values(byConcurrency).reduce((sum, result) => sum + result.errors, 0)
  const result = {
    id: workload.id,
    budgetClass: workload.budget,
    requests: paths.length,
    phoenixSummedMedianMs,
    budgetMs,
    c1WorstP95: c1?.worstP95 ?? null,
    pass: budgetMs !== null && c1 !== undefined && c1.worstP95 <= budgetMs && errors === 0,
    errors,
    concurrency: byConcurrency,
  }
  report.workloads.push(result)
  console.log(
    `${workload.id}: c1 p50/p95/p99 ${(c1?.repetitions ?? []).map((rep) => `${rep.p50}/${rep.p95}/${rep.p99}`).join(' | ')} ms; budget ${String(budgetMs)} ms; errors ${String(errors)}; ${result.pass ? 'pass' : 'MISS'}`,
  )
  writeFileSync(resolve(values.out), `${JSON.stringify(report, null, 2)}\n`)
}

report.pass = report.workloads.every((workload) => workload.pass)
writeFileSync(resolve(values.out), `${JSON.stringify(report, null, 2)}\n`)
console.log(`wrote ${resolve(values.out)}; overall ${report.pass ? 'pass' : 'MISS'}`)
if (!report.pass) {
  process.exitCode = 1
}
