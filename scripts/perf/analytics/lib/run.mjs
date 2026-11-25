// The analytics performance run's lifecycle: check the fresh owner holds nothing, seed the
// collection fixture, run the mutations, grow the owner to the capture size, grant premium,
// seed the snapshot history, run the analytics reads and writes, then delete every row the run
// gave the owner. Pure apart from the injected dependencies; unit-tested in
// ../analytics-perf.test.mjs.
//
// `deps` is `{ send, sql, grantPremium, readCaptures, clocks }`: `send(request)` answers
// `{ status, body }` on the owner's browser session; `sql({ script, readOnly })` runs psql on
// the grimoire-validate database and returns its output; `grantPremium(email)` runs
// `grant-analytics` in the grimoire-validate web container and returns its exit code;
// `readCaptures` and `clocks` are measureWorkload's.
import { quoteLiteral } from '../../lib/docker.mjs'
import { COLLECTION_CARDS, CREATED_NAME_PREFIX, CREATED_SET_CODE, DASHBOARD, dashboardProblems, measureWorkload } from './workloads.mjs'

/** A fresh lifecycle state, shared with perf.mjs's signal handlers. */
export function createState() {
  return { owner: null, extended: false, historySeeded: false, cleanup: null }
}

/** `text` with `:'owner'` replaced by the owner literal and each `:name` by its integer. */
export function fillScript(text, ownerLiteral, integers = {}) {
  let filled = String(text).replaceAll(":'owner'", ownerLiteral)
  for (const [name, value] of Object.entries(integers)) {
    if (!Number.isInteger(value) || value < 0) {
      throw new Error(`:${name} must be a non-negative integer, not ${String(value)}.`)
    }
    filled = filled.replace(new RegExp(`(?<!:):${name}\\b`, 'gu'), String(value))
  }
  return filled
}

/** The snapshot retry job kind, whose partition `{user_id}:{snapshot_date}` names its owner. */
export const RETRY_JOB_KIND = 'analytics.snapshot_capture'
export const UUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/iu

/** The owner as a SQL literal; throws unless `ownerId` is a UUID, before any SQL is built. */
export function ownerLiteral(ownerId) {
  if (typeof ownerId !== 'string' || !UUID_PATTERN.test(ownerId)) {
    throw new Error(`The owner id ${JSON.stringify(String(ownerId))} is not a UUID; refusing to build SQL.`)
  }
  return quoteLiteral(ownerId)
}

/** The condition selecting the owner's snapshot retry jobs. */
function retryJobsOf(ownerId) {
  return `kind = ${quoteLiteral(RETRY_JOB_KIND)} AND unique_key LIKE ${quoteLiteral(`${ownerId.toLowerCase()}:%`)}`
}

/** Read-only: the owner's cards, snapshots, positions, product events, and snapshot retry jobs. */
export function ownerCountsScript(ownerId) {
  const owner = ownerLiteral(ownerId)
  return (
    `SELECT (SELECT count(*) FROM cards WHERE user_id = ${owner}) || ' ' ||\n` +
    `       (SELECT count(*) FROM collection_value_snapshots WHERE user_id = ${owner}) || ' ' ||\n` +
    `       (SELECT count(*) FROM collection_value_snapshot_positions AS p JOIN collection_value_snapshots AS s ON s.id = p.snapshot_id WHERE s.user_id = ${owner}) || ' ' ||\n` +
    `       (SELECT count(*) FROM product_events WHERE user_id = ${owner}) || ' ' ||\n` +
    `       (SELECT count(*) FROM grimoire_operations.jobs WHERE ${retryJobsOf(ownerId)});\n`
  )
}

export function parseOwnerCounts(text) {
  const parts = String(text).trim().split(/\s+/u).map(Number)
  if (parts.length !== 5 || parts.some((part) => !Number.isInteger(part))) {
    throw new Error(`Unexpected owner counts ${JSON.stringify(String(text).trim())}.`)
  }
  const [cards, snapshots, positions, productEvents, retryJobs] = parts
  return { cards, snapshots, positions, productEvents, retryJobs }
}

/**
 * Deletes every row the run gave the owner, reporting each count, scoped to the owner alone:
 * its cards, snapshots (positions cascade), product events, and any snapshot retry job a failed
 * capture enqueued for it, except one a worker is executing.
 */
