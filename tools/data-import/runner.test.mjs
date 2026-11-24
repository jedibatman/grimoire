// The real runner, driven with small `node` child processes instead of Docker.
import assert from 'node:assert/strict'
import { mkdtempSync, readFileSync, statSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { test } from 'node:test'

import { createRunner } from './lib/runner.mjs'

const runner = createRunner({ cwd: tmpdir() })
const node = process.execPath
const echoStdin = ['-e', 'process.stdin.pipe(process.stdout)']

// A stand-in for psql reading stdin: `\echo X` prints X, `FAIL;` exits 3, anything else prints `ran: <line>`.
const fakePsql = [
  '-e',
  `const rl = require('node:readline').createInterface({ input: process.stdin })
   rl.on('line', (line) => {
     if (line.startsWith('\\\\echo ')) console.log(line.slice(6))
     else if (line === 'FAIL;') { console.error('ERROR: failed'); process.exit(3) }
     else console.log('ran: ' + line)
   })`,
]

test('exec passes input on stdin and can write stdout to a new private file', async () => {
  const result = await runner.exec(node, echoStdin, { input: 'hello' })
  assert.deepEqual(result, { status: 0, stdout: 'hello', stderr: '' })
  const file = join(mkdtempSync(join(tmpdir(), 'runner-')), 'out.bin')
  const written = await runner.exec(node, echoStdin, { input: 'dump bytes', stdoutFile: file })
  assert.equal(written.status, 0)
  assert.equal(readFileSync(file, 'utf8'), 'dump bytes')
  assert.equal(statSync(file).mode & 0o777, 0o600)
  await assert.rejects(runner.exec(node, echoStdin, { input: 'again', stdoutFile: file }), /EEXIST/)
  assert.equal((await runner.exec(node, ['-e', 'process.exit(4)'])).status, 4)
})

test('a session answers each statement in turn and reports an early exit', async () => {
  const session = runner.openSession(node, fakePsql)
  assert.equal(await session.query('SELECT 1'), 'ran: SELECT 1;\n')
  assert.equal(await session.query('SELECT 2;'), 'ran: SELECT 2;\n')
  await assert.rejects(session.query('FAIL'), /session ended \(3\): ERROR: failed/)
  assert.equal((await session.close()).status, 3)
})

test('stream writes text and producer output in order', async () => {
  const result = await runner.stream(node, echoStdin, [
    'BEGIN;\n',
    { command: node, args: ['-e', 'process.stdout.write("row 1\\nrow 2\\n")'] },
    '\\.\n',
    'COMMIT;\n',
  ])
  assert.deepEqual(result, { status: 0, stdout: 'BEGIN;\nrow 1\nrow 2\n\\.\nCOMMIT;\n', stderr: '' })
})

test('a failed producer stops the stream before COMMIT is written', async () => {
  const result = await runner.stream(node, echoStdin, [
    'BEGIN;\n',
    { command: node, args: ['-e', 'process.stdout.write("row 1\\n"); process.exit(5)'] },
    'COMMIT;\n',
  ])
  assert.notEqual(result.status, 0)
  assert.doesNotMatch(result.stdout, /COMMIT/)
  assert.match(result.stderr, /exited 5/)
})

test('a consumer that exits early ends the stream without hanging, and nothing later is written', async () => {
  const result = await runner.stream(node, ['-e', 'process.stdin.once("data", () => { console.error("refused"); process.exit(3) })'], [
    'BEGIN;\n',
    { command: node, args: ['-e', 'setTimeout(() => process.stdout.write("x".repeat(1 << 20)), 200)'] },
    'COMMIT;\n',
  ])
  assert.equal(result.status, 3)
  assert.match(result.stderr, /refused/)
})
