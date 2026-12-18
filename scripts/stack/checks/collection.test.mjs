import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { describe, test } from 'node:test'
import { fileURLToPath } from 'node:url'

import {
  COLLECTION_BROWSER_PROBES,
  COLLECTION_GATE_SQL,
  COLLECTION_PUBLIC_PROBES,
  EXPECTED_COLLECTION_GATE_SHAPES,
  checkCollectionGateShapes,
  checks,
  collectionProbeRequest,
} from './collection.mjs'

const repositoryRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..', '..')
const backend = join(repositoryRoot, 'src', 'backend', 'Grimoire.Server')
const openApi = (name) => JSON.parse(readFileSync(join(backend, 'openapi', name), 'utf8'))

// Each probe as "METHOD /template", with the probe identifier as {id} and the import or export format as {format}.
const templates = (probes) =>
  probes
    .map(
      ([method, path]) =>
        `${method} ${path
          .replace(/\/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/, '/{id}')
          .replace(/^\/app-api\/collection\/import\/(?:manabox-csv|grimoire-backup)\//, '/app-api/collection/import/{format}/')
          .replace(/\/collection\/export\/(?:grimoire-backup|manabox-csv)(?=\/|$)/, '/collection/export/{format}')}`,
    )
    .sort()
const documented = (document, prefix) =>
  Object.entries(document.paths)
    .filter(([path]) => path === prefix || path.startsWith(`${prefix}/`))
    .flatMap(([path, operations]) => Object.keys(operations).map((method) => `${method.toUpperCase()} ${path}`))
    .sort()

