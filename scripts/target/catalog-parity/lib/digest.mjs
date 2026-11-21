// Import equivalence (migrate-catalog-ingestion-operations design Decision 7): the canonical
// text form of a catalog row, the SQL that hashes it, and the comparison of two digest lists.
// Pure; unit-tested in digest.test.mjs.
//
// Each business row becomes `name=value` pairs, in column-name byte order, joined by U+001F.
// Values come from the column's type as `information_schema.columns` reports it: `jsonb::text`,
// `numeric::text`, arrays as `::text`, timestamps as UTC ISO 8601 with microseconds, dates as ISO
// dates, and everything else as `::text`. A null is the fixed token U+001E. The row's digest is
// PostgreSQL's `sha256` over the UTF-8 text, so both databases hash in SQL and no payload leaves
// the server except for the capped detail rows.
import { createHash } from 'node:crypto'

import { quoteIdent, quoteLiteral } from './docker.mjs'

export const BUSINESS_TABLES = ['catalog_sets', 'catalog_oracle_cards', 'catalog_prints']
export const AUDIT_TABLE = 'catalog_imports'
/** Columns Decision 7 leaves out of the business digest. */
export const EXCLUDED_BUSINESS_COLUMNS = ['catalog_import_id', 'inserted_at', 'updated_at']
/**
 * Audit columns left out of the audit comparison: identity, timing, job links, the bounded error
 * text, and the set digest, which Decision 10 changes and which is reported on its own.
 */
export const EXCLUDED_AUDIT_COLUMNS = [
  'id',
  'started_at',
  'finished_at',
  'inserted_at',
  'updated_at',
  'oban_job_id',
  'target_job_id',
  'error_summary',
  'sets_digest',
]
export const FIELD_SEPARATOR = '\u001f'
export const NULL_TOKEN = '\u001e'
/** `CatalogWriteLock.Key`, `GrmCatWr` in ASCII. */
export const CATALOG_WRITE_LOCK_KEY = BigInt('0x47726D4361745772').toString()

const TEXT_TYPES = new Set(['text', 'character varying', 'character', 'citext', 'name'])
const ISO_TIMESTAMP = `'YYYY-MM-DD"T"HH24:MI:SS.US"Z"'`

/** Session settings that make every `::text` cast the same on both servers. */
export const SESSION_SETTINGS = [
  "SET LOCAL TimeZone = 'UTC'",
  "SET LOCAL DateStyle = 'ISO, YMD'",
  "SET LOCAL IntervalStyle = 'postgres'",
  'SET LOCAL extra_float_digits = 1',
  "SET LOCAL bytea_output = 'hex'",
  "SET LOCAL statement_timeout = '10min'",
]

/** Byte-order comparison, matching `COLLATE "C"`. */
export function compareBytes(left, right) {
  return Buffer.compare(Buffer.from(String(left), 'utf8'), Buffer.from(String(right), 'utf8'))
}

/** SQL text for one column's canonical value, from its `information_schema` data type. */
export function canonicalValueSql({ name, dataType }) {
  const column = quoteIdent(name)
  switch (dataType) {
    case 'json':
      return `${column}::jsonb::text`
    case 'timestamp without time zone':
      return `to_char(${column}, ${ISO_TIMESTAMP})`
    case 'timestamp with time zone':
      return `to_char(${column} AT TIME ZONE 'UTC', ${ISO_TIMESTAMP})`
    case 'date':
      return `to_char(${column}, 'YYYY-MM-DD')`
    default:
      // jsonb, numeric, ARRAY, uuid, boolean, integers, and text all cast to their canonical text.
      return `${column}::text`
  }
}

/** Columns in byte order of their names, without `excluded`. */
export function canonicalColumns(columns, excluded = []) {
  const skip = new Set(excluded)
  return columns.filter((column) => !skip.has(column.name)).sort((left, right) => compareBytes(left.name, right.name))
}

/** SQL text for a row's canonical form over `columns` (already filtered and ordered). */
export function canonicalRowSql(columns) {
  if (columns.length === 0) {
    throw new Error('A canonical row needs at least one column.')
  }
  return columns
    .map((column) => `${quoteLiteral(`${column.name}=`)} || coalesce(${canonicalValueSql(column)}, chr(30))`)
    .join(' || chr(31) || ')
}

