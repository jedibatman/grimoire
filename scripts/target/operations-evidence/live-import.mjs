#!/usr/bin/env node
// Full live import and the signal evaluation after it (migrate-catalog-ingestion-operations
// task 6.3, design Decision 14) against a started grimoire-target stack:
//
//   L1  limit the worker to 2 CPUs and 2 GiB (`docker update`, swap equal to memory), restart
//       it, sample `docker stats` every 2 seconds, and run a live `catalog-sync` snapshot
//       import from Scryfall. Records memory.peak, memory.events, OOMKilled, the job
//       timestamps, the elapsedMs of events 1550, 1553, and 1560, and the audit row.
//   S1  run the daily signal schedule once through `pnpm target:jobs run-schedule daily-signal`
//       and check the evaluation decides `skip`, queues no snapshot, and leaves the
//       schedule-daily-signal trigger's next fire time alone.
//
// Usage: live-import.mjs [L1] [S1] [--run <id>] [--force] [--after-job <id>] [--timeout-minutes <n>]
//
// The only change made outside the database's own job flow is the worker's resource limit,
// which lasts until the container is recreated (`pnpm target:stop` then `pnpm target:start`).
// The database is read only, Quartz tables included.
import { resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

import { containerFacts, parseMemoryEvents } from './lib/containers.mjs'
import { jobSnapshot } from './lib/db.mjs'
import { assertion } from './lib/evidence.mjs'
import { elapsedEvents, eventsForJob, parseLogEvents } from './lib/logs.mjs'
import { minutes, waitFor } from './lib/poll.mjs'
import {
  CATALOG_KIND,
  CATALOG_QUEUE,
  catalogSyncArgs,
  checkPreconditions,
  createContext,
  isFinal,
  newJobAfter,
  parseOptions,
  readPreconditions,
  usageError,
} from './lib/target.mjs'

export const SCENARIOS = ['L1', 'S1']
export const WORKER = 'target-worker'
export const LIMIT_CPUS = 2
export const LIMIT_MEMORY_BYTES = 2 * 1024 ** 3
export const STATS_INTERVAL_MS = 2000
export const SIGNAL_SCHEDULE = 'daily-signal'
export const SIGNAL_KIND = 'catalog.signal'
export const SIGNAL_QUEUE = 'catalog_signal'
/** Bulk file downloaded, card source streamed, import completed; 1551 marks a reused cache file. */
export const IMPORT_EVENT_IDS = [1550, 1551, 1553, 1560]

const SPEC = {
  scenarios: SCENARIOS,
  flags: { run: 'string', force: 'boolean', 'after-job': 'string', 'timeout-minutes': 'number' },
}

export const USAGE = [
  'Usage: live-import.mjs [L1] [S1] [--run <id>] [--force] [--after-job <id>] [--timeout-minutes <n>]',
  '  --force        passed to catalog-sync for L1',
  '  --after-job    the completed live snapshot job S1 follows (default: L1 of this run, else the latest)',
].join('\n')

// ---------------------------------------------------------------------------
// Pure checks (unit-tested)
// ---------------------------------------------------------------------------

const milliseconds = (from, to) => (from && to ? Date.parse(to) - Date.parse(from) : null)

/** Peak memory: cgroup memory.peak when readable, else the largest docker stats sample. */
export function peakMemory(peakText, samples) {
  const peak = /^\s*[0-9]+\s*$/.test(String(peakText ?? '')) ? Number(peakText) : null
  const sampled = samples.map((sample) => sample.memoryBytes).filter(Number.isFinite)
  return { source: peak !== null ? 'memory.peak' : 'docker stats', bytes: peak ?? (sampled.length ? Math.max(...sampled) : null), maxSampledBytes: sampled.length ? Math.max(...sampled) : null }
}

/** The L1 measurements: durations from the job row and the import events' elapsedMs. */
export function importMeasurements({ job, events }) {
  return {
    queuedToCompletedMs: milliseconds(job?.inserted_at, job?.completed_at),
    attemptToCompletedMs: milliseconds(job?.attempted_at, job?.completed_at),
    downloaded: elapsedEvents(events, 1550, ['fileName', 'bytes']),
    reused: elapsedEvents(events, 1551, ['fileName']),
    streamed: elapsedEvents(events, 1553, ['elements', 'prints', 'duplicates', 'skipped']),
    completed: elapsedEvents(events, 1560, ['jobId', 'prints', 'oracles', 'sets']),
  }
}

export function checkL1({ limits, job, audits, container, memoryEvents, peak, measurements }) {
  return [
    assertion('worker limited to 2 CPUs', limits.nanoCpus, LIMIT_CPUS * 1e9),
    assertion('worker limited to 2 GiB', limits.memoryBytes, LIMIT_MEMORY_BYTES),
    assertion('worker has no swap beyond the limit', limits.memorySwapBytes, LIMIT_MEMORY_BYTES),
    assertion('live import job completed', job?.state, 'completed'),
    assertion('live import ran in one attempt', job?.attempt, 1),
    assertion('live import job is a live snapshot', [job?.args?.source_kind, job?.args?.from_file ?? null], ['snapshot', null]),
    assertion('one audit', audits.length, 1),
    assertion('the audit completed', audits[0]?.status, 'completed'),
    assertion('worker not OOM-killed', container.oomKilled, false),
    assertion('worker still running', container.running, true),
    assertion('cgroup recorded no OOM kill', memoryEvents?.oom_kill ?? null, 0),
    assertion('peak memory below the 2 GiB limit', peak.bytes, `< ${LIMIT_MEMORY_BYTES}`, {
      pass: Number.isFinite(peak.bytes) && peak.bytes < LIMIT_MEMORY_BYTES,
    }),
    assertion('card source streamed (event 1553)', measurements.streamed.length, 1),
    assertion('import completed (event 1560)', measurements.completed.length, 1),
  ]
}

/** S1: one new evaluation deciding skip, no snapshot queued, the schedule's next fire time untouched. */
export function checkS1({ reference, evaluations, signalJob, newCatalogJobs, triggerBefore, triggerAfter }) {
  const evaluation = evaluations[0]
  return [
    assertion('reference import is a completed live snapshot', [reference?.state, reference?.args?.source_kind, reference?.args?.from_file ?? null], ['completed', 'snapshot', null]),
    assertion('signal job completed', signalJob?.state, 'completed'),
    assertion('one new signal evaluation', evaluations.length, 1),
    assertion('evaluation decides skip', evaluation?.decision, 'skip'),
    assertion('evaluation links no snapshot job', evaluation?.target_snapshot_job_id ?? null, null),
    assertion('no new catalog.refresh job queued', newCatalogJobs.map((job) => job.id), []),
    assertion('schedule-daily-signal trigger exists', triggerBefore !== null && triggerAfter !== null, true),
    assertion('schedule-daily-signal next_fire_time unchanged', triggerAfter?.next_fire_ticks ?? null, triggerBefore?.next_fire_ticks ?? null),
  ]
}

// ---------------------------------------------------------------------------
// Scenarios
// ---------------------------------------------------------------------------

/** Samples `docker stats` every `intervalMs` (non-overlapping) until stopped. */
export function startSampler(ctx, { intervalMs = STATS_INTERVAL_MS } = {}) {
  let stopped = false
  let wake = null
  const samples = []
  const loop = (async () => {
    while (!stopped) {
      const begun = Date.now()
      try {
        const sample = await ctx.containers.stats(WORKER)
        samples.push(sample)
        ctx.evidence.append('stats.jsonl', sample)
      } catch (error) {
        const failure = { at: new Date().toISOString(), error: error instanceof Error ? error.message : String(error) }
        samples.push(failure)
        ctx.evidence.append('stats.jsonl', failure)
      }
      const wait = intervalMs - (Date.now() - begun)
      if (wait > 0 && !stopped) {
        await new Promise((resolvePromise) => {
          wake = resolvePromise
          setTimeout(resolvePromise, wait)
        })
      }
    }
  })()
  return {
    async stop() {
      stopped = true
      wake?.()
      await loop
      return samples
    },
  }
}

export async function runL1(ctx, { force, timeoutMs }) {
  const scenario = ctx.evidence.scenario('L1', 'live catalog-sync import with the worker at 2 CPUs and 2 GiB')
  let sampler = null
  try {
    scenario.check(checkPreconditions(await readPreconditions(ctx)))
    scenario.observe('limitsBefore', containerFacts(await ctx.containers.inspect(WORKER)))

    scenario.step('limit and restart the worker')
    scenario.observe('update', await ctx.containers.update(WORKER, { cpus: LIMIT_CPUS, memoryBytes: LIMIT_MEMORY_BYTES }))
    const instancesBefore = (await ctx.db.schedulerInstances()).map((row) => row.instance_name)
    const restartedAt = new Date().toISOString()
    scenario.observe('restart', await ctx.containers.restart(WORKER, { timeSeconds: 30 }))
    const limits = containerFacts(await ctx.containers.inspect(WORKER))
    scenario.observe('limitsAfter', limits)
    const checkedIn = await waitFor(
      () => ctx.db.schedulerInstances(),
      (rows) => rows.some((row) => row.current && !instancesBefore.includes(row.instance_name)),
      { timeoutMs: 180_000, intervalMs: 2000, description: 'the restarted worker to check in' },
    )
    scenario.observe('schedulerInstances', checkedIn.value)
    scenario.observe('cgroupMemoryMax', (await ctx.containers.readFile(WORKER, '/sys/fs/cgroup/memory.max'))?.trim() ?? null)

    sampler = startSampler(ctx)
    const maxId = await ctx.db.maxJobId()
    const result = await ctx.target('L1', 'target:catalog-sync', catalogSyncArgs({ force }))
    scenario.check(assertion('catalog-sync exits 0', result.status, 0))
    if (result.status !== 0) throw new Error('catalog-sync failed')
    const id = (await newJobAfter(ctx.db, maxId)).id
    scenario.observe('jobId', id)

    scenario.step(`wait for job ${id}`)
    await waitFor(
      async () => ({ job: await ctx.db.job(id), worker: containerFacts(await ctx.containers.inspect(WORKER)) }),
      ({ job, worker }) => isFinal(job) || worker.running !== true,
      { timeoutMs, intervalMs: 5000, description: `live import job ${id}` },
    )
    const samples = await sampler.stop()
    sampler = null

    const [peakText, eventsText] = await Promise.all([
      ctx.containers.readFile(WORKER, '/sys/fs/cgroup/memory.peak'),
      ctx.containers.readFile(WORKER, '/sys/fs/cgroup/memory.events'),
    ])
    const container = containerFacts(await ctx.containers.inspect(WORKER))
    const snapshot = await jobSnapshot(ctx.db, id, { queue: CATALOG_QUEUE })
    const events = parseLogEvents(await ctx.containers.logs(WORKER, { since: restartedAt }), { eventIds: IMPORT_EVENT_IDS })
    const importEvents = events.filter((event) => event.eventId !== 1560 || String(event.state.jobId) === String(id))
    const measurements = importMeasurements({ job: snapshot.job, events: importEvents })
    const peak = peakMemory(peakText, samples)
    const memoryEvents = eventsText === null ? null : parseMemoryEvents(eventsText)

    scenario.observe('job', snapshot.job)
    scenario.observe('audit', snapshot.audits)
    scenario.observe('container', container)
    scenario.observe('memoryPeak', peak)
    scenario.observe('memoryEvents', memoryEvents)
    scenario.observe('statsSamples', samples.length)
    scenario.observe('measurements', measurements)
    if (measurements.downloaded.length === 0) {
      scenario.observe('note', 'no 1550 download event: the worker reused a cached bulk file (1551), so durations exclude the download')
    }
    scenario.check(checkL1({ limits, job: snapshot.job, audits: snapshot.audits, container, memoryEvents, peak, measurements }))
  } catch (error) {
    scenario.fail(error)
  } finally {
    if (sampler) await sampler.stop()
  }
  const passed = scenario.finish()
  if (!passed) {
    ctx.log('STOP L1 missed its pass condition: the Repository Owner decides how to proceed (task 6.3).')
  }
  return { passed, jobId: scenario.record.observations.jobId ?? null }
}

export async function runS1(ctx, { afterJob, timeoutMs }) {
  const scenario = ctx.evidence.scenario('S1', 'signal evaluation after the live import, through run-schedule daily-signal')
  try {
    const reference = afterJob
      ? await ctx.db.job(afterJob)
      : await ctx.db.latestJob({ kind: CATALOG_KIND, states: ['completed'] })
    scenario.observe('reference', reference)
    scenario.check(checkPreconditions(await readPreconditions(ctx), { requireCatalog: true }))

    const triggerBefore = await ctx.db.signalTrigger()
    const since = await ctx.db.now()
    const maxId = await ctx.db.maxJobId()
    const result = await ctx.target('S1', 'target:jobs', ['run-schedule', SIGNAL_SCHEDULE])
    scenario.check(assertion('jobs run-schedule daily-signal exits 0', result.status, 0))
    if (result.status !== 0) throw new Error('run-schedule failed')

    const signalJob = await newJobAfter(ctx.db, maxId, { queue: SIGNAL_QUEUE })
    scenario.observe('signalJobId', signalJob.id)
    const finished = await waitFor(() => ctx.db.job(signalJob.id), isFinal, {
      timeoutMs,
      intervalMs: 2000,
      description: `signal job ${signalJob.id}`,
    })
    const evaluations = await ctx.db.signalEvaluationsSince(since)
    const newCatalogJobs = await ctx.db.jobsAfter(maxId, { queue: CATALOG_QUEUE })
    const triggerAfter = await ctx.db.signalTrigger()
    const events = eventsForJob(parseLogEvents(await ctx.containers.logs(WORKER, { since: new Date(since).toISOString() }), {}), signalJob.id)

    scenario.observe('signalJob', finished.value)
    scenario.observe('evaluations', evaluations)
    scenario.observe('triggerBefore', triggerBefore)
    scenario.observe('triggerAfter', triggerAfter)
    scenario.observe('signalJobEvents', events)
    scenario.check(checkS1({ reference, evaluations, signalJob: finished.value, newCatalogJobs, triggerBefore, triggerAfter }))
  } catch (error) {
    scenario.fail(error)
  }
  return scenario.finish()
}

export async function main(argv, { contextFactory = createContext } = {}) {
  const parsed = parseOptions(argv, SPEC)
  if (parsed.error) return usageError(parsed.error, USAGE)
  const { scenarios, options } = parsed
  if (options['after-job'] !== undefined && !/^[0-9]+$/.test(options['after-job'])) {
    return usageError('--after-job must be a job id', USAGE)
  }
  const ctx = contextFactory({ script: 'live-import', run: options.run })
  let afterJob = options['after-job'] ? Number(options['after-job']) : null
  if (scenarios.includes('L1')) {
    const l1 = await runL1(ctx, { force: Boolean(options.force), timeoutMs: minutes(options['timeout-minutes'] ?? 90) })
    afterJob ??= l1.jobId
  }
  if (scenarios.includes('S1')) {
    await runS1(ctx, { afterJob, timeoutMs: minutes(options['timeout-minutes'] ?? 15) })
  }
  const summary = ctx.evidence.finish({ task: '6.3', script: 'live-import' })
  process.exitCode = summary.passed ? 0 : 1
  return summary
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main(process.argv.slice(2)).catch((error) => {
    console.error(error instanceof Error ? error.message : error)
    process.exitCode = 1
  })
}
