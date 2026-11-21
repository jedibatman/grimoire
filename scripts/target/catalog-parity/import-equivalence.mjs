#!/usr/bin/env node
// Import equivalence (migrate-catalog-ingestion-operations Task 6.1, design Decision 7): compares
// the catalog Phoenix imported into the disposable parity database with the catalog the target
// imported into its own database, row by row, over the canonical text form in lib/digest.mjs.
//
//   node scripts/target/catalog-parity/import-equivalence.mjs \
//     --phoenix grimoire-catalog-parity-db [--phoenix-db grimoire_parity] \
//     [--target grimoire-target-target-db-1] [--target-db grimoire_target] \
//     --out .tmp/catalog-parity/run/import-equivalence.json [--cap 50] [--detail 5]
//
//   node scripts/target/catalog-parity/import-equivalence.mjs --fingerprint \
//     [--target grimoire-target-target-db-1] [--target-db grimoire_target] \
//     --out .tmp/catalog-parity/run/fingerprint.json [--against <earlier fingerprint.json>]
//
// Every query runs through `docker exec <container> psql` in a REPEATABLE READ READ ONLY
// transaction with `default_transaction_read_only` also set for the session. A container must
// carry com.docker.compose.project=grimoire-target or grimoire.lane=catalog-parity; the Phoenix
// reference container (grimoire-db-1) and anything mounting the Phoenix volume are refused. The
// target side also takes the catalog write lock in shared mode for the read, so it refuses while
// an import, bootstrap, or pricing run holds it.
//
// Compare mode exits 1 on any business-row difference, any audit difference other than the set
// digest, or imports on different UTC days. Fingerprint mode records, for the target only, each
// business table's row count, `catalog_import_id` histogram, and business digest, plus the audit
// rows; with --against it exits 1 when the catalog changed since that fingerprint.
import { mkdirSync, writeFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { parseArgs } from 'node:util'

import { loadJson } from './lib/corpus.mjs'
import {
  AUDIT_TABLE,
  auditQuerySql,
  BUSINESS_TABLES,
  canonicalColumns,
  canonicalTextQuerySql,
  compareAudits,
  compareTable,
  diffCanonicalRows,
  diffFingerprints,
  digestQuerySql,
  durationMs,
  EXCLUDED_AUDIT_COLUMNS,
  EXCLUDED_BUSINESS_COLUMNS,
  importHistogramSql,
  metadataQuerySql,
  parseCanonicalRow,
  parseMetadata,
  readOnlyScript,
  setDigest,
} from './lib/digest.mjs'
import { parseJsonLines, psql, requireContainer, TARGET_DATABASE, TARGET_DB_CONTAINER } from './lib/docker.mjs'

const { values } = parseArgs({
  options: {
    phoenix: { type: 'string' },
    'phoenix-db': { type: 'string', default: 'grimoire_parity' },
    target: { type: 'string', default: TARGET_DB_CONTAINER },
    'target-db': { type: 'string', default: TARGET_DATABASE },
    user: { type: 'string', default: 'postgres' },
    out: { type: 'string' },
    cap: { type: 'string', default: '50' },
    detail: { type: 'string', default: '5' },
    fingerprint: { type: 'boolean', default: false },
    against: { type: 'string' },
  },
})
const cap = Number(values.cap)
const detail = Number(values.detail)
if (!values.out || (!values.fingerprint && !values.phoenix) || !(cap >= 0) || !(detail >= 0) || (values.against && !values.fingerprint)) {
  console.error(
    'usage: import-equivalence.mjs --phoenix <container> --out <file> [--phoenix-db grimoire_parity] [--target <container>] [--target-db grimoire_target] [--cap 50] [--detail 5]\n' +
      '       import-equivalence.mjs --fingerprint --out <file> [--target <container>] [--target-db grimoire_target] [--against <fingerprint.json>]',
  )
  process.exit(64)
}

const TABLES = [...BUSINESS_TABLES, AUDIT_TABLE]

function side(container, database, { writeLockProbe }) {
  requireContainer(container, { allowParity: true })
  const [columnRows, keyRows] = parseJsonLines(psql({ container, database, user: values.user, script: readOnlyScript([metadataQuerySql(TABLES)]) }))
  return { container, database, writeLockProbe, metadata: parseMetadata(columnRows, keyRows, TABLES) }
}

function business(meta, table) {
  return canonicalColumns(meta.metadata[table].columns, EXCLUDED_BUSINESS_COLUMNS)
}

function auditColumns(meta) {
  return canonicalColumns(meta.metadata[AUDIT_TABLE].columns, EXCLUDED_AUDIT_COLUMNS)
}

/** Runs `statements` in one read-only transaction on `meta`'s database; one JSON result each. */
function read(meta, statements) {
  const results = parseJsonLines(
    psql({ container: meta.container, database: meta.database, user: values.user, script: readOnlyScript(statements, { writeLockProbe: meta.writeLockProbe }) }),
  )
  if (results.length !== statements.length) {
    throw new Error(`Expected ${String(statements.length)} results from ${meta.container}, got ${String(results.length)}.`)
  }
  return results
}

function write(report) {
  const path = resolve(values.out)
  mkdirSync(dirname(path), { recursive: true })
  writeFileSync(path, `${JSON.stringify(report, null, 2)}\n`)
  return path
}

function fingerprint() {
  const target = side(values.target, values['target-db'], { writeLockProbe: true })
  const statements = BUSINESS_TABLES.flatMap((table) => [
    digestQuerySql(table, target.metadata[table].primaryKey, business(target, table)),
    importHistogramSql(table),
  ])
  statements.push(auditQuerySql(auditColumns(target)))
  const results = read(target, statements)
  const tables = {}
  BUSINESS_TABLES.forEach((table, index) => {
    const rows = results[index * 2]
    tables[table] = { rowCount: rows.length, businessDigest: setDigest(rows), importHistogram: results[index * 2 + 1] }
  })
  const audits = results.at(-1).map(([text, setsDigest, startedAt, finishedAt]) => ({
    ...Object.fromEntries(parseCanonicalRow(text)),
    sets_digest: setsDigest,
    started_at: startedAt,
    finished_at: finishedAt,
    durationMs: durationMs(startedAt, finishedAt),
  }))
  const report = { mode: 'fingerprint', measuredAt: new Date().toISOString(), container: target.container, database: target.database, tables, audits }
  if (values.against) {
    report.against = { file: values.against, ...diffFingerprints(loadJson(resolve(values.against)), report) }
  }
  const path = write(report)
  console.log(JSON.stringify({ tables, audits: audits.map(({ status, started_at, finished_at, durationMs: ms }) => ({ status, started_at, finished_at, durationMs: ms })), against: report.against }, null, 2))
  console.log(`wrote ${path}`)
  if (report.against && !report.against.unchanged) {
    process.exitCode = 1
  }
}

function compare() {
  const phoenix = side(values.phoenix, values['phoenix-db'], { writeLockProbe: false })
  const target = side(values.target, values['target-db'], { writeLockProbe: true })
  const statementsFor = (meta) => [
    ...BUSINESS_TABLES.map((table) => digestQuerySql(table, meta.metadata[table].primaryKey, business(meta, table))),
    auditQuerySql(auditColumns(meta)),
  ]
  const phoenixResults = read(phoenix, statementsFor(phoenix))
  const targetResults = read(target, statementsFor(target))

  const tables = BUSINESS_TABLES.map((table, index) =>
    compareTable({
      table,
      phoenixRows: phoenixResults[index],
      targetRows: targetResults[index],
      phoenixColumns: business(phoenix, table),
      targetColumns: business(target, table),
      cap,
    }),
  )

  // Column-level detail for the first changed keys of each table.
  for (const result of tables) {
    const keys = result.differences.changed.slice(0, detail)
    if (keys.length === 0) {
      continue
    }
    const fetch = (meta) =>
      new Map(read(meta, [canonicalTextQuerySql(result.table, meta.metadata[result.table].primaryKey, business(meta, result.table), keys)])[0])
    const left = fetch(phoenix)
    const right = fetch(target)
    result.differences.detail = keys.map((key) => ({ key, columns: diffCanonicalRows(left.get(key), right.get(key)) }))
  }

  const audits = compareAudits(phoenixResults.at(-1), targetResults.at(-1))
  const report = {
    mode: 'compare',
    measuredAt: new Date().toISOString(),
    phoenix: { container: phoenix.container, database: phoenix.database },
    target: { container: target.container, database: target.database },
    canonicalForm: {
      excludedBusinessColumns: EXCLUDED_BUSINESS_COLUMNS,
      excludedAuditColumns: EXCLUDED_AUDIT_COLUMNS,
      separator: 'U+001F',
      nullToken: 'U+001E',
    },
    pass: tables.every((table) => table.equal) && audits.equal && audits.sameUtcDay,
    tables,
    audits,
  }
  const path = write(report)
  console.log(
    JSON.stringify(
      {
        pass: report.pass,
        tables: tables.map(({ table, equal, rowCounts, setDigests, differences }) => ({ table, equal, rowCounts, setDigests, counts: differences.counts })),
        audits: { equal: audits.equal, rowCounts: audits.rowCounts, utcDays: audits.utcDays, sameUtcDay: audits.sameUtcDay, setDigests: audits.pairs.map((pair) => pair.setDigest) },
      },
      null,
      2,
    ),
  )
  console.log(`wrote ${path}`)
  if (!report.pass) {
    process.exitCode = 1
  }
}

try {
  if (values.fingerprint) {
    fingerprint()
  } else {
    compare()
  }
} catch (error) {
  console.error(error instanceof Error ? error.message : error)
  process.exitCode = 1
}
