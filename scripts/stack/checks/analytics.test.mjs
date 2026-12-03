import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { describe, test } from 'node:test'
import { fileURLToPath } from 'node:url'

import {
  ANALYTICS_DASHBOARD_PROBE,
  ANALYTICS_GATE_SQL,
  EXPECTED_ANALYTICS_GATE_SHAPES,
  checkAnalyticsGateShapes,
  checks,
} from './analytics.mjs'

const repositoryRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..', '..')
const backend = join(repositoryRoot, 'src', 'backend', 'Grimoire.Server')

const response = (status, contentType, body) => ({
  status,
  headers: new Headers({ 'content-type': contentType }),
  json: async () => body,
})
const harness = ({ answer = () => response(401, 'application/problem+json', { type: 'urn:grimoire:problem:unauthenticated' }), rows = 'analytics|v1\n' } = {}) => {
  const requests = []
  const queries = []
  const context = {
    baseUrl: 'http://stack.test',
    fetch: async (url, init) => {
      requests.push({ url, init })
      return answer(url)
    },
    expect: (condition, message) => {
      if (!condition) throw new Error(message)
    },
    psql: (database, query) => {
      queries.push([database, query])
      return { stdout: rows }
    },
  }
  const byName = Object.fromEntries(checks(context).map((check) => [check.name, check.run]))
  return { requests, queries, byName }
}
const DASHBOARD = 'the anonymous analytics dashboard route is a 401 unauthenticated problem'
const GATE =
  'the migrated stack stamps the analytics shape version the analytics gate requires (the marker is proven by the readiness check)'

describe('analytics stack checks', () => {
  test('the dashboard probe is the documented dashboard operation', () => {
    const document = JSON.parse(readFileSync(join(backend, 'openapi', 'grimoire.json'), 'utf8'))
    const [method, path] = ANALYTICS_DASHBOARD_PROBE
    assert.equal(method, 'POST')
    assert.deepEqual(Object.keys(document.paths[path] ?? {}), ['post'])
    assert.ok(document.paths[path].post.responses['401'], 'the dashboard documents no 401')
  })

  test('the expected analytics shape is the manifest this build expects', () => {
    const analytics = JSON.parse(
      readFileSync(join(backend, 'Features', 'Analytics', 'Internal', 'Persistence', 'AnalyticsShape.v1.json'), 'utf8'),
    )
    assert.deepEqual(EXPECTED_ANALYTICS_GATE_SHAPES, { analytics: analytics.version })
    assert.match(ANALYTICS_GATE_SQL, /FROM grimoire_platform\.shape_versions/)
    assert.match(ANALYTICS_GATE_SQL, /WHERE shape = 'analytics'/)
  })

  test('the analytics shape check accepts exactly the analytics v1 row', () => {
    assert.deepEqual(checkAnalyticsGateShapes('analytics|v1\n'), [])
    assert.deepEqual(checkAnalyticsGateShapes('analytics|v1\r\n'), [])
    assert.deepEqual(checkAnalyticsGateShapes(''), ['no analytics shape row'])
    assert.deepEqual(checkAnalyticsGateShapes('analytics|v2'), ['analytics shape is "v2", expected "v1"'])
    assert.deepEqual(checkAnalyticsGateShapes('analytics|v1\ncollection|v1'), ['unexpected collection shape row'])
    assert.deepEqual(checkAnalyticsGateShapes('analytics|v1\nanalytics|v1'), ['unexpected shape row "analytics|v1"'])
    assert.deepEqual(checkAnalyticsGateShapes('analytics v1'), ['unexpected shape row "analytics v1"'])
  })

  test('the module answers its two checks in order', () => {
    assert.deepEqual(Object.keys(harness().byName), [DASHBOARD, GATE])
  })

  test('the dashboard check posts anonymously and passes only on a 401 problem that hides the analytics state', async () => {
    const { requests, byName } = harness()
    assert.equal(await byName[DASHBOARD](), 'POST /app-api/analytics/dashboard')
    assert.deepEqual(requests, [{ url: 'http://stack.test/app-api/analytics/dashboard', init: { method: 'POST' } }])

    const cases = [
      [() => response(200, 'application/problem+json', { type: 'urn:grimoire:problem:unauthenticated' }), /status 200/],
      [() => response(401, 'application/json', { type: 'urn:grimoire:problem:unauthenticated' }), /is not a problem/],
      [() => response(401, 'application/problem+json', { type: 'urn:grimoire:problem:forbidden' }), /type "urn:grimoire:problem:forbidden"/],
      [
        () => response(401, 'application/problem+json', { type: 'urn:grimoire:problem:unauthenticated', analyticsState: 'ready' }),
        /reveals analytics state/,
      ],
    ]
    for (const [answer, message] of cases) {
      await assert.rejects(harness({ answer }).byName[DASHBOARD](), message)
    }
  })

  test('the gate check reads the shape row from the grimoire database and fails on any problem', () => {
    const { queries, byName } = harness()
    assert.equal(byName[GATE](), 'analytics v1')
    assert.deepEqual(queries, [['grimoire', ANALYTICS_GATE_SQL]])
    assert.throws(() => harness({ rows: '' }).byName[GATE](), /no analytics shape row/)
  })
})
