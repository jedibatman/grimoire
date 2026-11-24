import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { test } from 'node:test'

import { destinationPsqlArgs } from './lib/destination.mjs'
import { copyOutArgs, RESTORE_IMAGE, scratchPsqlArgs } from './lib/scratch.mjs'
import {
  collectionCountsSql,
  copyInSql,
  copyOutSql,
  destinationFactsSql,
  digestSql,
  discardScript,
  guardPrelude,
  importParts,
  missingParentsSql,
  parseDigest,
  parseRefusal,
  parseTableList,
  quoteIdent,
  quoteLiteral,
  rehearsalPasswordSql,
  signInStateSql,
} from './lib/sql.mjs'
import { loadTableMap, tablesOf } from './lib/table-map.mjs'

const map = loadTableMap()
const cards = map.tables.find((entry) => entry.app === 'cards')
const MARKER = '0b5a2c1e-1111-4222-8333-444455556666'

test('identifiers and literals are quoted', () => {
  assert.equal(quoteIdent('a"b'), '"a""b"')
  assert.equal(quoteLiteral("o'k"), "'o''k'")
  assert.throws(() => quoteIdent(''))
})

test('the copy reads exactly the mapped source columns and writes exactly the mapped app columns', () => {
  const imports = map.tables.find((entry) => entry.app === 'catalog_imports')
  const out = copyOutSql(imports)
  assert.match(out, /^COPY \(SELECT t\."id", .* FROM public\."catalog_imports" AS t\) TO STDOUT$/)
  assert.doesNotMatch(out, /job_id/)
  const into = copyInSql(imports)
  assert.match(into, /^COPY public\."catalog_imports" \("id", .*\) FROM STDIN;$/)
  assert.doesNotMatch(into, /job_id/)
  assert.equal(copyOutSql(cards, { omitMissingParents: true }).includes('EXISTS (SELECT 1 FROM public."users" AS p'), true)
})

test('the row-hash digest hashes each row with md5 and aggregates in byte order of the key', () => {
  const sql = digestSql({ table: 'catalog_sets', columns: ['code', 'name'], types: ['character varying(255)', 'text'], key: ['code'] })
  assert.equal(
    sql,
    "SELECT count(*)::text || ' ' || md5(coalesce(string_agg(r.h, '' ORDER BY r.k COLLATE \"C\"), '')) " +
      'FROM (SELECT md5(ROW(t."code"::character varying(255), t."name"::text)::text) AS h, ROW(t."code")::text AS k ' +
      'FROM public."catalog_sets" AS t) AS r',
  )
  assert.deepEqual(parseDigest(`12 ${'a'.repeat(32)}\n`), { rows: 12, digest: 'a'.repeat(32) })
  assert.throws(() => parseDigest('12'))
  assert.throws(() => digestSql({ table: 't', columns: ['a'], types: [], key: ['a'] }))
})

test('the missing-parent report counts, per reference, source rows whose parent is missing', () => {
  const sql = missingParentsSql([cards])
  assert.match(sql, /'table', 'cards', 'column', 'user_id', 'parent', 'users'/)
  assert.match(sql, /NOT EXISTS \(SELECT 1 FROM public\."users" AS p WHERE p\."id" = c\."user_id"\)/)
  assert.match(sql, /'column', 'catalog_print_id', 'parent', 'catalog_prints'/)
  assert.equal(missingParentsSql(tablesOf(map, 'identity').slice(0, 1)), "SELECT '[]'::json")
})

