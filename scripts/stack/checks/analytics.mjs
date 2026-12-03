// Analytics checks for `stack.mjs verify`: the anonymous dashboard probe and the shape row the
// analytics gate needs.
import { checkShapeRows } from '../stack.mjs'

/**
 * The shape row the analytics gate needs: `analytics` names the analytics manifest this build
 * expects. With the marker verified, which /health/ready proves, the gate is open, so the
 * dashboard, events, and usage routes never answer 503 on a migrated stack.
 */
export const EXPECTED_ANALYTICS_GATE_SHAPES = { analytics: 'v1' }

export const ANALYTICS_GATE_SQL = [
  "SELECT shape || '|' || manifest_version FROM grimoire_platform.shape_versions",
  "WHERE shape = 'analytics'",
].join('\n')

/** Compares `psql -tAX` output of ANALYTICS_GATE_SQL with the expected shape; answers the problems. */
export function checkAnalyticsGateShapes(text, expected = EXPECTED_ANALYTICS_GATE_SHAPES) {
  return checkShapeRows(text, expected)
}

/**
 * The analytics dashboard route verify probes anonymously. Its capability policy refuses an
 * anonymous caller with 401 before the request protection and the analytics gate, so the probe
 * never captures a snapshot or learns the analytics state.
 */
export const ANALYTICS_DASHBOARD_PROBE = ['POST', '/app-api/analytics/dashboard']

/** The analytics verify checks. `context` carries baseUrl, fetch, expect, and psql. */
export function checks({ baseUrl, fetch, expect, psql }) {
  return [
    {
      name: 'the anonymous analytics dashboard route is a 401 unauthenticated problem',
      async run() {
        const [method, path] = ANALYTICS_DASHBOARD_PROBE
        const response = await fetch(`${baseUrl}${path}`, { method })
        const body = await response.json()
        expect(response.status === 401, `${method} ${path} status ${response.status}`)
        expect(response.headers.get('content-type')?.startsWith('application/problem+json'), `${method} ${path} is not a problem`)
        expect(body.type === 'urn:grimoire:problem:unauthenticated', `${method} ${path} type ${JSON.stringify(body.type)}`)
        expect(!JSON.stringify(body).includes('analyticsState'), `${method} ${path} reveals analytics state to an anonymous caller`)
        return `${method} ${path}`
      },
    },
    {
      name: 'the migrated stack stamps the analytics shape version the analytics gate requires (the marker is proven by the readiness check)',
      run() {
        const rows = psql('grimoire', ANALYTICS_GATE_SQL).stdout
        const problems = checkAnalyticsGateShapes(rows)
        expect(problems.length === 0, problems.join('; '))
        return Object.entries(EXPECTED_ANALYTICS_GATE_SHAPES)
          .map(([shape, version]) => `${shape} ${version}`)
          .join(', ')
      },
    },
  ]
}
