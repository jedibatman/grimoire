#!/usr/bin/env node
// Glossary perf client (design Decisions 6 and 10 of the speed-up-mechanic-glossary change).
// Latency workloads: one browser session, concurrency 1, 5 warm-ups, then 3 repetitions of 20
// requests, judged per repetition by nearest-rank p95, never pooled. Restart workloads: rounds
// that restart web, wait for readiness with the catalog available, sign in, and time one read.
//
//   node scripts/perf/glossary/perf.mjs --out .tmp/perf/glossary/perf.json
//     [--workloads <workloads.json>] [--only id,id] [--allow-unlimited] [--max-load 5]
//     [--project grimoire-validate] [--base-url <grimoire-validate web origin>]
//
// Before anything reaches Docker or the network it refuses any Compose project but
// grimoire-validate, any origin but grimoire-validate's, and any --out outside the ignored .tmp/
// directory. It then holds the validate-profile lock for the whole run (it restarts web, and
// only one command at a time may act on the shared stack; an inherited lock token is accepted),
// finds the web and db containers by their Compose labels, and refuses unless each is limited
// to 2 CPUs and 2 GiB (--allow-unlimited records the run anyway, marked unlimited). The run and
// each restart round wait up to loadWaitMs for the 1-minute load to fall under --max-load.
//
// The client ingests nothing and writes no row: the rules edition is the owner's local,
// uncommitted file, so it refuses a stack whose catalog is not available or whose glossary has
// no rules text, and names the setup. It signs in fresh @example.test users, which stay, as in
// the other clients. It reads the rules support snapshot build times (event 1510) logged since
// the run started. A miss, a failed guard, or an error exits 1; a miss is recorded, never tuned
// away, and stops for the owner's decision.
import { spawnSync } from 'node:child_process'
import { mkdirSync, writeFileSync } from 'node:fs'
import { loadavg } from 'node:os'
import { dirname, relative } from 'node:path'

import { acquireValidateLock, repositoryRoot } from '../../stack/stack.mjs'
import { send, signIn } from '../decks/lib/session.mjs'
import { findServiceContainer } from '../lib/docker.mjs'
import { containerLimits, limitProblems } from '../lib/limits.mjs'
import { parseMemoryUsage } from '../playtest/lib/workloads.mjs'
import { parseOptions, RESTART_KINDS, USAGE } from './lib/plan.mjs'
import {
  failedRecord,
  findNoExampleMechanics,
  fixtureFromList,
  listPath,
  measureLatency,
  measureRestarts,
  overallPass,
  restartSummaryLine,
  snapshotBuilds,
  summaryLine,
  waitForLoad,
} from './lib/workloads.mjs'

const SETUP = [
  'pnpm reset --profile validate',
  'pnpm catalog:bootstrap --profile validate',
  'copy the owner\'s Comprehensive Rules file into .tmp/catalog-imports/ (never stage it), then pnpm rules:ingest --profile validate --file <file> --rules-version <version> --effective-date <date>',
  'docker update --cpus 2 --memory 2g --memory-swap 2g on db, and the same with --pids-limit 256 on web',
].join('\n  ')

let options
try {
  options = parseOptions(process.argv.slice(2), process.env)
} catch (error) {
  console.error(error.message === USAGE ? USAGE : `${error.message}\n${USAGE}`)
  process.exit(64)
}
const { plan, workloads, baseUrl, project, out, workloadsPath, maxLoad } = options
mkdirSync(dirname(out), { recursive: true })

let lock
try {
  lock = acquireValidateLock({ command: 'glossary perf' })
} catch (error) {
  console.error(error.message)
  process.exit(1)
}

const now = () => performance.now()
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms))
const docker = (args) => {
  const result = spawnSync('docker', args, { encoding: 'utf8', maxBuffer: 256 * 1024 * 1024 })
  if (result.status !== 0) {
    throw new Error(`docker ${args[0]} failed: ${(result.stderr || result.error?.message || '').trim()}`)
  }
  return result
}

/** The web container's memory use in bytes, as `docker stats` reports it. */
function memory(container) {
  const row = JSON.parse(docker(['stats', '--no-stream', '--format', '{{json .}}', container]).stdout.trim().split('\n')[0])
  return parseMemoryUsage(row.MemUsage)
}

/** Polls /health/ready until it answers 200 with the catalog available. */
async function waitReady() {
  const started = now()
  while (now() - started < plan.readinessTimeoutMs) {
    try {
      const response = await fetch(new URL('/health/ready', baseUrl), { signal: AbortSignal.timeout(5_000) })
      const body = await response.json().catch(() => null)
      if (response.status === 200 && body?.catalog?.state === 'available') {
        return
      }
    } catch {
      // Not listening yet, or not answering within 5 s.
    }
    await sleep(50)
  }
  throw new Error(`${baseUrl}/health/ready did not report the catalog available within ${String(plan.readinessTimeoutMs)} ms.\nSet up the stack:\n  ${SETUP}`)
}