/** The same canonical text in JavaScript, for tests and for reading detail rows. */
export function canonicalRowText(pairs) {
  return pairs.map(([name, value]) => `${name}=${value === null ? NULL_TOKEN : value}`).join(FIELD_SEPARATOR)
}

/** Splits canonical text back into `[name, value | null]` pairs. */
export function parseCanonicalRow(text) {
  if (text === '') {
    return []
  }
  return text.split(FIELD_SEPARATOR).map((pair) => {
    const separator = pair.indexOf('=')
    const name = pair.slice(0, separator)
    const value = pair.slice(separator + 1)
    return [name, value === NULL_TOKEN ? null : value]
  })
}

function orderBySql(primaryKey) {
  return TEXT_TYPES.has(primaryKey.dataType) ? `${quoteIdent(primaryKey.name)} COLLATE "C"` : quoteIdent(primaryKey.name)
}

/** One-line `jsonb` result: `[[pk, sha256 hex], …]` in primary-key order. */
export function digestQuerySql(table, primaryKey, columns) {
  const pk = quoteIdent(primaryKey.name)
  return (
    `SELECT coalesce(jsonb_agg(jsonb_build_array(${pk}::text, encode(sha256(convert_to(${canonicalRowSql(columns)}, 'UTF8')), 'hex')) ` +
    `ORDER BY ${orderBySql(primaryKey)}), '[]'::jsonb)::text FROM public.${quoteIdent(table)};`
  )
}

/** One-line `jsonb` result: `[[pk, canonical text], …]` for the listed keys only. */
export function canonicalTextQuerySql(table, primaryKey, columns, keys) {
  const pk = quoteIdent(primaryKey.name)
  const list = keys.length === 0 ? 'NULL' : keys.map((key) => quoteLiteral(key)).join(', ')
  return (
    `SELECT coalesce(jsonb_agg(jsonb_build_array(${pk}::text, ${canonicalRowSql(columns)}) ORDER BY ${orderBySql(primaryKey)}), '[]'::jsonb)::text ` +
    `FROM public.${quoteIdent(table)} WHERE ${pk}::text IN (${list});`
  )
}

/** One-line `jsonb` result: `[[canonical text, sets_digest, started_at ISO, finished_at ISO], …]` oldest first. */
export function auditQuerySql(columns) {
  return (
    `SELECT coalesce(jsonb_agg(jsonb_build_array(${canonicalRowSql(columns)}, sets_digest, ` +
    `to_char(started_at, ${ISO_TIMESTAMP}), to_char(finished_at, ${ISO_TIMESTAMP})) ORDER BY started_at, id), '[]'::jsonb)::text ` +
    `FROM public.${quoteIdent(AUDIT_TABLE)};`
  )
}

/** One-line `jsonb` result: `{ "<catalog_import_id or null>": count }`. */
export function importHistogramSql(table) {
  return (
    `SELECT coalesce(jsonb_object_agg(coalesce(catalog_import_id::text, 'null'), n), '{}'::jsonb)::text ` +
    `FROM (SELECT catalog_import_id, count(*) AS n FROM public.${quoteIdent(table)} GROUP BY catalog_import_id) h;`
  )
}

/** One-line `jsonb` metadata for `tables`: columns with data types, and single-column primary keys. */
export function metadataQuerySql(tables) {
  const list = tables.map((table) => quoteLiteral(table)).join(', ')
  return [
    `SELECT coalesce(jsonb_agg(jsonb_build_array(table_name, column_name, data_type) ORDER BY table_name, column_name), '[]'::jsonb)::text ` +
      `FROM information_schema.columns WHERE table_schema = 'public' AND table_name IN (${list});`,
    `SELECT coalesce(jsonb_agg(jsonb_build_array(tc.table_name, kcu.column_name) ORDER BY tc.table_name, kcu.ordinal_position), '[]'::jsonb)::text ` +
      `FROM information_schema.table_constraints tc JOIN information_schema.key_column_usage kcu ` +
      `ON kcu.constraint_schema = tc.constraint_schema AND kcu.constraint_name = tc.constraint_name AND kcu.table_name = tc.table_name ` +
      `WHERE tc.table_schema = 'public' AND tc.constraint_type = 'PRIMARY KEY' AND tc.table_name IN (${list});`,
  ].join('\n')
}

