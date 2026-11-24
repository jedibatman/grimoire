#!/usr/bin/env node
// Deck performance client (design Decision 16): per workload, 5 warm-ups, then 3 repetitions of
// 20 requests at concurrency 1 over keep-alive HTTP/1.1 on one browser session. Percentiles are
// per repetition, never pooled; raw samples are not kept.
//
//   node scripts/perf/decks/perf.mjs --out .tmp/perf/decks/perf.json
//     [--only id,id] [--allow-unlimited] [--keep-fixture] [--project grimoire-validate]
//     [--base-url <grimoire-validate web origin>]
//
// Before anything reaches Docker or the network it refuses any Compose project but
// grimoire-validate (from --project, COMPOSE_PROJECT_NAME, or GRIMOIRE_PROJECT) and any origin
// but grimoire-validate's. It then finds the `web` and `db` containers by their Compose labels
// in grimoire-validate (the shared guard refuses the protected project, container, and volume),
// and refuses unless each is limited to 2 CPUs and 2 GiB (--allow-unlimited records the run
// anyway, marked unlimited). It reads card names from the catalog with a read-only
// `docker exec … psql` (fixture.sql), signs in one fresh user, creates the fixture decks through
// /app-api/decks, checks them and both lists' previews, runs the workloads, and deletes the
// decks unless --keep-fixture. A miss is recorded, never tuned away; the exit code is 1.
import { spawnSync } from 'node:child_process'
import { mkdirSync, writeFileSync } from 'node:fs'
import { dirname } from 'node:path'

import { limitProblems } from '../collection/lib/perf.mjs'
import { DATABASE_NAME, findServiceContainer, psql } from '../lib/docker.mjs'
import { buildLists, fixtureDecks, fixtureQuery, parseNames, previewProblems, workspaceProblems } from './lib/fixture.mjs'
import { parseOptions, USAGE } from './lib/plan.mjs'
import { send, signIn } from './lib/session.mjs'
import { DECKS_PREFIX, IMPORT_MODE, measureWorkload, overallPass, PREVIEW_LISTS, summaryLine } from './lib/workloads.mjs'

let options
try {
  options = parseOptions(process.argv.slice(2), process.env)
} catch (error) {
  console.error(error.message === USAGE ? USAGE : `${error.message}\n${USAGE}`)
  process.exit(64)
}
const { plan, workloads, baseUrl, project, out } = options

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
if (problems.length > 0 && !options.allowUnlimited) {
  console.error(`Refusing: web and db must each be limited to 2 CPUs and 2 GiB:\n  - ${problems.join('\n  - ')}`)
  process.exit(1)
}

// Card names, read-only.
const names = parseNames(psql({ container: dbContainer, database: DATABASE_NAME, readOnly: true, script: fixtureQuery(plan.fixture) }), plan.fixture)
const lists = buildLists(names, plan.fixture)

const session = await signIn({ baseUrl, label: 'decks-perf' })
const sendRequest = (request) => send(session, request)

const listed = await sendRequest({ method: 'GET', path: DECKS_PREFIX })
if (listed.status !== 200 || !Array.isArray(listed.body?.decks) || listed.body.decks.length !== 0) {
  throw new Error(`GET ${DECKS_PREFIX} answered ${String(listed.status)}; expected 200 and no decks for the fresh user.`)
}

const label = `Perf ${new Date().toISOString().slice(0, 10)}`
const decks = {}
let entryIds = []
const report = {
  measuredAt: new Date().toISOString(),
  utcDate: new Date().toISOString().slice(0, 10),
  baseUrl,
  project,
  client: {
    tool: `node ${process.version} fetch (undici)`,
    transport: 'HTTP/1.1 keep-alive over loopback, one browser session',
    percentileRule: 'nearest rank per repetition; every concurrency-1 repetition must pass',
  },
  shape: { warmups: plan.warmups, repetitions: plan.repetitions, requestsPerRepetition: plan.requestsPerRepetition, concurrency: plan.concurrency },
  containers,
  limited: problems.length === 0,
  limitProblems: problems,
  fixture: null,
  workloads: [],
}
mkdirSync(dirname(out), { recursive: true })

try {
  for (const { role, body } of fixtureDecks(lists, label)) {
    const created = await sendRequest({ method: 'POST', path: DECKS_PREFIX, body: JSON.stringify(body) })
    if (created.status !== 201 || typeof created.body?.deck?.id !== 'string') {
      throw new Error(`Creating the ${role} deck answered ${String(created.status)} ${JSON.stringify(created.body?.type ?? null)}.`)
    }
    decks[role] = created.body.deck.id
    const list = role === 'apply' ? lists.shortA : lists.workspace
    const found = workspaceProblems(created.body, list)
    if (found.length > 0) {
      throw new Error(`The ${role} deck does not match its list: ${found.join('; ')}.`)
    }
    if (role === 'entries') {
      entryIds = created.body.entries.map((entry) => entry.id)
    }
  }
  for (const [name, key] of Object.entries(PREVIEW_LISTS)) {
    const preview = await sendRequest({
      method: 'POST',
      path: `${DECKS_PREFIX}/${decks.workspace}/import/preview`,
      body: JSON.stringify({ mode: IMPORT_MODE, text: lists[key].text }),
    })
    const found = preview.status === 200 ? previewProblems(preview.body, lists[key]) : [`HTTP ${String(preview.status)}`]
    if (found.length > 0) {
      throw new Error(`The ${name} list's preview is not usable: ${found.join('; ')}.`)
    }
  }
  report.fixture = {
    workspaceDeck: { commanders: 1, entries: lists.workspace.cards.length },
    lists: Object.fromEntries(Object.entries(lists).map(([key, list]) => [key, { lines: list.lines, cards: list.cards.length + 1 }])),
  }

  const dataset = { decks, entryIds, lists }
  for (const workload of workloads) {
    const record = await measureWorkload({ workload, dataset, plan, send: sendRequest })
    report.workloads.push(record)
    console.log(summaryLine(record))
    writeFileSync(out, `${JSON.stringify(report, null, 2)}\n`)
  }
} finally {
  if (!options.keepFixture) {
    for (const [role, id] of Object.entries(decks)) {
      const deleted = await sendRequest({ method: 'DELETE', path: `${DECKS_PREFIX}/${id}` }).catch((error) => ({ status: String(error.message) }))
      if (deleted.status !== 204) {
        console.error(`Deleting the ${role} deck answered ${String(deleted.status)}; delete it by hand.`)
      }
    }
  }
}

report.pass = overallPass(report)
writeFileSync(out, `${JSON.stringify(report, null, 2)}\n`)
console.log(`wrote ${out}; overall ${report.pass ? 'pass' : 'MISS'}`)
if (!report.pass) {
  process.exitCode = 1
}
