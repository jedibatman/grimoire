#!/usr/bin/env node
// Target side of the catalog differential (Task 4.1) and the record-only canonical pass (Task 4.3).
//
//   node scripts/target/catalog-parity/run-target.mjs --corpus full --out .tmp/catalog-parity/run
//   node scripts/target/catalog-parity/run-target.mjs --corpus canonical --mode record --out <dir>
//
// Options: --base-url (default http://localhost:4100, the target's Identity:Issuer origin),
// --locales (default: the corpus's own list), --mode compare|record (default compare).
// Writes target.<locale>.json (same shape as reference.exs output); record mode also writes
// record-summary.<locale>.json with statuses, totals, and the URL hosts seen. Each locale gets a
// fresh target user and token (see lib/target-client.mjs); no token is printed or written.
import { mkdirSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { parseArgs } from 'node:util'

import { loadCorpus } from './lib/corpus.mjs'
import { recordSummary } from './lib/record.mjs'
import { targetPath } from './lib/request.mjs'
import { acquireToken, catalogGet, ensureFresh } from './lib/target-client.mjs'

const { values } = parseArgs({
  options: {
    corpus: { type: 'string', default: 'full' },
    out: { type: 'string' },
    'base-url': { type: 'string', default: 'http://localhost:4100' },
    locales: { type: 'string' },
    mode: { type: 'string', default: 'compare' },
  },
})
if (!values.out || !['compare', 'record'].includes(values.mode)) {
  console.error('usage: run-target.mjs --out <dir> [--corpus full|canonical|<path>] [--mode compare|record] [--locales en-US,en-GB] [--base-url <url>]')
  process.exit(64)
}

const corpus = loadCorpus(values.corpus)
const locales = values.locales ? values.locales.split(',') : corpus.locales
const baseUrl = values['base-url']
const outDirectory = resolve(values.out)
mkdirSync(outDirectory, { recursive: true })

for (const locale of locales) {
  let token = await acquireToken({ baseUrl, locale })
  const results = {}
  for (const entry of corpus.entries) {
    token = await ensureFresh(baseUrl, token)
    let path
    try {
      path = targetPath(entry, results)
    } catch (error) {
      results[entry.id] = { status: null, error: { harness: String(error.message) } }
      continue
    }
    results[entry.id] = await catalogGet(baseUrl, path, token)
  }
  const document = {
    side: 'target',
    corpus: corpus.name,
    locale,
    utc_date: new Date().toISOString().slice(0, 10),
    generated_at: new Date().toISOString(),
    base_url: baseUrl,
    results,
  }
  const file = join(outDirectory, `target.${locale}.json`)
  writeFileSync(file, `${JSON.stringify(document, null, 2)}\n`)
  console.log(`wrote ${file}`)
  if (values.mode === 'record') {
    const summaryFile = join(outDirectory, `record-summary.${locale}.json`)
    const summary = { corpus: corpus.name, locale, utc_date: document.utc_date, ...recordSummary(corpus.entries, results) }
    writeFileSync(summaryFile, `${JSON.stringify(summary, null, 2)}\n`)
    console.log(`wrote ${summaryFile}`)
    console.log(JSON.stringify({ totals: summary.totals, imageHosts: summary.imageHosts }, null, 2))
  }
}
