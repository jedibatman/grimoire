// Read-only queries against the target database through `docker exec psql` in
// grimoire-target-target-db-1. Each session runs with default_transaction_read_only=on, so a
// query here cannot write, and the harness has no other database path: it never writes any
// table, Quartz's qrtz_* tables included.
//
// Every statement carries a `/* oe:<name> */` tag, which names it in pg_stat_activity and lets
// the unit tests route a fake exec by query.
import { requireSuccess } from './exec.mjs'

export const DB_CONTAINER = 'grimoire-target-target-db-1'
export const DB_SERVICE = 'target-db'
export const DATABASE = 'grimoire_target'
export const SCHEDULER = 'grimoire'
export const OPERATIONS_SCHEMA = 'grimoire_operations'
export const ATTEMPT_TRIGGER_GROUP = 'jobs'
export const QUEUE_JOB_GROUP = 'queues'
export const SCHEDULE_TRIGGER_GROUP = 'schedules'
export const RECOVERY_TRIGGER_GROUP = 'RECOVERING_JOBS'
export const SIGNAL_SCHEDULE_TRIGGER = 'schedule-daily-signal'
export const WEB_ROLE = 'grimoire_web'
/** CatalogWriteLock.Key 0x47726D4361745772 as pg_locks stores a bigint advisory key. */
export const CATALOG_LOCK = { classid: 1198681411, objid: 1635014514, objsubid: 1 }
export const INCOMPLETE_STATES = ['available', 'scheduled', 'executing', 'retryable']
export const FINAL_STATES = ['completed', 'discarded', 'cancelled']
/** .NET ticks at the Unix epoch; Quartz.NET stores times as UTC ticks. */
export const EPOCH_TICKS = 621355968000000000n

const NOW_TICKS_SQL = '((extract(epoch FROM clock_timestamp()) * 10000000)::bigint + 621355968000000000)'
const TICKS_TO_TIMESTAMP = (column) => `to_timestamp((${column} - 621355968000000000) / 10000000.0)`

// ---------------------------------------------------------------------------
// Literal guards: the only values interpolated into SQL.
// ---------------------------------------------------------------------------

export function sqlInteger(value) {
  const number = typeof value === 'string' && /^[0-9]+$/.test(value) ? Number(value) : value
  if (!Number.isSafeInteger(number) || number < 0) {
    throw new Error(`not a non-negative integer: ${JSON.stringify(value)}`)
  }
  return String(number)
}

/** A lowercase token such as a queue, kind, state, or service name. */
export function sqlToken(value) {
  if (typeof value !== 'string' || !/^[a-z][a-z0-9_.-]*$/.test(value)) {
    throw new Error(`not a plain token: ${JSON.stringify(value)}`)
  }
  return `'${value}'`
}

/** An ISO 8601 instant, as a timestamptz literal. */
export function sqlInstant(value) {
  const text = value instanceof Date ? value.toISOString() : value
  if (typeof text !== 'string' || !/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:?\d{2})$/.test(text)) {
    throw new Error(`not an ISO instant: ${JSON.stringify(value)}`)
  }
  return `timestamptz '${text}'`
}

const tag = (name, sql) => `/* oe:${name} */ ${sql}`
/**
 * Wraps a row query so psql prints the rows as one JSON array. It uses jsonb, not json:
 * json_agg puts a newline between rows, and parsePsqlJson reads one line.
 */
export const asJsonRows = (name, sql) => tag(name, `SELECT coalesce(jsonb_agg(q), '[]'::jsonb) FROM (${sql}) q`)

// ---------------------------------------------------------------------------
// Query builders (pure; unit-tested)
// ---------------------------------------------------------------------------

const JOB_COLUMNS = [
  'id',
  'kind',
  'queue',
  'state',
  'attempt',
  'max_attempts',
  'unique_key',
  'args',
  'errors',
  'inserted_at',
  'scheduled_at',
  'attempted_at',
  'completed_at',
  'cancelled_at',
  'discarded_at',
  'attempted_by',
  'fire_instance_id',
].join(', ')

const TRIGGER_COLUMNS = `trigger_name, trigger_group, job_name, job_group, trigger_state,
  next_fire_time::text AS next_fire_ticks, ${TICKS_TO_TIMESTAMP('next_fire_time')} AS next_fire_at`