/** `{ table: { columns: [{ name, dataType }], primaryKey } }` from the two metadata results. */
export function parseMetadata(columnRows, keyRows, tables) {
  const result = {}
  for (const table of tables) {
    const columns = columnRows.filter(([name]) => name === table).map(([, name, dataType]) => ({ name, dataType }))
    if (columns.length === 0) {
      throw new Error(`Table public.${table} is missing.`)
    }
    const keys = keyRows.filter(([name]) => name === table).map(([, column]) => column)
    if (keys.length !== 1) {
      throw new Error(`Table public.${table} needs a single-column primary key; found ${String(keys.length)}.`)
    }
    result[table] = { columns, primaryKey: columns.find((column) => column.name === keys[0]) }
  }
  return result
}

/** The write-lock probe: fails the transaction when a catalog writer holds the lock. */
export function writeLockProbeSql() {
  return (
    `DO $probe$ BEGIN IF NOT pg_try_advisory_xact_lock_shared(${CATALOG_WRITE_LOCK_KEY}) THEN ` +
    `RAISE EXCEPTION 'a catalog writer holds the catalog write lock; wait for it to finish'; END IF; END $probe$;`
  )
}

/** A whole read-only, repeatable-read script around `statements`. */
export function readOnlyScript(statements, { writeLockProbe = false } = {}) {
  return [
    'BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;',
    ...SESSION_SETTINGS.map((setting) => `${setting};`),
    ...(writeLockProbe ? [writeLockProbeSql()] : []),
    ...statements,
    'COMMIT;',
    '',
  ].join('\n')
}

/** SHA-256 over the sorted `pk<TAB>digest` lines, so a whole table compares as one value. */
export function setDigest(rows) {
  const hash = createHash('sha256')
  for (const [key, digest] of sortRows(rows)) {
    hash.update(`${key}\t${digest}\n`)
  }
  return hash.digest('hex')
}

/** Rows sorted by primary key in byte order, independent of the server's ordering. */
export function sortRows(rows) {
  return [...rows].sort((left, right) => compareBytes(left[0], right[0]))
}

/** Keys only on one side, and keys whose digests differ, each list capped at `cap`. */
export function diffDigests(phoenixRows, targetRows, cap = 50) {
  const phoenix = new Map(phoenixRows)
  const target = new Map(targetRows)
  const onlyPhoenix = []
  const onlyTarget = []
  const changed = []
  for (const [key, digest] of sortRows(phoenixRows)) {
    if (!target.has(key)) {
      onlyPhoenix.push(key)
    } else if (target.get(key) !== digest) {
      changed.push(key)
    }
  }
  for (const [key] of sortRows(targetRows)) {
    if (!phoenix.has(key)) {
      onlyTarget.push(key)
    }
  }
  return {
    counts: { onlyPhoenix: onlyPhoenix.length, onlyTarget: onlyTarget.length, changed: changed.length },
    onlyPhoenix: onlyPhoenix.slice(0, cap),
    onlyTarget: onlyTarget.slice(0, cap),
    changed: changed.slice(0, cap),
  }
}

function clip(value, limit) {
  if (value === null) {
    return null
  }
  return value.length > limit ? `${value.slice(0, limit)}… (${String(value.length)} chars)` : value
}

/** Column-level differences between two canonical texts, with values clipped to `limit` characters. */
export function diffCanonicalRows(phoenixText, targetText, limit = 160) {
  const phoenix = new Map(parseCanonicalRow(phoenixText ?? ''))
  const target = new Map(parseCanonicalRow(targetText ?? ''))
  const names = [...new Set([...phoenix.keys(), ...target.keys()])].sort(compareBytes)
  return names
    .filter((name) => !phoenix.has(name) || !target.has(name) || phoenix.get(name) !== target.get(name))
    .map((name) => ({
      column: name,
      phoenix: phoenix.has(name) ? clip(phoenix.get(name), limit) : '(column absent)',
      target: target.has(name) ? clip(target.get(name), limit) : '(column absent)',
    }))
}

