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
  insertStagedSql,
  keyText,
  missingParentsSql,
  parseAdjustments,
  parseDigest,
  parseRefusal,
  stagingSql,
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
  assert.match(into, /^COPY pg_temp\."import_stage_catalog_imports" \("id", .*\) FROM STDIN;$/)
  assert.doesNotMatch(into, /job_id/)
  assert.equal(copyOutSql(cards, { omitMissingParents: true }).includes('EXISTS (SELECT 1 FROM public."users" AS p'), true)
})

test('the row-hash digest hashes each row with md5 and aggregates in byte order of the key', () => {
  const sql = digestSql({ table: 'catalog_sets', columns: ['code', 'name'], types: ['character varying(255)', 'text'], key: ['code'] })
  assert.equal(
    sql,
    "SELECT count(*)::text || ' ' || md5(coalesce(string_agg(r.h, '' ORDER BY r.k COLLATE \"C\"), '')) " +
      'FROM (SELECT md5(ROW(t."code"::character varying(255), t."name"::text)::text) AS h, ROW(t."code"::character varying(255))::text AS k ' +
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

test('the import session stages tables in foreign-key order, inserts them, advances sequences, and commits last', () => {
  const entries = tablesOf(map, 'catalog')
  const parts = importParts({ markerId: MARKER, entries, map })
  assert.match(parts[0], /^\\set ON_ERROR_STOP on\nBEGIN;/)
  assert.match(parts[0], /data_import_refused:group_not_empty/)
  assert.ok(parts[0].indexOf('group_not_empty') < parts[0].indexOf('CREATE TEMP TABLE'))
  assert.match(parts[0], /CREATE TEMP TABLE "import_stage_catalog_prints" ON COMMIT DROP AS SELECT "id", .* FROM public\."catalog_prints" WITH NO DATA;/)
  const copies = parts.filter((part) => typeof part === 'string' && part.startsWith('COPY '))
  assert.deepEqual(
    copies.map((part) => /COPY pg_temp\."import_stage_([^"]+)"/.exec(part)[1]),
    entries.map((entry) => entry.app),
  )
  assert.deepEqual(
    [...parts.at(-1).matchAll(/INSERT INTO public\."([^"]+)" .* FROM pg_temp\."import_stage_([^"]+)";/g)].map((match) => [match[1], match[2]]),
    entries.map((entry) => [entry.app, entry.app]),
  )
  assert.doesNotMatch(parts.at(-1), /import_adjustments" \("table"/, 'the catalog declares no delete actions, so nothing is adjusted')
  const producers = parts.filter((part) => typeof part !== 'string')
  assert.deepEqual(producers.map((part) => part.entry.source), entries.map((entry) => entry.source))
  parts.forEach((part, index) => {
    if (typeof part !== 'string') {
      assert.match(parts[index - 1], /FROM STDIN;\n$/)
      assert.equal(parts[index + 1], '\\.\n')
    }
  })
  assert.match(parts.at(-1), /pg_get_serial_sequence\('public\."catalog_imports"'/)
  assert.match(parts.at(-1), /data_import_adjustments:/)
  assert.ok(parts.at(-1).indexOf('data_import_adjustments:') < parts.at(-1).indexOf('COMMIT;'))
  assert.match(parts.at(-1), /COMMIT;\n$/)
  assert.equal(parts.filter((part) => typeof part === 'string' && /^COMMIT;$/m.test(part)).length, 1)
})

test('the decks session applies each declared delete action to the staged rows, drops before nulls, in foreign-key order', () => {
  const parts = importParts({ markerId: MARKER, entries: tablesOf(map, 'decks'), map })
  const tail = parts.at(-1)
  const changes = [...tail.matchAll(/WITH changed AS \((DELETE FROM|UPDATE) pg_temp\."import_stage_([^"]+)" AS t (?:SET "[^"]+" = NULL )?WHERE t\."([^"]+)" IS NOT NULL AND NOT EXISTS \(SELECT 1 FROM ([^ ]+) AS p/g)].map(
    (match) => `${match[1] === 'UPDATE' ? 'null' : 'drop'} ${match[2]}.${match[3]} in ${match[4]}`,
  )
  assert.deepEqual(changes, [
    'drop decks.user_id in public."users"',
    'drop deck_entries.deck_id in pg_temp."import_stage_decks"',
    'drop deck_entries.oracle_card_id in public."catalog_oracle_cards"',
    'null deck_entries.catalog_print_id in public."catalog_prints"',
    'drop deck_commanders.deck_id in pg_temp."import_stage_decks"',
    'drop deck_commanders.oracle_card_id in public."catalog_oracle_cards"',
    'null deck_commanders.catalog_print_id in public."catalog_prints"',
  ])
  assert.match(tail, /RETURNING t\."id"::text AS k\) INSERT INTO pg_temp\."import_adjustments" \("table", "column", "action", "key"\) SELECT 'deck_entries', 'catalog_print_id', 'nulled', changed\.k FROM changed;/)
  // Every adjustment runs before the staged rows reach the app tables.
  assert.ok(tail.lastIndexOf('WITH changed AS') < tail.indexOf('INSERT INTO public."decks"'))
  assert.match(tail, /EXCEPTION WHEN unique_violation THEN[\s\S]*data_import_refused:adjustment_collision: [^\n]*% violates % \(%\)/)
  assert.match(tail, /GET STACKED DIAGNOSTICS v_constraint = CONSTRAINT_NAME, v_table = TABLE_NAME, v_detail = PG_EXCEPTION_DETAIL;/)
  const banlists = importParts({ markerId: MARKER, entries: tablesOf(map, 'banlists'), map }).at(-1)
  assert.match(banlists, /DELETE FROM pg_temp\."import_stage_mtg_banlist_entries" AS t WHERE t\."banlist_snapshot_id" IS NOT NULL AND NOT EXISTS \(SELECT 1 FROM pg_temp\."import_stage_mtg_banlist_snapshots"/)
  assert.match(banlists, /UPDATE pg_temp\."import_stage_mtg_banlist_entries" AS t SET "oracle_card_id" = NULL WHERE t\."oracle_card_id" IS NOT NULL AND NOT EXISTS \(SELECT 1 FROM public\."catalog_oracle_cards"/)
})

test('the analytics session drops a missing user\'s snapshots and events, and the dropped snapshots\' positions, before any insert', () => {
  const tail = importParts({ markerId: MARKER, entries: tablesOf(map, 'analytics'), map }).at(-1)
  const changes = [...tail.matchAll(/WITH changed AS \((DELETE FROM|UPDATE) pg_temp\."import_stage_([^"]+)" AS t (?:SET "[^"]+" = NULL )?WHERE t\."([^"]+)" IS NOT NULL AND NOT EXISTS \(SELECT 1 FROM ([^ ]+) AS p/g)].map(
    (match) => `${match[1] === 'UPDATE' ? 'null' : 'drop'} ${match[2]}.${match[3]} in ${match[4]}`,
  )
  assert.deepEqual(changes, [
    'drop collection_value_snapshots.user_id in public."users"',
    'drop collection_value_snapshot_positions.snapshot_id in pg_temp."import_stage_collection_value_snapshots"',
    'drop product_events.user_id in public."users"',
  ])
  assert.match(tail, /SELECT 'collection_value_snapshot_positions', 'snapshot_id', 'dropped', changed\.k FROM changed;/)
  assert.ok(tail.lastIndexOf('WITH changed AS') < tail.indexOf('INSERT INTO public."collection_value_snapshots"'))
  assert.ok(tail.indexOf('INSERT INTO public."collection_value_snapshots"') < tail.indexOf('INSERT INTO public."collection_value_snapshot_positions"'))
  assert.doesNotMatch(tail, /catalog_prints/, 'a position\'s print has no foreign key, so nothing adjusts it')
})

test('staging tables hold only the mapped columns, so an app-only column takes its default at the insert', () => {
  for (const group of Object.keys(map.groups)) {
    for (const entry of tablesOf(map, group)) {
      const staged = new RegExp(`CREATE TEMP TABLE "import_stage_${entry.app}" ON COMMIT DROP AS SELECT (.*) FROM public\\."${entry.app}" WITH NO DATA;`).exec(stagingSql([entry]))
      assert.ok(staged, entry.app)
      assert.deepEqual(staged[1].split(', '), entry.columns.map(([, app]) => `"${app}"`), entry.app)
    }
  }
  const entry = { app: 'events', columns: [['id', 'id'], ['name', 'label']], appOnly: ['recorded_at'] }
  const sql = stagingSql([entry])
  assert.match(sql, /CREATE TEMP TABLE "import_stage_events" ON COMMIT DROP AS SELECT "id", "label" FROM public\."events" WITH NO DATA;/)
  assert.doesNotMatch(sql, /recorded_at|LIKE/)
  assert.match(insertStagedSql([entry]), /INSERT INTO public\."events" \("id", "label"\) OVERRIDING SYSTEM VALUE SELECT "id", "label" FROM pg_temp\."import_stage_events";/)
})

test('a unique violation is an adjustment collision only when the adjustment nulled a column in that table', () => {
  const sql = insertStagedSql(tablesOf(map, 'identity'))
  const handler = sql.slice(sql.indexOf('EXCEPTION WHEN unique_violation THEN'))
  assert.match(
    handler,
    /IF EXISTS \(SELECT 1 FROM pg_temp\."import_adjustments" AS a WHERE a\."table" = v_table AND a\."action" = 'nulled'\) THEN\n\s+RAISE EXCEPTION 'data_import_refused:adjustment_collision: after the adjustments for missing parents, % violates % \(%\); nothing was imported'/,
  )
  const neutral = /END IF;\n\s+RAISE EXCEPTION 'data_import_refused:unique_violation: % violates % \(%\); nothing was imported', v_table, v_constraint, v_detail;\nEND\n\$insert\$;$/.exec(handler)
  assert.ok(neutral, 'any other unique violation refuses with a neutral reason')
  assert.doesNotMatch(neutral[0], /adjustment/)
  assert.deepEqual(
    parseRefusal('ERROR:  data_import_refused:unique_violation: users violates users_email_index (Key (email)=(a)); nothing was imported'),
    { reason: 'unique_violation', message: 'users violates users_email_index (Key (email)=(a)); nothing was imported' },
  )
})

test('the adjustment report line is parsed, and a missing or broken line reads as null', () => {
  const rows = [{ table: 'decks', column: 'user_id', action: 'dropped', key: 'd2' }]
  assert.deepEqual(parseAdjustments(`noise\ndata_import_adjustments:${JSON.stringify(rows)}\n`), rows)
  assert.deepEqual(parseAdjustments('data_import_adjustments:[]'), [])
  assert.equal(parseAdjustments(''), null)
  assert.equal(parseAdjustments('data_import_adjustments:{oops'), null)
  assert.equal(parseAdjustments('data_import_adjustments:{}'), null)
})

test('a digest replays a recorded adjustment: dropped keys are left out and nulled columns digest as null', () => {
  const sql = digestSql({
    table: 'deck_entries',
    columns: ['id', 'catalog_print_id'],
    types: ['uuid', 'uuid'],
    key: ['id'],
    dropped: ['e3', "e'4"],
    nulled: { catalog_print_id: ['e2'] },
  })
  assert.match(sql, /md5\(ROW\(t\."id"::uuid, \(CASE WHEN t\."id"::uuid::text = ANY\(ARRAY\['e2'\]::text\[\]\) THEN NULL ELSE t\."catalog_print_id" END\)::uuid\)::text\)/)
  assert.match(sql, /FROM public\."deck_entries" AS t WHERE NOT \(t\."id"::uuid::text = ANY\(ARRAY\['e3', 'e''4'\]::text\[\]\)\)\) AS r$/)
  const filtered = digestSql({ table: 'cards', columns: ['id'], types: ['uuid'], key: ['id'], filter: '(x)', dropped: ['c1'] })
  assert.match(filtered, / WHERE \(x\) AND NOT \(t\."id"::uuid::text = ANY\(ARRAY\['c1'\]::text\[\]\)\)\) AS r$/)
  assert.equal(
    digestSql({ table: 't', columns: ['a'], types: ['text'], key: ['a'], dropped: [], nulled: { a: [] } }),
    digestSql({ table: 't', columns: ['a'], types: ['text'], key: ['a'] }),
  )
  assert.equal(keyText('t', ['a', 'b']), 'ROW(t."a", t."b")::text')
  // A source key of another type is cast to the app type before it is matched as text.
  assert.equal(keyText('t', ['a', 'b'], ['uuid', 'integer']), 'ROW(t."a"::uuid, t."b"::integer)::text')
  const composite = digestSql({ table: 't', columns: ['b', 'a'], types: ['integer', 'uuid'], key: ['a', 'b'], dropped: ['(x,1)'] })
  assert.match(composite, /WHERE NOT \(ROW\(t\."a"::uuid, t\."b"::integer\)::text = ANY\(ARRAY\['\(x,1\)'\]::text\[\]\)\)/)
  assert.match(composite, /ROW\(t\."a"::uuid, t\."b"::integer\)::text AS k/)
  assert.throws(() => digestSql({ table: 't', columns: ['a'], types: ['uuid'], key: ['b'] }), /key column b among the columns/)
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
