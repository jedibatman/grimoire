import assert from 'node:assert/strict'
import { test } from 'node:test'

import { PROTECTED_CONTAINER, PROTECTED_VOLUME } from '../../scripts/stack/stack.mjs'
import { checkDockerCommand, checkSourceStatement, guardRunner, SOURCE_ENCODING, SOURCE_READ_ONLY } from './lib/guard.mjs'
import { sourceDumpArgs, sourceSessionArgs, volumeCopyArgs } from './lib/source.mjs'
import { countSql, TABLE_LIST_SQL } from './lib/sql.mjs'
import { fakeRunner, SOURCE } from './testing/fakes.mjs'

const stopped = { source: { name: SOURCE.name, id: SOURCE.id, volume: SOURCE.volume, running: false }, destinations: new Set(['db1']), removable: new Set() }
const running = { ...stopped, source: { ...stopped.source, running: true } }
const described = { name: SOURCE.name, id: SOURCE.id, image: SOURCE.image, volume: SOURCE.volume, user: 'postgres', running: true }

test('the source allowlist accepts only the snapshot transaction, the table list, and counts', () => {
  for (const sql of [
    'BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY',
    'SELECT pg_export_snapshot()',
    TABLE_LIST_SQL,
    countSql('public', 'users'),
    countSql('public', 'odd"name'),
    'ROLLBACK',
  ]) {
    assert.equal(checkSourceStatement(sql), null, sql)
  }
  for (const sql of [
    'BEGIN',
    'COMMIT',
    'SELECT * FROM users',
    'SELECT count(*) FROM users',
    'SELECT count(*) FROM "public"."users"; DELETE FROM "public"."users"',
    'DELETE FROM users',
    'UPDATE users SET email = email',
    'INSERT INTO users DEFAULT VALUES',
    'DROP TABLE users',
    'TRUNCATE users',
    "SET default_transaction_read_only = off",
    'SET TRANSACTION READ WRITE',
    'COPY users TO STDOUT',
    'VACUUM',
    'CHECKPOINT',
    'SELECT pg_terminate_backend(1)',
    'CREATE TABLE x ()',
    `${TABLE_LIST_SQL}; DROP TABLE users`,
  ]) {
    assert.match(checkSourceStatement(sql), /not allowed against the source/, sql)
  }
})

test('the source may be inspected only with docker inspect --type container', () => {
  assert.equal(checkDockerCommand(['inspect', '--type', 'container', SOURCE.name], stopped), null)
  assert.equal(checkDockerCommand(['inspect', '--type', 'container', SOURCE.id.slice(0, 12)], stopped), null)
  assert.ok(checkDockerCommand(['inspect', SOURCE.name], stopped))
  assert.ok(checkDockerCommand(['volume', 'inspect', SOURCE.volume], stopped))
})

test('no other Docker verb reaches the source container or its volume, and it is never started', () => {
  const verbs = [
    ['start', SOURCE.name],
    ['container', 'start', SOURCE.name],
    ['restart', SOURCE.name],
    ['stop', SOURCE.name],
    ['kill', SOURCE.name],
    ['pause', SOURCE.name],
    ['rm', '-f', SOURCE.name],
    ['rename', SOURCE.name, 'x'],
    ['update', '--memory', '1g', SOURCE.name],
    ['commit', SOURCE.name],
    ['export', SOURCE.name],
    ['cp', `${SOURCE.name}:/var/lib/postgresql/data`, '/tmp/x'],
    ['cp', '/tmp/x', `${SOURCE.name}:/tmp/x`],
    ['attach', SOURCE.name],
    ['logs', SOURCE.name],
    ['volume', 'rm', SOURCE.volume],
    ['volume', 'create', SOURCE.volume],
    ['volume', 'prune', '--filter', `label=x`, SOURCE.volume],
    ['compose', '--project-name', 'grimoire', 'up', 'db'],
    ['network', 'connect', 'n', SOURCE.name],
  ]
  for (const args of verbs) {
    assert.ok(checkDockerCommand(args, stopped), args.join(' '))
    assert.ok(checkDockerCommand(args, running), args.join(' '))
  }
})

