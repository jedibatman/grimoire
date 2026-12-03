// Arguments, guards, and the checked-in plan of the glossary perf client (../perf.mjs).
// Pure apart from reading the plan file; unit-tested in ../glossary-perf.test.mjs.
import { readFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { parseArgs } from 'node:util'

import { VALIDATE_PROFILE } from '../../../stack/stack.mjs'
import { requireTmpOut, selectWorkloads, validateOrigin } from '../../lib/cli.mjs'
import { PERF_PROJECT } from '../../lib/docker.mjs'

/** `scripts/perf/glossary`: the client and its workloads. */
export const GLOSSARY_PERF_DIRECTORY = resolve(dirname(fileURLToPath(import.meta.url)), '..')

export const USAGE =
  'usage: perf.mjs --out <perf.json> [--workloads <workloads.json>] [--only id,id] [--allow-unlimited] [--max-load 5] ' +
  '[--project grimoire-validate] [--base-url <grimoire-validate web origin>]'

/** The default 1-minute load ceiling, chosen for the 14-core development machine. */
export const DEFAULT_MAX_LOAD = 5

/** Workloads measured on one warm session with the house latency shape. */
export const LATENCY_KINDS = new Set(['list', 'search', 'detail-repeat', 'detail-spread', 'detail-no-examples'])
/** Workloads that restart web and time the first read. */
export const RESTART_KINDS = new Set(['first-list', 'first-detail'])

/** Environment variables that name a Compose project; when set, each must name the perf project. */
export const PROJECT_VARIABLES = ['COMPOSE_PROJECT_NAME', 'GRIMOIRE_PROJECT']

/**
 * Throws unless `project`, and every project variable set in `env`, is `grimoire-validate`.
 * The client signs users in and restarts web, so it never reaches the day-to-day
 * `grimoire-app` project, which holds the owner's real data.
 */
export function requirePerfProject(project, env = {}) {
  const named = [['--project', project], ...PROJECT_VARIABLES.map((name) => [name, env[name]]).filter(([, value]) => value !== undefined && value !== '')]
  for (const [source, value] of named) {
    if (value !== PERF_PROJECT) {
      throw new Error(`Refusing Compose project ${JSON.stringify(String(value))} from ${source}: the glossary performance client runs only against ${PERF_PROJECT}.`)
    }
  }
  return PERF_PROJECT
}

/** A positive `--max-load`; throws otherwise. */
export function parseMaxLoad(text) {
  if (!/^[0-9]+(\.[0-9]+)?$/u.test(String(text)) || !(Number(text) > 0)) {
    throw new Error(`--max-load ${JSON.stringify(String(text))} is not a positive number.`)
  }
  return Number(text)
}

const isPositiveInteger = (value) => Number.isInteger(value) && value >= 1
const isNonEmptyStrings = (value) => Array.isArray(value) && value.length > 0 && value.every((item) => typeof item === 'string' && item.trim() !== '')

/** Problems with a plan: the house latency shape, known kinds, budgets, and each kind's inputs. */
export function planProblems(plan) {
  const problems = []
  if (!Number.isInteger(plan?.warmups) || plan.warmups < 0) {
    problems.push('warmups must be a non-negative integer')
  }
  for (const key of ['repetitions', 'requestsPerRepetition', 'readinessTimeoutMs', 'loadWaitMs']) {
    if (!isPositiveInteger(plan?.[key])) {
      problems.push(`${key} must be a positive integer`)
    }
  }
  if (JSON.stringify(plan?.concurrency) !== '[1]') {
    problems.push('concurrency must be [1]: one browser session reads at a time')
  }
  const ids = new Set()
  for (const workload of plan?.workloads ?? []) {
    const id = String(workload.id)
    if (ids.has(workload.id)) {
      problems.push(`workload ${id} is repeated`)
    }
    ids.add(workload.id)
    if (!LATENCY_KINDS.has(workload.kind) && !RESTART_KINDS.has(workload.kind)) {
      problems.push(`workload ${id} has unknown kind ${String(workload.kind)}`)
      continue
    }
    if (!isPositiveInteger(workload.budgetMs)) {
      problems.push(`workload ${id} needs a positive integer budgetMs`)
    }
    if (workload.expectStatus !== 200) {
      problems.push(`workload ${id} needs expectStatus 200`)
    }
    if (workload.gated !== undefined && typeof workload.gated !== 'boolean') {
      problems.push(`workload ${id} has a non-boolean gated`)
    }
    if (workload.kind === 'search' && !isNonEmptyStrings(workload.queries)) {
      problems.push(`workload ${id} needs a non-empty queries list`)
    }
    if (workload.kind === 'detail-repeat' && !isNonEmptyStrings(workload.mechanics)) {
      problems.push(`workload ${id} needs a non-empty mechanics list`)
    }
    if (RESTART_KINDS.has(workload.kind) && !isPositiveInteger(workload.rounds)) {
      problems.push(`workload ${id} needs a positive integer rounds`)
    }
    if (workload.kind === 'first-detail' && (typeof workload.mechanic !== 'string' || workload.mechanic.trim() === '')) {
      problems.push(`workload ${id} needs a fixed mechanic, so no list read warms the snapshot first`)
    }
  }
  if (ids.size === 0) {
    problems.push('the plan has no workloads')
  }
  return problems
}

/**
 * Parses `argv` and checks it against `env` before anything reaches Docker or the network.
 * Returns `{ out, baseUrl, project, workloadsPath, plan, workloads, allowUnlimited, maxLoad }`;
 * throws a usage error otherwise.
 */
export function parseOptions(argv, env = {}, { cwd = process.cwd() } = {}) {
  const { values } = parseArgs({
    args: argv,
    options: {
      workloads: { type: 'string', default: join(GLOSSARY_PERF_DIRECTORY, 'workloads.json') },
      out: { type: 'string' },
      'base-url': { type: 'string', default: VALIDATE_PROFILE.issuer },
      project: { type: 'string', default: PERF_PROJECT },
      only: { type: 'string' },
      'allow-unlimited': { type: 'boolean', default: false },
      'max-load': { type: 'string', default: String(DEFAULT_MAX_LOAD) },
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
  const maxLoad = parseMaxLoad(values['max-load'])
  const workloadsPath = resolve(cwd, values.workloads)
  const plan = JSON.parse(readFileSync(workloadsPath, 'utf8'))
  const problems = planProblems(plan)
  if (problems.length > 0) {
    throw new Error(`${workloadsPath} is not a valid glossary plan:\n  - ${problems.join('\n  - ')}`)
  }
  const workloads = selectWorkloads(plan.workloads, values.only)
  return { out, baseUrl, project, workloadsPath, plan, workloads, allowUnlimited: values['allow-unlimited'], maxLoad }
}
