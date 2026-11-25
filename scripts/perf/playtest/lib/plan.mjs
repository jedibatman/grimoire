// Arguments, the project refusal, and the checked-in plan for the playtest resource client
// (../perf.mjs). Pure apart from reading the plan file; unit-tested in ../playtest-perf.test.mjs.
import { readFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { parseArgs } from 'node:util'

import { PROTECTED_PROJECT, VALIDATE_PROFILE } from '../../../stack/stack.mjs'
import { requireTmpOut, selectWorkloads, validateOrigin } from '../../lib/cli.mjs'
import { PERF_PROJECT } from '../../lib/docker.mjs'

/** `scripts/perf/playtest`: the client, its workloads, and its fixture files. */
export const PLAYTEST_PERF_DIRECTORY = resolve(dirname(fileURLToPath(import.meta.url)), '..')

export const USAGE =
  'usage: perf.mjs --out <perf.json> [--workloads <workloads.json>] [--only id,id] [--allow-unlimited] [--keep-fixture] ' +
  '[--project grimoire-validate] [--base-url <grimoire-validate web origin>]'

/** Latency workload kinds, each one Decision 17 budget. */
export const LATENCY_KINDS = new Set(['readiness', 'start', 'action', 'read'])
/** Every workload kind the client knows. */
export const WORKLOAD_KINDS = new Set([...LATENCY_KINDS, 'memory'])

/** Environment variables that name a Compose project; when set, each must name the perf project. */
export const PROJECT_VARIABLES = ['COMPOSE_PROJECT_NAME', 'GRIMOIRE_PROJECT']

export function loadJson(path) {
  return JSON.parse(readFileSync(path, 'utf8'))
}

/**
 * Throws unless `project`, and every project variable set in `env`, is `grimoire-validate`.
 * The client signs users in, writes a catalog row, ruleset and banlist rows, and decks, and
 * starts sessions, so it never reaches the day-to-day `grimoire-app` project, which holds the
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
      `Refusing Compose project ${JSON.stringify(String(value))} from ${source}: the playtest performance client runs only against ${PERF_PROJECT}${protectedNote}.`,
    )
  }
  return PERF_PROJECT
}

const isPositiveInteger = (value) => Number.isInteger(value) && value >= 1

/** Problems with one memory workload against the plan's session caps. */
function memoryProblems(workload, caps) {
  const problems = []
  const id = String(workload.id)
  for (const key of ['sessions', 'steps', 'budgetMiB', 'samples', 'maxCommandsPerSession']) {
    if (!isPositiveInteger(workload[key])) {
      problems.push(`workload ${id} needs a positive integer ${key}`)
    }
  }
  for (const key of ['sampleGapMs', 'settleMs']) {
    if (!Number.isInteger(workload[key]) || workload[key] < 0) {
      problems.push(`workload ${id} needs a non-negative integer ${key}`)
    }
  }
  if (isPositiveInteger(workload.sessions) && isPositiveInteger(caps?.global) && workload.sessions > caps.global) {
    problems.push(`workload ${id} asks for ${String(workload.sessions)} sessions, over the global cap of ${String(caps.global)}`)
  }
  // One command adds at most 26 log entries: the human action and an AI budget of 25 steps.
  if (isPositiveInteger(workload.steps) && isPositiveInteger(workload.maxCommandsPerSession) && workload.maxCommandsPerSession < workload.steps / 26) {
    problems.push(`workload ${id} cannot reach ${String(workload.steps)} steps in ${String(workload.maxCommandsPerSession)} commands`)
  }
  return problems
}

/** Problems with a plan: the Decision 17 client shape, the caps, known kinds, budgets, and the fixture. */
export function planProblems(plan) {
  const problems = []
  if (!Number.isInteger(plan?.warmups) || plan.warmups < 0) {
    problems.push('warmups must be a non-negative integer')
  }
  for (const key of ['repetitions', 'requestsPerRepetition']) {
    if (!isPositiveInteger(plan?.[key])) {
      problems.push(`${key} must be a positive integer`)
    }
  }
  if (JSON.stringify(plan?.concurrency) !== '[1]') {
    problems.push('concurrency must be [1]: one browser session drives one table at a time')
  }
  for (const key of ['perUser', 'global']) {
    if (!isPositiveInteger(plan?.caps?.[key])) {
      problems.push(`caps.${key} must be a positive integer`)
    }
  }
  if (plan?.fixture?.decksPerUser !== 4) {
    problems.push('fixture.decksPerUser must be 4: a table is the human deck and three opponents')
  }
  if (!isPositiveInteger(plan?.fixture?.mainboardIslands)) {
    problems.push('fixture.mainboardIslands must be a positive integer')
  }
  const ids = new Set()
  for (const workload of plan?.workloads ?? []) {
    const id = String(workload.id)
    if (ids.has(workload.id)) {
      problems.push(`workload ${id} is repeated`)
    }
    ids.add(workload.id)
    if (!WORKLOAD_KINDS.has(workload.kind)) {
      problems.push(`workload ${id} has unknown kind ${String(workload.kind)}`)
      continue
    }
    if (workload.kind === 'memory') {
      problems.push(...memoryProblems(workload, plan.caps))
      continue
    }
    if (!isPositiveInteger(workload.budgetMs)) {
      problems.push(`workload ${id} needs a positive integer budgetMs`)
    }
    if (!Number.isInteger(workload.expectStatus)) {
      problems.push(`workload ${id} needs an integer expectStatus`)
    }
  }
  if (ids.size === 0) {
    problems.push('the plan has no workloads')
  }
  return problems
}

/** Requests one latency workload sends, warm-ups included. */
export function requestCount(plan) {
  return plan.warmups + plan.repetitions * plan.requestsPerRepetition * plan.concurrency.length
}

/**
 * Fixture users the selected workloads need: one for the latency workloads, and for a memory
 * workload enough that no user goes over the per-user cap.
 */
export function usersNeeded(plan, workloads) {
  let users = 1
  for (const workload of workloads) {
    if (workload.kind === 'memory') {
      users = Math.max(users, Math.ceil(workload.sessions / plan.caps.perUser))
    }
  }
  return users
}

/** How `sessions` sessions spread over users at `perUser` each: `[3, 3, 3, 3, 3, 1]` for 16 at 3. */
export function sessionSpread(sessions, perUser) {
  const spread = []
  for (let left = sessions; left > 0; left -= perUser) {
    spread.push(Math.min(perUser, left))
  }
  return spread
}

/**
 * Parses `argv` and checks it against `env` before anything reaches Docker or the network.
 * `--out` must resolve inside the repository's ignored `.tmp/` directory.
 * Returns `{ out, baseUrl, project, workloadsPath, plan, workloads, users, allowUnlimited, keepFixture }`;
 * throws a usage error otherwise.
 */
export function parseOptions(argv, env = {}, { cwd = process.cwd() } = {}) {
  const { values } = parseArgs({
    args: argv,
    options: {
      workloads: { type: 'string', default: join(PLAYTEST_PERF_DIRECTORY, 'workloads.json') },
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
  const workloadsPath = resolve(cwd, values.workloads)
  const plan = loadJson(workloadsPath)
  const problems = planProblems(plan)
  if (problems.length > 0) {
    throw new Error(`${workloadsPath} is not a valid playtest plan:\n  - ${problems.join('\n  - ')}`)
  }
  const workloads = selectWorkloads(plan.workloads, values.only)
  return {
    out,
    baseUrl,
    project,
    workloadsPath,
    plan,
    workloads,
    users: usersNeeded(plan, workloads),
    allowUnlimited: values['allow-unlimited'],
    keepFixture: values['keep-fixture'],
  }
}
