import assert from 'node:assert/strict'
import { createHash } from 'node:crypto'
import { describe, it } from 'node:test'

import {
  auditQuerySql,
  CATALOG_WRITE_LOCK_KEY,
  canonicalColumns,
  canonicalRowSql,
  canonicalRowText,
  canonicalTextQuerySql,
  canonicalValueSql,
  compareAudits,
  compareTable,
  diffCanonicalRows,
  diffDigests,
  diffFingerprints,
  digestQuerySql,
  durationMs,
  EXCLUDED_AUDIT_COLUMNS,
  EXCLUDED_BUSINESS_COLUMNS,
  parseCanonicalRow,
  parseMetadata,
  readOnlyScript,
  setDigest,
} from './lib/digest.mjs'
import { checkContainer, isDeniedContainerName, parseJsonLines, quoteIdent, quoteLiteral } from './lib/docker.mjs'

const running = { Running: true }
const inspect = (name, labels, extra = {}) => ({ Name: `/${name}`, Config: { Labels: labels }, State: running, Mounts: [], ...extra })

describe('container guard', () => {
  it('accepts the target project and the parity lane', () => {
    assert.deepEqual(checkContainer(inspect('grimoire-target-target-db-1', { 'com.docker.compose.project': 'grimoire-target' })), [])
    assert.deepEqual(checkContainer(inspect('grimoire-catalog-parity-db', { 'grimoire.lane': 'catalog-parity' })), [])
  })

  it('refuses the parity lane where only the target project is allowed', () => {
    assert.equal(checkContainer(inspect('grimoire-catalog-parity-db', { 'grimoire.lane': 'catalog-parity' }), { allowParity: false }).length, 1)
  })

  it('refuses unlabelled, stopped, Phoenix-named, Phoenix-project, and Phoenix-volume containers', () => {
    assert.ok(checkContainer(inspect('other', {})).some((problem) => problem.includes('neither')))
    assert.ok(checkContainer({ ...inspect('x', { 'grimoire.lane': 'catalog-parity' }), State: { Running: false } }).some((problem) => problem.includes('not running')))
    assert.ok(checkContainer(inspect('grimoire-db-1', { 'grimoire.lane': 'catalog-parity' })).some((problem) => problem.includes('Phoenix reference')))
    assert.ok(checkContainer(inspect('db', { 'com.docker.compose.project': 'grimoire' })).length >= 2)
    const mounted = inspect('db', { 'grimoire.lane': 'catalog-parity' }, { Mounts: [{ Name: 'grimoire_postgres-data' }] })
    assert.ok(checkContainer(mounted).some((problem) => problem.includes('Phoenix volume')))
    assert.ok(isDeniedContainerName('grimoire-db-1'))
    assert.ok(isDeniedContainerName('/grimoire-db-1'))
    assert.ok(!isDeniedContainerName('grimoire-target-target-db-1'))
  })

  it('accepts labels in the comma-separated form too', () => {
    assert.deepEqual(checkContainer(inspect('db', 'a=b,com.docker.compose.project=grimoire-target')), [])
  })
})

describe('SQL quoting and results', () => {
  it('quotes literals and identifiers', () => {
    assert.equal(quoteLiteral("it's"), "'it''s'")
    assert.equal(quoteIdent('we"ird'), '"we""ird"')
  })

  it('parses one JSON document per line', () => {
    assert.deepEqual(parseJsonLines('[1]\n\n{"a": "x\\ny"}\n'), [[1], { a: 'x\ny' }])
  })
})

