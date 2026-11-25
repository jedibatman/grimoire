// The operator console's usage read: product events and analytics snapshots, each loaded on its
// own by the server, and their merged recent activity. A session route under the administrator
// policy, on the typed transport, with the shapes generated from the application OpenAPI document.
import { settleAdmin, type AdminOutcome } from './admin'
import { transport } from './client'
import type { components } from './generated/schema'
import type { RequestOptions } from './outcome'

type Schemas = components['schemas']

export type AdminUsage = Schemas['AnalyticsUsageResponse']
/** The product-event source: its seven-day counts and its eight newest events. */
export type AdminUsageProductEvents = Schemas['AnalyticsUsageProductEvents']
/** The analytics-snapshot source: its seven-day counts, its eight newest refreshes, and its retry jobs. */
export type AdminUsageSnapshots = Schemas['AnalyticsUsageSnapshots']
export type AdminUsageProductEvent = Schemas['AnalyticsUsageProductEventRow']
export type AdminUsageSnapshot = Schemas['AnalyticsUsageSnapshotRow']
export type AdminUsageCaptureRetries = Schemas['AnalyticsUsageCaptureRetries']
/** One merged feed row: its source and the one row shape that source names. */
export type AdminUsageActivity = Schemas['AnalyticsUsageActivity']
/**
 * Whether a source loaded. An `error` source carries zeroed counts and no rows, which must not
 * read as zero activity.
 */
export type AdminUsageSourceStatus = Schemas['AnalyticsUsageSourceStatus']

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

/** Enough of a source to render it: its status, counts, and rows. The server owns the rest. */
function isSource(value: unknown): value is Record<string, unknown> {
  return (
    isRecord(value) &&
    (value['status'] === 'ok' || value['status'] === 'error') &&
    typeof value['count'] === 'number' &&
    typeof value['distinctUsers'] === 'number' &&
    Array.isArray(value['recent'])
  )
}

function isUsage(value: unknown): value is AdminUsage {
  if (!isRecord(value) || !isSource(value['productEvents']) || !isSource(value['analyticsSnapshots'])) {
    return false
  }
  const retries = value['analyticsSnapshots']['captureRetries']
  return (
    isRecord(retries) &&
    typeof retries['waiting'] === 'number' &&
    typeof retries['abandoned'] === 'number' &&
    Array.isArray(value['recentActivity'])
  )
}

/**
 * Reads the usage section. While the analytics feature is unavailable the read is
 * `analytics-unavailable`; a single failed source still answers `200`, with that source's status
 * `error`.
 */
export function loadAdminUsage(options: RequestOptions = {}): Promise<AdminOutcome<AdminUsage>> {
  return settleAdmin(() => transport.GET('/app-api/admin/analytics/usage', { ...options }), options.signal, isUsage)
}