test('the owner\'s protected container and volume are guarded even when another container is the source', () => {
  const other = { source: { name: 'some-db', id: 'c3'.repeat(32), volume: 'some-volume', running: false }, destinations: new Set(), removable: new Set() }
  assert.ok(checkDockerCommand(['start', 'grimoire-db-1'], other))
  assert.ok(checkDockerCommand(['volume', 'rm', 'grimoire_postgres-data'], other))
  assert.ok(checkDockerCommand(['run', '--rm', '-v', 'grimoire_postgres-data:/from', 'img'], other))
  assert.ok(checkDockerCommand(['exec', 'grimoire-db-1', 'psql'], { source: null }))
})

test('a stopped source is reached only by the read-only volume copy, never by exec', () => {
  const copy = volumeCopyArgs({ ...described, running: false }, { copyVolume: 'grimoire-import-pgcopy-20261124T100000Z', stamp: '20261124T100000Z' })
  assert.equal(checkDockerCommand(copy, stopped), null)
  assert.ok(copy.includes(`${SOURCE.volume}:/from:ro`))
  assert.match(checkDockerCommand(copy, running), /only while the source container is stopped/)
  const writable = copy.map((arg) => (arg === `${SOURCE.volume}:/from:ro` ? `${SOURCE.volume}:/from` : arg))
  assert.match(checkDockerCommand(writable, stopped), /only read-only/)
  const writableMount = ['run', '--rm', '--network', 'none', '--label', 'grimoire.import=disposable', '--entrypoint', 'cp', '--mount', `type=volume,source=${SOURCE.volume},target=/from`, 'img']
  assert.match(checkDockerCommand(writableMount, stopped), /option "--mount" is not allowed/)
  const volumesFrom = ['run', '--rm', '--volumes-from', SOURCE.name, 'img']
  assert.ok(checkDockerCommand(volumesFrom, stopped))
  const unlabelled = copy.filter((arg) => arg !== '--rm')
  assert.ok(checkDockerCommand(unlabelled, stopped))
  const bind = [...copy.slice(0, -4), '-v', '/Users:/host', ...copy.slice(-4)]
  assert.ok(checkDockerCommand(bind, stopped))
  assert.match(checkDockerCommand(sourceSessionArgs(described, 'grimoire_dev'), stopped), /stopped source/)
  assert.match(checkDockerCommand(sourceDumpArgs(described, 'grimoire_dev', '00000003-0000001B-1'), stopped), /stopped source/)
})

test('a running source is reached only by psql over stdin and pg_dump of the snapshot, both read-only', () => {
  assert.equal(checkDockerCommand(sourceSessionArgs(described, 'grimoire_dev'), running), null)
  assert.equal(checkDockerCommand(sourceDumpArgs(described, 'grimoire_dev', '00000003-0000001B-1'), running), null)
  const exec = (env, program) => ['exec', ...env.flatMap((value) => ['-e', value]), SOURCE.name, ...program]
  const bothEnv = [SOURCE_ENCODING, SOURCE_READ_ONLY]
  for (const [env, program, interactive] of [
    [bothEnv, ['psql', '-U', 'postgres', '-d', 'db', '-c', 'DELETE FROM users'], true],
    [bothEnv, ['psql', '-U', 'postgres', '-d', 'db', '-f', '/tmp/x.sql'], true],
    [bothEnv, ['psql', '-U', 'postgres', '-d', 'db', '--command=DROP TABLE users'], true],
    [bothEnv, ['psql', '-U', 'postgres', '-d', 'db'], false],
    [[SOURCE_ENCODING], ['psql', '-U', 'postgres', '-d', 'db'], true],
    [[...bothEnv, 'PGOPTIONS=-c default_transaction_read_only=off'], ['psql', '-U', 'postgres', '-d', 'db'], true],
    [bothEnv, ['pg_dump', '--format=custom', '--dbname=db'], false],
    [bothEnv, ['pg_dump', '--format=custom', '--snapshot=00000003-0000001B-1', '--dbname=db', '--clean'], false],
    [bothEnv, ['pg_dump', '--snapshot=00000003-0000001B-1', '--format=plain', '--dbname=db'], false],
    [bothEnv, ['pg_dump', '--format=custom', '--snapshot=00000003-0000001B-1', '--dbname=postgresql://postgres@elsewhere/db'], false],
    [bothEnv, ['pg_dump', '--format=custom', '--snapshot=00000003-0000001B-1', '--dbname=host=elsewhere dbname=db'], false],
    [bothEnv, ['pg_restore', '-d', 'db', '/tmp/x'], false],
    [bothEnv, ['sh', '-c', 'rm -rf /var/lib/postgresql/data'], false],
    [bothEnv, ['pg_ctl', 'stop'], false],
  ]) {
    const args = exec(env, program)
    if (interactive) {
      args.splice(1, 0, '-i')
    }
    assert.ok(checkDockerCommand(args, running), args.join(' '))
  }
})