describe('canonical form', () => {
  it('casts by information_schema data type', () => {
    assert.equal(canonicalValueSql({ name: 'payload', dataType: 'jsonb' }), '"payload"::text')
    assert.equal(canonicalValueSql({ name: 'doc', dataType: 'json' }), '"doc"::jsonb::text')
    assert.equal(canonicalValueSql({ name: 'price_usd', dataType: 'numeric' }), '"price_usd"::text')
    assert.equal(canonicalValueSql({ name: 'face_names', dataType: 'ARRAY' }), '"face_names"::text')
    assert.equal(canonicalValueSql({ name: 'released_at', dataType: 'date' }), `to_char("released_at", 'YYYY-MM-DD')`)
    assert.equal(canonicalValueSql({ name: 'at', dataType: 'timestamp without time zone' }), `to_char("at", 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"')`)
    assert.equal(canonicalValueSql({ name: 'at', dataType: 'timestamp with time zone' }), `to_char("at" AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"')`)
    assert.equal(canonicalValueSql({ name: 'id', dataType: 'uuid' }), '"id"::text')
  })

  it('orders columns by name bytes and drops the excluded ones', () => {
    const columns = [
      { name: 'updated_at', dataType: 'timestamp without time zone' },
      { name: 'name', dataType: 'character varying' },
      { name: 'catalog_import_id', dataType: 'uuid' },
      { name: 'Zed', dataType: 'text' },
      { name: 'code', dataType: 'character varying' },
      { name: 'inserted_at', dataType: 'timestamp without time zone' },
    ]
    assert.deepEqual(
      canonicalColumns(columns, EXCLUDED_BUSINESS_COLUMNS).map((column) => column.name),
      ['Zed', 'code', 'name'],
    )
  })

  it('joins name=value pairs with U+001F and uses U+001E for null', () => {
    const sql = canonicalRowSql([
      { name: 'code', dataType: 'character varying' },
      { name: 'released_at', dataType: 'date' },
    ])
    assert.equal(sql, `'code=' || coalesce("code"::text, chr(30)) || chr(31) || 'released_at=' || coalesce(to_char("released_at", 'YYYY-MM-DD'), chr(30))`)
    const text = canonicalRowText([['code', 'lea'], ['released_at', null]])
    assert.equal(text, 'code=lea\u001freleased_at=\u001e')
    assert.deepEqual(parseCanonicalRow(text), [['code', 'lea'], ['released_at', null]])
    assert.deepEqual(parseCanonicalRow('note=a=b'), [['note', 'a=b']])
  })

  it('hashes in SQL and orders text keys with COLLATE "C"', () => {
    const columns = [{ name: 'name', dataType: 'text' }]
    const sets = digestQuerySql('catalog_sets', { name: 'code', dataType: 'character varying' }, columns)
    assert.match(sets, /encode\(sha256\(convert_to\(.*, 'UTF8'\)\), 'hex'\)/u)
    assert.match(sets, /ORDER BY "code" COLLATE "C"/u)
    assert.match(sets, /FROM public\."catalog_sets";$/u)
    const prints = digestQuerySql('catalog_prints', { name: 'id', dataType: 'uuid' }, columns)
    assert.match(prints, /ORDER BY "id"\)/u)
    assert.doesNotMatch(prints, /COLLATE/u)
    assert.match(canonicalTextQuerySql('catalog_sets', { name: 'code', dataType: 'text' }, columns, ["o'k", 'lea']), /IN \('o''k', 'lea'\)/u)
    assert.match(canonicalTextQuerySql('catalog_sets', { name: 'code', dataType: 'text' }, columns, []), /IN \(NULL\)/u)
  })

  it('compares audits without the set digest and records it separately', () => {
    assert.ok(EXCLUDED_AUDIT_COLUMNS.includes('sets_digest'))
    assert.match(auditQuerySql([{ name: 'status', dataType: 'character varying' }]), /sets_digest, to_char\(started_at/u)
  })

  it('wraps statements in one read-only repeatable-read transaction with pinned output settings', () => {
    const script = readOnlyScript(['SELECT 1;'], { writeLockProbe: true })
    const lines = script.trim().split('\n')
    assert.equal(lines[0], 'BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;')
    assert.equal(lines.at(-1), 'COMMIT;')
    assert.ok(lines.includes("SET LOCAL TimeZone = 'UTC';"))
    assert.ok(lines.includes("SET LOCAL DateStyle = 'ISO, YMD';"))
    assert.ok(script.includes(`pg_try_advisory_xact_lock_shared(${CATALOG_WRITE_LOCK_KEY})`))
    assert.ok(!readOnlyScript(['SELECT 1;']).includes('advisory'))
  })

  it('uses the CatalogWriteLock key', () => {
    assert.equal(CATALOG_WRITE_LOCK_KEY, '5148297460203149170')
    assert.equal(BigInt(CATALOG_WRITE_LOCK_KEY), 0x47726d4361745772n)
  })
})

describe('metadata', () => {
  it('needs every table and a single-column primary key', () => {
    const columns = [
      ['catalog_sets', 'code', 'character varying'],
      ['catalog_sets', 'name', 'character varying'],
    ]
    const parsed = parseMetadata(columns, [['catalog_sets', 'code']], ['catalog_sets'])
    assert.deepEqual(parsed.catalog_sets.primaryKey, { name: 'code', dataType: 'character varying' })
    assert.throws(() => parseMetadata(columns, [], ['catalog_sets']), /single-column primary key/u)
    assert.throws(() => parseMetadata(columns, [['catalog_sets', 'code']], ['catalog_prints']), /missing/u)
  })
})