const response = (status, contentType, body, headers = {}) => ({
  status,
  headers: new Headers({ 'content-type': contentType, ...headers }),
  json: async () => body,
})
const problem = () => response(401, 'application/problem+json', { type: 'urn:grimoire:problem:unauthenticated' })
const envelope = () => response(401, 'application/json', { errors: { detail: 'unauthenticated' } }, { 'x-trace-id': '0af7651916cd43dd' })
const harness = ({ answer = problem, rows = 'catalog|v1\ncollection|v1\n' } = {}) => {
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
const BROWSER = 'anonymous browser collection routes are 401 unauthenticated problems'
const PUBLIC = 'tokenless public collection routes are 401 errors envelopes with X-Trace-Id'
const GATE =
  'the migrated stack stamps the catalog and collection shape versions the collection gate requires (the marker is proven by the readiness check)'

describe('collection stack checks', () => {
  test('the probes cover every documented collection operation on both transports', () => {
    const publicDocument = openApi('grimoire-public.json')
    assert.deepEqual(
      templates(COLLECTION_PUBLIC_PROBES),
      [...documented(publicDocument, '/api/v1/cards'), ...documented(publicDocument, '/api/v1/collection')].sort(),
    )
    // Each import operation is probed once per registered format, and the browser export once per probed format.
    assert.deepEqual([...new Set(templates(COLLECTION_BROWSER_PROBES))], documented(openApi('grimoire.json'), '/app-api/collection'))
    assert.equal(templates(COLLECTION_PUBLIC_PROBES).length, 7)
    assert.equal(templates(COLLECTION_BROWSER_PROBES).length, 14)
  })

  test('the export probes name the registered export formats', () => {
    const exports = [...COLLECTION_PUBLIC_PROBES, ...COLLECTION_BROWSER_PROBES].filter(([, path]) => path.includes('/collection/export/'))
    assert.deepEqual(exports, [
      ['GET', '/api/v1/collection/export/grimoire-backup'],
      ['GET', '/app-api/collection/export/grimoire-backup'],
      ['GET', '/app-api/collection/export/grimoire-backup/summary'],
      ['GET', '/app-api/collection/export/manabox-csv'],
    ])
  })

  test('the import probes name both registered import formats', () => {
    const imports = COLLECTION_BROWSER_PROBES.filter(([, path]) => path.startsWith('/app-api/collection/import/'))
    assert.deepEqual(imports, [
      ['POST', '/app-api/collection/import/manabox-csv/preview'],
      ['POST', '/app-api/collection/import/manabox-csv/apply'],
      ['POST', '/app-api/collection/import/grimoire-backup/preview'],
      ['POST', '/app-api/collection/import/grimoire-backup/apply'],
    ])
  })

  test('a probe carries a JSON card body only on POST, PATCH, and PUT', () => {
    for (const method of ['POST', 'PATCH', 'PUT']) {
      const request = collectionProbeRequest(method)
      assert.equal(request.method, method)
      assert.equal(request.headers['Content-Type'], 'application/json')
      assert.deepEqual(JSON.parse(request.body), { card: {} })
    }

    for (const method of ['GET', 'DELETE']) {
      assert.deepEqual(collectionProbeRequest(method), { method })
    }
  })

  test('the expected gate shapes are the manifests this build expects', () => {
    const collection = JSON.parse(
      readFileSync(join(backend, 'Features', 'Collection', 'Internal', 'Persistence', 'CollectionShape.v1.json'), 'utf8'),
    )
    const catalog = readFileSync(join(backend, 'Features', 'Catalog', 'Contracts', 'CatalogShapeVersion.cs'), 'utf8')
    assert.deepEqual(Object.keys(EXPECTED_COLLECTION_GATE_SHAPES).sort(), ['catalog', 'collection'])
    assert.equal(EXPECTED_COLLECTION_GATE_SHAPES.collection, collection.version)
    assert.equal(EXPECTED_COLLECTION_GATE_SHAPES.catalog, /public const string ManifestVersion = "([^"]+)";/.exec(catalog)?.[1])
    assert.match(COLLECTION_GATE_SQL, /FROM grimoire_platform\.shape_versions/)
    assert.match(COLLECTION_GATE_SQL, /WHERE shape IN \('catalog', 'collection'\)/)
  })

  test('the gate shape check accepts exactly the expected rows', () => {
    assert.deepEqual(checkCollectionGateShapes('catalog|v1\ncollection|v1\n'), [])
    assert.deepEqual(checkCollectionGateShapes('collection|v1\r\ncatalog|v1'), [])
    assert.deepEqual(checkCollectionGateShapes('catalog|v1\n'), ['no collection shape row'])
    assert.deepEqual(checkCollectionGateShapes(''), ['no catalog shape row', 'no collection shape row'])
    assert.deepEqual(checkCollectionGateShapes('catalog|v2\ncollection|v1'), ['catalog shape is "v2", expected "v1"'])
    assert.deepEqual(checkCollectionGateShapes('catalog|v1\ncollection|v2'), ['collection shape is "v2", expected "v1"'])
    assert.deepEqual(checkCollectionGateShapes('catalog|v1\ncollection|v1\ndecks|v1'), ['unexpected decks shape row'])
    assert.deepEqual(checkCollectionGateShapes('catalog|v1\ncatalog|v1\ncollection|v1'), ['unexpected shape row "catalog|v1"'])
    assert.deepEqual(checkCollectionGateShapes('catalog v3'), ['unexpected shape row "catalog v3"'])
  })

  test('the module answers its three checks in order', () => {
    assert.deepEqual(Object.keys(harness().byName), [BROWSER, PUBLIC, GATE])
  })

  test('the browser check sends each probe request anonymously and passes on 401 problems', async () => {
    const { requests, byName } = harness()
    assert.equal(await byName[BROWSER](), COLLECTION_BROWSER_PROBES.map(([method, path]) => `${method} ${path}`).join(', '))
    assert.deepEqual(
      requests,
      COLLECTION_BROWSER_PROBES.map(([method, path]) => ({ url: `http://stack.test${path}`, init: collectionProbeRequest(method) })),
    )
    const cases = [
      [() => response(200, 'application/problem+json', { type: 'urn:grimoire:problem:unauthenticated' }), /status 200/],
      [envelope, /is not a problem/],
      [() => response(401, 'application/problem+json', { type: 'urn:grimoire:problem:forbidden' }), /type "urn:grimoire:problem:forbidden"/],
      [
        () => response(401, 'application/problem+json', { type: 'urn:grimoire:problem:unauthenticated', collectionState: 'ready' }),
        /reveals collection state/,
      ],
    ]
    for (const [answer, message] of cases) {
      await assert.rejects(harness({ answer }).byName[BROWSER](), message)
    }
  })

  test('the public check needs a 401 errors envelope with an X-Trace-Id header', async () => {
    const { requests, byName } = harness({ answer: envelope })
    assert.equal(await byName[PUBLIC](), COLLECTION_PUBLIC_PROBES.map(([method, path]) => `${method} ${path}`).join(', '))
    assert.deepEqual(
      requests,
      COLLECTION_PUBLIC_PROBES.map(([method, path]) => ({ url: `http://stack.test${path}`, init: collectionProbeRequest(method) })),
    )
    const traced = { 'x-trace-id': '0af7651916cd43dd' }
    const cases = [
      [() => response(200, 'application/json', { errors: { detail: 'unauthenticated' } }, traced), /status 200/],
      [() => response(401, 'application/problem+json', { errors: { detail: 'unauthenticated' } }, traced), /is not JSON/],
      [() => response(401, 'application/json', {}, traced), /body \{\}/],
      [() => response(401, 'application/json', { errors: { detail: 'unauthenticated' } }), /has no X-Trace-Id header/],
    ]
    for (const [answer, message] of cases) {
      await assert.rejects(harness({ answer }).byName[PUBLIC](), message)
    }
  })

  test('the gate check reads both shape rows from the grimoire database and fails on any problem', () => {
    const { queries, byName } = harness()
    assert.equal(byName[GATE](), 'catalog v1, collection v1')
    assert.deepEqual(queries, [['grimoire', COLLECTION_GATE_SQL]])
    assert.throws(() => harness({ rows: 'catalog|v1' }).byName[GATE](), /no collection shape row/)
  })
})
