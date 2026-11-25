// Arguments, the project refusal, and the checked-in plan for the analytics performance client
// (../perf.mjs). Pure apart from reading the plan file; unit-tested in ../analytics-perf.test.mjs.
import { readFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { parseArgs } from 'node:util'

import { PROTECTED_PROJECT, VALIDATE_PROFILE } from '../../../stack/stack.mjs'
import { requireTmpOut, selectWorkloads, validateOrigin } from '../../lib/cli.mjs'
import { PERF_PROJECT } from '../../lib/docker.mjs'

/** `scripts/perf/analytics`: the client, its workloads, and its fixture SQL. */
export const ANALYTICS_PERF_DIRECTORY = resolve(dirname(fileURLToPath(import.meta.url)), '..')
/** The collection client's synthetic owner, reused as the base fixture so both clients measure one collection. */
export const BASE_FIXTURE = resolve(ANALYTICS_PERF_DIRECTORY, '..', 'collection', 'fixture.sql')

export const USAGE =
  'usage: perf.mjs --out <perf.json> [--workloads <workloads.json>] [--only id,id] [--allow-unlimited] [--keep-fixture] ' +
  '[--project grimoire-validate] [--base-url <grimoire-validate web origin>]'

/** The workload kinds requestSource knows. */
export const WORKLOAD_KINDS = new Set(['update-quantity', 'create', 'delete', 'dashboard', 'event'])
/** Kinds that change the collection, so the capture subscriber runs once per request. */
export const MUTATION_KINDS = new Set(['update-quantity', 'create', 'delete'])
/** What a workload's budget judges: the request's latency, or the elapsed time its capture logs. */
export const MEASURES = new Set(['request', 'capture'])
/** The capture sources a collection mutation's capture logs (design Decision 5). */
export const CAPTURE_SOURCES = new Set(['collection_create', 'collection_update', 'collection_delete'])
/** The group sets an update-quantity workload draws from. */
export const GROUP_SETS = new Set(['base', 'extension'])

/** Environment variables that name a Compose project; when set, each must name the perf project. */
export const PROJECT_VARIABLES = ['COMPOSE_PROJECT_NAME', 'GRIMOIRE_PROJECT']

export function loadJson(path) {
  return JSON.parse(readFileSync(path, 'utf8'))
}

/**
 * Throws unless `project`, and every project variable set in `env`, is `grimoire-validate`.
 * The client signs a user in, grants it premium, and inserts and deletes collection and
 * analytics rows, so it never reaches the day-to-day `grimoire-app` project, which holds the
 * owner's real data, or the protected `grimoire` project.
 */
export function requirePerfProject(project, env = {}) {
  const named = [['--project', project], ...PROJECT_VARIABLES.map((name) => [name, env[name]]).filter(([, value]) => value !== undefined && value !== '')]
  for (const [source, value] of named) {
    if (value === PERF_PROJECT) {
      continue
    }
    const protectedNote = value === PROTECTED_PROJECT ? `; ${PROTECTED_PROJECT} is the protected project and is never used` : ''
    throw new Error(
      `Refusing Compose project ${JSON.stringify(String(value))} from ${source}: the analytics performance client runs only against ${PERF_PROJECT}${protectedNote}.`,
    )
  }
  return PERF_PROJECT
}

/** Requests one workload sends, warm-ups included. */
export function requestCount(plan) {
  return plan.warmups + plan.repetitions * plan.requestsPerRepetition * plan.concurrency.length
}

/** The number of groups each update-quantity set offers. */
export function groupSetSizes(fixture) {
  return { base: fixture.baseGroups, extension: fixture.captureGroups - fixture.baseGroups }
}

/** Problems with a plan: the Decision 18 client shape, known kinds and measures, positive budgets, and its fixture. */
export function planProblems(plan) {
  const problems = []
  if (!Number.isInteger(plan?.warmups) || plan.warmups < 0) {
    problems.push('warmups must be a non-negative integer')
  }
  for (const key of ['repetitions', 'requestsPerRepetition']) {
    if (!Number.isInteger(plan?.[key]) || plan[key] < 1) {
      problems.push(`${key} must be a positive integer`)
    }
  }
  const levels = plan?.concurrency
  if (!Array.isArray(levels) || !levels.includes(1) || !levels.every((level) => Number.isInteger(level) && level >= 1) || new Set(levels).size !== levels.length) {
    problems.push('concurrency must list distinct positive integers including 1, the level budgets judge')
  }
  if (!Number.isInteger(plan?.gapMs) || plan.gapMs < 0) {
    problems.push('gapMs must be a non-negative integer')
  }
  for (const key of ['baseGroups', 'baseCopies', 'captureGroups', 'snapshots']) {
    if (!Number.isInteger(plan?.fixture?.[key]) || plan.fixture[key] < 1) {
      problems.push(`fixture.${key} must be a positive integer`)
    }
  }
  if (Number.isInteger(plan?.fixture?.captureGroups) && plan.fixture.captureGroups <= plan.fixture.baseGroups) {
    problems.push('fixture.captureGroups must exceed fixture.baseGroups')
  }
  const sizes = plan?.fixture ? groupSetSizes(plan.fixture) : {}
  const needed = problems.length === 0 ? requestCount(plan) : 0
  const ids = new Set()
  for (const workload of plan?.workloads ?? []) {
    const id = String(workload.id)
    if (ids.has(workload.id)) {
      problems.push(`workload ${id} is repeated`)
    }
    ids.add(workload.id)
    if (!WORKLOAD_KINDS.has(workload.kind)) {
      problems.push(`workload ${id} has unknown kind ${String(workload.kind)}`)
    }
    if (!MEASURES.has(workload.measure)) {
      problems.push(`workload ${id} has unknown measure ${String(workload.measure)}`)
    } else if (workload.measure === 'capture' && !MUTATION_KINDS.has(workload.kind)) {
      problems.push(`workload ${id} measures a capture, but ${String(workload.kind)} does not change the collection`)
    }
    if (!Number.isInteger(workload.budgetMs) || workload.budgetMs < 1) {
      problems.push(`workload ${id} needs a positive integer budgetMs`)
    }
    if (!Number.isInteger(workload.expectStatus)) {
      problems.push(`workload ${id} needs an integer expectStatus`)
    }
    if (MUTATION_KINDS.has(workload.kind)) {
      const sources = workload.captureSources
      if (!Array.isArray(sources) || sources.length === 0 || !sources.every((source) => CAPTURE_SOURCES.has(source))) {
        problems.push(`workload ${id} needs captureSources from ${[...CAPTURE_SOURCES].join(', ')}`)
      }
      const counts = workload.captureGroupCounts
      if (counts !== undefined && (!Array.isArray(counts) || counts.length === 0 || !counts.every((count) => Number.isInteger(count) && count >= 0))) {
        problems.push(`workload ${id} has captureGroupCounts that are not non-negative integers`)
      }
    } else if (workload.captureSources !== undefined || workload.captureGroupCounts !== undefined) {
      problems.push(`workload ${id} does not change the collection, so it may name no capture sources or group counts`)
    }
    if (workload.kind === 'update-quantity') {
      if (!GROUP_SETS.has(workload.groups)) {
        problems.push(`workload ${id} names unknown group set ${String(workload.groups)}`)
      } else if (needed > 0 && sizes[workload.groups] < needed) {
        problems.push(`workload ${id} needs ${String(needed)} distinct groups; the ${String(workload.groups)} set has ${String(sizes[workload.groups])}`)
      }
      if (!Number.isInteger(workload.quantity) || workload.quantity < 1) {
        problems.push(`workload ${id} needs a positive integer quantity`)
      }
    }
  }
  problems.push(...orderProblems(plan?.workloads ?? []))
  if (ids.size === 0) {
    problems.push('the plan has no workloads')
  }
  return problems
}

/** Order problems with a workload list: delete consumes the groups create makes. */
export function orderProblems(workloads) {
  const kinds = workloads.map((workload) => workload.kind)
  const deleteAt = kinds.indexOf('delete')
  const createAt = kinds.indexOf('create')
  return deleteAt !== -1 && (createAt === -1 || deleteAt < createAt) ? ['delete consumes the groups create makes, so create must run before it'] : []
}

/**
 * Parses `argv` and checks it against `env` before anything reaches Docker or the network.
 * `--out` must resolve inside the repository's ignored `.tmp/` directory.
 * Returns `{ out, baseUrl, project, workloadsPath, plan, workloads, allowUnlimited, keepFixture }`;
 * throws a usage error otherwise.
 */
export function parseOptions(argv, env = {}, { cwd = process.cwd() } = {}) {
  const { values } = parseArgs({
    args: argv,
    options: {
      workloads: { type: 'string', default: join(ANALYTICS_PERF_DIRECTORY, 'workloads.json') },
      out: { type: 'string' },
      'base-url': { type: 'string', default: VALIDATE_PROFILE.issuer },
      project: { type: 'string', default: PERF_PROJECT },
      only: { type: 'string' },
      'allow-unlimited': { type: 'boolean', default: false },
      'keep-fixture': { type: 'boolean', default: false },
    },
    strict: true,
    allowPositionals: false,
  })
  if (!values.out) {
    throw new Error(USAGE)
  }
  const out = requireTmpOut(values.out, { cwd })
  const project = requirePerfProject(values.project, env)
  const baseUrl = validateOrigin(values['base-url'])
  const workloadsPath = resolve(values.workloads)
  const plan = loadJson(workloadsPath)
  const problems = planProblems(plan)
  if (problems.length > 0) {
    throw new Error(`${workloadsPath} is not a valid analytics plan:\n  - ${problems.join('\n  - ')}`)
  }
  const workloads = selectWorkloads(plan.workloads, values.only)
  const selected = orderProblems(workloads)
  if (selected.length > 0) {
    throw new Error(`--only ${String(values.only)}: ${selected.join('; ')}.`)
  }
  return {
    out,
    baseUrl,
    project,
    workloadsPath,
    plan,
    workloads,
    allowUnlimited: values['allow-unlimited'],
    keepFixture: values['keep-fixture'],
  }
}
