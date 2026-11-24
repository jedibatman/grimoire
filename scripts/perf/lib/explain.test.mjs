import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { tmpdir } from 'node:os'
import { dirname, join } from 'node:path'
import { describe, it } from 'node:test'
import { fileURLToPath } from 'node:url'

import { signIn } from '../collection/lib/session.mjs'
import { parsePositiveIntegers, selectWorkloads, VALIDATE_ORIGINS, validateOrigin } from './cli.mjs'
import { acquireToken } from './http-client.mjs'
import {
  assignWindow,
  enableSql,
  indexesUsed,
  leftoverSettings,
  parseAutoExplainLog,
  planFindings,
  planNodes,
  resetSql,
  roleSettingsSnapshotSql,
  sameSnapshot,
  summarizeCapture,
} from './explain.mjs'

const browsePlan = {
  'Node Type': 'Limit',
  Plans: [
    {
      'Node Type': 'Sort',
      'Sort Key': ['o.name COLLATE "C"', 'o.id'],
      'Sort Method': 'top-N heapsort',
      'Actual Rows': 60,
      'Actual Loops': 1,
      Plans: [
        { 'Node Type': 'Seq Scan', 'Relation Name': 'catalog_oracle_cards', Alias: 'o', Filter: '(game = \'mtg\')', 'Actual Rows': 32000, 'Actual Loops': 1 },
        { 'Node Type': 'Index Scan', 'Relation Name': 'catalog_prints', 'Index Name': 'catalog_prints_pkey', 'Actual Rows': 1, 'Actual Loops': 60 },
      ],
    },
  ],
}
const jobPlan = { 'Node Type': 'Seq Scan', 'Relation Name': 'jobs', 'Actual Rows': 0, 'Actual Loops': 1 }

/** The stderr shape PostgreSQL 16 writes, after `docker logs --timestamps`. */
function logEntry(at, pid, document) {
  const json = JSON.stringify(document, null, 2).split('\n')
  return [`${at} 2026-11-21 10:00:00.000 UTC [${pid}] LOG:  duration: 12.500 ms  plan:`, ...json.map((line) => `${at} \t${line}`)].join('\n')
}

const log = [
  '2026-11-21T10:00:00.100000000Z 2026-11-21 10:00:00.100 UTC [1] LOG:  checkpoint starting: time',
  logEntry('2026-11-21T10:00:01.000000000Z', 41, { 'Query Text': 'SELECT 1 FROM grimoire_operations.jobs', Plan: jobPlan }),
  logEntry('2026-11-21T10:00:05.000000000Z', 42, { 'Query Text': 'SELECT o.*\n  FROM catalog_oracle_cards o', Plan: browsePlan }),
  logEntry('2026-11-21T10:00:05.500000000Z', 43, { 'Query Text': 'SELECT o.* FROM catalog_oracle_cards o', Plan: browsePlan }),
  '2026-11-21T10:00:06.000000000Z 2026-11-21 10:00:06.000 UTC [44] LOG:  duration: 1.000 ms  plan:',
  '2026-11-21T10:00:06.000000000Z \t{ not json',
  '',
].join('\n')

describe('role settings', () => {
  it('loads auto_explain, then sets each setting on the web role in the application database', () => {
    const lines = enableSql('grimoire').trim().split('\n')
    assert.equal(lines[0], "LOAD 'auto_explain';")
    assert.deepEqual(lines.slice(1), [
      `ALTER ROLE "grimoire_web" IN DATABASE "grimoire" SET session_preload_libraries = 'auto_explain';`,
      `ALTER ROLE "grimoire_web" IN DATABASE "grimoire" SET auto_explain.log_min_duration = '0';`,
      `ALTER ROLE "grimoire_web" IN DATABASE "grimoire" SET auto_explain.log_analyze = 'on';`,
      `ALTER ROLE "grimoire_web" IN DATABASE "grimoire" SET auto_explain.log_buffers = 'on';`,
      `ALTER ROLE "grimoire_web" IN DATABASE "grimoire" SET auto_explain.log_format = 'json';`,
    ])
  })

  it('resets every setting it set', () => {
    const sql = resetSql('grimoire')
    for (const name of ['session_preload_libraries', 'auto_explain.log_min_duration', 'auto_explain.log_analyze', 'auto_explain.log_buffers', 'auto_explain.log_format']) {
      assert.ok(sql.includes(`IN DATABASE "grimoire" RESET ${name};`), name)
    }
    assert.ok(!sql.includes(' SET '))
  })

  it('snapshots pg_db_role_setting and finds leftovers only for the web role in the application database', () => {
    assert.match(roleSettingsSnapshotSql(), /FROM pg_db_role_setting/u)
    const snapshot = [
      ['grimoire', 'grimoire_web', ['search_path=public', 'auto_explain.log_analyze=on']],
      ['grimoire', 'grimoire_migrator', ['session_preload_libraries=auto_explain']],
      ['other', 'grimoire_web', ['auto_explain.log_format=json']],
    ]
    assert.deepEqual(leftoverSettings(snapshot, 'grimoire'), ['auto_explain.log_analyze=on'])
    assert.deepEqual(leftoverSettings([['grimoire', 'grimoire_web', ['search_path=public']]], 'grimoire'), [])
    assert.ok(sameSnapshot(snapshot, structuredClone(snapshot)))
    assert.ok(!sameSnapshot(snapshot, snapshot.slice(1)))
  })
})

