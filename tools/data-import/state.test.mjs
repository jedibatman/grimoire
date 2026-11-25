import assert from 'node:assert/strict'
import { existsSync, mkdtempSync, statSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { test } from 'node:test'

import { checkRestoreRun, checkStepOrder, createStore, runStamp } from './lib/state.mjs'
import { loadTableMap } from './lib/table-map.mjs'

const map = loadTableMap()
const run = (steps, extra = {}) => ({ stamp: '20261124T100000Z', steps, ...extra })

test('steps refuse to run out of order', () => {
  assert.deepEqual(checkStepOrder('restore-test', { run: run({}) }), ['run `backup` first'])
  assert.deepEqual(checkStepOrder('restore-test', { run: run({ backup: {}, restoreTest: {} }) }), ['run 20261124T100000Z has already been restore-tested'])
  assert.deepEqual(checkStepOrder('import', { run: run({ backup: {} }), group: 'identity', map }), ['run `restore-test` first'])
  assert.deepEqual(checkStepOrder('verify', { run: run({ backup: {}, restoreTest: {} }), group: 'identity', map }), [
    'group identity has not been imported into this database',
  ])
  assert.deepEqual(checkStepOrder('spot-check', { group: 'catalog', map }), ['group catalog has no passing verification for this database'])
  assert.deepEqual(checkStepOrder('discard', { group: 'catalog', map }), ['group catalog has not been imported into this database'])
})

test('a group imports only after every parent group passed verification into the same database, and only once', () => {
  const ready = run({ backup: {}, restoreTest: {} })
  assert.deepEqual(checkStepOrder('import', { run: ready, group: 'collection', map, records: { verified: { identity: { passed: true } } } }), [
    'parent group catalog has no passing verification for this database',
  ])
  assert.deepEqual(
    checkStepOrder('import', { run: ready, group: 'collection', map, records: { verified: { identity: { passed: true }, catalog: { passed: false } } } }),
    ['parent group catalog has no passing verification for this database'],
  )
  assert.deepEqual(
    checkStepOrder('import', { run: ready, group: 'collection', map, records: { verified: { identity: { passed: true }, catalog: { passed: true } } } }),
    [],
  )
  // analytics has one parent, identity: the catalog need not be verified first.
  assert.deepEqual(checkStepOrder('import', { run: ready, group: 'analytics', map, records: { verified: {} } }), [
    'parent group identity has no passing verification for this database',
  ])
  assert.deepEqual(checkStepOrder('import', { run: ready, group: 'analytics', map, records: { verified: { identity: { passed: true } } } }), [])
  assert.match(checkStepOrder('import', { run: ready, group: 'identity', map, records: { imported: { identity: { run: 'x' } } } })[0], /already imported/)
  assert.match(checkStepOrder('import', { run: { ...ready, cleaned: 'now' }, group: 'identity', map })[0], /cleaned up/)
})

test('a cleaned run is restored again only with --destination, for a database holding this run\'s groups alone and lacking a group', () => {
  const cleaned = run({ backup: {}, restoreTest: {} }, { cleaned: '2026-11-24T12:00:00.000Z' })
  const first = { identity: { run: cleaned.stamp }, catalog: { run: cleaned.stamp }, collection: { run: cleaned.stamp } }
  assert.match(checkStepOrder('restore-test', { run: cleaned, map })[0], /was cleaned up; restore it again with --destination/)
  assert.deepEqual(checkStepOrder('restore-test', { run: cleaned, destination: 'app', records: { imported: first }, map }), [])
  assert.deepEqual(checkStepOrder('restore-test', { run: cleaned, destination: 'app', records: { imported: { ...first, decks: { run: cleaned.stamp, state: 'in-flight' } } }, map }), [])
  assert.deepEqual(checkStepOrder('restore-test', { run: cleaned, destination: 'app', records: { imported: {} }, map }), [
    'the destination holds no group from run 20261124T100000Z; a cleaned run is restored again only for the database its first groups went to',
  ])
  assert.deepEqual(checkStepOrder('restore-test', { run: cleaned, destination: 'app', records: { imported: { ...first, decks: { run: '20261125T100000Z' } } }, map }), [
    'the destination holds group decks from run 20261125T100000Z, not 20261124T100000Z',
  ])
  const everything = { ...first, decks: { run: cleaned.stamp }, banlists: { run: cleaned.stamp }, analytics: { run: cleaned.stamp }, rules: { run: cleaned.stamp } }
  assert.match(checkStepOrder('restore-test', { run: cleaned, destination: 'app', records: { imported: everything }, map })[0], /every mapped group is already imported/)

  const rehearsal = { ...cleaned, rehearsal: { email: 'owner@example.test', destination: 'validate' } }
  assert.match(checkStepOrder('restore-test', { run: rehearsal, destination: 'validate', records: { imported: first }, map })[0], /is a rehearsal; restore it again with --rehearsal/)
  assert.deepEqual(
    checkStepOrder('restore-test', { run: rehearsal, destination: 'validate', rehearsal: true, rehearsalUser: 'owner@example.test', records: { imported: first }, map }),
    [],
  )
  assert.match(checkStepOrder('restore-test', { run: cleaned, destination: 'app', rehearsal: true, records: { imported: first }, map })[0], /is not a rehearsal/)
  // The run-only rules, which restore-test checks before opening the destination: no records needed.
  assert.match(checkRestoreRun({ run: rehearsal, destination: 'app' })[0], /is a rehearsal; restore it again with --rehearsal/)
  assert.match(checkRestoreRun({ run: rehearsal, destination: 'validate', rehearsal: true, rehearsalUser: 'x@example.test' })[0], /rehearses with owner@example\.test/)
  assert.deepEqual(checkRestoreRun({ run: cleaned, destination: 'app' }), [], 'the destination rules wait for the records')

  const fresh = run({ backup: {} })
  assert.deepEqual(checkStepOrder('restore-test', { run: fresh, map }), [])
  assert.deepEqual(checkStepOrder('restore-test', { run: fresh, destination: 'validate', rehearsal: true, map }), [])
  assert.match(checkStepOrder('restore-test', { run: fresh, destination: 'app', map })[0], /--destination without --rehearsal restores a cleaned run again/)
})

test('verify runs once per import, and discard is only for a group that has not passed', () => {
  const records = { imported: { identity: { run: 'x' } }, verified: { identity: { passed: false } } }
  assert.match(checkStepOrder('verify', { run: run({}), group: 'identity', map, records })[0], /already verified \(failed\); verify runs once per import/)
  assert.deepEqual(checkStepOrder('discard', { group: 'identity', map, records }), [])
  const passed = { imported: { identity: { run: 'x' } }, verified: { identity: { passed: true } } }
  assert.match(checkStepOrder('discard', { group: 'identity', map, records: passed })[0], /passed verification/)
  assert.deepEqual(checkStepOrder('spot-check', { group: 'identity', map, records: passed }), [])
})

test('the store keeps runs and per-marker records, and archives records on discard', () => {
  const root = mkdtempSync(join(tmpdir(), 'data-import-state-'))
  const store = createStore(root)
  assert.equal(store.readRun(), null)
  const stamp = runStamp(new Date('2026-11-24T10:00:00.123Z'))
  assert.equal(stamp, '20261124T100000Z')
  store.createRun(stamp, { source: { container: 'c' } })
  assert.throws(() => store.createRun(stamp, {}))
  assert.equal(store.readRun().stamp, stamp)
  assert.equal(statSync(store.runDirectory(stamp)).mode & 0o777, 0o700)
  store.writeRunJson(stamp, 'secret.json', { a: 1 }, { mode: 0o600 })
  assert.equal(statSync(store.runFile(stamp, 'secret.json')).mode & 0o777, 0o600)
  store.writeRecord('verified', 'm1', 'identity', { passed: false })
  assert.throws(() => store.writeRecord('verified', 'm1', 'identity', { passed: true }), /EEXIST/)
  store.writeRecord('imported', 'm1', 'identity', { run: stamp })
  store.archiveRecords('m1', 'identity', '20261124T110000Z')
  assert.equal(store.readRecord('verified', 'm1', 'identity'), null)
  assert.equal(store.readRecord('imported', 'm1', 'identity'), null)
  assert.ok(existsSync(join(store.base, 'discarded', 'm1', 'identity-verified-20261124T110000Z.json')))
  assert.throws(() => store.readRun('../x'), /invalid run stamp/)
})