test('scratch containers must be named, labelled, unnetworked, and mount only scratch volumes', () => {
  const base = ['run', '--detach', '--name', 'grimoire-import-source-x', '--label', 'grimoire.import=disposable', '--network', 'none']
  assert.equal(checkDockerCommand([...base, '-v', 'grimoire-import-source-x:/var/lib/postgresql/data', 'postgres:16.14-alpine'], {}), null)
  assert.ok(checkDockerCommand([...base, '-p', '5432:5432', 'postgres:16.14-alpine'], {}))
  assert.ok(checkDockerCommand([...base, '-v', 'grimoire-app-pgdata:/data', 'postgres:16.14-alpine'], {}))
  assert.ok(checkDockerCommand([...base, '-v', '/:/host', 'postgres:16.14-alpine'], {}))
  assert.ok(checkDockerCommand([...base, '--privileged', 'postgres:16.14-alpine'], {}))
  assert.ok(checkDockerCommand(['run', '--name', 'other', '--label', 'grimoire.import=disposable', '--network', 'none', 'img'], {}))
  assert.ok(checkDockerCommand(['run', '--name', 'grimoire-import-x', '--network', 'none', 'img'], {}))
})

test('docker run options are parsed strictly, so no spelling mounts the source volume or reuses its container', () => {
  const copy = volumeCopyArgs({ ...described, running: false }, { copyVolume: 'grimoire-import-pgcopy-20261124T100000Z', stamp: '20261124T100000Z' })
  const scratch = ['run', '--detach', '--name', 'grimoire-import-source-x', '--label', 'grimoire.import=disposable', '--network', 'none']
  const image = 'postgres:16.14-alpine'
  const bypasses = [
    // The review's three forms, against both the configured source and the owner's protected names.
    [...scratch, `--volumes-from=${PROTECTED_CONTAINER}`, image],
    [...scratch, `-v=${PROTECTED_VOLUME}:/d`, image],
    [...scratch, `-v${PROTECTED_VOLUME}:/d`, image],
    [...scratch, `--volumes-from=${SOURCE.name}`, image],
    [...scratch, `-v=${SOURCE.volume}:/d`, image],
    [...scratch, `-v${SOURCE.volume}:/d`, image],
    [...scratch, '--volumes-from', SOURCE.name, image],
    [...scratch, `--volume=${SOURCE.volume}:/d`, image],
    [...scratch, '--volume', `${SOURCE.volume}:/d`, image],
    [...scratch, '--mount', `type=volume,src=${SOURCE.volume},dst=/d`, image],
    [...scratch, `--mount=type=volume,source=${SOURCE.volume},target=/d`, image],
    // The copy container itself with one smuggled option.
    [...copy.slice(0, 1), `--volumes-from=${SOURCE.name}`, ...copy.slice(1)],
    [...copy.slice(0, 1), `-v${SOURCE.volume}:/again`, ...copy.slice(1)],
    [...copy.slice(0, 1), '--restart', 'always', ...copy.slice(1)],
    [...copy.slice(0, 1), '--detach', ...copy.slice(1)],
    // A source mount that is not read-only, or names extra options.
    copy.map((arg) => (arg === `${SOURCE.volume}:/from:ro` ? `${SOURCE.volume}:/from:rw` : arg)),
    copy.map((arg) => (arg === `${SOURCE.volume}:/from:ro` ? `${SOURCE.volume}:/from:ro:z` : arg)),
  ]
  for (const args of bypasses) {
    assert.ok(checkDockerCommand(args, stopped), args.join(' '))
    assert.ok(checkDockerCommand(args, { source: null, destinations: new Set(), removable: new Set() }), args.join(' '))
  }
  assert.equal(checkDockerCommand(copy, stopped), null)
})