describe('auto_explain log parsing', () => {
  it('reads multi-line JSON plans with their Docker timestamps and backend pids', () => {
    const entries = parseAutoExplainLog(log)
    assert.equal(entries.length, 4)
    assert.equal(entries[0].at, '2026-11-21T10:00:01.000000000Z')
    assert.equal(entries[0].pid, '41')
    assert.equal(entries[0].durationMs, 12.5)
    assert.equal(entries[1].queryText, 'SELECT o.*\n  FROM catalog_oracle_cards o')
    assert.equal(entries[1].plan['Node Type'], 'Limit')
    assert.equal(entries[3].plan, null)
    assert.ok(entries[3].unparsed.startsWith('{ not json'))
  })

  it('works without Docker timestamps', () => {
    const plain = log.replace(/^\S+Z /gmu, '')
    const entries = parseAutoExplainLog(plain)
    assert.equal(entries.length, 4)
    assert.equal(entries[0].at, null)
  })
})

describe('plan findings', () => {
  it('walks every node with the relations beneath it', () => {
    const nodes = planNodes(browsePlan)
    assert.equal(nodes.length, 4)
    const sort = nodes.find(({ node }) => node['Node Type'] === 'Sort')
    assert.deepEqual(sort.relations.sort(), ['catalog_oracle_cards', 'catalog_prints'])
    assert.deepEqual(indexesUsed(browsePlan), ['catalog_prints_pkey'])
  })

  it('reports catalog sequential scans and sorts, not other tables', () => {
    const findings = planFindings({ queryText: 'q', plan: browsePlan })
    assert.deepEqual(findings.map((finding) => finding.kind).sort(), ['seq-scan', 'sort'])
    const scan = findings.find((finding) => finding.kind === 'seq-scan')
    assert.deepEqual(scan.relations, ['catalog_oracle_cards'])
    assert.equal(scan.actualRows, 32000)
    assert.match(scan.signature, /^Seq Scan on catalog_oracle_cards \[\(game = 'mtg'\)\] q:[0-9a-f]{12}$/u)
    const sort = findings.find((finding) => finding.kind === 'sort')
    assert.deepEqual(sort.sortKey, ['o.name COLLATE "C"', 'o.id'])
    assert.equal(planFindings({ queryText: 'q', plan: jobPlan }).length, 0)
    assert.equal(planFindings({ queryText: 'q', plan: null }).length, 0)
  })

  it('marks parallel scans', () => {
    const [finding] = planFindings({ queryText: 'q', plan: { 'Node Type': 'Seq Scan', 'Parallel Aware': true, 'Relation Name': 'catalog_prints' } })
    assert.equal(finding.nodeType, 'Parallel Seq Scan')
  })
})

