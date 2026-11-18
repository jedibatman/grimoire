#!/usr/bin/env node
// Compares reference.<locale>.json (reference.exs) with target.<locale>.json (run-target.mjs) in
// one run directory, classifying every difference against design Decision 4.
//
//   node scripts/target/catalog-parity/compare-results.mjs --dir .tmp/catalog-parity/run
//
// Writes comparison.json (summary plus every entry's differences) and exits 1 when any difference
// is unsanctioned, an entry is missing, or the two sides ran on different UTC days.
import { writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { parseArgs } from 'node:util'

import { compareEntry, summarize } from './lib/compare.mjs'
import { loadCorpus, loadJson } from './lib/corpus.mjs'

const { values } = parseArgs({
  options: {
    dir: { type: 'string' },
    corpus: { type: 'string', default: 'full' },
    locales: { type: 'string' },
  },
})
if (!values.dir) {
  console.error('usage: compare-results.mjs --dir <run dir> [--corpus full|<path>] [--locales en-US,en-GB]')
  process.exit(64)
}

const directory = resolve(values.dir)
const corpus = loadCorpus(values.corpus)
const locales = values.locales ? values.locales.split(',') : corpus.locales
const outcomesByLocale = {}
const days = {}
for (const locale of locales) {
  const reference = loadJson(join(directory, `reference.${locale}.json`))
  const target = loadJson(join(directory, `target.${locale}.json`))
  days[locale] = { phoenix: reference.utc_date, target: target.utc_date }
  outcomesByLocale[locale] = corpus.entries.map((entry) => compareEntry(entry, reference.results[entry.id], target.results[entry.id]))
}

const summary = summarize(outcomesByLocale)
const sameDay = Object.values(days).every(({ phoenix, target }) => phoenix === target) && new Set(Object.values(days).map((day) => day.phoenix)).size === 1
const report = {
  corpus: corpus.name,
  locales,
  entriesPerLocale: corpus.entries.length,
  utcDays: days,
  sameUtcDay: sameDay,
  summary,
  outcomes: outcomesByLocale,
}
writeFileSync(join(directory, 'comparison.json'), `${JSON.stringify(report, null, 2)}\n`)

console.log(JSON.stringify({ corpus: corpus.name, locales, entriesPerLocale: corpus.entries.length, utcDays: days, sameUtcDay: sameDay, ...summary, unsanctionedDifferences: summary.unsanctionedDifferences.slice(0, 40) }, null, 2))
if (!sameDay || summary.unsanctioned > 0) {
  process.exitCode = 1
}
