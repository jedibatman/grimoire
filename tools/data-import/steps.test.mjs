import assert from 'node:assert/strict'
import { existsSync, readFileSync, statSync, writeFileSync } from 'node:fs'
import { PassThrough } from 'node:stream'
import { test } from 'node:test'

import { main, readSecret, signIn } from './import.mjs'
import { Refusal } from './lib/errors.mjs'
import { RESTORE_IMAGE } from './lib/scratch.mjs'
import { TABLE_LIST_SQL } from './lib/sql.mjs'
import { backup, cleanup, discard, importGroup, restoreTest, spotCheck, verify } from './lib/steps.mjs'
import { DB_CONTAINER, fakeDependencies, fakeWorld, MARKER_ID, setService, SOURCE, sourceInspect } from './testing/fakes.mjs'

const STAMP = '20261124T100000Z'
const SOURCE_DATABASE = 'grimoire_dev'
const ISSUER = 'https://issuer.example.test'

/** A fresh set of dependencies (a new process, as the CLI would start) over one world and one store root. */
function session(world, handler, root) {
  return fakeDependencies(world, handler, root ? { root } : {})
}

async function refusal(promise, reason) {
  await assert.rejects(promise, (error) => {
    assert.ok(error instanceof Refusal, error.stack)
    assert.equal(error.reason, reason, error.message)
    return true
  })
}

function touchesSource(call) {
  return (call.args ?? []).some((arg) => arg.includes(SOURCE.name) || arg.includes(SOURCE.volume) || arg === SOURCE.id)
}

async function backedUp(overrides) {
  const { world, handler } = fakeWorld(overrides)
  const first = session(world, handler)
  await backup({ sourceContainer: SOURCE.name, sourceDatabase: SOURCE_DATABASE }, first.deps)
  return { world, handler, root: first.root, first }
}

async function restored(overrides, options = {}) {
  const context = await backedUp(overrides)
  await restoreTest(options, session(context.world, context.handler, context.root).deps)
  return context
}

function writeVerified(store, group, passed = true) {
  store.writeRecord('imported', MARKER_ID, group, { group, importId: `import-${group}`, run: STAMP })
  store.writeRecord('verified', MARKER_ID, group, { group, importId: `import-${group}`, run: STAMP, passed })
}

// ---------------------------------------------------------------------------
// backup

test('backup of a stopped source copies its volume read-only and dumps from a scratch server on the copy', async () => {
  const { world, handler } = fakeWorld()
  const { deps, raw, root } = session(world, handler)
  const run = await backup({ sourceContainer: SOURCE.name, sourceDatabase: SOURCE_DATABASE }, deps)

  const sourceCalls = raw.calls.filter(touchesSource)
  assert.deepEqual(
    sourceCalls.map((call) => call.args[0]),
    ['inspect', 'run', 'inspect'],
  )
  assert.ok(!raw.calls.some((call) => ['start', 'stop', 'restart', 'kill'].includes(call.args?.[0])))
  assert.ok(!raw.calls.some((call) => call.args?.[0] === 'exec' && touchesSource(call)))
  const copy = sourceCalls[1].args
  assert.ok(copy.includes(`${SOURCE.volume}:/from:ro`))
  assert.ok(copy.includes('grimoire-import-pgcopy-20261124T100000Z:/to'))
  assert.deepEqual(copy.slice(-4), [SOURCE.image, '-a', '/from/.', '/to/'], 'cp -a keeps ownership and modes, run from the source image ID')
  assert.ok(copy.includes('--rm') && copy.includes('none'))

  const server = raw.calls.find((call) => call.args?.[0] === 'run' && call.args.includes('--detach'))
  assert.equal(server.args.at(-1), SOURCE.image)
  assert.ok(server.args.includes('grimoire-import-pgcopy-20261124T100000Z:/var/lib/postgresql/data'))
  assert.ok(!server.args.some((arg) => arg === '-p' || arg.startsWith('--publish')))
  const dump = raw.calls.find((call) => call.args?.includes('pg_dump'))
  assert.equal(dump.args[1], 'grimoire-import-pgcopy-20261124T100000Z')
  assert.ok(raw.calls.some((call) => call.args?.join(' ') === 'volume rm grimoire-import-pgcopy-20261124T100000Z'))

  assert.equal(run.steps.backup.mode, 'stopped')
  assert.equal(run.source.startedAt, SOURCE.startedAt)
  assert.ok(existsSync(deps.store.runFile(STAMP, 'source.dump')))
  assert.equal(deps.store.readRunJson(STAMP, 'counts.json')['public.users'], 2)
  assert.deepEqual(deps.store.readRunJson(STAMP, 'clients.json'), [{ id: 'c1', name: 'personal', redirectUris: ['http://localhost/callback'] }])
  assert.equal(deps.store.readRunJson(STAMP, 'source.dump.sha256.json').sha256, 'f'.repeat(64))
  assert.ok(root)
})

test('backup deletes the copy and refuses when the stopped source started or stopped meanwhile', async () => {
  for (const after of [sourceInspect({ startedAt: '2026-11-24T09:59:00Z' }), sourceInspect({ running: true }), sourceInspect({ finishedAt: 'x' })]) {
    const { world, handler } = fakeWorld({ inspects: [sourceInspect(), after] })
    const { deps, raw } = session(world, handler)
    await refusal(backup({ sourceContainer: SOURCE.name, sourceDatabase: SOURCE_DATABASE }, deps), 'source_changed')
    assert.ok(raw.calls.some((call) => call.args?.join(' ') === 'volume rm grimoire-import-pgcopy-20261124T100000Z'))
    assert.ok(!raw.calls.some((call) => call.args?.includes('--detach')))
    assert.ok(!raw.calls.some((call) => call.args?.includes('pg_dump')))
  }
})

test('backup of a running source counts and dumps one read-only snapshot, sending only allowlisted statements', async () => {
  const { world, handler } = fakeWorld({ inspects: [sourceInspect({ running: true })] })
  const { deps, raw } = session(world, handler)
  const run = await backup({ sourceContainer: SOURCE.name, sourceDatabase: SOURCE_DATABASE }, deps)
  const sessionCall = raw.calls.find((call) => call.kind === 'session')
  assert.ok(sessionCall.args.includes('PGOPTIONS=-c default_transaction_read_only=on -c DateStyle=ISO -c TimeZone=UTC -c extra_float_digits=3'))
  assert.equal(sessionCall.queries[0], 'BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY')
  assert.equal(sessionCall.queries[1], 'SELECT pg_export_snapshot()')
  assert.equal(sessionCall.queries[2], TABLE_LIST_SQL)
  assert.ok(sessionCall.queries.slice(3, -1).every((sql) => /^SELECT count\(\*\) FROM "public"\."[a-z_]+"$/.test(sql)))
  assert.equal(sessionCall.queries.at(-1), 'ROLLBACK')
  assert.ok(sessionCall.closed)
  const dump = raw.calls.find((call) => call.args?.includes('pg_dump'))
  assert.ok(dump.args.includes('--snapshot=00000003-0000001B-1'))
  assert.ok(world.events.indexOf('query ROLLBACK') > world.events.findIndex((event) => event.startsWith('exec exec')), 'the snapshot stays open during pg_dump')
  assert.ok(!raw.calls.some((call) => call.args?.[0] === 'run'))
  assert.equal(run.steps.backup.mode, 'running')
  assert.equal(deps.store.readRunJson(STAMP, 'clients.json'), null, 'the running path reads clients from the restored copy instead')
})

test('backup refuses a source in the app\'s own Compose projects or one of its scratch containers', async () => {
  for (const inspect of [sourceInspect({ project: 'grimoire-app' }), sourceInspect({ project: 'grimoire-validate' }), sourceInspect({ name: 'grimoire-import-source-x' })]) {
    const { world, handler } = fakeWorld({ inspects: [inspect] })
    const { deps, raw } = session(world, handler)
    await refusal(backup({ sourceContainer: SOURCE.name, sourceDatabase: SOURCE_DATABASE }, deps), 'source_container')
    assert.equal(raw.calls.length, 1)
    assert.deepEqual(deps.store.listRuns(), [])
  }
})

// ---------------------------------------------------------------------------
// restore-test

test('restore-test restores into an unpublished PostgreSQL 16 scratch container and compares counts', async () => {
  const context = await backedUp()
  const { deps, raw } = session(context.world, context.handler, context.root)
  const run = await restoreTest({}, deps)
  const server = raw.calls.find((call) => call.args?.[0] === 'run')
  assert.equal(server.args.at(-1), RESTORE_IMAGE)
  assert.ok(server.args.includes('grimoire-import-source-20261124T100000Z'))
  assert.ok(server.args.includes('grimoire.import=disposable'))
  assert.ok(!server.args.some((arg) => arg === '-p' || arg.startsWith('--publish')))
  const restore = raw.calls.find((call) => call.args?.includes('pg_restore'))
  assert.ok(restore.args.includes('--exit-on-error'))
  assert.equal(run.steps.restoreTest.container, 'grimoire-import-source-20261124T100000Z')
  assert.ok(!raw.calls.some(touchesSource), 'restore-test never touches the source')
  await refusal(restoreTest({}, session(context.world, context.handler, context.root).deps), 'step_order')
})