test('every write session checks role, migration lock, other sessions, and marker before anything else', () => {
  const prelude = guardPrelude({ markerId: MARKER, appTables: ['users', 'external_identities'] })
  const lines = prelude.split('\n')
  assert.equal(lines[1], 'BEGIN;')
  assert.match(prelude, /current_user <> 'grimoire_migrator' OR \(SELECT r\.rolsuper/)
  assert.match(prelude, /pg_try_advisory_xact_lock\(x'4772696D6F697265'::bigint\)/)
  assert.match(prelude, /data_import_refused:database_busy: another session is connected/)
  assert.match(prelude, /pid <> pg_catalog\.pg_backend_pid\(\) AND a\.usesysid IS NOT NULL AND/)
  // The pre-check counts the same sessions the in-transaction check refuses on.
  assert.match(destinationFactsSql(['users']), /pid <> pg_catalog\.pg_backend_pid\(\) AND a\.usesysid IS NOT NULL AND/)
  assert.match(prelude, new RegExp(`m.marker_id = '${MARKER}'::uuid AND m.server_identity = s.system_identifier::text`))
  assert.equal(lines.at(-1), 'LOCK TABLE public."users", public."external_identities" IN EXCLUSIVE MODE;')
  assert.throws(() => guardPrelude({ markerId: "x'; DROP", appTables: [] }))
})

test('the import session copies tables in foreign-key order, advances sequences, and commits last', () => {
  const entries = tablesOf(map, 'catalog')
  const parts = importParts({ markerId: MARKER, entries })
  assert.match(parts[0], /^\\set ON_ERROR_STOP on\nBEGIN;/)
  assert.match(parts[0], /data_import_refused:group_not_empty/)
  const copies = parts.filter((part) => typeof part === 'string' && part.startsWith('COPY '))
  assert.deepEqual(
    copies.map((part) => /COPY public\."([^"]+)"/.exec(part)[1]),
    entries.map((entry) => entry.app),
  )
  const producers = parts.filter((part) => typeof part !== 'string')
  assert.deepEqual(producers.map((part) => part.entry.source), entries.map((entry) => entry.source))
  parts.forEach((part, index) => {
    if (typeof part !== 'string') {
      assert.match(parts[index - 1], /FROM STDIN;\n$/)
      assert.equal(parts[index + 1], '\\.\n')
    }
  })
  assert.match(parts.at(-1), /pg_get_serial_sequence\('public\."catalog_imports"'/)
  assert.match(parts.at(-1), /COMMIT;\n$/)
  assert.equal(parts.filter((part) => typeof part === 'string' && part.includes('COMMIT')).length, 1)
})

test('discard deletes children before parents inside the guarded transaction', () => {
  const script = discardScript({ markerId: MARKER, appTables: ['users', 'external_identities', 'cards'] })
  const deletes = [...script.matchAll(/DELETE FROM public\."([^"]+)"/g)].map((match) => match[1])
  assert.deepEqual(deletes, ['cards', 'external_identities', 'users'])
  assert.ok(script.indexOf('pg_try_advisory_xact_lock') < script.indexOf('DELETE FROM'))
  assert.match(script, /COMMIT;\n$/)
})

test('session refusals are parsed from psql errors', () => {
  const stderr = 'psql:<stdin>:20: ERROR:  data_import_refused:database_busy: another session is connected to the database\nCONTEXT:  PL/pgSQL'
  assert.deepEqual(parseRefusal(stderr), { reason: 'database_busy', message: 'another session is connected to the database' })
  assert.equal(parseRefusal('ERROR:  duplicate key'), null)
})

test('the table list, collection counts, and rehearsal password SQL', () => {
  assert.deepEqual(parseTableList('public\tusers\nother\tx\n'), [
    { schema: 'public', table: 'users' },
    { schema: 'other', table: 'x' },
  ])
  assert.match(collectionCountsSql({ table: 'cards', userColumn: 'user_id', grouping: ['game', 'notes'] }), /count\(DISTINCT ROW\(t\."game", t\."notes"\)::text\)/)
  const rehearsal = rehearsalPasswordSql({ email: "a'b@example.test", password: 'pw' })
  assert.match(rehearsal, /crypt\('pw', gen_salt\('bf', 12\)\)/)
  assert.match(rehearsal, /WHERE email = 'a''b@example\.test' RETURNING 1;/)
  const state = signInStateSql("a'b@example.test")
  assert.match(state, /'hasPassword', bool_and\(u\.hashed_password IS NOT NULL\)/)
  assert.match(state, /WHERE u\.email = 'a''b@example\.test'/)
})

test('the restored copy runs the same PostgreSQL image as the stack database', () => {
  const compose = readFileSync(new URL('../../compose.yml', import.meta.url), 'utf8')
  assert.match(compose, new RegExp(`image: ${RESTORE_IMAGE.replace(/\./g, '\\.')}\\n`))
})

test('every session pins ISO dates, UTC, and exact floats, so both sides of a digest render text alike', () => {
  const pinned = '-c DateStyle=ISO -c TimeZone=UTC -c extra_float_digits=3'
  const sessions = {
    destination: destinationPsqlArgs('db1'),
    'restored copy (read)': scratchPsqlArgs('grimoire-import-source-x', { user: 'postgres', database: 'grimoire_dev' }),
    'restored copy (write)': scratchPsqlArgs('grimoire-import-source-x', { user: 'postgres', database: 'grimoire_dev', write: true }),
    'copy producer': copyOutArgs('grimoire-import-source-x', 'grimoire_dev', 'COPY (SELECT 1) TO STDOUT'),
  }
  for (const [label, args] of Object.entries(sessions)) {
    const options = args.filter((arg) => arg.startsWith('PGOPTIONS='))
    assert.equal(options.length, 1, label)
    assert.ok(options[0].endsWith(pinned), label)
  }
  assert.ok(!sessions['restored copy (write)'].some((arg) => arg.includes('default_transaction_read_only')))
  assert.ok(sessions['restored copy (read)'].some((arg) => arg.includes('default_transaction_read_only=on')))
})