export function cleanupScript(ownerId) {
  const owner = ownerLiteral(ownerId)
  const deletes = ['cards', 'collection_value_snapshots', 'product_events'].map(
    (table) => `WITH removed AS (DELETE FROM ${table} WHERE user_id = ${owner} RETURNING 1) SELECT '${table} ' || count(*) FROM removed;`,
  )
  deletes.push(
    `WITH removed AS (DELETE FROM grimoire_operations.jobs WHERE ${retryJobsOf(ownerId)} AND state <> 'executing' RETURNING 1) SELECT 'retry_jobs ' || count(*) FROM removed;`,
  )
  return `${deletes.join('\n')}\n`
}

/**
 * Deletes the owner's rows once, unless already done, then counts what is left. Records
 * `state.cleanup` as `{ removed: { table: count }, remaining: { … } }` or `{ error }`.
 */
export function cleanupOwner(sql, state) {
  if (state.owner === null || state.cleanup !== null) {
    return state.cleanup
  }
  try {
    const removed = {}
    for (const line of sql({ script: cleanupScript(state.owner), readOnly: false }).trim().split('\n')) {
      const [table, count] = line.trim().split(' ')
      removed[table] = Number(count)
    }
    const remaining = parseOwnerCounts(sql({ script: ownerCountsScript(state.owner), readOnly: true }))
    state.cleanup = { removed, remaining }
  } catch (error) {
    state.cleanup = { error: error.message }
  }
  return state.cleanup
}

/** True when the cleanup failed or left any of the owner's rows behind. */
export function cleanupFailed(state) {
  if (state.cleanup === null) {
    return false
  }
  return state.cleanup.error !== undefined || Object.values(state.cleanup.remaining ?? {}).some((count) => count !== 0)
}

async function listGroups(send) {
  const listed = await send({ method: 'GET', path: COLLECTION_CARDS })
  const groups = listed.body?.data
  if (listed.status !== 200 || !Array.isArray(groups)) {
    throw new Error(`GET ${COLLECTION_CARDS} answered ${String(listed.status)}.`)
  }
  return groups
}

/**
 * Runs the whole measured part of a run and fills `report.fixture` and `report.workloads`.
 * `ownerId` and `ownerEmail` are the user sign-in created; premium goes only to that address.
 * `fixtures` holds the SQL texts `base`, `extension`, and `history`. Whatever fails, the
 * owner's rows are deleted unless `keepFixture`; the failure is then rethrown.
 */
