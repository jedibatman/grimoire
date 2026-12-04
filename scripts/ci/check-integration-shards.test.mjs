import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join } from 'node:path'
import { describe, test } from 'node:test'
import { fileURLToPath } from 'node:url'

import { compareShards, listingCounts, main, parseArguments, reportCounts, testKey, unescapeXml } from './check-integration-shards.mjs'

const script = join(dirname(fileURLToPath(import.meta.url)), 'check-integration-shards.mjs')
const NS = 'Grimoire.Server.IntegrationTests'

const listing = (...names) =>
  JSON.stringify({ version: '1.0', testContainers: [{ assemblyPath: 'a.dll', tests: names.map((displayName) => ({ displayName, namespace: null })) }] })

const escapeAttribute = (text) => text.replaceAll('&', '&amp;').replaceAll('"', '&quot;').replaceAll('<', '&lt;').replaceAll('>', '&gt;')

const report = (...names) =>
  `<?xml version="1.0" encoding="utf-8"?><assemblies schema-version="3"><assembly name="a.dll" total="${names.length}"><collection name="c">` +
  names.map((name, index) => `<test id="${index}" name="${escapeAttribute(name)}" result="Pass" time="0.1" type="T" method="M" />`).join('') +
  '</collection></assembly><errors /></assemblies>'

function check(listed, ...shards) {
  return compareShards(
    listingCounts(listing(...listed)),
    new Map(shards.map((names, index) => [`shard ${index + 1}`, reportCounts(report(...names))])),
  )
}

describe('test keys', () => {
  test('cut the display name at the first parenthesis', () => {
    assert.equal(testKey(`${NS}.A.B.Method(x: 1, y: "(z)")`), `${NS}.A.B.Method`)
    assert.equal(testKey(`${NS}.A.B.Method`), `${NS}.A.B.Method`)
  })

  test('unescape character and entity references', () => {
    assert.equal(unescapeXml('a &quot;b&quot; &amp; &lt;c&gt; &apos;d&apos; &#65;&#x42;'), `a "b" & <c> 'd' AB`)
  })
})

describe('the shard check', () => {
  test('passes when the shards split the listing between them', () => {
    const result = check([`${NS}.A.T.One`, `${NS}.B.T.Two`, `${NS}.C.T.Three`], [`${NS}.A.T.One`], [`${NS}.B.T.Two`, `${NS}.C.T.Three`])
    assert.deepEqual(result, { problems: [], listed: 3, ran: 3, keys: 3 })
  })

  test('counts a repeated display name once per occurrence', () => {
    const row = `${NS}.A.T.Theory(value: 1)`
    assert.deepEqual(check([row, row, `${NS}.A.T.Fact`], [row, row, `${NS}.A.T.Fact`]).problems, [])
    assert.deepEqual(check([row, row], [row]).problems, [`${NS}.A.T.Theory: listed 2, ran 1`])
  })

  test('matches theory rows whose GUID argument differs between discovery and the run', () => {
    const listed = [`${NS}.A.T.Row(id: 0b6a5b0e-8a43-4bd5-9a5f-1f0b8f2e1c11)`, `${NS}.A.T.Row(id: 7d1c2e44-90f1-4a3b-8f7e-2c9a1b3d4e55)`]
    const ran = [`${NS}.A.T.Row(id: 11111111-2222-3333-4444-555555555555)`, `${NS}.A.T.Row(id: 66666666-7777-8888-9999-000000000000)`]
    assert.deepEqual(check(listed, ran).problems, [])
  })

  test('reads names with escaped quotes, angle brackets, and ampersands from the report', () => {
    const name = `${NS}.A.T.Quoted(variant: \\"a > b\\", other: "<c & d>")`
    const counts = reportCounts(report(name))
    assert.deepEqual([...counts], [[`${NS}.A.T.Quoted`, 1]])
    assert.deepEqual(check([name], [name]).problems, [])
  })

  test('fails when a listed test ran in no shard', () => {
    const result = check([`${NS}.A.T.One`, `${NS}.New.T.Lost`], [`${NS}.A.T.One`])
    assert.deepEqual(result.problems, [`${NS}.New.T.Lost: listed 1, ran 0`])
    assert.equal(result.ran, 1)
  })

  test('fails when a test ran in two shards', () => {
    const result = check([`${NS}.A.T.One`], [`${NS}.A.T.One`], [`${NS}.A.T.One`])
    assert.deepEqual(result.problems, [`${NS}.A.T.One: in 2 shards (shard 1, shard 2)`, `${NS}.A.T.One: listed 1, ran 2`])
  })

  test('fails when a shard ran a test the listing does not have', () => {
    assert.deepEqual(check([], [`${NS}.A.T.Extra`]).problems, [`${NS}.A.T.Extra: listed 0, ran 1`])
  })
})

describe('the command', () => {
  test('requires a listing and at least one report', () => {
    assert.throws(() => parseArguments(['a.xml']), /usage/u)
    assert.throws(() => parseArguments(['--listing', 'l.json']), /usage/u)
    assert.throws(() => parseArguments(['--listing']), /needs a file/u)
    assert.throws(() => parseArguments(['--listing', 'l.json', '--other', 'a.xml']), /unknown argument/u)
    assert.deepEqual(parseArguments(['--listing', 'l.json', 'a.xml', 'b.xml']), { listing: 'l.json', reports: ['a.xml', 'b.xml'] })
  })

  test('counts a report passed twice as two shards', () => {
    const files = { 'l.json': listing(`${NS}.A.T.One`), 'a.xml': report(`${NS}.A.T.One`) }
    const printed = []
    assert.equal(main(['--listing', 'l.json', 'a.xml', 'a.xml'], { read: (file) => files[file], print: (line) => printed.push(line) }), 1)
    assert.match(printed[0], /in 2 shards \(#1 a\.xml, #2 a\.xml\)/u)
  })

  test('exits 0 on a match and 1 on a lost test, printing each problem', () => {
    const directory = mkdtempSync(join(tmpdir(), 'integration-shards-'))
    try {
      writeFileSync(join(directory, 'listing.json'), listing(`${NS}.A.T.One`, `${NS}.B.T.Two`))
      writeFileSync(join(directory, 'one.xml'), report(`${NS}.A.T.One`))
      writeFileSync(join(directory, 'two.xml'), report(`${NS}.B.T.Two`))
      const run = (...reports) =>
        spawnSync(process.execPath, [script, '--listing', join(directory, 'listing.json'), ...reports.map((name) => join(directory, name))], { encoding: 'utf8' })
      const passed = run('one.xml', 'two.xml')
      assert.equal(passed.status, 0, passed.stderr)
      assert.match(passed.stdout, /2 shards ran 2 tests under 2 names, matching the listing/u)
      const failed = run('one.xml')
      assert.equal(failed.status, 1)
      assert.match(failed.stdout, new RegExp(`${NS.replaceAll('.', '\\.')}\\.B\\.T\\.Two: listed 1, ran 0`, 'u'))
      const missing = run('one.xml', 'absent.xml')
      assert.equal(missing.status, 2)
      assert.match(missing.stderr, /cannot read .*absent\.xml: ENOENT/u)
      const broken = spawnSync(process.execPath, [script, 'one.xml'], { encoding: 'utf8' })
      assert.equal(broken.status, 2)
      assert.match(broken.stderr, /usage/u)
    } finally {
      rmSync(directory, { recursive: true, force: true })
    }
  })
})
