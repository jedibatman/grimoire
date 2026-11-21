#!/usr/bin/env node
// Read-index admission verdicts (migrate-catalog-ingestion-operations Task 6.2, design
// Decision 13), from evidence already captured without and with each candidate index:
//
//   node scripts/target/catalog-parity/index-trial.mjs --index ix_catalog_prints_name \
//     --explain-without without/target-explain.json --explain-with with/target-explain.json \
//     --perf-without without/perf.json --perf-with with/perf.json \
//     --bootstrap-without 41200,40800,41900 --bootstrap-with 43000,42600,43900 \
//     [--for search-exact,search-prefix] [--workloads workloads.json] --out .tmp/catalog-parity/run/index-trial.json
//
//   node scripts/target/catalog-parity/index-trial.mjs --spec trials.json --out <file>
//
// A spec file holds `{ "candidates": [{ "index", "for"?, "explainWithout", "explainWith",
// "perfWithout", "perfWith", "bootstrapWithout": [...], "bootstrapWith": [...] }] }`, with report
// paths relative to the spec file. Bootstrap durations are any one unit (for example each
// import's audit duration in milliseconds from `import-equivalence.mjs --fingerprint`) and must
// be three per side. `--for` names the workloads the index is meant for; without it, rule 1
// checks every captured workload and rule 2 the ones rule 1 qualified. Every workload in
// workloads.json has a budget, so each counts as budgeted.
//
// Writes one verdict per candidate, `admit` or `reject`, with each rule's numbers and outcome.
// Verdicts are evidence; the exit code is 0 unless the inputs cannot be read.
import { mkdirSync, writeFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { parseArgs } from 'node:util'

import { admitCandidate, parseDurations } from './lib/admission.mjs'
import { loadJson, PARITY_DIRECTORY } from './lib/corpus.mjs'

const { values } = parseArgs({
  options: {
    spec: { type: 'string' },
    index: { type: 'string' },
    for: { type: 'string' },
    'explain-without': { type: 'string' },
    'explain-with': { type: 'string' },
    'perf-without': { type: 'string' },
    'perf-with': { type: 'string' },
    'bootstrap-without': { type: 'string' },
    'bootstrap-with': { type: 'string' },
    workloads: { type: 'string', default: join(PARITY_DIRECTORY, 'workloads.json') },
    out: { type: 'string' },
  },
})
const single = ['index', 'explain-without', 'explain-with', 'perf-without', 'perf-with', 'bootstrap-without', 'bootstrap-with']
if (!values.out || (values.spec ? single.some((name) => values[name] !== undefined) : single.some((name) => values[name] === undefined))) {
  console.error(
    'usage: index-trial.mjs --index <name> --explain-without <file> --explain-with <file> --perf-without <file> --perf-with <file>\n' +
      '         --bootstrap-without a,b,c --bootstrap-with a,b,c [--for id,id] [--workloads workloads.json] --out <file>\n' +
      '       index-trial.mjs --spec <trials.json> [--workloads workloads.json] --out <file>',
  )
  process.exit(64)
}

function candidatesFromSpec(path) {
  const spec = loadJson(path)
  const base = dirname(path)
  return (spec.candidates ?? []).map((candidate) => ({
    index: candidate.index,
    workloads: candidate.for ?? null,
    explainWithout: loadJson(resolve(base, candidate.explainWithout)),
    explainWith: loadJson(resolve(base, candidate.explainWith)),
    perfWithout: loadJson(resolve(base, candidate.perfWithout)),
    perfWith: loadJson(resolve(base, candidate.perfWith)),
    bootstrapWithout: parseDurations(JSON.stringify(candidate.bootstrapWithout ?? [])),
    bootstrapWith: parseDurations(JSON.stringify(candidate.bootstrapWith ?? [])),
    sources: { explainWithout: candidate.explainWithout, explainWith: candidate.explainWith, perfWithout: candidate.perfWithout, perfWith: candidate.perfWith },
  }))
}

try {
  const plan = loadJson(resolve(values.workloads))
  const budgetedWorkloads = plan.workloads.filter((workload) => workload.budget === 'relative' || workload.budget === 'absolute').map((workload) => workload.id)
  const candidates = values.spec
    ? candidatesFromSpec(resolve(values.spec))
    : [
        {
          index: values.index,
          workloads: values.for ? values.for.split(',').map((id) => id.trim()).filter(Boolean) : null,
          explainWithout: loadJson(resolve(values['explain-without'])),
          explainWith: loadJson(resolve(values['explain-with'])),
          perfWithout: loadJson(resolve(values['perf-without'])),
          perfWith: loadJson(resolve(values['perf-with'])),
          bootstrapWithout: parseDurations(values['bootstrap-without']),
          bootstrapWith: parseDurations(values['bootstrap-with']),
          sources: {
            explainWithout: values['explain-without'],
            explainWith: values['explain-with'],
            perfWithout: values['perf-without'],
            perfWith: values['perf-with'],
          },
        },
      ]
  if (candidates.length === 0) {
    throw new Error('The spec names no candidates.')
  }
  const known = new Set(plan.workloads.map((workload) => workload.id))
  for (const candidate of candidates) {
    const unknown = (candidate.workloads ?? []).filter((id) => !known.has(id))
    if (unknown.length > 0) {
      throw new Error(`${candidate.index}: --for names unknown workloads ${unknown.join(', ')}.`)
    }
  }

  const verdicts = candidates.map((candidate) => ({ ...admitCandidate(candidate, { budgetedWorkloads }), sources: candidate.sources }))
  const report = { decidedAt: new Date().toISOString(), rules: 'design Decision 13', budgetedWorkloads, verdicts }
  const outPath = resolve(values.out)
  mkdirSync(dirname(outPath), { recursive: true })
  writeFileSync(outPath, `${JSON.stringify(report, null, 2)}\n`)
  for (const verdict of verdicts) {
    const { scanOrSort, latency, bootstrap } = verdict.rules
    console.log(
      `${verdict.index}: ${verdict.verdict.toUpperCase()}\n` +
        `  1 scan/sort removed: ${scanOrSort.pass ? 'pass' : 'fail'} (${scanOrSort.qualifyingWorkloads.join(', ') || 'no qualifying workload'})\n` +
        `  2 median p95: ${latency.pass ? 'pass' : 'fail'} ${latency.workloads.map((row) => `${row.workload} ${String(row.medianP95Without)} -> ${String(row.medianP95With)} ms`).join('; ') || '(no workload)'}\n` +
        `  3 bootstrap: ${bootstrap.pass ? 'pass' : 'fail'} median ${String(bootstrap.medianWithout)} -> ${String(bootstrap.medianWith)} (${String(bootstrap.growthPercent)}%, limit ${String(bootstrap.limitPercent)}%)`,
    )
  }
  console.log(`wrote ${outPath}`)
} catch (error) {
  console.error(error instanceof Error ? error.message : error)
  process.exitCode = 1
}