describe('capture windows', () => {
  const windows = [
    { id: 'idle', start: '2026-11-21T10:00:00.500Z', end: '2026-11-21T10:00:02.000Z' },
    { id: 'browse-p1', start: '2026-11-21T10:00:04.000Z', end: '2026-11-21T10:00:05.800Z', requests: 2, statuses: { 200: 2 } },
    { id: 'search-exact', start: '2026-11-21T10:00:08.000Z', end: '2026-11-21T10:00:09.000Z', requests: 1, statuses: { 200: 1 } },
  ]

  it('assigns a timestamp to the window holding it, with padding', () => {
    assert.equal(assignWindow('2026-11-21T10:00:05.000000000Z', windows), 'browse-p1')
    assert.equal(assignWindow('2026-11-21T10:00:03.000Z', windows), null)
    assert.equal(assignWindow('2026-11-21T10:00:03.600Z', windows, 500), 'browse-p1')
    assert.equal(assignWindow(null, windows), null)
  })

  it('aggregates findings per workload and marks idle-window signatures as background', () => {
    const background = logEntry('2026-11-21T10:00:01.500000000Z', 50, { 'Query Text': 'SELECT o.* FROM catalog_oracle_cards o', Plan: browsePlan })
    const summary = summarizeCapture(parseAutoExplainLog(`${log}\n${background}`), windows)
    assert.equal(summary.idlePlans, 2)
    const browse = summary.workloads.find((workload) => workload.id === 'browse-p1')
    assert.equal(browse.plansCaptured, 2)
    assert.equal(browse.unparsedPlans, 0)
    assert.deepEqual(browse.indexesUsed, ['catalog_prints_pkey'])
    // The two browse statements differ only in whitespace, so their findings aggregate.
    assert.equal(browse.findings.length, 2)
    assert.ok(browse.findings.every((finding) => finding.occurrences === 2 && finding.background === true))
    assert.equal(browse.workloadFindings, 0)
    const search = summary.workloads.find((workload) => workload.id === 'search-exact')
    assert.equal(search.plansCaptured, 0)
    assert.deepEqual(search.statuses, { 200: 1 })
    assert.ok(!summary.workloads.some((workload) => workload.id === 'idle'))
  })
})

describe('argument helpers', () => {
  const workloads = [{ id: 'a' }, { id: 'b' }, { id: 'c' }]

  it('parses concurrency lists', () => {
    assert.deepEqual(parsePositiveIntegers('1', '--concurrency'), [1])
    assert.deepEqual(parsePositiveIntegers(' 1, 5 ', '--concurrency'), [1, 5])
    assert.throws(() => parsePositiveIntegers('0', '--concurrency'), /positive integer/u)
    assert.throws(() => parsePositiveIntegers('1.5', '--concurrency'), /positive integer/u)
    assert.throws(() => parsePositiveIntegers('1,1', '--concurrency'), /repeats/u)
    assert.throws(() => parsePositiveIntegers('', '--concurrency'), /at least one/u)
  })

  it('selects workloads in plan order and refuses unknown ids', () => {
    assert.equal(selectWorkloads(workloads, undefined), workloads)
    assert.deepEqual(selectWorkloads(workloads, 'c,a').map((workload) => workload.id), ['a', 'c'])
    assert.throws(() => selectWorkloads(workloads, 'a,z'), /unknown workloads: z/u)
    assert.throws(() => selectWorkloads(workloads, ','), /at least one/u)
  })
})

describe('perf tools reach only the grimoire-validate web origin', () => {
  const repositoryRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..')

  it('accepts only the validate profile origins', () => {
    assert.deepEqual(VALIDATE_ORIGINS, ['http://localhost:4110', 'http://127.0.0.1:4110'])
    assert.equal(validateOrigin('http://localhost:4110'), 'http://localhost:4110')
    assert.equal(validateOrigin('http://127.0.0.1:4110/health/ready'), 'http://127.0.0.1:4110')
    for (const url of ['http://localhost:4100', 'http://127.0.0.1:4100', 'https://localhost:4110', 'http://example.test:4110', 'http://localhost']) {
      assert.throws(() => validateOrigin(url), /must be the grimoire-validate web origin/u, url)
    }
    assert.throws(() => validateOrigin('not a url'), /is not a URL/u)
  })

  it('the sign-in clients refuse another origin before any request', async () => {
    await assert.rejects(acquireToken({ baseUrl: 'http://localhost:4100', locale: 'en-US' }), /grimoire-validate web origin/u)
    await assert.rejects(signIn({ baseUrl: 'http://localhost:4100' }), /grimoire-validate web origin/u)
  })

  for (const tool of [
    ['scripts', 'perf', 'catalog', 'perf.mjs'],
    ['scripts', 'perf', 'catalog', 'explain.mjs'],
    ['scripts', 'perf', 'collection', 'perf.mjs'],
  ]) {
    it(`${tool.slice(2).join('/')} exits 64 on --base-url http://localhost:4100 without calling Docker`, () => {
      const result = spawnSync(
        process.execPath,
        [join(repositoryRoot, ...tool), '--out', join(tmpdir(), 'grimoire-perf-refused.json'), '--base-url', 'http://localhost:4100'],
        { cwd: repositoryRoot, encoding: 'utf8', env: { ...process.env, PATH: '' } },
      )
      assert.equal(result.status, 64, result.stderr)
      assert.match(result.stderr, /must be the grimoire-validate web origin .*not http:\/\/localhost:4100/u)
    })
  }
})