/** Column names that are on one side only. */
export function diffColumnLists(phoenixColumns, targetColumns) {
  const phoenix = new Set(phoenixColumns.map((column) => `${column.name}:${column.dataType}`))
  const target = new Set(targetColumns.map((column) => `${column.name}:${column.dataType}`))
  return {
    onlyPhoenix: [...phoenix].filter((column) => !target.has(column)).sort(compareBytes),
    onlyTarget: [...target].filter((column) => !phoenix.has(column)).sort(compareBytes),
  }
}

/** One table's result from both sides' digest rows and column lists. */
export function compareTable({ table, phoenixRows, targetRows, phoenixColumns, targetColumns, cap }) {
  const columns = diffColumnLists(phoenixColumns, targetColumns)
  const differences = diffDigests(phoenixRows, targetRows, cap)
  const digests = { phoenix: setDigest(phoenixRows), target: setDigest(targetRows) }
  const equal =
    columns.onlyPhoenix.length === 0 &&
    columns.onlyTarget.length === 0 &&
    phoenixRows.length === targetRows.length &&
    digests.phoenix === digests.target &&
    differences.counts.onlyPhoenix + differences.counts.onlyTarget + differences.counts.changed === 0
  return { table, equal, rowCounts: { phoenix: phoenixRows.length, target: targetRows.length }, setDigests: digests, columns, differences }
}

/**
 * Audit comparison: rows pair up oldest first; each pair compares the canonical audit text
 * (status, selection, counts, skip summary, provenance). The set digest is reported, not compared.
 */
export function compareAudits(phoenixAudits, targetAudits, limit = 160) {
  const pairs = []
  for (let index = 0; index < Math.max(phoenixAudits.length, targetAudits.length); index += 1) {
    const phoenix = phoenixAudits[index]
    const target = targetAudits[index]
    const differences = phoenix && target ? diffCanonicalRows(phoenix[0], target[0], limit) : []
    pairs.push({
      index,
      equal: Boolean(phoenix && target) && differences.length === 0,
      missing: phoenix ? (target ? null : 'target') : 'phoenix',
      differences,
      setDigest: { phoenix: phoenix?.[1] ?? null, target: target?.[1] ?? null, equal: (phoenix?.[1] ?? null) === (target?.[1] ?? null) },
      startedAt: { phoenix: phoenix?.[2] ?? null, target: target?.[2] ?? null },
      finishedAt: { phoenix: phoenix?.[3] ?? null, target: target?.[3] ?? null },
    })
  }
  const latest = (audits) => audits.at(-1)?.[2]?.slice(0, 10) ?? null
  const utcDays = { phoenix: latest(phoenixAudits), target: latest(targetAudits) }
  return {
    equal: phoenixAudits.length === targetAudits.length && pairs.every((pair) => pair.equal),
    rowCounts: { phoenix: phoenixAudits.length, target: targetAudits.length },
    utcDays,
    sameUtcDay: utcDays.phoenix !== null && utcDays.phoenix === utcDays.target,
    pairs,
  }
}

/** Milliseconds between two ISO timestamps, or null. */
export function durationMs(startedAt, finishedAt) {
  if (!startedAt || !finishedAt) {
    return null
  }
  return Date.parse(finishedAt) - Date.parse(startedAt)
}

/** Fingerprint differences between an earlier fingerprint and a later one. */
export function diffFingerprints(before, after) {
  const problems = []
  for (const table of BUSINESS_TABLES) {
    const left = before.tables?.[table]
    const right = after.tables?.[table]
    if (!left || !right) {
      problems.push(`${table}: missing from one fingerprint`)
      continue
    }
    if (left.rowCount !== right.rowCount) {
      problems.push(`${table}: row count ${String(left.rowCount)} -> ${String(right.rowCount)}`)
    }
    if (left.businessDigest !== right.businessDigest) {
      problems.push(`${table}: business digest changed`)
    }
    const histogram = (value) => JSON.stringify(Object.entries(value ?? {}).sort(([a], [b]) => compareBytes(a, b)))
    if (histogram(left.importHistogram) !== histogram(right.importHistogram)) {
      problems.push(`${table}: catalog_import_id histogram changed`)
    }
  }
  return { unchanged: problems.length === 0, problems }
}
