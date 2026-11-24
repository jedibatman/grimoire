// Arguments, the project refusal, and the checked-in plan for the deck performance client
// (../perf.mjs). Pure; unit-tested in ../decks-perf.test.mjs.
import { readFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { parseArgs } from 'node:util'

import { PROTECTED_PROJECT, VALIDATE_PROFILE } from '../../../stack/stack.mjs'
import { requireTmpOut, selectWorkloads, validateOrigin } from '../../lib/cli.mjs'
import { PERF_PROJECT } from '../../lib/docker.mjs'

/** `scripts/perf/decks`: the client, its workloads, and its fixture query. */
export const DECKS_PERF_DIRECTORY = resolve(dirname(fileURLToPath(import.meta.url)), '..')

export const USAGE =
  'usage: perf.mjs --out <perf.json> [--only id,id] [--allow-unlimited] [--keep-fixture] ' +
  '[--project grimoire-validate] [--base-url <grimoire-validate web origin>]'

/** The workload kinds requestSource knows, each one Decision 16 budget. */
export const WORKLOAD_KINDS = new Set(['workspace-read', 'preview', 'apply', 'entry-quantity'])
export const LIST_NAMES = new Set(['short', 'long'])

/** Environment variables that name a Compose project; when set, each must name the perf project. */
export const PROJECT_VARIABLES = ['COMPOSE_PROJECT_NAME', 'GRIMOIRE_PROJECT']

export function loadJson(path) {
  return JSON.parse(readFileSync(path, 'utf8'))
}

/**
 * Throws unless `project`, and every project variable set in `env`, is `grimoire-validate`.
 * The client signs users in, creates decks, and reads the catalog, so it never reaches the
 * day-to-day `grimoire-app` project or the protected `grimoire` project.
 */
export function requirePerfProject(project, env = {}) {
  const named = [['--project', project], ...PROJECT_VARIABLES.map((name) => [name, env[name]]).filter(([, value]) => value !== undefined && value !== '')]
  for (const [source, value] of named) {
    if (value === PERF_PROJECT) {
      continue
    }
    const protectedNote = value === PROTECTED_PROJECT ? `; ${PROTECTED_PROJECT} is the protected project and is never used` : ''
    throw new Error(
      `Refusing Compose project ${JSON.stringify(String(value))} from ${source}: the deck performance client runs only against ${PERF_PROJECT}${protectedNote}.`,
    )
  }
  return PERF_PROJECT
}

/** Problems with a plan: the Decision 16 client shape, known kinds, positive budgets, and its fixture. */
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
  if (JSON.stringify(plan?.concurrency) !== '[1]') {
    problems.push('concurrency must be [1]: the deck workloads share decks and run one request at a time')
  }
  for (const key of ['workspaceEntries', 'shortListLines', 'longListLines']) {
    if (!Number.isInteger(plan?.fixture?.[key]) || plan.fixture[key] < 1) {
      problems.push(`fixture.${key} must be a positive integer`)
    }
  }
  const ids = new Set()
  for (const workload of plan?.workloads ?? []) {
    if (ids.has(workload.id)) {
      problems.push(`workload ${String(workload.id)} is repeated`)
    }
    ids.add(workload.id)
    if (!WORKLOAD_KINDS.has(workload.kind)) {
      problems.push(`workload ${String(workload.id)} has unknown kind ${String(workload.kind)}`)
    }
    if (!Number.isInteger(workload.budgetMs) || workload.budgetMs < 1) {
      problems.push(`workload ${String(workload.id)} needs a positive integer budgetMs`)
    }
    if (!Number.isInteger(workload.expectStatus)) {
      problems.push(`workload ${String(workload.id)} needs an integer expectStatus`)
    }
    if (workload.kind === 'preview' && !LIST_NAMES.has(workload.list)) {
      problems.push(`workload ${String(workload.id)} names unknown list ${String(workload.list)}`)
    }
  }
  if (ids.size === 0) {
    problems.push('the plan has no workloads')
  }
  return problems
}

/** Requests one workload sends, warm-ups included. */
export function requestCount(plan) {
  return plan.warmups + plan.repetitions * plan.requestsPerRepetition * plan.concurrency.length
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
      workloads: { type: 'string', default: join(DECKS_PERF_DIRECTORY, 'workloads.json') },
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
    throw new Error(`${workloadsPath} is not a valid deck plan:\n  - ${problems.join('\n  - ')}`)
  }
  return {
    out,
    baseUrl,
    project,
    workloadsPath,
    plan,
    workloads: selectWorkloads(plan.workloads, values.only),
    allowUnlimited: values['allow-unlimited'],
    keepFixture: values['keep-fixture'],
  }
}