const runStarted = new Date()
const report = {
  measuredAt: runStarted.toISOString(),
  utcDate: runStarted.toISOString().slice(0, 10),
  baseUrl,
  project,
  workloadsPath: relative(repositoryRoot, workloadsPath),
  maxLoad,
  client: {
    tool: `node ${process.version} fetch (undici)`,
    transport: 'HTTP/1.1 keep-alive over loopback, one browser session per measurement',
    percentileRule: 'nearest rank per repetition; every concurrency-1 repetition must pass',
    restartRule: 'each round restarts web, waits for /health/ready with the catalog available, signs in, and times one read; every round must be within budget',
    memoryRule: 'docker stats MemUsage of web after the first readiness and after each restart workload: the container cgroup use less page cache, not the .NET working set',
    fixtureRule: 'the catalog and the glossary rules and coverage must be available over HTTP; the catalog size is not checked, so read cardCount in snapshotBuilds',
  },
  shape: { warmups: plan.warmups, repetitions: plan.repetitions, requestsPerRepetition: plan.requestsPerRepetition, concurrency: plan.concurrency },
  containers: [],
  limited: false,
  limitProblems: [],
  fixture: null,
  workloads: [],
  snapshotBuilds: [],
  webMemoryBytes: [],
}
const writeReport = () => writeFileSync(out, `${JSON.stringify(report, null, 2)}\n`)

try {
  const webContainer = findServiceContainer('web')
  const dbContainer = findServiceContainer('db')
  report.containers = containerLimits([
    ['web', webContainer],
    ['db', dbContainer],
  ])
  report.limitProblems = limitProblems(report.containers)
  report.limited = report.limitProblems.length === 0
  if (!report.limited && !options.allowUnlimited) {
    throw new Error(`Refusing: web and db must each be limited to 2 CPUs and 2 GiB:\n  - ${report.limitProblems.join('\n  - ')}`)
  }

  const waitLoad = () => waitForLoad({ readLoad: () => loadavg()[0], ceiling: maxLoad, timeoutMs: plan.loadWaitMs, sleep, now })
  report.load = await waitLoad()
  await waitReady()
  report.webMemoryBytes.push({ after: 'readiness', bytes: memory(webContainer) })

  // One read checks the fixture and warms the snapshot before the latency workloads.
  const session = await signIn({ baseUrl, label: 'glossary-perf' })
  const listed = await send(session, { method: 'GET', path: listPath() })
  if (listed.status !== 200) {
    throw new Error(`GET ${listPath()} answered ${String(listed.status)}.`)
  }
  let fixture
  try {
    fixture = fixtureFromList(listed.body, plan)
  } catch (error) {
    throw new Error(`${error.message}\nSet up the stack:\n  ${SETUP}`)
  }
  if (workloads.some((workload) => workload.kind === 'detail-no-examples')) {
    const found = await findNoExampleMechanics({ candidates: fixture.noCoverageIds, send: (request) => send(session, request), now })
    fixture.noExampleIds = found.ids
    fixture.noExampleProbes = found.probes
  }
  const { mechanicIds, noCoverageIds, ...facts } = fixture
  report.fixture = { ...facts, noCoverageMechanics: noCoverageIds.length }
  writeReport()

  /** Measures one workload and prints its line. */
  const measureWorkload = async (workload) => {
    let record
    if (RESTART_KINDS.has(workload.kind)) {
      record = await measureRestarts({
        workload,
        deps: {
          waitLoad,
          restart: async () => docker(['restart', webContainer]),
          waitReady,
          signIn: () => signIn({ baseUrl, label: 'glossary-perf' }),
          send,
          now,
        },
      })
      console.log(restartSummaryLine(record))
    } else {
      record = await measureLatency({ workload, fixture, plan, send: (request) => send(session, request), now })
      console.log(`${summaryLine(record)}${record.gated ? '' : ' (recorded, not gated)'}`)
    }
    return record
  }

  for (const workload of workloads) {
    let record
    try {
      record = await measureWorkload(workload)
    } catch (error) {
      // A workload that cannot run is recorded and the run goes on; when gated it is a miss.
      record = failedRecord(workload, error.message)
      console.error(`${workload.id}: ${error.message}`)
    }
    report.workloads.push(record)
    if (RESTART_KINDS.has(workload.kind)) {
      try {
        report.webMemoryBytes.push({ after: workload.id, bytes: memory(webContainer) })
      } catch (error) {
        report.webMemoryBytes.push({ after: workload.id, bytes: null, error: error.message })
      }
    }
    writeReport()
  }

  const logs = docker(['logs', '--since', runStarted.toISOString(), webContainer])
  report.snapshotBuilds = snapshotBuilds(`${logs.stdout}\n${logs.stderr}`)
} catch (error) {
  report.error = error.message
  console.error(error.message)
} finally {
  lock.release()
}

report.pass = report.error === undefined && overallPass(report)
writeReport()
console.log(`wrote ${out}; overall ${report.pass ? 'pass' : 'MISS'}`)
if (!report.pass) {
  console.error('A glossary budget or guard was not met. A miss is recorded, never tuned away, and stops for the owner\'s decision.')
  process.exitCode = 1
}
