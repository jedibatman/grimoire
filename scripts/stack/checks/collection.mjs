// Collection checks for `stack.mjs verify`: anonymous and tokenless probes of every collection
// operation, and the shape rows the collection gate needs.
import { checkShapeRows } from '../stack.mjs'

/** A well-formed identifier for the anonymous collection probes; no row is read for them. */
const COLLECTION_PROBE_ID = '00000000-0000-4000-8000-000000000001'

/**
 * The collection routes verify probes anonymously:
 * every browser and public operation, each refused with 401 before the collection gate,
 * so an anonymous probe never reads a row or learns the collection state.
 */
export const COLLECTION_BROWSER_PROBES = [
  ['GET', '/app-api/collection/cards'],
  ['POST', '/app-api/collection/cards'],
  ['GET', `/app-api/collection/cards/${COLLECTION_PROBE_ID}`],
  ['PATCH', `/app-api/collection/cards/${COLLECTION_PROBE_ID}`],
  ['DELETE', `/app-api/collection/cards/${COLLECTION_PROBE_ID}`],
  ['GET', '/app-api/collection/export/grimoire-backup'],
  ['GET', '/app-api/collection/export/grimoire-backup/summary'],
  ['GET', '/app-api/collection/export/manabox-csv'],
  ['POST', '/app-api/collection/import/manabox-csv/preview'],
  ['POST', '/app-api/collection/import/manabox-csv/apply'],
  ['POST', '/app-api/collection/import/grimoire-backup/preview'],
  ['POST', '/app-api/collection/import/grimoire-backup/apply'],
  ['GET', '/app-api/collection/owned-counts'],
  ['POST', '/app-api/collection/undo-add'],
]

export const COLLECTION_PUBLIC_PROBES = [
  ['GET', '/api/v1/cards'],
  ['POST', '/api/v1/cards'],
  ['GET', `/api/v1/cards/${COLLECTION_PROBE_ID}`],
  ['PATCH', `/api/v1/cards/${COLLECTION_PROBE_ID}`],
  ['PUT', `/api/v1/cards/${COLLECTION_PROBE_ID}`],
  ['DELETE', `/api/v1/cards/${COLLECTION_PROBE_ID}`],
  ['GET', '/api/v1/collection/export/grimoire-backup'],
]

/** A well-formed write body for the anonymous collection probes; none is ever read. */
export const COLLECTION_PROBE_BODY = '{"card":{}}'

/** The fetch options of one anonymous collection probe: a JSON body on POST, PATCH, and PUT only. */
export function collectionProbeRequest(method) {
  const hasBody = method === 'POST' || method === 'PATCH' || method === 'PUT'
  return hasBody
    ? { method, headers: { 'Content-Type': 'application/json' }, body: COLLECTION_PROBE_BODY }
    : { method }
}

/**
 * The shape rows the collection gate needs: `collection` names the
 * collection manifest and `catalog` the catalog manifest this build expects. With the
 * marker verified, which /health/ready proves, the gate is open, so no collection route
 * answers 503 on a migrated stack.
 */
export const EXPECTED_COLLECTION_GATE_SHAPES = { catalog: 'v1', collection: 'v1' }

export const COLLECTION_GATE_SQL = [
  "SELECT shape || '|' || manifest_version FROM grimoire_platform.shape_versions",
  "WHERE shape IN ('catalog', 'collection')",
  'ORDER BY shape',
].join('\n')

/** Compares `psql -tAX` output of COLLECTION_GATE_SQL with the expected shapes; answers the problems. */
export function checkCollectionGateShapes(text, expected = EXPECTED_COLLECTION_GATE_SHAPES) {
  return checkShapeRows(text, expected)
}

/** The collection's verify checks. `context` carries baseUrl, fetch, expect, and psql. */
export function checks({ baseUrl, fetch, expect, psql }) {
  return [
    {
      name: 'anonymous browser collection routes are 401 unauthenticated problems',
      async run() {
        const seen = []
        for (const [method, path] of COLLECTION_BROWSER_PROBES) {
          const response = await fetch(`${baseUrl}${path}`, collectionProbeRequest(method))
          const body = await response.json()
          expect(response.status === 401, `${method} ${path} status ${response.status}`)
          expect(response.headers.get('content-type')?.startsWith('application/problem+json'), `${method} ${path} is not a problem`)
          expect(body.type === 'urn:grimoire:problem:unauthenticated', `${method} ${path} type ${JSON.stringify(body.type)}`)
          expect(!JSON.stringify(body).includes('collectionState'), `${method} ${path} reveals collection state to an anonymous caller`)
          seen.push(`${method} ${path}`)
        }
        return seen.join(', ')
      },
    },
    {
      name: 'tokenless public collection routes are 401 errors envelopes with X-Trace-Id',
      async run() {
        const seen = []
        for (const [method, path] of COLLECTION_PUBLIC_PROBES) {
          const response = await fetch(`${baseUrl}${path}`, collectionProbeRequest(method))
          const body = await response.json()
          expect(response.status === 401, `${method} ${path} status ${response.status}`)
          expect(response.headers.get('content-type')?.startsWith('application/json'), `${method} ${path} is not JSON`)
          expect(typeof body.errors?.detail === 'string', `${method} ${path} body ${JSON.stringify(body)}`)
          expect((response.headers.get('x-trace-id') ?? '') !== '', `${method} ${path} has no X-Trace-Id header`)
          seen.push(`${method} ${path}`)
        }
        return seen.join(', ')
      },
    },
    {
      name: 'the migrated stack stamps the catalog and collection shape versions the collection gate requires (the marker is proven by the readiness check)',
      run() {
        const rows = psql('grimoire', COLLECTION_GATE_SQL).stdout
        const problems = checkCollectionGateShapes(rows)
        expect(problems.length === 0, problems.join('; '))
        return Object.entries(EXPECTED_COLLECTION_GATE_SHAPES)
          .map(([shape, version]) => `${shape} ${version}`)
          .join(', ')
      },
    },
  ]
}
