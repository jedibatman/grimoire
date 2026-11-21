#!/usr/bin/env node
// Target plan capture (migrate-catalog-ingestion-operations Task 6.2, design Decision 13): the
// plans PostgreSQL actually ran for every workloads.json read on the target, through auto_explain
// on the web role, with each sequential scan on a catalog table and each sort above one reported
// by workload.
//
//   node scripts/target/catalog-parity/target-explain.mjs --out .tmp/catalog-parity/run/target-explain.json \
//     [--only id,id] [--runs 1] [--workloads workloads.json] [--base-url http://localhost:4100]
//   node scripts/target/catalog-parity/target-explain.mjs --reset-only
//
// Steps: snapshot pg_db_role_setting; `LOAD 'auto_explain'`; `ALTER ROLE grimoire_web IN DATABASE
// grimoire_target SET` session_preload_libraries, log_min_duration 0, log_analyze, log_buffers,
// and log_format json; restart grimoire-target-target-web-1 so every pooled connection loads it;
// sign a parity user in; record an idle window (health checks and the worker run there, and any
// finding also seen idle is marked `background`); request every workload entry --runs times
// inside its own time window; read `docker logs --timestamps` of the database container; then
// reset the settings, restart web again, and require pg_db_role_setting to equal the snapshot.
// The reset also runs on SIGINT and SIGTERM. --reset-only runs only the reset and restart, for
// recovery after an interrupted capture.
//
// Both containers must carry com.docker.compose.project=grimoire-target. The worker shares the web
// role, so its new connections are explained too; their findings normally show as background.
// Exits 1 when the role settings are not restored exactly; findings are evidence, not failures.
import { spawnSync } from 'node:child_process'
import { mkdirSync, writeFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { parseArgs } from 'node:util'

import { selectWorkloads } from './lib/cli.mjs'
import { expandWorkloadEntries, loadCorpus, loadJson, PARITY_DIRECTORY } from './lib/corpus.mjs'
import { parseJsonLines, psql, requireContainer, TARGET_DATABASE, TARGET_DB_CONTAINER, TARGET_WEB_CONTAINER } from './lib/docker.mjs'
import {
  AUTO_EXPLAIN_SETTINGS,
  enableSql,
  leftoverSettings,
  parseAutoExplainLog,
  resetSql,
  roleSettingsSnapshotSql,
  sameSnapshot,
  summarizeCapture,
  WEB_ROLE,
} from './lib/explain.mjs'
import { targetPath } from './lib/request.mjs'
import { acquireToken, catalogGet, ensureFresh } from './lib/target-client.mjs'

const { values } = parseArgs({
  options: {
    workloads: { type: 'string', default: join(PARITY_DIRECTORY, 'workloads.json') },
    only: { type: 'string' },
    runs: { type: 'string', default: '1' },
    out: { type: 'string' },
    'base-url': { type: 'string', default: 'http://localhost:4100' },
    'db-container': { type: 'string', default: TARGET_DB_CONTAINER },
    'web-container': { type: 'string', default: TARGET_WEB_CONTAINER },
    database: { type: 'string', default: TARGET_DATABASE },
    'gap-ms': { type: 'string', default: '1500' },
    'idle-ms': { type: 'string', default: '7000' },
    'ready-timeout-ms': { type: 'string', default: '180000' },
    'reset-only': { type: 'boolean', default: false },
  },
})
const runs = Number(values.runs)
const gapMs = Number(values['gap-ms'])
const idleMs = Number(values['idle-ms'])
const readyTimeoutMs = Number(values['ready-timeout-ms'])
if ((!values.out && !values['reset-only']) || !Number.isInteger(runs) || runs < 1 || !(gapMs >= 0) || !(idleMs >= 0)) {
  console.error('usage: target-explain.mjs --out <file> [--only id,id] [--runs N] [--workloads <file>] [--base-url <url>] [--gap-ms 1500] [--idle-ms 7000]\n       target-explain.mjs --reset-only')
  process.exit(64)
}

const dbContainer = values['db-container']
const webContainer = values['web-container']
const database = values.database
const baseUrl = values['base-url']
const sleep = (ms) => new Promise((resolvePromise) => setTimeout(resolvePromise, ms))

function snapshot() {
  return parseJsonLines(psql({ container: dbContainer, database, script: `BEGIN READ ONLY;\n${roleSettingsSnapshotSql()}\nCOMMIT;\n` }))[0]
}

function restartWeb() {
  const result = spawnSync('docker', ['restart', webContainer], { encoding: 'utf8' })
  if (result.status !== 0) {
    throw new Error(`docker restart ${webContainer} failed: ${result.stderr.trim()}`)
  }
}

async function waitReady() {
  const deadline = Date.now() + readyTimeoutMs
  while (Date.now() < deadline) {
    try {
      const response = await fetch(new URL('/health/ready', baseUrl))
      await response.arrayBuffer()
      if (response.status === 200) {
        return
      }
    } catch {
      // not listening yet
    }
    await sleep(1000)
  }
  throw new Error(`${baseUrl}/health/ready did not answer 200 within ${String(readyTimeoutMs)} ms.`)
}

/** Synchronous, so it can also run from a signal handler. */
function resetSettings() {
  psql({ container: dbContainer, database, script: resetSql(database), readOnly: false })
  restartWeb()
}

function databaseLogs(since) {
  const result = spawnSync('docker', ['logs', '--timestamps', '--since', since, dbContainer], { encoding: 'utf8', maxBuffer: 1024 * 1024 * 1024 })
  if (result.status !== 0) {
    throw new Error(`docker logs ${dbContainer} failed: ${result.stderr.trim()}`)
  }
  // PostgreSQL logs to stderr; parse each stream on its own so no entry's lines interleave.
  return [...parseAutoExplainLog(result.stderr), ...parseAutoExplainLog(result.stdout)]
}

requireContainer(dbContainer, { allowParity: false })
requireContainer(webContainer, { allowParity: false })

if (values['reset-only']) {
  resetSettings()
  await waitReady()
  console.log(JSON.stringify({ reset: AUTO_EXPLAIN_SETTINGS.map(([name]) => name), role: WEB_ROLE, database, roleSettings: snapshot() }, null, 2))
  process.exit(0)
}

const workloadsPath = resolve(values.workloads)
const plan = loadJson(workloadsPath)
const corpus = loadCorpus(join(dirname(workloadsPath), plan.corpus))
const selected = selectWorkloads(plan.workloads, values.only)

const before = snapshot()
const leftovers = leftoverSettings(before, database)
if (leftovers.length > 0) {
  console.error(`Refusing: ${WEB_ROLE} already has ${leftovers.join(', ')} in ${database}. Run target-explain.mjs --reset-only first.`)
  process.exit(1)
}

let enabled = false
let restored = false
const onSignal = (signal) => {
  if (enabled && !restored) {
    console.error(`${signal}: resetting the ${WEB_ROLE} settings and restarting ${webContainer}`)
    try {
      resetSettings()
      restored = true
      console.error(sameSnapshot(before, snapshot()) ? 'role settings restored' : 'role settings DIFFER from the snapshot; run --reset-only')
    } catch (error) {
      console.error(error instanceof Error ? error.message : error)
    }
  }
  process.exit(130)
}
process.once('SIGINT', onSignal)
process.once('SIGTERM', onSignal)

const report = {
  capturedAt: new Date().toISOString(),
  baseUrl,
  database,
  role: WEB_ROLE,
  settings: Object.fromEntries(AUTO_EXPLAIN_SETTINGS),
  runs,
  gapMs,
  idleMs,
  roleSettings: { snapshot: before, restored: false },
}
const windows = []
let captureStart
try {
  psql({ container: dbContainer, database, script: enableSql(database), readOnly: false })
  enabled = true
  restartWeb()
  await waitReady()

  captureStart = new Date().toISOString()
  let token = await acquireToken({ baseUrl, locale: plan.locale, label: 'catalog-explain' })
  await sleep(gapMs)
  const idleStart = new Date().toISOString()
  await sleep(idleMs)
  windows.push({ id: 'idle', start: idleStart, end: new Date().toISOString() })

  for (const workload of selected) {
    const paths = expandWorkloadEntries(workload.entries, corpus.entries).map((entry) => targetPath(entry))
    token = await ensureFresh(baseUrl, token)
    await sleep(gapMs)
    const start = new Date().toISOString()
    const statuses = {}
    for (let run = 0; run < runs; run += 1) {
      for (const path of paths) {
        const { status } = await catalogGet(baseUrl, path, token)
        statuses[status] = (statuses[status] ?? 0) + 1
      }
    }
    windows.push({ id: workload.id, start, end: new Date().toISOString(), requests: paths.length * runs, statuses })
    console.log(`${workload.id}: ${String(paths.length * runs)} requests, statuses ${JSON.stringify(statuses)}`)
  }
  await sleep(gapMs)
} finally {
  if (enabled && !restored) {
    resetSettings()
    restored = true
    await waitReady()
    const after = snapshot()
    report.roleSettings = { snapshot: before, after, restored: sameSnapshot(before, after) }
  }
}

const capture = summarizeCapture(captureStart ? databaseLogs(captureStart) : [], windows, { padMs: Math.floor(gapMs / 2) })
Object.assign(report, capture)
const outPath = resolve(values.out)
mkdirSync(dirname(outPath), { recursive: true })
writeFileSync(outPath, `${JSON.stringify(report, null, 2)}\n`)
for (const workload of capture.workloads) {
  const own = workload.findings.filter((finding) => !finding.background)
  console.log(`${workload.id}: ${String(workload.plansCaptured)} plans; ${String(own.length)} scan/sort findings${own.map((finding) => `\n  ${finding.signature} x${String(finding.occurrences)}`).join('')}`)
}
console.log(`wrote ${outPath}; role settings ${report.roleSettings.restored ? 'restored' : 'NOT restored'}`)
if (!report.roleSettings.restored) {
  process.exitCode = 1
}
