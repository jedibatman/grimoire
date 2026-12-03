// Catalog checks for `stack.mjs verify`: anonymous and tokenless probes of every catalog read.
// stack.mjs loads every non-test module in this directory; see checks(context) below.

/** A well-formed identifier for the anonymous catalog probes; no catalog is read for them. */
const CATALOG_PROBE_ID = '00000000-0000-4000-8000-000000000001'

/** A legality key for the anonymous rules support format probes; no snapshot is read for them. */
const CATALOG_PROBE_FORMAT = 'commander'

/**
 * The catalog routes verify probes anonymously: every browser and public catalog read,
 * rules support included, each refused with 401 before catalog readiness, so an anonymous
 * probe never reads the catalog or learns its state.
 */
export const CATALOG_BROWSER_PROBES = [
  '/app-api/catalog/mtg/cards',
  `/app-api/catalog/mtg/cards/${CATALOG_PROBE_ID}`,
  `/app-api/catalog/mtg/cards/${CATALOG_PROBE_ID}/prints`,
  `/app-api/catalog/mtg/cards/${CATALOG_PROBE_ID}/rules-support`,
  `/app-api/catalog/mtg/prints/${CATALOG_PROBE_ID}`,
  '/app-api/catalog/mtg/filter-options',
  '/app-api/catalog/mtg/rules-support/formats',
  `/app-api/catalog/mtg/rules-support/formats/${CATALOG_PROBE_FORMAT}`,
  `/app-api/catalog/mtg/rules-support/formats/${CATALOG_PROBE_FORMAT}/cards`,
]

export const CATALOG_PUBLIC_PROBES = [
  '/api/v1/catalog/mtg/cards',
  `/api/v1/catalog/mtg/cards/${CATALOG_PROBE_ID}`,
  `/api/v1/catalog/mtg/cards/${CATALOG_PROBE_ID}/prints`,
  `/api/v1/catalog/mtg/cards/${CATALOG_PROBE_ID}/rules-support`,
  `/api/v1/catalog/mtg/prints/${CATALOG_PROBE_ID}`,
  '/api/v1/catalog/mtg/rules-support/formats',
  `/api/v1/catalog/mtg/rules-support/formats/${CATALOG_PROBE_FORMAT}`,
  `/api/v1/catalog/mtg/rules-support/formats/${CATALOG_PROBE_FORMAT}/cards`,
]

/** The catalog's verify checks. `context` carries baseUrl, fetch, expect, and psql. */
export function checks({ baseUrl, fetch, expect }) {
  return [
    {
      name: 'anonymous browser catalog routes are 401 unauthenticated problems',
      async run() {
        const seen = []
        for (const path of CATALOG_BROWSER_PROBES) {
          const response = await fetch(`${baseUrl}${path}`)
          const body = await response.json()
          expect(response.status === 401, `${path} status ${response.status}`)
          expect(response.headers.get('content-type')?.startsWith('application/problem+json'), `${path} is not a problem`)
          expect(body.type === 'urn:grimoire:problem:unauthenticated', `${path} type ${JSON.stringify(body.type)}`)
          expect(!JSON.stringify(body).includes('catalogState'), `${path} reveals catalog state to an anonymous caller`)
          seen.push(path)
        }
        return seen.join(', ')
      },
    },
    {
      name: 'tokenless public catalog routes are 401 errors envelopes',
      async run() {
        const seen = []
        for (const path of CATALOG_PUBLIC_PROBES) {
          const response = await fetch(`${baseUrl}${path}`)
          const body = await response.json()
          expect(response.status === 401, `${path} status ${response.status}`)
          expect(response.headers.get('content-type')?.startsWith('application/json'), `${path} is not JSON`)
          expect(typeof body.errors?.detail === 'string', `${path} body ${JSON.stringify(body)}`)
          seen.push(path)
        }
        return seen.join(', ')
      },
    },
  ]
}