describe('digest comparison', () => {
  const rows = [
    ['b', 'd2'],
    ['a', 'd1'],
  ]

  it('hashes sorted pk and digest lines, independent of input order', () => {
    const expected = createHash('sha256').update('a\td1\nb\td2\n').digest('hex')
    assert.equal(setDigest(rows), expected)
    assert.equal(setDigest([...rows].reverse()), expected)
  })

  it('sorts keys in byte order, like COLLATE "C"', () => {
    const upper = setDigest([['B', 'x'], ['a', 'y']])
    assert.equal(upper, createHash('sha256').update('B\tx\na\ty\n').digest('hex'))
  })

  it('reports keys on one side and changed digests, capped', () => {
    const result = diffDigests(
      [['a', '1'], ['b', '2'], ['c', '3'], ['d', '4']],
      [['a', '1'], ['b', 'X'], ['c', 'Y'], ['e', '5']],
      1,
    )
    assert.deepEqual(result.counts, { onlyPhoenix: 1, onlyTarget: 1, changed: 2 })
    assert.deepEqual(result.changed, ['b'])
    assert.deepEqual(result.onlyPhoenix, ['d'])
    assert.deepEqual(result.onlyTarget, ['e'])
  })

  it('compares a table on columns, counts, and digests', () => {
    const columns = [{ name: 'name', dataType: 'text' }]
    const same = compareTable({ table: 'catalog_sets', phoenixRows: rows, targetRows: [...rows].reverse(), phoenixColumns: columns, targetColumns: columns, cap: 10 })
    assert.equal(same.equal, true)
    assert.deepEqual(same.rowCounts, { phoenix: 2, target: 2 })
    const typed = compareTable({
      table: 'catalog_sets',
      phoenixRows: rows,
      targetRows: rows,
      phoenixColumns: columns,
      targetColumns: [{ name: 'name', dataType: 'character varying' }],
      cap: 10,
    })
    assert.equal(typed.equal, false)
    assert.deepEqual(typed.columns, { onlyPhoenix: ['name:text'], onlyTarget: ['name:character varying'] })
  })

  it('names the differing columns and clips long values', () => {
    const phoenix = canonicalRowText([['name', 'Alpha'], ['payload', 'x'.repeat(300)], ['price', '1.50']])
    const target = canonicalRowText([['name', 'Alpha'], ['payload', 'y'.repeat(300)], ['price', null], ['extra', '1']])
    const differences = diffCanonicalRows(phoenix, target, 10)
    assert.deepEqual(differences.map((difference) => difference.column), ['extra', 'payload', 'price'])
    assert.equal(differences[0].phoenix, '(column absent)')
    assert.equal(differences[1].phoenix, `${'x'.repeat(10)}… (300 chars)`)
    assert.equal(differences[2].target, null)
  })
})

describe('audit comparison', () => {
  const audit = (status, digest, started = '2026-11-21T10:00:00.000000Z') => [canonicalRowText([['status', status], ['print_count', '10']]), digest, started, '2026-11-21T10:01:00.500000Z']

  it('ignores a set digest difference but reports it', () => {
    const result = compareAudits([audit('completed', 'aaa')], [audit('completed', 'bbb')])
    assert.equal(result.equal, true)
    assert.equal(result.sameUtcDay, true)
    assert.deepEqual(result.pairs[0].setDigest, { phoenix: 'aaa', target: 'bbb', equal: false })
  })

  it('fails on a differing audit field, a missing row, or another UTC day', () => {
    assert.equal(compareAudits([audit('completed', 'a')], [audit('failed', 'a')]).equal, false)
    const missing = compareAudits([audit('completed', 'a')], [])
    assert.equal(missing.equal, false)
    assert.equal(missing.pairs[0].missing, 'target')
    assert.equal(compareAudits([audit('completed', 'a')], [audit('completed', 'a', '2026-11-22T00:00:01.000000Z')]).sameUtcDay, false)
  })

  it('measures durations', () => {
    assert.equal(durationMs('2026-11-21T10:00:00.000000Z', '2026-11-21T10:01:00.500000Z'), 60_500)
    assert.equal(durationMs('2026-11-21T10:00:00.000000Z', null), null)
  })
})

describe('fingerprints', () => {
  const fingerprint = (digest, histogram) => ({
    tables: Object.fromEntries(['catalog_sets', 'catalog_oracle_cards', 'catalog_prints'].map((table) => [table, { rowCount: 2, businessDigest: digest, importHistogram: histogram }])),
  })

  it('is unchanged when digests and histograms match, regardless of key order', () => {
    assert.deepEqual(diffFingerprints(fingerprint('d', { a: 1, b: 1 }), fingerprint('d', { b: 1, a: 1 })), { unchanged: true, problems: [] })
  })

  it('reports a changed digest or a replaced import', () => {
    const changed = diffFingerprints(fingerprint('d', { a: 2 }), fingerprint('e', { b: 2 }))
    assert.equal(changed.unchanged, false)
    assert.equal(changed.problems.length, 6)
  })
})
