#!/usr/bin/env node
// Collection performance client: per workload, 10 sequential warm-ups, then 3 repetitions of 50
// requests at each concurrency (1 and 5) over keep-alive HTTP/1.1. Percentiles are per
// repetition, never pooled; raw samples are not kept. A request is an error when it fails or its
// status is not the workload's.
//
//   node scripts/perf/collection/perf.mjs --out .tmp/perf/collection/perf.json
//     [--only id,id] [--concurrency 1,5] [--allow-unlimited] [--keep-fixture] [--base-url <grimoire-validate web origin>]
//
// It finds the `web` and `db` containers of the grimoire-validate project by their Compose labels,
// and before timing it refuses unless each is limited to 2 CPUs and 2 GiB (--allow-unlimited
// records the run anyway, marked unlimited). It signs in one fresh user (a browser session for the
// browser list, a bearer token for the rest), inserts fixture.sql for that user through
// `docker exec … psql`, runs ANALYZE, and checks the API lists 1,000 groups and 5,000 copies.
// Afterwards it deletes the user's cards unless --keep-fixture. Budgets: every concurrency-1
// repetition's p95 within budgetMs, zero errors at both concurrencies. A miss is recorded, never
// tuned away; the exit code is 1.
import { spawnSync } from 'node:child_process'
import { readFileSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { parseArgs } from 'node:util'

import { VALIDATE_PROFILE } from '../../stack/stack.mjs'
import { parsePositiveIntegers, selectWorkloads, validateOrigin } from '../lib/cli.mjs'
import { DATABASE_NAME, findServiceContainer, psql, quoteLiteral } from '../lib/docker.mjs'
import { round3, summarizeLatencies } from '../lib/stats.mjs'
import { COLLECTION_PERF_DIRECTORY, loadJson } from './lib/corpus.mjs'
import { judge, limitProblems, requestSource } from './lib/perf.mjs'
import { ensureFreshToken, send, signIn } from './lib/session.mjs'

const { values } = parseArgs({
  options: {
    workloads: { type: 'string', default: join(COLLECTION_PERF_DIRECTORY, 'workloads.json') },
    out: { type: 'string' },
    'base-url': { type: 'string', default: VALIDATE_PROFILE.issuer },
    only: { type: 'string' },
    concurrency: { type: 'string' },
    'allow-unlimited': { type: 'boolean', default: false },
    'keep-fixture': { type: 'boolean', default: false },
  },
})
if (!values.out) {
  console.error('usage: perf.mjs --out <perf.json> [--only id,id] [--concurrency 1,5] [--allow-unlimited] [--keep-fixture] [--base-url <grimoire-validate web origin>]')
  process.exit(64)
}

const plan = loadJson(resolve(values.workloads))
let baseUrl
let workloads
let concurrencyLevels
try {
  baseUrl = validateOrigin(values['base-url'])
  workloads = selectWorkloads(plan.workloads, values.only)
  concurrencyLevels = values.concurrency === undefined ? plan.concurrency : parsePositiveIntegers(values.concurrency, '--concurrency')
} catch (error) {
  console.error(error.message)
  process.exit(64)
}
const shape = { ...plan, concurrency: concurrencyLevels }

// Found by Compose labels in the grimoire-validate project and guarded before anything runs.
const webContainer = findServiceContainer('web')
const dbContainer = findServiceContainer('db')

function containerLimits(entries) {
  return entries.map(([name, id]) => {
    const result = spawnSync('docker', ['inspect', id, '--format', '{{json .HostConfig}}'], { encoding: 'utf8' })
    if (result.status !== 0) {
      return { name, error: result.stderr.trim() }
    }
    const host = JSON.parse(result.stdout)
    return { name, nanoCpus: host.NanoCpus, cpus: host.NanoCpus / 1e9, memoryBytes: host.Memory, memorySwapBytes: host.MemorySwap, pidsLimit: host.PidsLimit }
  })
}

const containers = containerLimits([
  ['web', webContainer],
  ['db', dbContainer],
])
const problems = limitProblems(containers)
if (problems.length > 0 && !values['allow-unlimited']) {
  console.error(`Refusing: web and db must each be limited to 2 CPUs and 2 GiB:\n  - ${problems.join('\n  - ')}`)
  process.exit(1)
}

const session = await signIn({ baseUrl, label: 'collection-perf' })
const owner = quoteLiteral(session.userId)
const fixture = readFileSync(join(COLLECTION_PERF_DIRECTORY, 'fixture.sql'), 'utf8').replaceAll(":'owner'", owner)
const seeded = psql({
  container: dbContainer,
  database: DATABASE_NAME,
  readOnly: false,
  script: `${fixture}\nANALYZE cards;\nSELECT count(*) FROM cards WHERE user_id = ${owner};\n`,
}).trim()
if (seeded !== String(plan.fixture.copies)) {
  throw new Error(`The fixture inserted ${seeded} copies, expected ${String(plan.fixture.copies)}.`)
}

const listed = await send(session, { method: 'GET', path: '/api/v1/cards' })
const groups = listed.body?.data ?? []
const copies = groups.reduce((sum, group) => sum + group.copy_count, 0)
const catalogBacked = groups.filter((group) => group.catalog_print_id !== null).length
if (listed.status !== 200 || groups.length !== plan.fixture.groups || copies !== plan.fixture.copies || catalogBacked !== plan.fixture.catalogBackedGroups) {
  throw new Error(`The API lists ${String(groups.length)} groups, ${String(copies)} copies, ${String(catalogBacked)} catalog-backed; expected the fixture.`)
}
const browser = await send(session, { method: 'GET', path: '/app-api/collection/cards?sort=name_identity', auth: 'session' })
if (browser.status !== 200 || browser.body?.data?.length !== plan.fixture.groups) {
  throw new Error(`The browser list answered ${String(browser.status)} with ${String(browser.body?.data?.length)} groups.`)
}
const dataset = { groupIds: groups.map((group) => group.id), created: [] }

async function timed(workload, request) {
  await ensureFreshToken(session)
  const started = performance.now()
  try {
    const response = await send(session, { ...request, headers: request.body === null ? {} : { 'content-type': 'application/json' }, auth: workload.auth })
    const ms = performance.now() - started
    if (workload.kind === 'create' && response.status === 201 && typeof response.body?.data?.id === 'string') {
      dataset.created.push(response.body.data.id)
    }
    return { ms, status: response.status }
  } catch (error) {
    return { ms: performance.now() - started, status: null, error: String(error.cause?.code ?? error.message) }
  }
}

async function repetition(workload, source, count, concurrency) {
  let issued = 0
  const samples = []
  const errors = []
  const started = performance.now()
  async function worker() {
    while (issued < count) {
      issued += 1
      const request = source.next()
      const sample = await timed(workload, request)
      samples.push(sample.ms)
      if (sample.status !== workload.expectStatus) {
        errors.push({ method: request.method, path: request.path.replace(/[0-9a-f-]{36}/giu, '<id>'), status: sample.status, error: sample.error })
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
  client: { tool: `node ${process.version} fetch (undici)`, transport: 'HTTP/1.1 keep-alive over loopback', percentileRule: 'nearest rank per repetition; every concurrency-1 repetition must pass' },
  shape: { warmups: plan.warmups, repetitions: plan.repetitions, requestsPerRepetition: plan.requestsPerRepetition, concurrency: concurrencyLevels },
  containers,
  limited: problems.length === 0,
  limitProblems: problems,
  fixture: { groups: groups.length, copies, catalogBackedGroups: catalogBacked },
  workloads: [],
}
const out = resolve(values.out)

for (const workload of workloads) {
  const source = requestSource(workload, dataset, shape)
  for (let index = 0; index < plan.warmups; index += 1) {
    await timed(workload, source.next())
  }
  const byConcurrency = {}
  for (const concurrency of concurrencyLevels) {
    const repetitions = []
    for (let run = 1; run <= plan.repetitions; run += 1) {
      repetitions.push({ run, ...(await repetition(workload, source, plan.requestsPerRepetition, concurrency)) })
    }
    byConcurrency[concurrency] = { repetitions }
  }
  const verdict = judge(byConcurrency, workload.budgetMs)
  report.workloads.push({ id: workload.id, kind: workload.kind, auth: workload.auth, expectStatus: workload.expectStatus, budgetMs: workload.budgetMs, ...verdict, concurrency: byConcurrency })
  const reps = (level) => (byConcurrency[level]?.repetitions ?? []).map((rep) => `${rep.p50}/${rep.p95}/${rep.p99}`).join(' | ')
  console.log(`${workload.id}: c1 p50/p95/p99 ${reps(1)}; c5 ${reps(5)}; budget ${String(workload.budgetMs)} ms; errors ${String(verdict.errors)}; ${verdict.pass ? 'pass' : 'MISS'}`)
  writeFileSync(out, `${JSON.stringify(report, null, 2)}\n`)
}

if (!values['keep-fixture']) {
  psql({ container: dbContainer, database: DATABASE_NAME, readOnly: false, script: `DELETE FROM cards WHERE user_id = ${owner};\n` })
}
report.pass = report.limited && report.workloads.every((workload) => workload.pass)
writeFileSync(out, `${JSON.stringify(report, null, 2)}\n`)
console.log(`wrote ${out}; overall ${report.pass ? 'pass' : 'MISS'}`)
if (!report.pass) {
  process.exitCode = 1
}
