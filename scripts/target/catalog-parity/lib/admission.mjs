// Read-index admission (migrate-catalog-ingestion-operations design Decision 13). A candidate
// index is admitted only when all three rules pass:
//   1. it removes a measured sequential scan or sort on a budgeted workload;
//   2. the median of the per-repetition concurrency-1 p95s is lower with the index than without;
//   3. the median of three seed bootstrap durations grows by no more than 10% with the index.
// Inputs are two target-explain.mjs reports, two perf.mjs reports, and two duration lists.
// Pure; unit-tested in admission.test.mjs.
import { median, round3 } from './stats.mjs'

export const MAX_BOOTSTRAP_GROWTH = 0.1
export const REQUIRED_REPETITIONS = 3
export const REQUIRED_BOOTSTRAPS = 3

function explainWorkload(report, id) {
  return report?.workloads?.find((workload) => workload.id === id) ?? null
}

function workloadFindings(report, id) {
  return (explainWorkload(report, id)?.findings ?? []).filter((finding) => !finding.background)
}

/**
 * Rule 1. For each workload, the findings present without the index and gone with it, and
 * whether the with-index plans used the candidate. Passes when some budgeted workload lost a
 * finding and its with-index plans used the candidate.
 */
export function scanOrSortRule({ index, workloads, explainWithout, explainWith, budgeted }) {
  const rows = workloads.map((id) => {
    const without = workloadFindings(explainWithout, id)
    const withIndex = workloadFindings(explainWith, id)
    const remaining = new Set(withIndex.map((finding) => finding.signature))
    const earlier = new Set(without.map((finding) => finding.signature))
    const captured = explainWorkload(explainWithout, id) !== null && explainWorkload(explainWith, id) !== null
    return {
      workload: id,
      budgeted: budgeted.has(id),
      captured,
      findingsWithout: without.length,
      findingsWith: withIndex.length,
      removed: without.filter((finding) => !remaining.has(finding.signature)).map((finding) => finding.signature),
      added: withIndex.filter((finding) => !earlier.has(finding.signature)).map((finding) => finding.signature),
      candidateUsed: (explainWorkload(explainWith, id)?.indexesUsed ?? []).includes(index),
    }
  })
  const qualifying = rows.filter((row) => row.budgeted && row.captured && row.removed.length > 0 && row.candidateUsed)
  return { rule: 'removes a measured sequential scan or sort on a budgeted workload', pass: qualifying.length > 0, qualifyingWorkloads: qualifying.map((row) => row.workload), workloads: rows }
}

function c1Repetitions(report, id) {
  const workload = report?.workloads?.find((candidate) => candidate.id === id)
  const c1 = workload?.concurrency?.['1'] ?? workload?.concurrency?.[1]
  return { repetitions: c1?.repetitions ?? null, errors: c1 === undefined ? null : c1.errors }
}

/**
 * Rule 2. For each workload, the median of the concurrency-1 per-repetition p95s without and
 * with the index. Every workload must have at least three repetitions on both sides, no errors,
 * and a strictly lower median with the index.
 */
export function latencyRule({ workloads, perfWithout, perfWith }) {
  const rows = workloads.map((id) => {
    const without = c1Repetitions(perfWithout, id)
    const withIndex = c1Repetitions(perfWith, id)
    const p95Without = without.repetitions?.map((rep) => rep.p95) ?? []
    const p95With = withIndex.repetitions?.map((rep) => rep.p95) ?? []
    const medianWithout = median(p95Without)
    const medianWith = median(p95With)
    const problems = []
    if (p95Without.length < REQUIRED_REPETITIONS || p95With.length < REQUIRED_REPETITIONS) {
      problems.push(`needs ${String(REQUIRED_REPETITIONS)} concurrency-1 repetitions on both sides; found ${String(p95Without.length)} and ${String(p95With.length)}`)
    }
    if (without.errors !== 0 || withIndex.errors !== 0) {
      problems.push(`concurrency-1 errors without ${String(without.errors)}, with ${String(withIndex.errors)}`)
    }
    const lower = medianWithout !== null && medianWith !== null && medianWith < medianWithout
    if (!lower && problems.length === 0) {
      problems.push('median p95 is not lower with the index')
    }
    return {
      workload: id,
      p95Without,
      p95With,
      medianP95Without: round3(medianWithout),
      medianP95With: round3(medianWith),
      changeMs: medianWithout === null || medianWith === null ? null : round3(medianWith - medianWithout),
      pass: problems.length === 0,
      problems,
    }
  })
  return { rule: 'median of per-repetition p95s is lower with the index', pass: rows.length > 0 && rows.every((row) => row.pass), workloads: rows }
}