export const queries = {
  now: () => asJsonRows('now', 'SELECT clock_timestamp() AS now'),
  maxJobId: () => asJsonRows('max-job-id', `SELECT coalesce(max(id), 0) AS id FROM ${OPERATIONS_SCHEMA}.jobs`),
  job: (id) => asJsonRows('job', `SELECT ${JOB_COLUMNS} FROM ${OPERATIONS_SCHEMA}.jobs WHERE id = ${sqlInteger(id)}`),
  jobsAfter: (id, { queue, kind } = {}) =>
    asJsonRows(
      'jobs-after',
      `SELECT ${JOB_COLUMNS} FROM ${OPERATIONS_SCHEMA}.jobs WHERE id > ${sqlInteger(id)}` +
        (queue ? ` AND queue = ${sqlToken(queue)}` : '') +
        (kind ? ` AND kind = ${sqlToken(kind)}` : '') +
        ' ORDER BY id',
    ),
  jobsInsertedSince: (instant, { kind }) =>
    asJsonRows(
      'jobs-since',
      `SELECT ${JOB_COLUMNS} FROM ${OPERATIONS_SCHEMA}.jobs WHERE inserted_at >= ${sqlInstant(instant)} AND kind = ${sqlToken(kind)} ORDER BY id`,
    ),
  incompleteJobs: ({ queue } = {}) =>
    asJsonRows(
      'incomplete-jobs',
      `SELECT ${JOB_COLUMNS} FROM ${OPERATIONS_SCHEMA}.jobs WHERE state IN (${INCOMPLETE_STATES.map(sqlToken).join(', ')})` +
        (queue ? ` AND queue = ${sqlToken(queue)}` : '') +
        ' ORDER BY id',
    ),
  latestJob: ({ kind, states }) =>
    asJsonRows(
      'latest-job',
      `SELECT ${JOB_COLUMNS} FROM ${OPERATIONS_SCHEMA}.jobs WHERE kind = ${sqlToken(kind)}` +
        ` AND state IN (${states.map(sqlToken).join(', ')}) ORDER BY id DESC LIMIT 1`,
    ),
  jobsOtherThanKinds: (kinds) =>
    asJsonRows(
      'jobs-other-kinds',
      `SELECT ${JOB_COLUMNS} FROM ${OPERATIONS_SCHEMA}.jobs WHERE kind NOT IN (${kinds.map(sqlToken).join(', ')}) ORDER BY id DESC LIMIT 1`,
    ),
  jobCounts: () =>
    asJsonRows(
      'job-counts',
      `SELECT queue, state, count(*)::int AS count FROM ${OPERATIONS_SCHEMA}.jobs GROUP BY queue, state ORDER BY queue, state`,
    ),
  /** Attempt triggers `job-{id}-{n}`; `job-1-%` cannot match job 12, whose names start `job-12-`. */
  attemptTriggers: (id) =>
    asJsonRows(
      'attempt-triggers',
      `SELECT ${TRIGGER_COLUMNS} FROM ${OPERATIONS_SCHEMA}.qrtz_triggers WHERE sched_name = '${SCHEDULER}'` +
        ` AND trigger_group = '${ATTEMPT_TRIGGER_GROUP}' AND trigger_name LIKE 'job-${sqlInteger(id)}-%' ORDER BY trigger_name`,
    ),
  /** Quartz cluster-recovery triggers aimed at a queue's runner job. */
  recoveryTriggers: (queue) =>
    asJsonRows(
      'recovery-triggers',
      `SELECT ${TRIGGER_COLUMNS} FROM ${OPERATIONS_SCHEMA}.qrtz_triggers WHERE sched_name = '${SCHEDULER}'` +
        ` AND trigger_group = '${RECOVERY_TRIGGER_GROUP}' AND job_name = ${sqlToken(queue)} AND job_group = '${QUEUE_JOB_GROUP}'` +
        ' ORDER BY trigger_name',
    ),
  /** Fired entries of a job's attempt triggers and of recovery triggers for its queue. */
  firedEntries: (id, queue) =>
    asJsonRows(
      'fired-entries',
      `SELECT entry_id, trigger_name, trigger_group, instance_name, state, job_name, job_group, requests_recovery` +
        ` FROM ${OPERATIONS_SCHEMA}.qrtz_fired_triggers WHERE sched_name = '${SCHEDULER}'` +
        ` AND ((trigger_group = '${ATTEMPT_TRIGGER_GROUP}' AND trigger_name LIKE 'job-${sqlInteger(id)}-%')` +
        ` OR (trigger_group = '${RECOVERY_TRIGGER_GROUP}' AND job_name = ${sqlToken(queue)} AND job_group = '${QUEUE_JOB_GROUP}'))` +
        ' ORDER BY entry_id',
    ),
  schedulerInstances: () =>
    asJsonRows(
      'scheduler-instances',
      `SELECT instance_name, ${TICKS_TO_TIMESTAMP('last_checkin_time')} AS last_checkin_at, checkin_interval,` +
        ` (last_checkin_time + checkin_interval * 10000 + 75000000 >= ${NOW_TICKS_SQL}) AS current` +
        ` FROM ${OPERATIONS_SCHEMA}.qrtz_scheduler_state WHERE sched_name = '${SCHEDULER}' ORDER BY instance_name`,
    ),
  signalTrigger: () =>
    asJsonRows(
      'signal-trigger',
      `SELECT ${TRIGGER_COLUMNS}, ${TICKS_TO_TIMESTAMP('prev_fire_time')} AS prev_fire_at` +
        ` FROM ${OPERATIONS_SCHEMA}.qrtz_triggers WHERE sched_name = '${SCHEDULER}'` +
        ` AND trigger_group = '${SCHEDULE_TRIGGER_GROUP}' AND trigger_name = '${SIGNAL_SCHEDULE_TRIGGER}'`,
    ),
  auditsForJob: (id) =>
    asJsonRows(
      'audits-for-job',
      'SELECT id, status, source_kind, selection, started_at, finished_at, set_count, oracle_count, print_count,' +
        ' standard_family_print_count, card_count, skipped_count, error_summary, target_job_id, inserted_at' +
        ` FROM public.catalog_imports WHERE target_job_id = ${sqlInteger(id)} ORDER BY started_at, inserted_at, id`,
    ),
  importAudits: () =>
    asJsonRows(
      'import-audits',
      'SELECT id, status, source_kind, selection, started_at, finished_at, print_count, target_job_id' +
        ' FROM public.catalog_imports ORDER BY started_at, inserted_at, id',
    ),
  signalEvaluationsSince: (instant) =>
    asJsonRows(
      'signal-evaluations',
      'SELECT id, decision, signal_keys, reason_summary, error_summary, observed_bulk_updated_at, observed_bulk_size,' +
        ' observed_sets_updated_at, cardinality(observed_set_codes) AS observed_set_code_count, target_snapshot_job_id,' +
        ' evaluated_at, inserted_at FROM public.catalog_refresh_signal_evaluations' +
        ` WHERE inserted_at >= date_trunc('second', ${sqlInstant(instant)} AT TIME ZONE 'UTC') ORDER BY inserted_at, id`,
    ),
  /**
   * Row counts and an order-stable digest of every row of the three catalog tables. Any
   * replacement, even of one column, changes the digest.
   */
  catalogFingerprint: () =>
    asJsonRows(
      'catalog-fingerprint',
      'SELECT' +
        " (SELECT count(*) FROM public.catalog_sets) AS sets," +
        " (SELECT md5(coalesce(string_agg(md5(s::text), '' ORDER BY s.code), '')) FROM public.catalog_sets s) AS sets_digest," +
        " (SELECT count(*) FROM public.catalog_oracle_cards) AS oracle_cards," +
        " (SELECT md5(coalesce(string_agg(md5(o::text), '' ORDER BY o.id), '')) FROM public.catalog_oracle_cards o) AS oracle_cards_digest," +
        " (SELECT count(*) FROM public.catalog_prints) AS prints," +
        " (SELECT md5(coalesce(string_agg(md5(p::text), '' ORDER BY p.id), '')) FROM public.catalog_prints p) AS prints_digest",
    ),
  catalogCounts: () =>
    asJsonRows(
      'catalog-counts',
      'SELECT (SELECT count(*) FROM public.catalog_prints)::int AS prints,' +
        ' (SELECT count(*) FROM public.catalog_imports)::int AS imports,' +
        ` (SELECT count(*) FROM ${OPERATIONS_SCHEMA}.jobs)::int AS jobs`,
    ),
  /** COPY operations run by the web role (the worker's import streams into stage_prints). */
  webCopyProgress: () =>
    asJsonRows(
      'copy-progress',
      'SELECT c.pid, c.relid::regclass::text AS relation, c.command, c.type, c.bytes_processed, c.tuples_processed,' +
        ' host(a.client_addr) AS client_addr FROM pg_stat_progress_copy c JOIN pg_stat_activity a ON a.pid = c.pid' +
        ` WHERE a.usename = '${WEB_ROLE}' ORDER BY c.pid`,
    ),
  catalogLockHolders: () =>
    asJsonRows(
      'catalog-lock',
      'SELECT l.pid, l.granted, a.usename, a.state, a.wait_event_type, a.wait_event, host(a.client_addr) AS client_addr,' +
        ' a.xact_start FROM pg_locks l JOIN pg_stat_activity a ON a.pid = l.pid' +
        ` WHERE l.locktype = 'advisory' AND l.classid = ${CATALOG_LOCK.classid} AND l.objid = ${CATALOG_LOCK.objid}` +
        ` AND l.objsubid = ${CATALOG_LOCK.objsubid} ORDER BY l.pid`,
    ),
  backend: (pid) =>
    asJsonRows(
      'backend',
      `SELECT pid, usename, state, wait_event_type, wait_event, backend_type FROM pg_stat_activity WHERE pid = ${sqlInteger(pid)}`,
    ),
}

