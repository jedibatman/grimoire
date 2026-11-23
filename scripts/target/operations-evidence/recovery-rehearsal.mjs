#!/usr/bin/env node
// Developer recovery rehearsal (migrate-catalog-ingestion-operations task 6.4, design
// Decision 14). Each step runs the documented `pnpm target:*` command and then checks the
// database:
//
//   R1  reset and re-bootstrap (needs --allow-reset: it deletes the target volumes);
//       readiness reports catalog not_ready after the reset and available after the bootstrap
//   R2  a failed import (a broken card file) runs to `discarded`; fix the file; `jobs retry`
//   R3  a queued job, with the stack stopped, is cancelled with `jobs cancel`
//   R4  worker downtime: a job queued while stopped drains after `target:start`
//   R5  `jobs list` and its filters, and the documented exit-2 cases of retry, cancel, and
//       run-schedule
//
// Usage: recovery-rehearsal.mjs [R1] [R2] [R3] [R4] [R5] [--allow-reset] [--no-build]
//          [--run <id>] [--timeout-minutes <n>]
import { resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { gzipSync } from 'node:zlib'

import { jobSnapshot } from './lib/db.mjs'
import { assertion } from './lib/evidence.mjs'
import { PollTimeoutError, minutes, waitFor } from './lib/poll.mjs'
import {
  CATALOG_QUEUE,
  DEFAULT_CARDS_INPUT,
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
  replaceInputFile,
  usageError,
  writeInputFile,
} from './lib/target.mjs'
import { checkF1Queued, checkNoLeftovers } from './fault-injection.mjs'

export const SCENARIOS = ['R1', 'R2', 'R3', 'R4', 'R5']
export const WORKER = 'target-worker'
export const BROKEN_CARDS = 'r2-cards.json.gz'
/** A gzip stream that decodes to a truncated JSON array: a fatal decode error mid-stream. */
export const BROKEN_CARDS_CONTENT = gzipSync(Buffer.from('[{"object":"card","id":"', 'utf8'))
export const MAX_ATTEMPTS = 5
export const RECOVERABLE_KINDS = ['catalog.refresh', 'catalog.pricing_refresh']
/** Readiness polls: a response within 30 s of a start, and `available` within twelve cache lifetimes of a bootstrap. */
export const READINESS_INTERVAL_MS = 1000
export const READINESS_RESPONSE_TIMEOUT_MS = 30_000
export const READY_AFTER_BOOTSTRAP_TIMEOUT_MS = 12 * READINESS_CACHE_MS

const SPEC = {
  scenarios: SCENARIOS,
  flags: { run: 'string', 'allow-reset': 'boolean', 'no-build': 'boolean', 'timeout-minutes': 'number' },
}

export const USAGE = [
  'Usage: recovery-rehearsal.mjs [R1] [R2] [R3] [R4] [R5] [--allow-reset] [--no-build] [--run <id>]',
  '                              [--timeout-minutes <n>]',
  '  R1 runs `pnpm target:reset`, which deletes grimoire-target-pgdata and grimoire-target-catalog-cache;',
  '  it refuses to run without --allow-reset.',
].join('\n')

// ---------------------------------------------------------------------------
// Pure checks (unit-tested)
// ---------------------------------------------------------------------------

export function checkR1Reset({ counts }) {
  return [
    assertion('reset leaves no import audit', counts?.imports, 0),
    assertion('reset leaves no catalog print', counts?.prints, 0),
    assertion('reset leaves no job', counts?.jobs, 0),
  ]
}

export function checkR1Bootstrapped({ audits, catalogJobs, counts }) {
  return [
    assertion('bootstrap wrote one audit', audits.length, 1),
    assertion('the audit is a completed seed import', [audits[0]?.source_kind, audits[0]?.status], ['seed', 'completed']),
    assertion('bootstrap linked no job', audits[0]?.target_job_id ?? null, null),
    assertion('bootstrap wrote no catalog.refresh job', catalogJobs.length, 0),
    assertion('the catalog has prints', counts?.prints > 0, true),
  ]
}

/** A readiness read that got an HTTP answer at all (network errors are retried). */
export const answered = (ready) => Number.isInteger(ready?.status)

/** The catalog is servable: web ready and catalog state `available`. */
export const isCatalogAvailable = (ready) => ready?.status === 200 && catalogState(ready) === 'available'

/** R1 after the reset and start: web is ready and the catalog is `not_ready`. */
export function checkR1ReadyAfterReset(ready) {
  return [
    assertion('readiness after the reset answers 200', ready?.status ?? null, 200),
    assertion('readiness after the reset reports catalog not_ready', catalogState(ready), 'not_ready'),
  ]
}

/** R1 after the bootstrap: readiness reached `available` within the bounded wait. */
export function checkR1ReadyAfterBootstrap({ ready, timedOut }) {
  return [
    assertion('readiness after the bootstrap answers 200', ready?.status ?? null, 200),
    assertion('readiness after the bootstrap reports catalog available', catalogState(ready), 'available'),
    assertion('readiness reached available within the bounded wait', Boolean(timedOut), false),
  ]
}

export function checkR1NoOp({ before, after }) {
  return [assertion('a second bootstrap is a no-op without an audit', after?.imports, before?.imports)]
}

export function checkR2Discarded({ job, audits, before, after }) {
  return [
    assertion('broken import discarded', job?.state, 'discarded'),
    assertion('every attempt used', job?.attempt, MAX_ATTEMPTS),
    assertion('one error per attempt', job?.errors?.length ?? null, MAX_ATTEMPTS),
    assertion('one audit per attempt', audits.length, MAX_ATTEMPTS),
    assertion('every audit failed', audits.map((audit) => audit.status), Array(MAX_ATTEMPTS).fill('failed')),
    assertion('catalog fingerprint unchanged by the failures', after, before),
  ]
}

export function checkR2Retried(snapshot) {
  const { job, audits } = snapshot
  return [
    assertion('retried job completed', job?.state, 'completed'),
    assertion('retry ran one more attempt', job?.attempt, MAX_ATTEMPTS + 1),
    assertion('max_attempts raised to attempt + 1', job?.max_attempts, MAX_ATTEMPTS + 1),
    assertion('one more audit', audits.length, MAX_ATTEMPTS + 1),
    assertion('the last audit completed', audits.at(-1)?.status, 'completed'),
    ...checkNoLeftovers(snapshot),
  ]
}

export function checkR3Cancelled({ job, attemptTriggers, audits }) {
  return [
    assertion('job cancelled', job?.state, 'cancelled'),
    assertion('cancelled_at set', Boolean(job?.cancelled_at), true),
    assertion('job never ran', job?.attempt, 0),
    assertion('its trigger is unscheduled', attemptTriggers.map((row) => row.trigger_name), []),
    assertion('no audit', audits.length, 0),
  ]
}

export function checkR4Drained({ backlog, finals, snapshot }) {
  const { job, audits } = snapshot
  return [
    assertion('backlog had queued work', backlog.length > 0, true),
    assertion('every backlog job finished', finals.filter((row) => !isFinal(row)).map((row) => row.id), []),
    assertion('queued import completed after start', job?.state, 'completed'),
    assertion('queued import ran once', job?.attempt, 1),
    assertion('one completed audit', audits.map((audit) => audit.status), ['completed']),
    ...checkNoLeftovers(snapshot),
  ]
}

/** R5's `jobs list` invocations: every one must exit 0. */
export const LIST_CASES = [
  { name: 'list', args: ['list'] },
  { name: 'list --queue catalog_refresh', args: ['list', '--queue', 'catalog_refresh'] },
  { name: 'list --state completed', args: ['list', '--state', 'completed'] },
  { name: 'list --queue catalog_refresh --state cancelled', args: ['list', '--queue', 'catalog_refresh', '--state', 'cancelled'] },
]

/**
 * R5's documented exit-2 cases (design Decision 12): retry and cancel of a missing job, an
 * ineligible job, and a job of another kind, plus run-schedule of an unknown name. A case
 * whose job is not present on this stack is listed in `skipped`.
 */
export function exitTwoCases({ missingId, completed, cancelled, other }) {
  const cases = [
    { name: 'retry a missing job', args: ['retry', String(missingId)], jobId: null },
    { name: 'cancel a missing job', args: ['cancel', String(missingId)], jobId: null },
    { name: 'run-schedule an unknown name', args: ['run-schedule', 'no-such-schedule'], jobId: null },
  ]
  const skipped = []
  const add = (job, label, commands) => {
    if (!job) {
      skipped.push(label)
      return
    }
    for (const command of commands) {
      cases.push({ name: `${command} a ${label}`, args: [command, String(job.id)], jobId: job.id })
    }
  }
  add(completed, 'completed catalog.refresh job', ['retry', 'cancel'])
  add(cancelled, 'cancelled catalog.refresh job', ['retry', 'cancel'])
  add(other, 'job of another kind', ['retry', 'cancel'])
  return { cases, skipped }
}

// ---------------------------------------------------------------------------
// Scenarios
// ---------------------------------------------------------------------------

const buildFlag = (noBuild) => (noBuild ? ['--no-build'] : [])

async function expectExit(ctx, scenario, name, args, expected) {
  const result = await ctx.target(scenario.record.scenario, name, args)
  scenario.check(assertion(`${[name.replace('target:', ''), ...args].join(' ')} exits ${expected}`, result.status, expected))
  return result.status === expected
}

async function waitForWorker(ctx) {
  return waitFor(() => ctx.db.schedulerInstances(), (rows) => rows.some((row) => row.current), {
    timeoutMs: 180_000,
    intervalMs: 2000,
    description: 'a worker scheduler check-in',
    retryErrors: true,
  })
}

/**
 * Polls `ctx.readiness()` until `predicate` holds, retrying network errors, for at most
 * `timeoutMs`. Returns `{ ready, attempts, elapsedMs }`, or `{ ready, attempts, timedOut: true }`
 * with the last read when the wait runs out.
 */
export async function pollReadiness(ctx, predicate, { timeoutMs, description }) {
  try {
    const result = await waitFor(() => ctx.readiness(), predicate, {
      timeoutMs,
      intervalMs: READINESS_INTERVAL_MS,
      description,
      retryErrors: true,
      ...(ctx.sleep ? { sleep: ctx.sleep } : {}),
      ...(ctx.now ? { now: ctx.now } : {}),
    })
    return { ready: result.value, attempts: result.attempts, elapsedMs: result.elapsedMs }
  } catch (error) {
    if (!(error instanceof PollTimeoutError)) throw error
    return { ready: error.last ?? null, attempts: error.attempts, timedOut: true }
  }
}

const waitForFinal = (ctx, id, timeoutMs) =>
  waitFor(() => ctx.db.job(id), isFinal, { timeoutMs, intervalMs: 2000, description: `job ${id} to finish` })

async function runStep(ctx, id, description, body) {
  const scenario = ctx.evidence.scenario(id, description)
  try {
    await body(scenario)
  } catch (error) {
    scenario.fail(error)
  }
  return scenario.finish()
}

export function runR1(ctx, { allowReset, noBuild }) {
  return runStep(ctx, 'R1', 'reset and re-bootstrap', async (scenario) => {
    if (!allowReset) throw new Error('R1 runs pnpm target:reset, which deletes the target volumes; pass --allow-reset')
    if (!(await expectExit(ctx, scenario, 'target:reset', buildFlag(noBuild), 0))) throw new Error('reset failed')
    scenario.observe('worker', (await waitForWorker(ctx)).value)
    const reset = await ctx.db.catalogCounts()
    scenario.observe('afterReset', reset)
    scenario.check(checkR1Reset({ counts: reset }))
    // A fresh web process has no cached catalog state, so the first answer is current.
    const readyAfterReset = await pollReadiness(ctx, answered, {
      timeoutMs: READINESS_RESPONSE_TIMEOUT_MS,
      description: 'a /health/ready answer after the reset',
    })
    scenario.observe('readinessAfterReset', readyAfterReset)
    scenario.check(checkR1ReadyAfterReset(readyAfterReset.ready))

    if (!(await expectExit(ctx, scenario, 'target:catalog-bootstrap', buildFlag(noBuild), 0))) throw new Error('bootstrap failed')
    const [audits, catalogJobs, counts] = await Promise.all([
      ctx.db.importAudits(),
      ctx.db.jobsAfter(0, { queue: CATALOG_QUEUE }),
      ctx.db.catalogCounts(),
    ])
    scenario.observe('afterBootstrap', { audits, counts })
    scenario.check(checkR1Bootstrapped({ audits, catalogJobs, counts }))
    // Web may serve its cached not_ready for up to one cache lifetime after the bootstrap commits.
    const readyAfterBootstrap = await pollReadiness(ctx, isCatalogAvailable, {
      timeoutMs: READY_AFTER_BOOTSTRAP_TIMEOUT_MS,
      description: 'readiness to report catalog available after the bootstrap',
    })
    scenario.observe('readinessAfterBootstrap', readyAfterBootstrap)
    scenario.check(checkR1ReadyAfterBootstrap(readyAfterBootstrap))

    await expectExit(ctx, scenario, 'target:catalog-bootstrap', buildFlag(noBuild), 0)
    const again = await ctx.db.catalogCounts()
    scenario.observe('afterSecondBootstrap', again)
    scenario.check(checkR1NoOp({ before: counts, after: again }))
  })
}

export function runR2(ctx, { timeoutMs }) {
  return runStep(ctx, 'R2', 'failed import, fix the file, jobs retry', async (scenario) => {
    scenario.check(checkPreconditions(await readPreconditions(ctx)))
    const inputs = prepareInputs()
    const broken = writeInputFile(BROKEN_CARDS, BROKEN_CARDS_CONTENT)
    scenario.observe('inputs', { cards: broken.container, sets: inputs.sets })
    const before = await ctx.db.catalogFingerprint()

    const maxId = await ctx.db.maxJobId()
    if (!(await expectExit(ctx, scenario, 'target:catalog-sync', catalogSyncArgs({ force: true, fromFile: broken.container, setsFromFile: inputs.sets }), 0))) {
      throw new Error('catalog-sync failed')
    }
    const id = (await newJobAfter(ctx.db, maxId)).id
    scenario.observe('jobId', id)
    scenario.step(`wait for job ${id} to exhaust its attempts`)
    await waitForFinal(ctx, id, timeoutMs)
    const discarded = await jobSnapshot(ctx.db, id)
    const after = await ctx.db.catalogFingerprint()
    scenario.observe('discarded', discarded)
    scenario.check(checkR2Discarded({ job: discarded.job, audits: discarded.audits, before, after }))

    scenario.step('replace the broken file with the committed seed copy')
    replaceInputFile(BROKEN_CARDS, DEFAULT_CARDS_INPUT)
    if (!(await expectExit(ctx, scenario, 'target:jobs', ['retry', String(id)], 0))) throw new Error('retry failed')
    scenario.observe('afterRetryCommand', await ctx.db.job(id))
    await waitForFinal(ctx, id, timeoutMs)
    const retried = await jobSnapshot(ctx.db, id)
    scenario.observe('retried', retried)
    scenario.check(checkR2Retried(retried))
  })
}

export function runR3(ctx) {
  return runStep(ctx, 'R3', 'cancel a queued job while the stack is stopped', async (scenario) => {
    const inputs = prepareInputs()
    const maxId = await ctx.db.maxJobId()
    if (!(await expectExit(ctx, scenario, 'target:stop', [], 0))) throw new Error('stop failed')
    // catalog-sync's one-shot container starts target-db again; the worker stays down.
    if (!(await expectExit(ctx, scenario, 'target:catalog-sync', catalogSyncArgs({ force: true, fromFile: inputs.cards, setsFromFile: inputs.sets }), 0))) {
      throw new Error('catalog-sync failed')
    }
    const id = (await newJobAfter(ctx.db, maxId)).id
    scenario.observe('jobId', id)
    const queued = await jobSnapshot(ctx.db, id)
    scenario.observe('queued', queued)
    scenario.check(checkF1Queued(queued))

    await expectExit(ctx, scenario, 'target:jobs', ['cancel', String(id)], 0)
    const cancelled = await jobSnapshot(ctx.db, id)
    scenario.observe('cancelled', cancelled)
    scenario.check(checkR3Cancelled(cancelled))

    await expectExit(ctx, scenario, 'target:jobs', ['cancel', String(id)], 2)
    await expectExit(ctx, scenario, 'target:jobs', ['retry', String(id)], 2)
    scenario.check(assertion('job stays cancelled', (await ctx.db.job(id))?.state, 'cancelled'))
  })
}

export function runR4(ctx, { noBuild, timeoutMs }) {
  return runStep(ctx, 'R4', 'worker downtime: a backlog drains on start', async (scenario) => {
    const inputs = prepareInputs()
    const maxId = await ctx.db.maxJobId()
    if (!(await expectExit(ctx, scenario, 'target:stop', [], 0))) throw new Error('stop failed')
    if (!(await expectExit(ctx, scenario, 'target:catalog-sync', catalogSyncArgs({ force: true, fromFile: inputs.cards, setsFromFile: inputs.sets }), 0))) {
      throw new Error('catalog-sync failed')
    }
    const id = (await newJobAfter(ctx.db, maxId)).id
    const backlog = await ctx.db.incompleteJobs()
    scenario.observe('jobId', id)
    scenario.observe('backlog', backlog)
    scenario.check(assertion('queued import waits as available', backlog.find((job) => job.id === id)?.state ?? null, 'available'))

    if (!(await expectExit(ctx, scenario, 'target:start', buildFlag(noBuild), 0))) throw new Error('start failed')
    const finals = []
    for (const job of backlog) {
      finals.push((await waitForFinal(ctx, job.id, timeoutMs)).value)
    }
    const snapshot = await jobSnapshot(ctx.db, id)
    scenario.observe('finals', finals)
    scenario.observe('final', snapshot)
    scenario.check(checkR4Drained({ backlog, finals, snapshot }))
  })
}

export function runR5(ctx) {
  return runStep(ctx, 'R5', 'jobs list, filters, and exit-2 cases', async (scenario) => {
    for (const item of LIST_CASES) {
      await expectExit(ctx, scenario, 'target:jobs', item.args, 0)
    }
    scenario.observe('jobCounts', await ctx.db.jobCounts())

    const [maxId, completed, cancelled, other] = await Promise.all([
      ctx.db.maxJobId(),
      ctx.db.latestJob({ kind: 'catalog.refresh', states: ['completed'] }),
      ctx.db.latestJob({ kind: 'catalog.refresh', states: ['cancelled'] }),
      ctx.db.jobOtherThanKinds(RECOVERABLE_KINDS),
    ])
    const { cases, skipped } = exitTwoCases({ missingId: maxId + 1000, completed, cancelled, other })
    scenario.observe('skippedCases', skipped)
    for (const item of cases) {
      const before = item.jobId ? await ctx.db.job(item.jobId) : null
      await expectExit(ctx, scenario, 'target:jobs', item.args, 2)
      if (item.jobId) {
        const after = await ctx.db.job(item.jobId)
        scenario.check(assertion(`${item.name} leaves the job unchanged`, after, before))
      }
    }
  })
}

export async function main(argv, { contextFactory = createContext } = {}) {
  const parsed = parseOptions(argv, SPEC)
  if (parsed.error) return usageError(parsed.error, USAGE)
  const { scenarios, options } = parsed
  if (scenarios.includes('R1') && !options['allow-reset']) {
    return usageError('R1 runs pnpm target:reset, which deletes the target volumes; pass --allow-reset or omit R1', USAGE)
  }
  const ctx = contextFactory({ script: 'recovery-rehearsal', run: options.run })
  const timeoutMs = minutes(options['timeout-minutes'] ?? 20)
  const noBuild = Boolean(options['no-build'])
  for (const id of scenarios) {
    if (id === 'R1') await runR1(ctx, { allowReset: true, noBuild })
    if (id === 'R2') await runR2(ctx, { timeoutMs })
    if (id === 'R3') await runR3(ctx)
    if (id === 'R4') await runR4(ctx, { noBuild, timeoutMs })
    if (id === 'R5') await runR5(ctx)
  }
  const summary = ctx.evidence.finish({ task: '6.4', script: 'recovery-rehearsal' })
  process.exitCode = summary.passed ? 0 : 1
  return summary
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main(process.argv.slice(2)).catch((error) => {
    console.error(error instanceof Error ? error.message : error)
    process.exitCode = 1
  })
}