test('every allowed verb refuses an option it does not build', () => {
  const ctx = { destinations: new Set(['db1']), removable: new Set(['abc123', 'grimoire-import-source-x']) }
  const scratch = ['run', '--detach', '--name', 'grimoire-import-source-x', '--label', 'grimoire.import=disposable', '--network', 'none']
  const refused = [
    [...scratch, '--restart', 'always', 'img'],
    [...scratch, '--restart=always', 'img'],
    [...scratch, '--name=grimoire-import-y', 'img'],
    [...scratch, '--network=host', 'img'],
    [...scratch, '--network', 'host', 'img'],
    [...scratch, '--network', 'none', 'img'].map((arg, index, list) => (index === list.length - 2 ? 'bridge' : arg)),
    [...scratch, '--publish=5432:5432', 'img'],
    [...scratch, '-P', 'img'],
    [...scratch, '--cap-add=SYS_ADMIN', 'img'],
    [...scratch, '--pid', 'host', 'img'],
    [...scratch, '--', 'img'],
    [...scratch],
    ['run', '--detach', '--name', 'grimoire-import-a', '--name', 'grimoire-import-b', '--label', 'grimoire.import=disposable', '--network', 'none', 'img'],
    ['exec', '--privileged', 'grimoire-import-source-x', 'sh'],
    ['exec', '-it', 'grimoire-import-source-x', 'sh'],
    ['exec', '--env=X=1', 'grimoire-import-source-x', 'sh'],
    ['exec', '-u', 'root', 'db1', 'psql', '-U', 'grimoire_migrator'],
    ['inspect', '--type=container', 'grimoire-app-db-1'],
    ['inspect', '--type', 'volume', 'grimoire-app-pgdata'],
    ['inspect', 'grimoire-app-db-1'],
    ['ps', '--all', '--filter', 'name=grimoire'],
    ['ps', '--all', '--quiet'],
    ['rm', '-f', 'abc123'],
    ['rm', '--force=true', 'abc123'],
    ['rm', 'abc123', '--force'],
    ['cp', '--archive', '/tmp/x', 'grimoire-import-source-x:/tmp/x'],
    ['cp', 'grimoire-import-source-x:/tmp/x', '/tmp/x'],
    ['volume', 'create', '--driver', 'local', '--label', 'grimoire.import=disposable', 'grimoire-import-x'],
    ['volume', 'create', '--label', 'grimoire.import=disposable', 'grimoire-import-x', 'grimoire-import-y'],
    ['volume', 'rm', '--force', 'grimoire-import-source-x'],
    ['volume', 'ls', '--quiet'],
    ['volume', 'inspect', 'grimoire-import-source-x'],
    ['volume', 'prune'],
    ['context', 'use', 'remote'],
    ['context', 'show', 'extra'],
    ['--host', 'tcp://elsewhere', 'ps'],
    ['container', 'run', 'img'],
  ]
  for (const args of refused) {
    assert.ok(checkDockerCommand(args, ctx), args.join(' '))
  }
  for (const args of [
    [...scratch, '-e', 'POSTGRES_PASSWORD=x', '-v', 'grimoire-import-source-x:/var/lib/postgresql/data', 'img'],
    ['exec', '-i', '-e', 'PGCLIENTENCODING=UTF8', 'grimoire-import-source-x', 'psql'],
    ['inspect', '--type', 'container', 'grimoire-app-db-1'],
    ['ps', '--all', '--filter', 'label=com.docker.compose.project=grimoire-app', '--format', '{{json .}}'],
    ['volume', 'ls', '--filter', 'label=grimoire.import=disposable', '--format', '{{json .}}'],
    ['rm', '--force', '--volumes', 'abc123'],
    ['cp', '/tmp/x', 'grimoire-import-source-x:/tmp/x'],
    ['context', 'show'],
  ]) {
    assert.equal(checkDockerCommand(args, ctx), null, args.join(' '))
  }
})