test('restore-test refuses before a backup, a changed dump, a count mismatch, and an incomplete map', async () => {
  const { world, handler } = fakeWorld()
  await refusal(restoreTest({}, session(world, handler).deps), 'step_order')

  const changed = await backedUp()
  writeFileSync(changed.first.deps.store.runFile(STAMP, 'source.dump'), '')
  await refusal(restoreTest({}, session(changed.world, changed.handler, changed.root).deps), 'dump_changed')

  const mismatch = await backedUp()
  mismatch.world.restoredCounts = { ...mismatch.world.counts, 'public.users': 1 }
  await assert.rejects(restoreTest({}, session(mismatch.world, mismatch.handler, mismatch.root).deps), /public\.users: backup counted 2, restored copy has 1/)

  const incomplete = fakeWorld()
  incomplete.world.sourceSchema.push({ schema: 'public', table: 'trade_offers', columns: ['id'] })
  incomplete.world.counts['public.trade_offers'] = 3
  const before = session(incomplete.world, incomplete.handler)
  await backup({ sourceContainer: SOURCE.name, sourceDatabase: SOURCE_DATABASE }, before.deps)
  await assert.rejects(
    restoreTest({}, session(incomplete.world, incomplete.handler, before.root).deps),
    /table_map_incomplete[\s\S]*public\.trade_offers holds 3 row\(s\) and is neither mapped, pending, nor skipped/,
  )
})

test('--rehearsal is accepted only for grimoire-validate and replaces one account\'s password in the restored copy', async () => {
  const wrong = await backedUp()
  await refusal(
    restoreTest({ rehearsal: true, rehearsalUser: 'owner@example.test', destination: 'app' }, session(wrong.world, wrong.handler, wrong.root).deps),
    'rehearsal_destination',
  )
  const missing = await backedUp({ rehearsalRows: 0 })
  await refusal(
    restoreTest({ rehearsal: true, rehearsalUser: 'nobody@example.test', destination: 'validate' }, session(missing.world, missing.handler, missing.root).deps),
    'rehearsal_user',
  )
  const context = await backedUp()
  const { deps, raw } = session(context.world, context.handler, context.root)
  const run = await restoreTest({ rehearsal: true, rehearsalUser: 'owner@example.test', destination: 'validate' }, deps)
  assert.deepEqual(run.rehearsal, { email: 'owner@example.test', destination: 'validate' })
  const update = raw.calls.find((call) => call.input?.includes('gen_salt'))
  assert.ok(update.args.includes('grimoire-import-source-20261124T100000Z'), 'the password changes only in the restored copy')
  const file = deps.store.runFile(STAMP, 'rehearsal-account.json')
  assert.equal(statSync(file).mode & 0o777, 0o600)
  assert.equal(JSON.parse(readFileSync(file, 'utf8')).email, 'owner@example.test')
})

// ---------------------------------------------------------------------------
// import

test('import copies a group in one guarded destination session from the restored copy, committing last', async () => {
  const context = await restored()
  const { deps, raw } = session(context.world, context.handler, context.root)
  const record = await importGroup({ group: 'identity', destination: 'validate' }, deps)
  const stream = raw.calls.find((call) => call.kind === 'stream')
  assert.ok(stream.args.includes(DB_CONTAINER))
  assert.deepEqual(stream.args.slice(-4), ['-U', 'grimoire_migrator', '-d', 'grimoire'])
  const producers = stream.parts.filter((part) => typeof part !== 'string')
  assert.deepEqual(
    producers.map((part) => /FROM public\."([^"]+)"/.exec(part.args.at(-1))[1]),
    ['users', 'external_identities'],
  )
  assert.ok(producers.every((part) => part.args.includes('grimoire-import-source-20261124T100000Z')))
  assert.match(stream.parts[0], /pg_try_advisory_xact_lock/)
  assert.match(stream.parts.at(-1), /COMMIT;\n$/)
  assert.deepEqual(record.rows, { users: 2, external_identities: 1 })
  assert.equal(record.markerId, MARKER_ID)
  assert.deepEqual(deps.store.readRecord('imported', MARKER_ID, 'identity').rows, record.rows)
  assert.ok(!raw.calls.some(touchesSource), 'import never touches the source')
})

test('import refuses before copying anything when the destination is not quiet or not fresh', async () => {
  const cases = [
    ['web running', (world) => setService(world, 'web', 'running'), 'stack_state', /web is running/],
    ['worker running', (world) => setService(world, 'worker', 'running'), 'stack_state', /worker is running/],
    ['db down', (world) => setService(world, 'db', 'exited'), 'stack_state', /one running db/],
    ['migrate failed', (world) => Object.assign(world.containers.find((c) => c.service === 'migrate'), { Status: 'Exited (1) 1 minute ago' }), 'stack_state', /migrate has not completed/],
    ['another session', (world) => (world.facts.otherSessions = 1), 'import_preconditions', /database_busy/],
    ['a row already there', (world) => (world.rows.users = 1), 'import_preconditions', /group_not_empty: users holds 1/],
    ['marker mismatch', (world) => (world.facts.marker.serverIdentity = '1'), 'import_preconditions', /marker_mismatch/],
    ['no marker', (world) => (world.facts.marker = null), 'import_preconditions', /no marker/],
    ['superuser', (world) => Object.assign(world.facts, { user: 'postgres', superuser: true }), 'import_preconditions', /not the non-superuser grimoire_migrator/],
    ['identity shape', (world) => (world.facts.marker.manifestVersion = 'v2'), 'import_preconditions', /identity shape: the marker is v2/],
    ['extra app column', (world) => world.appColumns.users.push({ name: 'nickname', type: 'text' }), 'import_preconditions', /unmapped column\(s\) nickname/],
  ]
  for (const [label, arrange, reason, message] of cases) {
    const context = await restored()
    arrange(context.world)
    const { deps, raw } = session(context.world, context.handler, context.root)
    await assert.rejects(importGroup({ group: 'identity', destination: 'validate' }, deps), (error) => {
      assert.equal(error.reason, reason, label)
      assert.match(error.message, message, label)
      return true
    })
    assert.ok(!raw.calls.some((call) => call.kind === 'stream'), label)
  }
})