// ---------------------------------------------------------------------------
// psql invocation
// ---------------------------------------------------------------------------

/**
 * `docker exec` arguments that run SQL from stdin in the target database as the container's
 * superuser, in a session with default_transaction_read_only=on: any write fails.
 */
export function psqlArgs(containerId) {
  return [
    'exec',
    '-i',
    '-e',
    'PGOPTIONS=-c default_transaction_read_only=on',
    containerId,
    'psql',
    '-X',
    '-q',
    '-t',
    '-A',
    '-v',
    'ON_ERROR_STOP=1',
    '-U',
    'postgres',
    '-d',
    DATABASE,
    '-f',
    '-',
  ]
}

/** The last non-empty line of psql output, parsed as JSON. */
export function parsePsqlJson(stdout) {
  const lines = String(stdout ?? '').split('\n').map((line) => line.trim()).filter(Boolean)
  if (lines.length === 0) {
    throw new Error('psql printed nothing')
  }
  return JSON.parse(lines[lines.length - 1])
}

export function createDb({ exec, containers }) {
  let containerId = null

  async function guardedId() {
    if (!containerId) {
      const inspect = await containers.inspectByName(DB_CONTAINER, { service: DB_SERVICE })
      if (inspect.State?.Running !== true) {
        throw new Error(`${DB_CONTAINER} is not running`)
      }
      containerId = inspect.Id
    }
    return containerId
  }

  async function rows(sql) {
    for (let round = 0; ; round++) {
      const id = await guardedId()
      const result = await exec('docker', psqlArgs(id), { input: sql, timeoutMs: 600_000 })
      if (result.status === 0) {
        return parsePsqlJson(result.stdout)
      }
      // A recreated target-db container (a stop, then a Compose run) has a new ID: guard again once.
      containerId = null
      if (round > 0) {
        requireSuccess(result, `psql ${/oe:([a-z-]+)/.exec(sql)?.[1] ?? 'query'}`)
      }
    }
  }

  const one = async (sql) => (await rows(sql))[0] ?? null

  return {
    rows,
    one,
    invalidate() {
      containerId = null
    },
    containerId: guardedId,
    now: async () => (await one(queries.now())).now,
    maxJobId: async () => Number((await one(queries.maxJobId())).id),
    job: (id) => one(queries.job(id)),
    jobsAfter: (id, filter) => rows(queries.jobsAfter(id, filter)),
    jobsInsertedSince: (instant, filter) => rows(queries.jobsInsertedSince(instant, filter)),
    incompleteJobs: (filter) => rows(queries.incompleteJobs(filter)),
    latestJob: (filter) => one(queries.latestJob(filter)),
    jobOtherThanKinds: (kinds) => one(queries.jobsOtherThanKinds(kinds)),
    jobCounts: () => rows(queries.jobCounts()),
    attemptTriggers: (id) => rows(queries.attemptTriggers(id)),
    recoveryTriggers: (queue) => rows(queries.recoveryTriggers(queue)),
    firedEntries: (id, queue) => rows(queries.firedEntries(id, queue)),
    schedulerInstances: () => rows(queries.schedulerInstances()),
    signalTrigger: () => one(queries.signalTrigger()),
    auditsForJob: (id) => rows(queries.auditsForJob(id)),
    importAudits: () => rows(queries.importAudits()),
    signalEvaluationsSince: (instant) => rows(queries.signalEvaluationsSince(instant)),
    catalogFingerprint: () => one(queries.catalogFingerprint()),
    catalogCounts: () => one(queries.catalogCounts()),
    webCopyProgress: () => rows(queries.webCopyProgress()),
    catalogLockHolders: () => rows(queries.catalogLockHolders()),
    backend: (pid) => one(queries.backend(pid)),
  }
}

/** Everything the harness records about one job: its row, triggers, fired entries, and audits. */
export async function jobSnapshot(db, id, { queue = 'catalog_refresh', audits = true } = {}) {
  const [job, attemptTriggers, recoveryTriggers, firedEntries, auditRows] = await Promise.all([
    db.job(id),
    db.attemptTriggers(id),
    db.recoveryTriggers(queue),
    db.firedEntries(id, queue),
    audits ? db.auditsForJob(id) : Promise.resolve([]),
  ])
  return { job, attemptTriggers, recoveryTriggers, firedEntries, audits: auditRows }
}
