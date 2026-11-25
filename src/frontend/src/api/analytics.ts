// The analytics dashboard call goes through this module, on the typed transport, with the shapes
// generated from the application OpenAPI document. Decimals stay strings: the page shows the
// server's display strings and reads a raw decimal only for its sign, never as a float.
import { transport } from './client'
import type { components } from './generated/schema'
import { settle, type RequestOptions } from './outcome'
import { unreadableSuccessProblem, type ApiProblem } from './problem'

type Schemas = components['schemas']

export type AnalyticsDashboard = Schemas['AnalyticsDashboardResponse']
export type AnalyticsDashboardSnapshot = Schemas['AnalyticsDashboardSnapshot']
export type AnalyticsDashboardMovement = Schemas['AnalyticsDashboardMovement']
export type AnalyticsDashboardConcentration = Schemas['AnalyticsDashboardConcentration']
export type AnalyticsDashboardValuation = Schemas['AnalyticsDashboardValuation']
export type AnalyticsDashboardPricing = Schemas['AnalyticsDashboardPricing']
/** This load's own snapshot outcome: `captured`, `deduplicated`, or `present`. */
export type AnalyticsSnapshotStatus = Schemas['AnalyticsSnapshotStatusToken']

type ProblemBase = Pick<ApiProblem, 'status' | 'title' | 'traceId'>

/**
 * A dashboard call's problem: the shared classification, or `forbidden` for a `403`, which
 * means the server no longer grants this user the analytics capability.
 */
export type AnalyticsProblem = ApiProblem | (ProblemBase & { kind: 'forbidden' })

export type AnalyticsOutcome<T> = { ok: true; data: T } | { ok: false; problem: AnalyticsProblem }

const snapshotStatuses: Readonly<Record<AnalyticsSnapshotStatus, true>> = {
  captured: true,
  deduplicated: true,
  present: true,
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

/** Enough of the dashboard to render every section; the server owns the rest. */
function isDashboard(value: unknown): value is AnalyticsDashboard {
  if (!isRecord(value)) {
    return false
  }
  const status = value['snapshotStatus']
  const valuation = value['valuation']
  return (
    typeof status === 'string' &&
    Object.hasOwn(snapshotStatuses, status) &&
    Array.isArray(value['history']) &&
    isRecord(value['latestSnapshot']) &&
    typeof value['comparisonWindowReady'] === 'boolean' &&
    Array.isArray(value['movers']) &&
    Array.isArray(value['losers']) &&
    Array.isArray(value['concentration']) &&
    isRecord(valuation) &&
    isRecord(valuation['pricing'])
  )
}

/**
 * Loads the signed-in user's dashboard. It is a `POST` because a load captures today's snapshot
 * when the latest one is older; the owner is always the current user, so it sends no body.
 */
export async function loadAnalyticsDashboard(options: RequestOptions = {}): Promise<AnalyticsOutcome<AnalyticsDashboard>> {
  let status: number | null = null
  const outcome = await settle(async () => {
    const result = await transport.POST('/app-api/analytics/dashboard', { ...options })
    status = result.response.status
    return result
  }, options.signal)
  if (outcome.ok) {
    return isDashboard(outcome.data) ? outcome : { ok: false, problem: unreadableSuccessProblem(status) }
  }
  // Any `403` from this route is the capability policy refusing, whatever its body says.
  if (outcome.problem.status === 403) {
    const { status: problemStatus, title, traceId } = outcome.problem
    return { ok: false, problem: { kind: 'forbidden', status: problemStatus, title, traceId } }
  }
  return outcome
}