test('import checks only the group\'s own and parent shapes', async () => {
  const context = await restored()
  context.world.facts.shapeVersions = { catalog: 'v2', collection: 'v1' }
  await assert.rejects(importGroup({ group: 'catalog', destination: 'validate' }, session(context.world, context.handler, context.root).deps), /catalog shape: shape_versions\.catalog is v2/)
  const record = await importGroup({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps)
  assert.equal(record.group, 'identity')
})

test('import refuses a group before its parents are verified into the same database, naming the parent', async () => {
  const context = await restored()
  const { deps } = session(context.world, context.handler, context.root)
  await assert.rejects(importGroup({ group: 'collection', destination: 'validate' }, deps), (error) => {
    assert.match(error.message, /parent group identity has no passing verification/)
    assert.match(error.message, /parent group catalog has no passing verification/)
    return true
  })
  writeVerified(deps.store, 'identity')
  writeVerified(deps.store, 'catalog', false)
  await assert.rejects(importGroup({ group: 'collection', destination: 'validate' }, deps), /parent group catalog has no passing verification/)
})

test('import reports source rows with a missing parent by table and refuses before copying', async () => {
  const context = await restored({ missing: [{ table: 'cards', column: 'user_id', parent: 'users', missing: 2 }] })
  const { deps, raw, logs } = session(context.world, context.handler, context.root)
  writeVerified(deps.store, 'identity')
  writeVerified(deps.store, 'catalog')
  await refusal(importGroup({ group: 'collection', destination: 'validate' }, deps), 'missing_parents')
  assert.ok(logs.some((line) => line === 'Missing parent: 2 cards row(s) reference a missing users through user_id.'))
  assert.ok(!raw.calls.some((call) => call.kind === 'stream'))
})

test('import refuses a rehearsal run into grimoire-app, any other destination, an unknown group, and a run that was cleaned up', async () => {
  const rehearsal = await restored({}, { rehearsal: true, rehearsalUser: 'owner@example.test', destination: 'validate' })
  rehearsal.world.project = 'grimoire-app'
  await assert.rejects(
    importGroup({ group: 'identity', destination: 'app' }, session(rehearsal.world, rehearsal.handler, rehearsal.root).deps),
    /is a rehearsal .* imports only into grimoire-validate/,
  )
  const context = await restored()
  await refusal(importGroup({ group: 'identity', destination: 'grimoire' }, session(context.world, context.handler, context.root).deps), 'destination_not_allowed')
  await refusal(importGroup({ group: 'identity', destination: 'grimoire-app-db' }, session(context.world, context.handler, context.root).deps), 'destination_not_allowed')
  await assert.rejects(
    importGroup({ group: 'rulings', destination: 'validate' }, session(context.world, context.handler, context.root).deps),
    /unknown group "rulings"; groups: identity, catalog, collection, decks, banlists, analytics, rules/,
  )
  // A group a later change will add names its owner.
  const later = session(context.world, context.handler, context.root).deps
  later.map = { ...later.map, pending: [{ source: 'trade_offers', group: 'trades', owner: 'migrate-trades' }] }
  await assert.rejects(importGroup({ group: 'trades', destination: 'validate' }, later), /group trades is pending; migrate-trades adds it/)
  await cleanup({}, session(context.world, context.handler, context.root).deps)
  await assert.rejects(importGroup({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps), /was cleaned up/)
})

test('a refusal or failure inside the session rolls the group back and records nothing', async () => {
  const busy = await restored({
    streamResult: { status: 3, stderr: 'psql:<stdin>:9: ERROR:  data_import_refused:database_busy: another session is connected to the database' },
  })
  const busyDeps = session(busy.world, busy.handler, busy.root).deps
  await assert.rejects(importGroup({ group: 'identity', destination: 'validate' }, busyDeps), (error) => {
    assert.equal(error.reason, 'database_busy')
    assert.match(error.message, /rolled back; every table in the group is empty/)
    return true
  })
  assert.equal(busyDeps.store.readRecord('imported', MARKER_ID, 'identity'), null)

  const failed = await restored({ streamResult: { status: 3, stderr: 'ERROR:  insert or update on table "external_identities" violates foreign key constraint' } })
  const failedDeps = session(failed.world, failed.handler, failed.root).deps
  await assert.rejects(importGroup({ group: 'identity', destination: 'validate' }, failedDeps), /import failed: rolled back; every table in the group is empty/)
  assert.equal(failedDeps.store.readRecord('imported', MARKER_ID, 'identity'), null)
})

// ---------------------------------------------------------------------------
// verify

test('import into grimoire-app succeeds from a normal run and records the app destination', async () => {
  const context = await restored()
  context.world.project = 'grimoire-app'
  const { deps, raw } = session(context.world, context.handler, context.root)
  const record = await importGroup({ group: 'identity', destination: 'app' }, deps)
  assert.equal(record.destination, 'grimoire-app')
  assert.equal(record.state, 'imported')
  assert.deepEqual(record.rows, { users: 2, external_identities: 1 })
  assert.ok(raw.calls.find((call) => call.kind === 'stream').args.includes(DB_CONTAINER))
  assert.deepEqual(deps.store.readRecord('imported', MARKER_ID, 'identity'), record)
})

test('a commit whose counts cannot be read back is still recorded, and verify then runs normally', async () => {
  const context = await restored({ factsFailuresAfterStream: 1 })
  const deps = session(context.world, context.handler, context.root).deps
  await assert.rejects(importGroup({ group: 'identity', destination: 'validate' }, deps), /committed and is recorded, but its row counts could not be read back/)
  const record = deps.store.readRecord('imported', MARKER_ID, 'identity')
  assert.equal(record.state, 'imported')
  assert.equal(record.rows, null)
  assert.match(record.rowsUnread, /connection to server lost/)
  const report = await verify({ group: 'identity', destination: 'validate', upstreamIssuer: ISSUER }, session(context.world, context.handler, context.root).deps)
  assert.equal(report.passed, true)
  assert.equal(report.importId, record.importId)
})

test('an import that never reports its result leaves an in-flight record that verify refuses and discard clears', async () => {
  // The session dies after COMMIT reached the server: the rows are there, the status is not 0,
  // and the tables cannot be read back.
  const context = await restored({
    factsFailuresAfterStream: 1,
    streamResult: () => {
      context.world.rows.users = 2
      context.world.rows.external_identities = 1
      return { status: 2, stderr: 'psql: error: connection to server lost' }
    },
  })
  await assert.rejects(
    importGroup({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps),
    /could not re-read the group's tables .* the in-flight record stays, so run `discard --group identity`/,
  )
  const deps = session(context.world, context.handler, context.root).deps
  const record = deps.store.readRecord('imported', MARKER_ID, 'identity')
  assert.equal(record.state, 'in-flight')
  assert.equal(record.run, STAMP)
  assert.equal(record.markerId, MARKER_ID)
  assert.ok(record.importId)

  await assert.rejects(verify({ group: 'identity', destination: 'validate', upstreamIssuer: ISSUER }, deps), (error) => {
    assert.equal(error.reason, 'verify_preconditions')
    assert.match(error.message, /never recorded its result, so its rows cannot be trusted; run `discard --group identity` and import it again/)
    return true
  })
  await assert.rejects(importGroup({ group: 'identity', destination: 'validate' }, deps), /never recorded its result; `discard` it first/)

  assert.deepEqual(await discard({ group: 'identity', destination: 'validate' }, deps), ['identity'])
  assert.equal(context.world.rows.users, 0)
  assert.equal(deps.store.readRecord('imported', MARKER_ID, 'identity'), null)

  context.world.streamResult = null
  const again = await importGroup({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps)
  assert.equal(again.state, 'imported')
  const report = await verify({ group: 'identity', destination: 'validate', upstreamIssuer: ISSUER }, session(context.world, context.handler, context.root).deps)
  assert.equal(report.passed, true)
})

test('a failed session keeps the in-flight record while another session is connected, even with the group empty', async () => {
  const context = await restored({
    streamResult: () => {
      context.world.facts.otherSessions = 1
      return { status: 3, stderr: 'server closed the connection unexpectedly' }
    },
  })
  const deps = session(context.world, context.handler, context.root).deps
  await assert.rejects(importGroup({ group: 'identity', destination: 'validate' }, deps), /every table in the group is empty, but 1 other session\(s\) are connected, so the in-flight record stays/)
  assert.equal(deps.store.readRecord('imported', MARKER_ID, 'identity').state, 'in-flight')
  context.world.facts.otherSessions = 0
  assert.deepEqual(await discard({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps), ['identity'])
  assert.equal(deps.store.readRecord('imported', MARKER_ID, 'identity'), null)
})

test('a failed session that leaves rows keeps the in-flight record and says so', async () => {
  const context = await restored({
    streamResult: () => {
      context.world.rows.users = 2
      return { status: 3, stderr: 'server closed the connection unexpectedly' }
    },
  })
  const deps = session(context.world, context.handler, context.root).deps
  await assert.rejects(importGroup({ group: 'identity', destination: 'validate' }, deps), /ROWS REMAIN: .*"users":2.* run `discard --group identity`/)
  assert.equal(deps.store.readRecord('imported', MARKER_ID, 'identity').state, 'in-flight')
})

test('every group in one database imports from one run: a group defaults to the run already in use and refuses another', async () => {
  const context = await restored()
  await importGroup({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps)
  // A newer backup exists, but catalog still defaults to identity's run.
  const newer = '20261125T100000Z'
  const { deps } = session(context.world, context.handler, context.root)
  deps.store.createRun(newer, { source: { container: SOURCE.name, database: SOURCE_DATABASE }, steps: { backup: { sha256: 'x' }, restoreTest: { container: 'grimoire-import-source-20261125T100000Z' } } })
  await assert.rejects(importGroup({ group: 'catalog', destination: 'validate', run: newer }, deps), (error) => {
    assert.equal(error.reason, 'import_preconditions')
    assert.match(error.message, /already holds identity from run 20261124T100000Z; import every group from that run, not 20261125T100000Z/)
    return true
  })
  const record = await importGroup({ group: 'catalog', destination: 'validate' }, session(context.world, context.handler, context.root).deps)
  assert.equal(record.run, STAMP)
})

test('verify compares counts and row-hash digests once, and records counts and digests only', async () => {
  const context = await restored()
  await importGroup({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps)

  context.world.issuers = { [ISSUER]: 1, 'http://localhost:4000': 2 }
  const { deps, raw } = session(context.world, context.handler, context.root)
  const report = await verify({ group: 'identity', destination: 'validate', upstreamIssuer: ISSUER }, deps)
  assert.equal(report.passed, true)
  assert.deepEqual(report.tables.map((table) => [table.table, table.sourceRows, table.destinationRows, table.match]), [
    ['users', 2, 2, true],
    ['external_identities', 1, 1, true],
  ])
  assert.deepEqual(report.checks.issuer, { expected: ISSUER, others: { 'http://localhost:4000': 2 } })
  assert.equal(report.importId, 'import-0001')
  const digests = raw.calls.filter((call) => call.input?.includes('md5(ROW('))
  assert.equal(digests.length, 4)
  assert.ok(digests.some((call) => call.args.includes('grimoire-import-source-20261124T100000Z') && call.input.includes('FROM public."users"')))
  assert.ok(digests.some((call) => call.args.includes(DB_CONTAINER) && call.input.includes('FROM public."users"')))
  assert.ok(!JSON.stringify(report).includes('hashed_password'))

  await assert.rejects(
    verify({ group: 'identity', destination: 'validate', upstreamIssuer: ISSUER }, session(context.world, context.handler, context.root).deps),
    /already verified \(passed\); verify runs once per import/,
  )
})

test('identity verify without --upstream-issuer passes and warns about every stored issuer', async () => {
  const context = await restored()
  await importGroup({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps)
  const { deps, logs } = session(context.world, context.handler, context.root)
  const report = await verify({ group: 'identity', destination: 'validate' }, deps)
  assert.equal(report.passed, true)
  assert.deepEqual(report.checks.issuer, { expected: null, others: { [ISSUER]: 1 } })
  assert.ok(logs.some((line) => /WARNING: 1 external identity has issuer https:\/\/issuer\.example\.test, and no --upstream-issuer was given\. External sign-in will not link/.test(line)))
})

test('verify fails on a digest or per-user collection difference, and refuses while the stack runs', async () => {
  const context = await restored()
  await importGroup({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps)
  context.world.destinationDigests.users = `2 ${'9'.repeat(32)}`
  const { deps, logs } = session(context.world, context.handler, context.root)
  const report = await verify({ group: 'identity', destination: 'validate', upstreamIssuer: ISSUER }, deps)
  assert.equal(report.passed, false)
  assert.ok(logs.some((line) => /FAILED[\s\S]*users: count or digest differs[\s\S]*discard --group identity/.test(line)))

  const collection = await restored()
  const store = session(collection.world, collection.handler, collection.root).deps.store
  writeVerified(store, 'identity')
  writeVerified(store, 'catalog')
  await importGroup({ group: 'collection', destination: 'validate' }, session(collection.world, collection.handler, collection.root).deps)
  collection.world.collection.destination = { u1: [3, 2] }
  setService(collection.world, 'web', 'running')
  await refusal(verify({ group: 'collection', destination: 'validate' }, session(collection.world, collection.handler, collection.root).deps), 'stack_state')
  setService(collection.world, 'web', 'exited')
  const failed = await verify({ group: 'collection', destination: 'validate' }, session(collection.world, collection.handler, collection.root).deps)
  assert.equal(failed.passed, false)
  assert.deepEqual(failed.checks.collection, { users: 1, differing: 1 })
})

// ---------------------------------------------------------------------------
// discard

test('discard deletes a group that failed verification so it can be imported again, and refuses one that passed', async () => {
  const context = await restored()
  await importGroup({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps)
  context.world.destinationDigests.users = `2 ${'9'.repeat(32)}`
  await verify({ group: 'identity', destination: 'validate', upstreamIssuer: ISSUER }, session(context.world, context.handler, context.root).deps)

  const { deps, raw } = session(context.world, context.handler, context.root)
  assert.deepEqual(await discard({ group: 'identity', destination: 'validate' }, deps), ['identity'])
  const script = raw.calls.find((call) => call.input?.includes('DELETE FROM')).input
  assert.match(script, /pg_try_advisory_xact_lock/)
  assert.deepEqual(
    [...script.matchAll(/DELETE FROM public\."([^"]+)"/g)].map((match) => match[1]),
    ['product_events', 'collection_value_snapshot_positions', 'collection_value_snapshots', 'deck_commanders', 'deck_entries', 'decks', 'cards', 'external_identities', 'users'],
  )
  assert.equal(deps.store.readRecord('imported', MARKER_ID, 'identity'), null)
  assert.equal(context.world.rows.users, 0)

  delete context.world.destinationDigests.users
  await importGroup({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps)
  const report = await verify({ group: 'identity', destination: 'validate', upstreamIssuer: ISSUER }, session(context.world, context.handler, context.root).deps)
  assert.equal(report.passed, true)
  await refusal(discard({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps), 'discard_preconditions')
})

test('discard refuses while a descendant group the tool never imported holds rows', async () => {
  const context = await restored()
  await importGroup({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps)
  context.world.rows.cards = 5
  const { deps, raw } = session(context.world, context.handler, context.root)
  await assert.rejects(discard({ group: 'identity', destination: 'validate' }, deps), (error) => {
    assert.equal(error.reason, 'discard_preconditions')
    assert.match(error.message, /cards \(group collection, not imported by this tool\) holds 5 row\(s\)/)
    return true
  })
  assert.ok(!raw.calls.some((call) => call.input?.includes('DELETE FROM')))
  assert.equal(context.world.rows.users, 2)
})

test('discard removes child groups imported after the group first, and refuses a child that passed', async () => {
  const context = await restored()
  const { deps, raw } = session(context.world, context.handler, context.root)
  writeVerified(deps.store, 'identity')
  writeVerified(deps.store, 'catalog', false)
  deps.store.writeRecord('imported', MARKER_ID, 'collection', { group: 'collection', run: STAMP })
  assert.deepEqual(await discard({ group: 'catalog', destination: 'validate' }, deps), ['catalog', 'collection'])
  const deletes = [...raw.calls.find((call) => call.input?.includes('DELETE FROM')).input.matchAll(/DELETE FROM public\."([^"]+)"/g)].map((match) => match[1])
  assert.deepEqual(deletes.slice(0, 6), ['mtg_banlist_entries', 'mtg_banlist_snapshots', 'deck_commanders', 'deck_entries', 'decks', 'cards'])
  assert.equal(deletes.at(-1), 'catalog_imports')
  assert.equal(deps.store.readRecord('imported', MARKER_ID, 'collection'), null)

  const passedChild = await restored()
  const store = session(passedChild.world, passedChild.handler, passedChild.root).deps.store
  writeVerified(store, 'catalog', false)
  writeVerified(store, 'collection', true)
  await assert.rejects(
    discard({ group: 'catalog', destination: 'validate' }, session(passedChild.world, passedChild.handler, passedChild.root).deps),
    /child group collection passed verification/,
  )
})

// ---------------------------------------------------------------------------
// spot-check

test('spot-check reads catalog readiness, and checks that a copied bcrypt hash verifies and is rehashed on sign-in', async () => {
  const context = await restored()
  const store = session(context.world, context.handler, context.root).deps.store
  writeVerified(store, 'catalog')
  writeVerified(store, 'identity')
  await refusal(spotCheck({ group: 'catalog', destination: 'validate' }, session(context.world, context.handler, context.root).deps), 'stack_state')
  setService(context.world, 'web', 'running')
  setService(context.world, 'worker', 'running')

  const catalog = await spotCheck({ group: 'catalog', destination: 'validate' }, session(context.world, context.handler, context.root).deps)
  assert.equal(catalog.passed, true)
  context.world.readiness = { status: 'ready', catalog: { state: 'not_ready' } }
  const retry = await spotCheck({ group: 'catalog', destination: 'validate' }, session(context.world, context.handler, context.root).deps)
  assert.deepEqual([retry.catalogState, retry.passed], ['not_ready', false])

  context.world.signInStates = [
    { found: true, bcrypt: true, hashDigest: 'a', lastLoginAt: null },
    { found: true, bcrypt: false, hashDigest: 'b', lastLoginAt: '2026-11-24 10:05:00' },
  ]
  const { deps, prompts, signIns } = session(context.world, context.handler, context.root)
  const identity = await spotCheck({ group: 'identity', destination: 'validate', email: 'owner@example.test' }, deps)
  assert.deepEqual([identity.signInStatus, identity.rehashed, identity.signedIn, identity.passed], [200, true, true, true])
  assert.match(prompts[0], /^Password for owner@example\.test \(not shown\):$/)
  assert.deepEqual(signIns, [{ baseUrl: 'http://localhost:4110', email: 'owner@example.test', password: 'owner-password' }])
  assert.ok(!JSON.stringify(identity).includes('owner-password'))

  context.world.signInStates = [
    { found: true, bcrypt: true, hashDigest: 'a', lastLoginAt: null },
    { found: true, bcrypt: true, hashDigest: 'a', lastLoginAt: null },
  ]
  context.world.signInStatus = 400
  const refused = await spotCheck({ group: 'identity', destination: 'validate', email: 'owner@example.test' }, session(context.world, context.handler, context.root).deps)
  assert.deepEqual([refused.signInStatus, refused.signedIn, refused.passed], [400, false, false])

  // The status alone fails the check, even when the database shows a sign-in and a rehash.
  context.world.signInStates = [
    { found: true, bcrypt: true, hashDigest: 'a', lastLoginAt: null },
    { found: true, bcrypt: false, hashDigest: 'b', lastLoginAt: '2026-11-24 10:06:00' },
  ]
  context.world.signInStatus = 429
  const limited = await spotCheck({ group: 'identity', destination: 'validate', email: 'owner@example.test' }, session(context.world, context.handler, context.root).deps)
  assert.deepEqual([limited.signInStatus, limited.rehashed, limited.signedIn, limited.passed], [429, true, true, false])

  // An unanswered password prompt fails the command line with exit 1, never 0.
  context.world.signInStates = [{ found: true, bcrypt: true, hashDigest: 'a', lastLoginAt: null }]
  context.world.secretClosed = true
  const errors = []
  const original = console.error
  console.error = (message) => errors.push(String(message))
  try {
    const closedDeps = session(context.world, context.handler, context.root).deps
    assert.equal(await main(['spot-check', '--group', 'identity', '--destination', 'validate', '--email', 'owner@example.test'], closedDeps, {}), 1)
    assert.match(errors.at(-1), /input closed/)
  } finally {
    console.error = original
  }
})

test('spot-check refuses an account whose copied hash was already rehashed, and needs an account', async () => {
  const context = await restored()
  writeVerified(session(context.world, context.handler, context.root).deps.store, 'identity')
  setService(context.world, 'web', 'running')
  await refusal(spotCheck({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps), 'spot_check_account')
  context.world.signInStates = [{ found: true, bcrypt: false, hashDigest: 'b', lastLoginAt: 'x' }]
  await assert.rejects(
    spotCheck({ group: 'identity', destination: 'validate', email: 'owner@example.test' }, session(context.world, context.handler, context.root).deps),
    /no longer has its copied bcrypt hash/,
  )
})

test('spot-check checks an account without a password by an emailed-link sign-in the owner makes', async () => {
  const context = await restored()
  writeVerified(session(context.world, context.handler, context.root).deps.store, 'identity')
  setService(context.world, 'web', 'running')
  context.world.signInStates = [
    { found: true, hasPassword: false, bcrypt: null, hashDigest: null, lastLoginAt: '2026-11-01 09:00:00' },
    { found: true, hasPassword: false, bcrypt: null, hashDigest: null, lastLoginAt: '2026-11-24 10:05:00' },
  ]
  const { deps, prompts, signIns } = session(context.world, context.handler, context.root)
  const linked = await spotCheck({ group: 'identity', destination: 'validate', email: 'owner@example.test' }, deps)
  assert.deepEqual([linked.method, linked.signedIn, linked.passed], ['emailed-link', true, true])
  assert.deepEqual(deps.store.readRecord('spot-checked', linked.markerId, 'identity'), linked)
  assert.match(prompts[0], /has no password\. Sign in at http:\/\/localhost:4110\/users\/log-in, open the newest link in http:\/\/localhost:4110\/dev\/mailbox/)
  assert.deepEqual(signIns, [])

  context.world.signInStates = [
    { found: true, hasPassword: false, bcrypt: null, hashDigest: null, lastLoginAt: '2026-11-24 10:05:00' },
    { found: true, hasPassword: false, bcrypt: null, hashDigest: null, lastLoginAt: '2026-11-24 10:05:00' },
  ]
  const missed = await spotCheck({ group: 'identity', destination: 'validate', email: 'owner@example.test' }, session(context.world, context.handler, context.root).deps)
  assert.deepEqual([missed.signedIn, missed.passed], [false, false])

  context.world.signInStates = [{ found: true, hasPassword: false, bcrypt: null, hashDigest: null, lastLoginAt: null }]
  context.world.secretClosed = true
  await assert.rejects(
    spotCheck({ group: 'identity', destination: 'validate', email: 'owner@example.test' }, session(context.world, context.handler, context.root).deps),
    /input closed/,
  )
})

// ---------------------------------------------------------------------------
// cleanup

test('cleanup removes only labelled scratch containers and volumes and keeps the dump and reports', async () => {
  const context = await restored()
  context.world.scratchContainers = [
    { ID: 's1', Names: 'grimoire-import-source-20261124T100000Z', Labels: 'grimoire.import=disposable,grimoire.import.run=20261124T100000Z' },
    { ID: 'o1', Names: 'grimoire-app-db-1', Labels: 'grimoire.import=disposable' },
  ]
  context.world.scratchVolumes = [
    { Name: 'grimoire-import-source-20261124T100000Z', Labels: 'grimoire.import=disposable' },
    { Name: 'grimoire_postgres-data', Labels: 'grimoire.import=disposable' },
  ]
  const { deps, raw } = session(context.world, context.handler, context.root)
  const removed = await cleanup({}, deps)
  assert.deepEqual(removed, { containers: ['s1'], volumes: ['grimoire-import-source-20261124T100000Z'] })
  assert.ok(raw.calls.some((call) => call.args?.join(' ') === 'rm --force --volumes s1'))
  assert.ok(!raw.calls.some((call) => call.args?.includes('o1') || (call.args?.[0] === 'volume' && call.args.includes('grimoire_postgres-data'))))
  assert.ok(existsSync(deps.store.runFile(STAMP, 'source.dump')))
  assert.ok(deps.store.readRun(STAMP).cleaned)
})

// ---------------------------------------------------------------------------
// a later group: restore a cleaned run again, and adjust for parents missing from the destination

const DECK_COUNTS = {
  'public.decks': 2,
  'public.deck_entries': 4,
  'public.deck_commanders': 2,
  'public.mtg_banlist_snapshots': 1,
  'public.mtg_banlist_entries': 3,
}
const ANALYTICS_COUNTS = {
  'public.collection_value_snapshots': 3,
  'public.collection_value_snapshot_positions': 6,
  'public.product_events': 4,
}
const RULES_COUNTS = {
  'public.mtg_rulesets': 3,
  'public.mtg_rule_entries': 12,
}
const REHEARSAL = { rehearsal: true, rehearsalUser: 'owner@example.test', destination: 'validate' }
/** A call that creates a scratch object or restores into one. */
const RESTORE_CALLS = (call) =>
  ['run', 'cp'].includes(call.args?.[0]) || (call.args?.[0] === 'volume' && call.args[1] === 'create') || Boolean(call.args?.includes('pg_restore'))

/** The owner's first run: identity, catalog, and collection imported and verified from one backup, then cleaned up. */
async function firstGroupsCleaned({ rehearsal = false } = {}) {
  const { world, handler } = fakeWorld()
  Object.assign(world.counts, DECK_COUNTS, ANALYTICS_COUNTS, RULES_COUNTS)
  const first = session(world, handler)
  const raws = [first.raw]
  const next = () => {
    const step = session(world, handler, first.root)
    raws.push(step.raw)
    return step.deps
  }
  await backup({ sourceContainer: SOURCE.name, sourceDatabase: SOURCE_DATABASE }, first.deps)
  await restoreTest(rehearsal ? REHEARSAL : {}, next())
  for (const group of ['identity', 'catalog', 'collection']) {
    await importGroup({ group, destination: 'validate' }, next())
    assert.equal((await verify({ group, destination: 'validate', upstreamIssuer: ISSUER }, next())).passed, true, group)
  }
  await cleanup({}, next())
  return { world, handler, root: first.root, next, raws }
}

test('a cleaned run is restored again from its kept dump, and the later groups import and verify from the new copy', async () => {
  const context = await firstGroupsCleaned()
  await assert.rejects(importGroup({ group: 'decks', destination: 'validate' }, context.next()), /was cleaned up, so its restored copy is gone/)

  const { deps, raw, logs } = session(context.world, context.handler, context.root)
  const run = await restoreTest({ destination: 'validate' }, deps)
  assert.equal(run.cleaned, undefined)
  assert.deepEqual(run.steps.restoreTest, {
    at: '2026-11-24T10:00:00.000Z',
    container: 'grimoire-import-source-20261124T100000Z',
    destination: 'grimoire-validate',
    markerId: MARKER_ID,
  })
  assert.equal(run.restores.length, 1)
  assert.equal(run.restores[0].container, 'grimoire-import-source-20261124T100000Z')
  assert.ok(run.restores[0].cleaned, 'the earlier restore and its cleanup stay as history')
  const server = raw.calls.find((call) => call.args?.[0] === 'run')
  assert.equal(server.args.at(-1), RESTORE_IMAGE)
  assert.ok(server.args.includes('grimoire.import=disposable') && server.args.includes('none'))
  assert.ok(raw.calls.find((call) => call.args?.includes('pg_restore')).args.includes('--exit-on-error'))
  assert.ok(!raw.calls.some(touchesSource), 'restoring again never touches the source')
  assert.ok(logs.some((line) => /Restored again from the kept dump for the groups not yet imported into grimoire-validate/.test(line)))

  for (const group of ['decks', 'banlists', 'analytics', 'rules']) {
    const step = session(context.world, context.handler, context.root)
    const record = await importGroup({ group, destination: 'validate' }, step.deps)
    assert.equal(record.run, STAMP, group)
    assert.ok(step.raw.calls.find((call) => call.kind === 'stream').parts.filter((part) => typeof part !== 'string').every((part) => part.args.includes('grimoire-import-source-20261124T100000Z')))
    assert.equal((await verify({ group, destination: 'validate' }, context.next())).passed, true, group)
  }
  assert.deepEqual(deps.store.readRecord('imported', MARKER_ID, 'decks').rows, { decks: 2, deck_entries: 4, deck_commanders: 2 })
  assert.deepEqual(deps.store.readRecord('imported', MARKER_ID, 'banlists').rows, { mtg_banlist_snapshots: 1, mtg_banlist_entries: 3 })
  assert.deepEqual(deps.store.readRecord('imported', MARKER_ID, 'analytics').rows, {
    collection_value_snapshots: 3,
    collection_value_snapshot_positions: 6,
    product_events: 4,
  })
  assert.deepEqual(deps.store.readRecord('imported', MARKER_ID, 'rules').rows, { mtg_rulesets: 3, mtg_rule_entries: 12 })

  // Restored again, the run is no longer cleaned: restore-test refuses it until cleanup runs.
  await refusal(restoreTest({ destination: 'validate' }, context.next()), 'step_order')
  await cleanup({}, context.next())
  await assert.rejects(restoreTest({ destination: 'validate' }, context.next()), /every mapped group is already imported into the destination/)
})

test('restoring a cleaned run again needs --destination, and each refusal changes nothing', async () => {
  const context = await firstGroupsCleaned()
  const OTHER_RUN = '20261125T100000Z'
  const cases = [
    ['no destination', {}, () => {}, 'step_order', /was cleaned up; restore it again with --destination <app\|validate>/],
    ['another destination', { destination: 'grimoire' }, () => {}, 'destination_not_allowed', /the destination must be/],
    ['db down', { destination: 'validate' }, (world) => setService(world, 'db', 'exited'), 'stack_state', /one running db/],
    ['not a rehearsal', { destination: 'validate', rehearsal: true, rehearsalUser: 'owner@example.test' }, () => {}, 'step_order', /is not a rehearsal; restore it again without --rehearsal/],
    [
      'a database without this run',
      { destination: 'validate' },
      (world) => (world.facts.marker = { ...world.facts.marker, markerId: '1b5a2c1e-1111-4222-8333-444455556666' }),
      'step_order',
      /holds no group from run 20261124T100000Z/,
    ],
    [
      'a database holding another run',
      { destination: 'validate' },
      (_world, store) => store.writeRecord('imported', MARKER_ID, 'decks', { group: 'decks', run: OTHER_RUN, state: 'imported' }),
      'step_order',
      /holds group decks from run 20261125T100000Z, not 20261124T100000Z/,
    ],
    [
      'nothing left to import',
      { destination: 'validate' },
      (_world, store) => {
        store.removeRecord('imported', MARKER_ID, 'decks')
        store.writeRecord('imported', MARKER_ID, 'decks', { group: 'decks', run: STAMP, state: 'imported' })
        store.writeRecord('imported', MARKER_ID, 'banlists', { group: 'banlists', run: STAMP, state: 'imported' })
        store.writeRecord('imported', MARKER_ID, 'analytics', { group: 'analytics', run: STAMP, state: 'imported' })
        store.writeRecord('imported', MARKER_ID, 'rules', { group: 'rules', run: STAMP, state: 'imported' })
      },
      'step_order',
      /every mapped group is already imported into the destination/,
    ],
  ]
  for (const [label, options, arrange, reason, message] of cases) {
    const { world, handler } = context
    const saved = structuredClone({ containers: world.containers, facts: world.facts })
    const { deps, raw } = session(world, handler, context.root)
    arrange(world, deps.store)
    const before = JSON.stringify(deps.store.readRun(STAMP))
    await assert.rejects(restoreTest(options, deps), (error) => {
      assert.equal(error.reason, reason, label)
      assert.match(error.message, message, label)
      return true
    })
    assert.ok(!raw.calls.some(RESTORE_CALLS), `${label}: nothing was created or restored`)
    assert.equal(JSON.stringify(deps.store.readRun(STAMP)), before, `${label}: the run state is unchanged`)
    Object.assign(world, saved)
  }

  // A changed dump refuses before anything is created, too.
  context.world.adjustments = []
  const store = session(context.world, context.handler, context.root).deps.store
  store.removeRecord('imported', MARKER_ID, 'decks')
  store.removeRecord('imported', MARKER_ID, 'banlists')
  store.removeRecord('imported', MARKER_ID, 'analytics')
  store.removeRecord('imported', MARKER_ID, 'rules')
  writeFileSync(store.runFile(STAMP, 'source.dump'), '')
  const { deps, raw } = session(context.world, context.handler, context.root)
  await refusal(restoreTest({ destination: 'validate' }, deps), 'dump_changed')
  assert.ok(!raw.calls.some(RESTORE_CALLS))
  assert.ok(deps.store.readRun(STAMP).cleaned)
})

test('--destination without --rehearsal is only for a cleaned run', async () => {
  const context = await backedUp()
  const { deps, raw } = session(context.world, context.handler, context.root)
  await assert.rejects(restoreTest({ destination: 'validate' }, deps), (error) => {
    assert.equal(error.reason, 'step_order')
    assert.match(error.message, /--destination without --rehearsal restores a cleaned run again, and run 20261124T100000Z has not been cleaned up/)
    return true
  })
  assert.ok(!raw.calls.some(RESTORE_CALLS))
})

test('a cleaned rehearsal run is restored again only as the same rehearsal, with the same test password, into grimoire-validate', async () => {
  const context = await firstGroupsCleaned({ rehearsal: true })
  const store = session(context.world, context.handler, context.root).deps.store
  const { password } = store.readRunJson(STAMP, 'rehearsal-account.json')
  await assert.rejects(restoreTest({ destination: 'validate' }, context.next()), /is a rehearsal; restore it again with --rehearsal --rehearsal-user owner@example\.test --destination validate/)
  await assert.rejects(
    restoreTest({ ...REHEARSAL, rehearsalUser: 'someone@example.test' }, context.next()),
    /rehearses with owner@example\.test, not someone@example\.test/,
  )
  context.world.project = 'grimoire-app'
  const aimedAtApp = session(context.world, context.handler, context.root)
  await refusal(restoreTest({ ...REHEARSAL, destination: 'app' }, aimedAtApp.deps), 'rehearsal_destination')
  assert.deepEqual(aimedAtApp.raw.calls, [], 'a rehearsal aimed at grimoire-app refuses before opening any destination session')
  const noUser = session(context.world, context.handler, context.root)
  await refusal(restoreTest({ rehearsal: true, destination: 'validate' }, noUser.deps), 'rehearsal_user')
  assert.deepEqual(noUser.raw.calls, [], 'a rehearsal without --rehearsal-user refuses before opening any destination session')
  const withoutRehearsal = session(context.world, context.handler, context.root)
  await assert.rejects(restoreTest({ destination: 'app' }, withoutRehearsal.deps), (error) => {
    assert.equal(error.reason, 'step_order')
    assert.match(error.message, /is a rehearsal; restore it again with --rehearsal --rehearsal-user owner@example\.test --destination validate/)
    return true
  })
  assert.deepEqual(withoutRehearsal.raw.calls, [], 'a cleaned rehearsal run aimed at grimoire-app without --rehearsal refuses before opening any destination session')
  const wrongUser = session(context.world, context.handler, context.root)
  await assert.rejects(restoreTest({ ...REHEARSAL, rehearsalUser: 'someone@example.test' }, wrongUser.deps), /rehearses with owner@example\.test/)
  assert.deepEqual(wrongUser.raw.calls, [], 'a rehearsal with another account refuses before opening any destination session')
  context.world.project = 'grimoire-validate'
  assert.ok(store.readRun(STAMP).cleaned, 'the refusals changed nothing')

  const { deps, raw } = session(context.world, context.handler, context.root)
  const run = await restoreTest(REHEARSAL, deps)
  assert.deepEqual(run.rehearsal, { email: 'owner@example.test', destination: 'validate' })
  const update = raw.calls.find((call) => call.input?.includes('gen_salt'))
  assert.ok(update.args.includes('grimoire-import-source-20261124T100000Z'))
  assert.ok(update.input.includes(`crypt('${password}'`), 'the new copy gets the same test password')
  assert.equal(store.readRunJson(STAMP, 'rehearsal-account.json').password, password)
  assert.equal(statSync(store.runFile(STAMP, 'rehearsal-account.json')).mode & 0o777, 0o600)
})

test('import drops and nulls rows whose parents are missing from the destination, records their keys, and verify digests the adjusted rows', async () => {
  const context = await firstGroupsCleaned()
  await restoreTest({ destination: 'validate' }, context.next())
  context.world.adjustments = [
    { table: 'decks', column: 'user_id', action: 'dropped', key: 'd2' },
    { table: 'deck_commanders', column: 'deck_id', action: 'dropped', key: 'f2' },
    { table: 'deck_commanders', column: 'catalog_print_id', action: 'nulled', key: 'f1' },
    { table: 'deck_entries', column: 'deck_id', action: 'dropped', key: 'e4' },
    { table: 'deck_entries', column: 'oracle_card_id', action: 'dropped', key: 'e3' },
    { table: 'deck_entries', column: 'catalog_print_id', action: 'nulled', key: 'e2' },
  ]
  const { deps, raw, logs } = session(context.world, context.handler, context.root)
  const record = await importGroup({ group: 'decks', destination: 'validate' }, deps)
  assert.deepEqual(record.adjustments, [
    { table: 'decks', dropped: 1, droppedKeys: ['d2'], nulled: 0, nulledKeys: {} },
    { table: 'deck_entries', dropped: 2, droppedKeys: ['e4', 'e3'], nulled: 1, nulledKeys: { catalog_print_id: ['e2'] } },
    { table: 'deck_commanders', dropped: 1, droppedKeys: ['f2'], nulled: 1, nulledKeys: { catalog_print_id: ['f1'] } },
  ])
  assert.deepEqual(record.rows, { decks: 1, deck_entries: 2, deck_commanders: 1 })
  assert.deepEqual(deps.store.readRecord('imported', MARKER_ID, 'decks').adjustments, record.adjustments)
  assert.ok(
    logs.some((line) =>
      line.startsWith(
        'Adjusted for parents missing from the destination: decks dropped 1, nulled 0; deck_entries dropped 2, nulled 1 (catalog_print_id); deck_commanders dropped 1, nulled 1 (catalog_print_id).',
      ),
    ),
    logs.join('\n'),
  )
  const tail = raw.calls.find((call) => call.kind === 'stream').parts.at(-1)
  assert.match(tail, /DELETE FROM pg_temp\."import_stage_decks" AS t WHERE t\."user_id" IS NOT NULL AND NOT EXISTS \(SELECT 1 FROM public\."users"/)
  assert.match(tail, /UPDATE pg_temp\."import_stage_deck_entries" AS t SET "catalog_print_id" = NULL/)

  const checked = session(context.world, context.handler, context.root)
  const report = await verify({ group: 'decks', destination: 'validate' }, checked.deps)
  assert.equal(report.passed, true)
  assert.deepEqual(
    report.tables.map((table) => [table.table, table.sourceRows, table.destinationRows, table.adjusted]),
    [
      ['decks', 1, 1, { dropped: 1, nulled: 0 }],
      ['deck_entries', 2, 2, { dropped: 2, nulled: 1 }],
      ['deck_commanders', 1, 1, { dropped: 1, nulled: 1 }],
    ],
  )
  const digest = (container, table) =>
    checked.raw.calls.find((call) => call.args.includes(container) && call.input?.includes('md5(ROW(') && call.input.includes(`FROM public."${table}" AS t`)).input
  const sourceEntries = digest('grimoire-import-source-20261124T100000Z', 'deck_entries')
  assert.match(sourceEntries, /WHERE NOT \(t\."id"::text::text = ANY\(ARRAY\['e4', 'e3'\]::text\[\]\)\)/)
  assert.match(sourceEntries, /\(CASE WHEN t\."id"::text::text = ANY\(ARRAY\['e2'\]::text\[\]\) THEN NULL ELSE t\."catalog_print_id" END\)::text/)
  assert.doesNotMatch(digest(DB_CONTAINER, 'deck_entries'), /CASE WHEN|ANY\(ARRAY/, 'the destination side digests its rows as they are')
  assert.ok(!JSON.stringify(report).includes('e3'), 'the verification report records counts and digests, not keys')

  // A banlist entry whose Oracle card is gone keeps its row, with the card nulled.
  context.world.adjustments = [{ table: 'mtg_banlist_entries', column: 'oracle_card_id', action: 'nulled', key: 'b2' }]
  const banlists = await importGroup({ group: 'banlists', destination: 'validate' }, context.next())
  assert.deepEqual(banlists.rows, { mtg_banlist_snapshots: 1, mtg_banlist_entries: 3 })
  assert.deepEqual(banlists.adjustments.at(-1), { table: 'mtg_banlist_entries', dropped: 0, droppedKeys: [], nulled: 1, nulledKeys: { oracle_card_id: ['b2'] } })
  const banlistCheck = session(context.world, context.handler, context.root)
  assert.equal((await verify({ group: 'banlists', destination: 'validate' }, banlistCheck.deps)).passed, true)
  assert.match(
    banlistCheck.raw.calls.find((call) => call.args.includes('grimoire-import-source-20261124T100000Z') && call.input?.includes('FROM public."mtg_banlist_entries" AS t')).input,
    /CASE WHEN t\."id"::text::text = ANY\(ARRAY\['b2'\]::text\[\]\) THEN NULL ELSE t\."oracle_card_id" END/,
  )
})

test('a nulled print that collides with a no-print entry refuses, naming the deck and the constraint, and imports nothing', async () => {
  const context = await firstGroupsCleaned()
  await restoreTest({ destination: 'validate' }, context.next())
  context.world.streamResult = {
    status: 3,
    stderr:
      'psql:<stdin>:60: ERROR:  data_import_refused:adjustment_collision: after the adjustments for missing parents, deck_entries violates ' +
      'deck_entries_deck_id_section_oracle_card_id_index (Key (deck_id, section, oracle_card_id)=(d1, mainboard, o1) already exists.); nothing was imported\n' +
      'CONTEXT:  PL/pgSQL function inline_code_block line 12 at RAISE',
  }
  const deps = context.next()
  await assert.rejects(importGroup({ group: 'decks', destination: 'validate' }, deps), (error) => {
    assert.equal(error.reason, 'adjustment_collision')
    assert.match(error.message, /deck_entries_deck_id_section_oracle_card_id_index \(Key \(deck_id, section, oracle_card_id\)=\(d1, mainboard/)
    assert.match(error.message, /rolled back; every table in the group is empty/)
    return true
  })
  assert.equal(deps.store.readRecord('imported', MARKER_ID, 'decks'), null)
  assert.deepEqual([context.world.rows.decks, context.world.rows.deck_entries, context.world.rows.deck_commanders], [0, 0, 0])

  // Once the owner has decided, the import can run again.
  context.world.streamResult = null
  assert.equal((await importGroup({ group: 'decks', destination: 'validate' }, context.next())).state, 'imported')
})

test('the deck groups still refuse source-missing parents, a non-empty table, a wrong shape, and parents not verified', async () => {
  const cases = [
    ['source-missing parent', (world) => (world.missing = [{ table: 'deck_entries', column: 'oracle_card_id', parent: 'catalog_oracle_cards', missing: 1 }]), 'missing_parents', /1 deck_entries row\(s\) reference a missing catalog_oracle_cards row through oracle_card_id/],
    ['a deck already there', (world) => (world.rows.decks = 1), 'import_preconditions', /group_not_empty: decks holds 1 row/],
    ['deck shape absent', (world) => (world.facts.shapeVersions = { catalog: 'v1', collection: 'v1' }), 'import_preconditions', /decks shape: shape_versions\.decks is absent, but this tool was written for v1/],
    ['catalog shape changed', (world) => (world.facts.shapeVersions = { catalog: 'v2', collection: 'v1', decks: 'v1' }), 'import_preconditions', /catalog shape: shape_versions\.catalog is v2/],
  ]
  for (const [label, arrange, reason, message] of cases) {
    const context = await firstGroupsCleaned()
    await restoreTest({ destination: 'validate' }, context.next())
    arrange(context.world)
    const { deps, raw } = session(context.world, context.handler, context.root)
    await assert.rejects(importGroup({ group: 'decks', destination: 'validate' }, deps), (error) => {
      assert.equal(error.reason, reason, label)
      assert.match(error.message, message, label)
      return true
    })
    assert.ok(!raw.calls.some((call) => call.kind === 'stream'), label)
    assert.equal(deps.store.readRecord('imported', MARKER_ID, 'decks'), null, label)
  }
  const fresh = await restored()
  await assert.rejects(importGroup({ group: 'banlists', destination: 'validate' }, session(fresh.world, fresh.handler, fresh.root).deps), /parent group catalog has no passing verification/)
})

test('analytics drops a user missing from the destination with that user\'s snapshots, positions, and events, reports their keys, and verify passes', async () => {
  const context = await firstGroupsCleaned()
  await restoreTest({ destination: 'validate' }, context.next())
  context.world.adjustments = [
    { table: 'collection_value_snapshots', column: 'user_id', action: 'dropped', key: 's2' },
    { table: 'collection_value_snapshot_positions', column: 'snapshot_id', action: 'dropped', key: 'p3' },
    { table: 'collection_value_snapshot_positions', column: 'snapshot_id', action: 'dropped', key: 'p4' },
    { table: 'product_events', column: 'user_id', action: 'dropped', key: 'v2' },
  ]
  const { deps, raw, logs } = session(context.world, context.handler, context.root)
  const record = await importGroup({ group: 'analytics', destination: 'validate' }, deps)
  assert.deepEqual(record.adjustments, [
    { table: 'collection_value_snapshots', dropped: 1, droppedKeys: ['s2'], nulled: 0, nulledKeys: {} },
    { table: 'collection_value_snapshot_positions', dropped: 2, droppedKeys: ['p3', 'p4'], nulled: 0, nulledKeys: {} },
    { table: 'product_events', dropped: 1, droppedKeys: ['v2'], nulled: 0, nulledKeys: {} },
  ])
  assert.deepEqual(record.rows, { collection_value_snapshots: 2, collection_value_snapshot_positions: 4, product_events: 3 })
  assert.deepEqual(deps.store.readRecord('imported', MARKER_ID, 'analytics').adjustments, record.adjustments)
  assert.ok(
    logs.some((line) =>
      line.startsWith(
        'Adjusted for parents missing from the destination: collection_value_snapshots dropped 1, nulled 0; collection_value_snapshot_positions dropped 2, nulled 0; product_events dropped 1, nulled 0.',
      ),
    ),
    logs.join('\n'),
  )
  const stream = raw.calls.find((call) => call.kind === 'stream')
  assert.deepEqual(
    stream.parts.filter((part) => typeof part !== 'string').map((part) => /FROM public\."([^"]+)" AS t/.exec(part.args.at(-1))[1]),
    ['collection_value_snapshots', 'collection_value_snapshot_positions', 'product_events'],
    'the copy runs in foreign-key order',
  )
  assert.match(stream.parts.at(-1), /DELETE FROM pg_temp\."import_stage_product_events" AS t WHERE t\."user_id" IS NOT NULL AND NOT EXISTS \(SELECT 1 FROM public\."users"/)

  const checked = session(context.world, context.handler, context.root)
  const report = await verify({ group: 'analytics', destination: 'validate' }, checked.deps)
  assert.equal(report.passed, true)
  assert.deepEqual(
    report.tables.map((table) => [table.table, table.sourceRows, table.destinationRows, table.adjusted]),
    [
      ['collection_value_snapshots', 2, 2, { dropped: 1, nulled: 0 }],
      ['collection_value_snapshot_positions', 4, 4, { dropped: 2, nulled: 0 }],
      ['product_events', 3, 3, { dropped: 1, nulled: 0 }],
    ],
  )
  const sourcePositions = checked.raw.calls.find(
    (call) => call.args.includes('grimoire-import-source-20261124T100000Z') && call.input?.includes('FROM public."collection_value_snapshot_positions" AS t'),
  ).input
  assert.match(sourcePositions, /WHERE NOT \(t\."id"::text::text = ANY\(ARRAY\['p3', 'p4'\]::text\[\]\)\)/)
  assert.ok(!JSON.stringify(report).includes('p3'), 'the verification report records counts and digests, not keys')

  // A second import refuses: the group is already imported, and its tables hold rows.
  await assert.rejects(importGroup({ group: 'analytics', destination: 'validate' }, context.next()), /already imported/)
})

test('analytics refuses a source column the map does not list, a source-missing user, a non-empty table, a missing shape, and an unverified identity', async () => {
  const cases = [
    [
      'unlisted source column',
      (world) =>
        (world.sourceSchema = world.sourceSchema.map((table) => (table.table === 'product_events' ? { ...table, columns: [...table.columns, 'session_id'] } : table))),
      'table_map_incomplete',
      /source column product_events\.session_id is neither copied nor dropped/,
    ],
    [
      'source-missing user',
      (world) => (world.missing = [{ table: 'product_events', column: 'user_id', parent: 'users', missing: 2 }]),
      'missing_parents',
      /2 product_events row\(s\) reference a missing users row through user_id/,
    ],
    ['an event already there', (world) => (world.rows.product_events = 1), 'import_preconditions', /group_not_empty: product_events holds 1 row/],
    [
      'analytics shape absent',
      (world) => (world.facts.shapeVersions = { catalog: 'v1', collection: 'v1', decks: 'v1' }),
      'import_preconditions',
      /analytics shape: shape_versions\.analytics is absent, but this tool was written for v1/,
    ],
  ]
  for (const [label, arrange, reason, message] of cases) {
    const context = await firstGroupsCleaned()
    await restoreTest({ destination: 'validate' }, context.next())
    arrange(context.world)
    const { deps, raw } = session(context.world, context.handler, context.root)
    await assert.rejects(importGroup({ group: 'analytics', destination: 'validate' }, deps), (error) => {
      assert.equal(error.reason, reason, label)
      assert.match(error.message, message, label)
      return true
    })
    assert.ok(!raw.calls.some((call) => call.kind === 'stream'), label)
    assert.equal(deps.store.readRecord('imported', MARKER_ID, 'analytics'), null, label)
  }
  const fresh = await restored()
  await assert.rejects(
    importGroup({ group: 'analytics', destination: 'validate' }, session(fresh.world, fresh.handler, fresh.root).deps),
    /parent group identity has no passing verification/,
  )
})

test('an import whose adjustment report was not read is recorded, and verify refuses it until it is discarded', async () => {
  const context = await firstGroupsCleaned()
  await restoreTest({ destination: 'validate' }, context.next())
  context.world.streamResult = () => {
    Object.assign(context.world.rows, { decks: 2, deck_entries: 4, deck_commanders: 2 })
    return { status: 0, stdout: '' }
  }
  await assert.rejects(importGroup({ group: 'decks', destination: 'validate' }, context.next()), /committed, but its adjustment report could not be read/)
  const deps = context.next()
  assert.equal(deps.store.readRecord('imported', MARKER_ID, 'decks').adjustments, null)
  await assert.rejects(verify({ group: 'decks', destination: 'validate' }, deps), (error) => {
    assert.equal(error.reason, 'verify_preconditions')
    assert.match(error.message, /recorded no adjustment report/)
    return true
  })
  assert.deepEqual(await discard({ group: 'decks', destination: 'validate' }, context.next()), ['decks'])
})

// ---------------------------------------------------------------------------
// the whole rehearsal, and the command line

test('a full rehearsal touches the source only through inspect and the read-only copy', async () => {
  const { world, handler } = fakeWorld()
  const first = session(world, handler)
  const all = [first.raw]
  const next = () => {
    const step = session(world, handler, first.root)
    all.push(step.raw)
    return step.deps
  }
  await backup({ sourceContainer: SOURCE.name, sourceDatabase: SOURCE_DATABASE }, first.deps)
  await restoreTest({ rehearsal: true, rehearsalUser: 'owner@example.test', destination: 'validate' }, next())
  for (const group of ['identity', 'catalog', 'collection']) {
    await importGroup({ group, destination: 'validate' }, next())
    const report = await verify({ group, destination: 'validate', upstreamIssuer: ISSUER }, next())
    assert.equal(report.passed, true, group)
  }
  setService(world, 'web', 'running')
  world.signInStates = [
    { found: true, bcrypt: true, hashDigest: 'a', lastLoginAt: null },
    { found: true, bcrypt: false, hashDigest: 'b', lastLoginAt: '2026-11-24 10:05:00' },
  ]
  await assert.rejects(spotCheck({ group: 'identity', destination: 'validate', email: 'someone@example.test' }, next()), (error) => {
    assert.equal(error.reason, 'spot_check_account')
    assert.match(error.message, /signs in only as its rehearsal account/)
    return true
  })
  const spot = session(world, handler, first.root)
  all.push(spot.raw)
  assert.equal((await spotCheck({ group: 'identity', destination: 'validate' }, spot.deps)).passed, true)
  assert.deepEqual(spot.prompts, [])
  const testPassword = spot.deps.store.readRunJson('20261124T100000Z', 'rehearsal-account.json').password
  assert.deepEqual(spot.signIns, [{ baseUrl: 'http://localhost:4110', email: 'owner@example.test', password: testPassword }])
  await cleanup({}, next())

  // The later groups: restore the cleaned run again, then import and verify each, and clean up.
  setService(world, 'web', 'exited')
  await restoreTest({ rehearsal: true, rehearsalUser: 'owner@example.test', destination: 'validate' }, next())
  for (const group of ['decks', 'banlists']) {
    await importGroup({ group, destination: 'validate' }, next())
    assert.equal((await verify({ group, destination: 'validate' }, next())).passed, true, group)
  }
  await cleanup({}, next())

  const sourceCalls = all.flatMap((raw) => raw.calls).filter(touchesSource)
  assert.deepEqual(sourceCalls.map((call) => call.args[0]), ['inspect', 'run', 'inspect'])
})

test('the command line refuses a remote Docker endpoint and bad arguments, and fails a failed verification', async () => {
  const { world, handler } = fakeWorld()
  const { deps } = session(world, handler)
  const errors = []
  const original = console.error
  console.error = (message) => errors.push(String(message))
  try {
    assert.equal(await main(['cleanup'], deps, { DOCKER_HOST: 'tcp://elsewhere:2375' }), 2)
    assert.match(errors.at(-1), /docker_endpoint/)
    assert.equal(await main(['import', '--group', 'identity'], deps, {}), 2)
    assert.equal(await main(['import', '--group', 'identity', '--destination', 'elsewhere'], deps, {}), 2)
    assert.equal(await main(['cleanup'], deps, {}), 0)

    const context = await restored()
    await importGroup({ group: 'identity', destination: 'validate' }, session(context.world, context.handler, context.root).deps)
    context.world.destinationDigests.users = `2 ${'9'.repeat(32)}`
    const verifyDeps = session(context.world, context.handler, context.root).deps
    assert.equal(await main(['verify', '--group', 'identity', '--destination', 'validate', '--upstream-issuer', ISSUER], verifyDeps, {}), 1)
  } finally {
    console.error = original
  }
})

test('readSecret rejects when input closes before Enter, and answers the line without echoing it', async () => {
  const closed = new PassThrough()
  closed.end()
  await assert.rejects(readSecret('Password:', closed, new PassThrough()), /input closed .* before the prompt was answered/)

  // A terminal input, so readline runs in terminal mode, where it would echo what is typed.
  const answered = new PassThrough()
  answered.isTTY = true
  answered.setRawMode = () => answered
  const output = new PassThrough()
  const shown = []
  output.on('data', (chunk) => shown.push(String(chunk)))
  const pending = readSecret('Password:', answered, output)
  answered.write('s3cret\n')
  assert.equal(await pending, 's3cret')
  assert.ok(!shown.join('').includes('s3cret'))
})

test('signIn posts the credentials with the antiforgery token and its cookie', async () => {
  const calls = []
  const fetchImpl = async (url, init = {}) => {
    calls.push({ url: String(url), init })
    if (String(url).endsWith('/antiforgery')) {
      return { ok: true, status: 200, headers: { getSetCookie: () => ['.af=abc; path=/; httponly'] }, json: async () => ({ token: 't0k', headerName: 'X-CSRF', formFieldName: 'f' }) }
    }
    return { status: 200, headers: { getSetCookie: () => [] } }
  }
  assert.equal(await signIn('http://localhost:4110', 'owner@example.test', 'pw', fetchImpl), 200)
  assert.equal(calls[1].url, 'http://localhost:4110/app-api/account/password-sessions')
  assert.equal(calls[1].init.method, 'POST')
  assert.deepEqual(
    [calls[1].init.headers.Cookie, calls[1].init.headers['X-CSRF'], calls[1].init.headers.Origin],
    ['.af=abc', 't0k', 'http://localhost:4110'],
  )
  assert.deepEqual(JSON.parse(calls[1].init.body), { email: 'owner@example.test', password: 'pw', remember: false })

  const unready = async () => ({ ok: false, status: 503, headers: { getSetCookie: () => [] }, json: async () => ({ title: 'not ready' }) })
  await assert.rejects(signIn('http://localhost:4110', 'owner@example.test', 'pw', unready), /antiforgery token request answered 503/)
})