export async function runAnalyticsPerf({ plan, workloads, ownerId, ownerEmail, fixtures, deps, keepFixture = false, state = createState(), report, onRecord = () => {} }) {
  const owner = ownerLiteral(ownerId)
  const counts = () => parseOwnerCounts(deps.sql({ script: ownerCountsScript(ownerId), readOnly: true }))
  const { fixture } = plan
  state.owner = ownerId
  report.fixtureKept = keepFixture
  report.fixture = { baseGroups: null, baseCopies: null, captureGroups: null, snapshots: null, positions: null, premium: false }
  const dataset = { groups: { base: [], extension: [] }, created: [], fixture }

  // Grows the owner to the capture size. Groups create left behind go first, and the owner's
  // snapshots too, because SQL bypasses the subscriber: the next capture starts clean.
  async function extend() {
    // A quantity update can move a group's representative copy, so the ids listed at seeding may
    // be stale; the groups listed now, before the insert, are the ones the extension is not.
    const before = new Set((await listGroups(deps.send)).map((group) => group.id))
    const script = [
      `DELETE FROM cards WHERE user_id = ${owner} AND set_code = ${quoteLiteral(CREATED_SET_CODE)} AND name LIKE ${quoteLiteral(`${CREATED_NAME_PREFIX} %`)};`,
      `DELETE FROM collection_value_snapshots WHERE user_id = ${owner};`,
      fillScript(fixtures.extension, owner, { extension_groups: fixture.captureGroups - fixture.baseGroups }),
      'ANALYZE cards;',
      `SELECT count(*) FROM cards WHERE user_id = ${owner} AND notes = 'analytics perf';`,
    ].join('\n')
    const added = deps.sql({ script: `${script}\n`, readOnly: false }).trim()
    if (added !== String(fixture.captureGroups - fixture.baseGroups)) {
      throw new Error(`The extension inserted ${added} groups, expected ${String(fixture.captureGroups - fixture.baseGroups)}.`)
    }
    dataset.created.length = 0
    const groups = await listGroups(deps.send)
    dataset.groups.base = groups.map((group) => group.id).filter((id) => before.has(id))
    dataset.groups.extension = groups.map((group) => group.id).filter((id) => !before.has(id))
    if (groups.length !== fixture.captureGroups || dataset.groups.extension.length !== fixture.captureGroups - fixture.baseGroups) {
      throw new Error(
        `The collection lists ${String(groups.length)} groups after the extension, ${String(dataset.groups.extension.length)} of them new; expected ${String(fixture.captureGroups)} and ${String(fixture.captureGroups - fixture.baseGroups)}.`,
      )
    }
    report.fixture.captureGroups = groups.length
    state.extended = true
  }

  // The current day's snapshot (captured now unless capture-5000 already did), then the
  // earlier days, then one untimed load that must already pass the dashboard check.
  async function seedHistory() {
    const first = await deps.send({ method: 'POST', path: DASHBOARD })
    if (first.status !== 200 || first.body?.latestSnapshot?.uniqueCards !== fixture.captureGroups) {
      throw new Error(`The first dashboard load answered ${String(first.status)} with ${String(first.body?.latestSnapshot?.uniqueCards ?? null)} unique cards; expected 200 and ${String(fixture.captureGroups)}.`)
    }
    const current = counts()
    if (current.snapshots !== 1) {
      throw new Error(`The owner holds ${String(current.snapshots)} snapshots before the history; expected the current day's only.`)
    }
    deps.sql({
      script: `${fillScript(fixtures.history, owner, { history_days: fixture.snapshots - 1 })}\nANALYZE collection_value_snapshots;\nANALYZE collection_value_snapshot_positions;\n`,
      readOnly: false,
    })
    const seeded = counts()
    if (seeded.snapshots !== fixture.snapshots || seeded.positions !== fixture.snapshots * fixture.captureGroups) {
      throw new Error(`The history holds ${String(seeded.snapshots)} snapshots and ${String(seeded.positions)} positions; expected ${String(fixture.snapshots)} and ${String(fixture.snapshots * fixture.captureGroups)}.`)
    }
    const check = await deps.send({ method: 'POST', path: DASHBOARD })
    const problems = check.status === 200 ? dashboardProblems(check.body, fixture) : [`HTTP ${String(check.status)}`]
    if (problems.length > 0) {
      throw new Error(`The seeded dashboard is not usable: ${problems.join('; ')}.`)
    }
    report.fixture.snapshots = seeded.snapshots
    report.fixture.positions = seeded.positions
    state.historySeeded = true
  }

  try {
    const before = counts()
    if (Object.values(before).some((count) => count !== 0)) {
      throw new Error(`The fresh owner already holds rows: ${JSON.stringify(before)}.`)
    }

    const copies = deps.sql({ script: `${fillScript(fixtures.base, owner)}\nANALYZE cards;\nSELECT count(*) FROM cards WHERE user_id = ${owner};\n`, readOnly: false }).trim()
    if (copies !== String(fixture.baseCopies)) {
      throw new Error(`The base fixture inserted ${copies} copies, expected ${String(fixture.baseCopies)}.`)
    }
    const base = await listGroups(deps.send)
    const baseCopies = base.reduce((sum, group) => sum + group.copy_count, 0)
    if (base.length !== fixture.baseGroups || baseCopies !== fixture.baseCopies) {
      throw new Error(`The collection lists ${String(base.length)} groups and ${String(baseCopies)} copies; expected the base fixture.`)
    }
    report.fixture.baseGroups = base.length
    report.fixture.baseCopies = baseCopies
    dataset.groups.base = base.map((group) => group.id)

    if (workloads.some((workload) => workload.kind === 'dashboard')) {
      const email = deps.sql({ script: `SELECT email FROM users WHERE id = ${owner};\n`, readOnly: true }).trim()
      if (typeof ownerEmail !== 'string' || ownerEmail === '' || email !== ownerEmail) {
        throw new Error('The owner is not the user this run signed in; refusing to grant premium.')
      }
      const code = deps.grantPremium(email)
      if (code !== 0) {
        throw new Error(`grant-analytics exited ${String(code)}; expected 0.`)
      }
      report.fixture.premium = true
    }

    for (const workload of workloads) {
      if ((workload.groups === 'extension' || workload.kind === 'dashboard') && !state.extended) {
        await extend()
      }
      if (workload.kind === 'dashboard' && !state.historySeeded) {
        await seedHistory()
      }
      const record = await measureWorkload({ workload, dataset, plan, send: deps.send, clocks: deps.clocks, readCaptures: deps.readCaptures })
      report.workloads.push(record)
      onRecord(record)
    }
    return report
  } finally {
    if (!keepFixture) {
      cleanupOwner(deps.sql, state)
    }
    report.cleanup = state.cleanup
  }
}
