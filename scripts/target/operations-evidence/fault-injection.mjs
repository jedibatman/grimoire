#!/usr/bin/env node
// Real-process failure injection (migrate-catalog-ingestion-operations task 6.3, design
// Decision 14) against a started grimoire-target stack:
//
//   F1  SIGKILL the worker, enqueue, check the job waits untouched and web readiness stays
//       200 with the same catalog state, start the worker, and check it runs exactly once.
//   F2  SIGKILL the worker mid-stream (a `started` audit and a web-role COPY in progress),
//       check the catalog is unchanged and the attempt is left `executing`, restart, and
//       check one stopped attempt is recorded and attempt 2 completes.
//   F3  as F2, but SIGKILL once the web role holds the catalog write lock (the finalize
//       transaction), and record how long PostgreSQL takes to release the lock.
//
// Usage: fault-injection.mjs [F1] [F2] [F3] [--run <id>] [--cards-file <path>]
//          [--sets-file <path>] [--force] [--timeout-minutes <n>]
//
// Only containers of the grimoire-target project are killed or started; the database is
// read only. Job ids come from the database, and command output is never parsed.
import { resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

import { containerFacts } from './lib/containers.mjs'
import { jobSnapshot } from './lib/db.mjs'
import { assertion } from './lib/evidence.mjs'
import { parseLogEvents, eventsForJob } from './lib/logs.mjs'
import { minutes, poll, waitFor } from './lib/poll.mjs'
import { sleep as realSleep } from './lib/exec.mjs'
import {
  CATALOG_QUEUE,
  READINESS_CACHE_MS,
  catalogState,
  catalogSyncArgs,
  checkPreconditions,
  createContext,
  isFinal,
  newJobAfter,
  parseOptions,
  prepareInputs,
  readPreconditions,
  usageError,
} from './lib/target.mjs'

export const SCENARIOS = ['F1', 'F2', 'F3']
export const WORKER = 'target-worker'
export const STOPPED_ATTEMPT_1 = 'worker stopped during attempt 1'
/** Event ids of the jobs block recorded per job (enqueue through recovery). */
export const JOB_EVENT_IDS = Array.from({ length: 20 }, (_, index) => 1600 + index)

const SPEC = {
  scenarios: SCENARIOS,
  flags: { run: 'string', 'cards-file': 'string', 'sets-file': 'string', force: 'boolean', 'timeout-minutes': 'number' },
}

export const USAGE = [
  'Usage: fault-injection.mjs [F1] [F2] [F3] [--run <id>] [--cards-file <path>] [--sets-file <path>]',
  '                           [--force] [--timeout-minutes <n>]',
  '  Paths must lie inside .tmp/catalog-imports; the default is a copy of the committed seed bundle.',
].join('\n')

// ---------------------------------------------------------------------------
// Pure checks (unit-tested)
// ---------------------------------------------------------------------------

const names = (rows) => rows.map((row) => row.trigger_name)

/** F1, worker down: the job waits as `available` with only its first-attempt trigger. */
export function checkF1Queued({ job, attemptTriggers, firedEntries, audits }) {
  const id = job?.id
  return [
    assertion('queued job is available', job?.state, 'available'),
    assertion('queued job has no attempt yet', job?.attempt, 0),
    assertion('only trigger job-{id}-1 exists', names(attemptTriggers), [`job-${id}-1`]),
    assertion('trigger job-{id}-1 is WAITING', attemptTriggers[0]?.trigger_state, 'WAITING'),
    assertion('no fired entry', firedEntries.length, 0),
    assertion('no audit', audits.length, 0),
  ]
}

/**
 * F1, web readiness: 200 with the worker running and again with it down, with the same
 * catalog state both times; `workerDown` is the worker's state at the second read.
 */
export function checkF1WebReady({ before, down, workerDown }) {
  return [
    assertion('readiness answers 200 with the worker running', before?.status ?? null, 200),
    assertion('readiness reports a catalog state with the worker running', catalogState(before) !== null, true),
    assertion('the worker is down at the second readiness read', workerDown, true),
    assertion('readiness answers 200 with the worker down', down?.status ?? null, 200),
    assertion('the catalog state is unchanged with the worker down', catalogState(down), catalogState(before)),
  ]
}

/** No trigger, recovery trigger, or fired entry is left for a finished job. */
export function checkNoLeftovers({ attemptTriggers, recoveryTriggers, firedEntries }) {
  return [
    assertion('no leftover attempt trigger', names(attemptTriggers), []),
    assertion('no leftover recovery trigger', names(recoveryTriggers), []),
    assertion('no leftover fired entry', firedEntries.length, 0),
  ]
}

/** F1, after start: the job ran once and completed its one audit. */
export function checkF1Completed(snapshot) {
  const { job, audits } = snapshot
  return [
    assertion('job completed', job?.state, 'completed'),
    assertion('job ran exactly once', job?.attempt, 1),
    assertion('no job errors', job?.errors?.length ?? null, 0),
    assertion('one audit', audits.length, 1),
    assertion('the audit completed', audits[0]?.status, 'completed'),
    ...checkNoLeftovers(snapshot),
  ]
}

/** F2/F3, after SIGKILL and before restart: nothing committed, the attempt is left executing. */
export function checkStopped({ before, after, job, audits }) {
  return [
    assertion('catalog fingerprint unchanged', after, before),
    assertion('job stays executing', job?.state, 'executing'),
    assertion('job is on attempt 1', job?.attempt, 1),
    assertion('one audit', audits.length, 1),
    assertion('the audit stays started', audits[0]?.status, 'started'),
  ]
}

/** F2/F3, after restart: one stopped attempt recorded, attempt 2 completed, audits as expected. */
export function checkRecovered(snapshot) {
  const { job, audits } = snapshot
  const errors = job?.errors ?? []
  const stopped = errors.filter((entry) => entry.error === STOPPED_ATTEMPT_1)
  return [
    assertion('job completed', job?.state, 'completed'),
    assertion('job completed at attempt 2', job?.attempt, 2),
    assertion(`exactly one "${STOPPED_ATTEMPT_1}" error`, stopped.length, 1),
    assertion('the stopped error names attempt 1', stopped[0]?.attempt ?? null, 1),
    assertion('no other job error', errors.length, 1),
    assertion('two audits', audits.length, 2),
    assertion('the first audit stays started', audits[0]?.status, 'started'),
    assertion('the second audit completed', audits[1]?.status, 'completed'),
    ...checkNoLeftovers(snapshot),
  ]
}

/** Which recovery path recorded the stopped attempt, from the worker's 1607/1613 events. */
export function recoveryPath(jobEvents) {
  const recorded = jobEvents.filter((event) => event.eventId === 1607 || event.eventId === 1613)
  return recorded.map((event) => ({
    eventId: event.eventId,
    timestamp: event.timestamp,
    route: event.state.route ?? null,
    outcome: event.state.outcome ?? null,
  }))
}

/** The kill point of F2 (mid-stream) or F3 (catalog lock held), from one probe's rows. */
export function killPoint(kind, { audits, copies, locks }) {
  const started = audits.some((audit) => audit.status === 'started')
  if (!started) return null
  if (kind === 'copy') {
    const copy = copies.find((row) => row.type === 'PIPE' || row.command === 'COPY FROM') ?? copies[0]
    return copy ? { pid: copy.pid, copy } : null
  }
  const lock = locks.find((row) => row.granted && row.usename === 'grimoire_web')
  return lock ? { pid: lock.pid, lock } : null
}

// ---------------------------------------------------------------------------
// Scenarios
// ---------------------------------------------------------------------------

async function recordJobEvents(ctx, scenario, id, since) {
  const events = eventsForJob(parseLogEvents(await ctx.containers.logs(WORKER, { since }), { eventIds: JOB_EVENT_IDS }), id)
  scenario.observe('jobEvents', events)
  return events
}

async function waitForFinal(ctx, id, timeoutMs) {
  return waitFor(() => ctx.db.job(id), isFinal, { timeoutMs, intervalMs: 2000, description: `job ${id} to finish` })
}

async function enqueue(ctx, scenario, inputs, force) {
  const maxId = await ctx.db.maxJobId()
  const result = await ctx.target(scenario.record.scenario, 'target:catalog-sync', catalogSyncArgs({ force, fromFile: inputs.cards, setsFromFile: inputs.sets }))
  scenario.check(assertion('catalog-sync exits 0', result.status, 0))
  if (result.status !== 0) throw new Error('catalog-sync failed')
  const job = await newJobAfter(ctx.db, maxId)
  scenario.observe('jobId', job.id)
  return job.id
}

export async function runF1(ctx, { inputs, force, timeoutMs }) {
  const scenario = ctx.evidence.scenario('F1', 'SIGKILL between enqueue commit and first fire')
  try {
    scenario.check(checkPreconditions(await readPreconditions(ctx)))
    const readyBefore = await ctx.readiness()
    scenario.observe('readinessBeforeKill', readyBefore)
    scenario.step('kill the worker')
    scenario.observe('kill', await ctx.containers.kill(WORKER))
    const killed = await waitFor(async () => containerFacts(await ctx.containers.inspect(WORKER)), (facts) => facts.running === false, {
      timeoutMs: 60_000,
      intervalMs: 500,
      description: 'the worker to exit',
    })
    scenario.observe('workerAfterKill', killed.value)
    const killedAt = Date.now()

    const id = await enqueue(ctx, scenario, inputs, force)
    const queued = await jobSnapshot(ctx.db, id, { queue: CATALOG_QUEUE })
    scenario.observe('queued', queued)
    scenario.check(checkF1Queued(queued))

    // Read past web's catalog-state cache, counted from the confirmed exit, so the
    // worker-down answer is an observation made after the worker was down.
    const cached = READINESS_CACHE_MS + 1000 - (Date.now() - killedAt)
    if (cached > 0) await (ctx.sleep ?? realSleep)(cached)
    const readyDown = await ctx.readiness()
    const workerDown = containerFacts(await ctx.containers.inspect(WORKER)).running === false
    scenario.observe('readinessWorkerDown', readyDown)
    scenario.check(checkF1WebReady({ before: readyBefore, down: readyDown, workerDown }))

    scenario.step('start the worker')
    const startedAt = new Date().toISOString()
    scenario.observe('start', await ctx.containers.start(WORKER))
    const finished = await waitForFinal(ctx, id, timeoutMs)
    scenario.observe('finalAfterMs', finished.elapsedMs)
    const final = await jobSnapshot(ctx.db, id, { queue: CATALOG_QUEUE })
    scenario.observe('final', final)
    scenario.check(checkF1Completed(final))
    await recordJobEvents(ctx, scenario, id, startedAt)
  } catch (error) {
    scenario.fail(error)
  }
  return scenario.finish()
}

/** F2 (`kind: 'copy'`) and F3 (`kind: 'lock'`). */
export async function runMidImport(ctx, { id: scenarioId, kind, inputs, timeoutMs }) {
  const description =
    kind === 'copy'
      ? 'SIGKILL mid-stream: started audit and web-role COPY in progress'
      : 'SIGKILL with the catalog write lock granted to the web role'
  const scenario = ctx.evidence.scenario(scenarioId, description)
  try {
    scenario.check(checkPreconditions(await readPreconditions(ctx), { requireWorker: true }))
    scenario.step('fingerprint the catalog')
    const before = await ctx.db.catalogFingerprint()
    scenario.observe('fingerprintBefore', before)
    const worker = containerFacts(await ctx.containers.inspect(WORKER))
    scenario.observe('workerBeforeKill', worker)

    // --force: an earlier scenario already imported the same file, so the unchanged-source rule would skip it.
    const id = await enqueue(ctx, scenario, inputs, true)
    scenario.step(`wait for the ${kind === 'copy' ? 'COPY' : 'catalog lock'} kill point`)
    const point = await poll(
      async () => {
        const [audits, copies, locks] = await Promise.all([
          ctx.db.auditsForJob(id),
          kind === 'copy' ? ctx.db.webCopyProgress() : Promise.resolve([]),
          kind === 'lock' ? ctx.db.catalogLockHolders() : Promise.resolve([]),
        ])
        const value = killPoint(kind, { audits, copies, locks })
        if (!value) {
          const job = await ctx.db.job(id)
          if (isFinal(job)) throw new Error(`job ${id} finished (${job.state}) before the kill point was seen`)
        }
        return { done: value !== null, value: value ?? { audits, copies, locks } }
      },
      { timeoutMs, intervalMs: kind === 'copy' ? 200 : 50, description: `the ${scenarioId} kill point` },
    )
    const kill = await ctx.containers.kill(WORKER)
    const killedAt = Date.now()
    scenario.observe('killPoint', point.value)
    scenario.observe('kill', kill)

    if (kind === 'lock') {
      const released = await waitFor(
        () => ctx.db.catalogLockHolders(),
        (rows) => !rows.some((row) => row.pid === point.value.pid && row.granted),
        { timeoutMs, intervalMs: 50, description: 'the catalog lock to be released' },
      )
      scenario.observe('lockReleaseLatencyMs', Date.now() - killedAt)
      scenario.observe('lockHoldersAfterRelease', released.value)
    }
    const gone = await waitFor(() => ctx.db.backend(point.value.pid), (row) => row === null, {
      timeoutMs,
      intervalMs: 100,
      description: `backend ${point.value.pid} to exit`,
    })
    scenario.observe('backendExitLatencyMs', Date.now() - killedAt)
    scenario.observe('backendExitPolls', gone.attempts)

    const after = await ctx.db.catalogFingerprint()
    scenario.observe('fingerprintAfter', after)
    const stopped = await jobSnapshot(ctx.db, id, { queue: CATALOG_QUEUE })
    scenario.observe('stopped', stopped)
    scenario.check(checkStopped({ before, after, job: stopped.job, audits: stopped.audits }))

    scenario.step('restart the worker')
    const startedAt = new Date().toISOString()
    scenario.observe('start', await ctx.containers.start(WORKER))
    const finished = await waitForFinal(ctx, id, timeoutMs)
    scenario.observe('finalAfterMs', finished.elapsedMs)
    const final = await jobSnapshot(ctx.db, id, { queue: CATALOG_QUEUE })
    scenario.observe('final', final)
    scenario.check(checkRecovered(final))
    scenario.observe('recoveryPath', recoveryPath(await recordJobEvents(ctx, scenario, id, startedAt)))
  } catch (error) {
    scenario.fail(error)
  }
  return scenario.finish()
}

export async function main(argv, { contextFactory = createContext, prepare = prepareInputs } = {}) {
  const parsed = parseOptions(argv, SPEC)
  if (parsed.error) return usageError(parsed.error, USAGE)
  const { scenarios, options } = parsed
  const ctx = contextFactory({ script: 'fault-injection', run: options.run })
  const inputs = prepare({ cardsFile: options['cards-file'], setsFile: options['sets-file'] })
  ctx.evidence.write('inputs.json', { cards: inputs.cards, sets: inputs.sets })
  const timeoutMs = minutes(options['timeout-minutes'] ?? 20)
  const results = {}
  for (const id of scenarios) {
    results[id] =
      id === 'F1'
        ? await runF1(ctx, { inputs, force: Boolean(options.force), timeoutMs })
        : await runMidImport(ctx, { id, kind: id === 'F2' ? 'copy' : 'lock', inputs, timeoutMs })
  }
  const summary = ctx.evidence.finish({ task: '6.3', script: 'fault-injection' })
  process.exitCode = summary.passed ? 0 : 1
  return results
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main(process.argv.slice(2)).catch((error) => {
    console.error(error instanceof Error ? error.message : error)
    process.exitCode = 1
  })
}
