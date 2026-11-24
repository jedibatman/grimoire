import assert from 'node:assert/strict'
import { test } from 'node:test'

import { parseArguments } from './lib/args.mjs'

test('backup needs both source names and has no defaults', () => {
  assert.deepEqual(parseArguments(['backup', '--source-container', 'grimoire-db-1', '--source-database=grimoire_dev']), {
    command: 'backup',
    options: { sourceContainer: 'grimoire-db-1', sourceDatabase: 'grimoire_dev' },
  })
  assert.match(parseArguments(['backup', '--source-container', 'grimoire-db-1']).error, /needs --source-database/)
  assert.match(parseArguments(['backup']).error, /needs --source-container, --source-database/)
})

test('group steps need a group and a destination', () => {
  assert.deepEqual(parseArguments(['import', '--group', 'identity', '--destination', 'app']), {
    command: 'import',
    options: { group: 'identity', destination: 'app' },
  })
  assert.match(parseArguments(['verify', '--group', 'identity']).error, /needs --destination/)
  assert.match(parseArguments(['discard', '--destination', 'app']).error, /needs --group/)
})

test('unknown commands, unknown options, repeats, and missing values are errors', () => {
  assert.match(parseArguments([]).error, /no command/)
  assert.match(parseArguments(['restore']).error, /unknown command/)
  assert.match(parseArguments(['cleanup', '--force']).error, /does not accept/)
  assert.match(parseArguments(['import', '--group', 'a', '--group', 'b', '--destination', 'app']).error, /twice/)
  assert.match(parseArguments(['import', '--group', '--destination', 'app']).error, /--group needs a value/)
  assert.match(parseArguments(['verify', '--group', 'identity', '--destination', 'app', '--rehearsal']).error, /does not accept/)
})

test('--rehearsal is a flag and --rehearsal-user goes only with it', () => {
  assert.deepEqual(
    parseArguments(['restore-test', '--rehearsal', '--rehearsal-user', 'a@example.test', '--destination', 'validate']).options,
    { rehearsal: true, rehearsalUser: 'a@example.test', destination: 'validate' },
  )
  assert.match(parseArguments(['restore-test', '--rehearsal=yes']).error, /takes no value/)
  assert.match(parseArguments(['restore-test', '--rehearsal-user', 'a@example.test']).error, /--rehearsal-user goes only with --rehearsal/)
})

test('restore-test accepts --destination without --rehearsal, to restore a cleaned run again', () => {
  assert.deepEqual(parseArguments(['restore-test', '--run', '20261124T100000Z', '--destination', 'app']), {
    command: 'restore-test',
    options: { run: '20261124T100000Z', destination: 'app' },
  })
  assert.match(parseArguments(['restore-test', '--destination']).error, /--destination needs a value/)
})
