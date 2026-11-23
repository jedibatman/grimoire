#!/usr/bin/env node
// Compares reference.jsonl (reference.exs --corpus) with target.jsonl (run-target.mjs) and
// classifies every difference against design Decision 11 (and Decision 7's array `card` row).
//
//   node scripts/target/collection-parity/compare-results.mjs --dir .tmp/collection-parity/run
//
// Writes comparison.json (summary plus every step's outcome) in the run directory and exits 1
// when any difference is unsanctioned, a step is missing, the sides ran on different UTC days, or
// either side's records were made from a corpus whose requests differ from this one.
import { readFileSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { parseArgs } from 'node:util'

import { compareRun, NOT_VISIBLE } from './lib/compare.mjs'
import { corpusDigest, loadCorpus } from './lib/corpus.mjs'

const { values } = parseArgs({
  options: {
    dir: { type: 'string' },
    corpus: { type: 'string' },
    reference: { type: 'string', default: 'reference.jsonl' },
    target: { type: 'string', default: 'target.jsonl' },
  },
})
if (!values.dir) {
  console.error('usage: compare-results.mjs --dir <run dir> [--corpus corpus.json] [--reference reference.jsonl] [--target target.jsonl]')
  process.exit(64)
}

function readJsonLines(path) {
  return readFileSync(path, 'utf8')
    .split('\n')
    .filter((line) => line.trim() !== '')
    .map((line) => JSON.parse(line))
}

const directory = resolve(values.dir)
const corpus = loadCorpus(values.corpus)
const phoenix = readJsonLines(join(directory, values.reference))
const target = readJsonLines(join(directory, values.target))
const days = {
  phoenix: phoenix.find((record) => record.kind === 'session')?.utc_date ?? null,
  target: target.find((record) => record.kind === 'session')?.utc_date ?? null,
}
const sameUtcDay = days.phoenix !== null && days.phoenix === days.target
const digest = corpusDigest(corpus)
const digests = {
  corpus: digest,
  phoenix: phoenix.find((record) => record.kind === 'session')?.corpus_digest ?? null,
  target: target.find((record) => record.kind === 'session')?.corpus_digest ?? null,
}
const sameCorpus = digests.phoenix === digest && digests.target === digest
const { outcomes, summary } = compareRun(corpus, phoenix, target)
const scenarios = corpus.scenarios.length

const report = { corpus: corpus.name, scenarios, utcDays: days, sameUtcDay, corpusDigests: digests, sameCorpus, notVisible: NOT_VISIBLE, summary, outcomes }
writeFileSync(join(directory, 'comparison.json'), `${JSON.stringify(report, null, 2)}\n`)

const bySanction = Object.fromEntries(Object.entries(summary.bySanction).map(([row, bucket]) => [row, bucket.steps.length]))
console.log(
  JSON.stringify(
    {
      corpus: corpus.name,
      scenarios,
      steps: summary.steps,
      utcDays: days,
      sameUtcDay,
      sameCorpus,
      identical: summary.identical,
      sanctioned: summary.sanctioned,
      bySanction,
      unsanctioned: summary.unsanctioned,
      unsanctionedSteps: summary.unsanctionedSteps.slice(0, 30),
    },
    null,
    2,
  ),
)
if (!sameUtcDay || !sameCorpus || summary.unsanctioned > 0) {
  process.exitCode = 1
}