test('removal is limited to scratch objects found by their label, and the destination only gets psql as the migration role', () => {
  const ctx = { destinations: new Set(['db1']), removable: new Set(['abc123', 'grimoire-import-source-x']) }
  assert.equal(checkDockerCommand(['rm', '--force', '--volumes', 'abc123'], ctx), null)
  assert.ok(checkDockerCommand(['rm', '--force', 'def456'], ctx))
  assert.ok(checkDockerCommand(['rm', '--force', 'grimoire-app-db-1'], ctx))
  assert.equal(checkDockerCommand(['volume', 'rm', 'grimoire-import-source-x'], ctx), null)
  assert.ok(checkDockerCommand(['volume', 'rm', 'grimoire-import-other'], ctx))
  assert.ok(checkDockerCommand(['volume', 'rm', 'grimoire-app-pgdata'], ctx))
  assert.ok(checkDockerCommand(['volume', 'create', 'grimoire-import-x'], ctx))
  assert.equal(checkDockerCommand(['volume', 'create', '--label', 'grimoire.import=disposable', 'grimoire-import-x'], ctx), null)
  assert.equal(checkDockerCommand(['exec', '-i', 'db1', 'psql', '-X', '-U', 'grimoire_migrator', '-d', 'grimoire'], ctx), null)
  assert.ok(checkDockerCommand(['exec', '-i', 'db1', 'psql', '-U', 'postgres', '-d', 'grimoire'], ctx))
  assert.ok(checkDockerCommand(['exec', '-i', 'db1', 'psql', '-U', 'grimoire_migrator', '-c', 'DROP SCHEMA public'], ctx))
  assert.ok(checkDockerCommand(['exec', 'db1', 'sh'], ctx))
  assert.ok(checkDockerCommand(['exec', 'another', 'psql'], ctx))
  assert.ok(checkDockerCommand(['cp', '/tmp/x', 'grimoire-app-db-1:/tmp/x'], ctx))
  assert.ok(checkDockerCommand(['stop', 'grimoire-app-web-1'], ctx))
  assert.ok(checkDockerCommand(['start', 'grimoire-app-web-1'], ctx))
})

test('guardRunner refuses before the process starts and checks every source statement', async () => {
  const raw = fakeRunner(() => ({ stdout: '' }))
  const runner = guardRunner(raw, running)
  await assert.rejects(() => runner.exec('psql', ['-c', 'SELECT 1']), /runs only docker/)
  await assert.rejects(async () => runner.exec('docker', ['start', SOURCE.name]), /docker_not_allowed/)
  assert.equal(raw.calls.length, 0)
  const session = runner.openSession('docker', sourceSessionArgs(described, 'grimoire_dev'))
  await session.query('BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY')
  await assert.rejects(() => session.query('DELETE FROM users'), /statement_not_allowed/)
  assert.deepEqual(raw.calls[0].queries, ['BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY'])
  await assert.rejects(
    () => runner.stream('docker', ['exec', '-i', 'db1', 'psql', '-U', 'grimoire_migrator'], [{ command: 'docker', args: ['start', SOURCE.name] }]),
    /docker_not_allowed/,
  )
  assert.throws(() => runner.openSession('docker', ['exec', '-i', SOURCE.name, 'sh']), /docker_not_allowed/)
})