/** Rule 3. Median bootstrap duration growth with the index, at most 10%. */
export function bootstrapRule({ bootstrapWithout, bootstrapWith }) {
  const problems = []
  if (bootstrapWithout.length < REQUIRED_BOOTSTRAPS || bootstrapWith.length < REQUIRED_BOOTSTRAPS) {
    problems.push(`needs ${String(REQUIRED_BOOTSTRAPS)} bootstraps on both sides; found ${String(bootstrapWithout.length)} and ${String(bootstrapWith.length)}`)
  }
  if ([...bootstrapWithout, ...bootstrapWith].some((value) => !(Number.isFinite(value) && value > 0))) {
    problems.push('every bootstrap duration must be a positive number')
  }
  const medianWithout = median(bootstrapWithout)
  const medianWith = median(bootstrapWith)
  const growth = medianWithout && medianWith !== null ? (medianWith - medianWithout) / medianWithout : null
  if (problems.length === 0 && (growth === null || growth > MAX_BOOTSTRAP_GROWTH)) {
    problems.push(`bootstrap median grew ${String(round3(growth * 100))}%, over ${String(MAX_BOOTSTRAP_GROWTH * 100)}%`)
  }
  return {
    rule: 'median of three seed bootstraps grows by no more than 10%',
    pass: problems.length === 0,
    durationsWithout: bootstrapWithout,
    durationsWith: bootstrapWith,
    medianWithout,
    medianWith,
    growthPercent: growth === null ? null : round3(growth * 100),
    limitPercent: MAX_BOOTSTRAP_GROWTH * 100,
    problems,
  }
}

/**
 * The verdict for one candidate. `workloads` names the workloads the index is meant for; when
 * omitted, rule 1 checks every captured workload and rule 2 checks the ones rule 1 qualified.
 */
export function admitCandidate(candidate, { budgetedWorkloads }) {
  const budgeted = new Set(budgetedWorkloads)
  const explicit = Array.isArray(candidate.workloads) && candidate.workloads.length > 0
  const captured = [...new Set([...(candidate.explainWithout?.workloads ?? []), ...(candidate.explainWith?.workloads ?? [])].map((workload) => workload.id))]
  const ruleOne = scanOrSortRule({
    index: candidate.index,
    workloads: explicit ? candidate.workloads : captured,
    explainWithout: candidate.explainWithout,
    explainWith: candidate.explainWith,
    budgeted,
  })
  const latencyWorkloads = explicit ? candidate.workloads : ruleOne.qualifyingWorkloads
  const ruleTwo = latencyRule({ workloads: latencyWorkloads, perfWithout: candidate.perfWithout, perfWith: candidate.perfWith })
  const ruleThree = bootstrapRule({ bootstrapWithout: candidate.bootstrapWithout, bootstrapWith: candidate.bootstrapWith })
  return {
    index: candidate.index,
    verdict: ruleOne.pass && ruleTwo.pass && ruleThree.pass ? 'admit' : 'reject',
    rules: { scanOrSort: ruleOne, latency: ruleTwo, bootstrap: ruleThree },
  }
}

/** `"41.2,40.8,41.9"` or a JSON array to numbers. */
export function parseDurations(text) {
  const trimmed = String(text).trim()
  const values = trimmed.startsWith('[') ? JSON.parse(trimmed) : trimmed.split(',').map((part) => part.trim()).filter((part) => part !== '')
  return values.map((value) => {
    const number = Number(value)
    if (!Number.isFinite(number)) {
      throw new Error(`Bootstrap duration ${JSON.stringify(value)} is not a number.`)
    }
    return number
  })
}
