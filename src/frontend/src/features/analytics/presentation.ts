import type {
  AnalyticsDashboardConcentration,
  AnalyticsDashboardMovement,
  AnalyticsDashboardPricing,
  AnalyticsDashboardSnapshot,
  AnalyticsSnapshotStatus,
} from '@/api'

// The dashboard's copy. Every amount, date, and share comes from the server's display strings;
// raw decimals are read only for their sign, as text, so no value passes through float math.

/** Announced on the collection page when the dashboard answers `503` or fails unexpectedly. */
export const analyticsLoadFailureMessage =
  'Premium analytics could not be loaded right now. Please try again from your collection page.'

export const loadingMessage = 'Loading premium analytics…'

const statusLabels: Readonly<Record<AnalyticsSnapshotStatus, string>> = {
  captured: 'Captured now',
  deduplicated: 'Refreshed now',
  present: 'Already current',
}

const statusCopy: Readonly<Record<AnalyticsSnapshotStatus, string>> = {
  captured: 'Today was missing, so analytics captured a fresh snapshot on page load.',
  deduplicated: 'Today already existed, so analytics refreshed the same daily snapshot in place.',
  present: 'A current-day snapshot was already available before this page rendered.',
}

/** Today's snapshot tile: this load's own outcome. */
export function snapshotStatusLabel(status: AnalyticsSnapshotStatus): string {
  return statusLabels[status]
}

export function snapshotStatusCopy(status: AnalyticsSnapshotStatus): string {
  return statusCopy[status]
}

/** The page's polite status once the dashboard has loaded. */
export function loadedMessage(status: AnalyticsSnapshotStatus): string {
  return `Premium analytics loaded. Today's snapshot: ${snapshotStatusLabel(status)}.`
}

/** The latest-value tile's first caption line. */
export function latestSnapshotCopy(snapshot: AnalyticsDashboardSnapshot): string {
  const dated = `Latest snapshot from ${snapshot.snapshotDateDisplay}.`
  return snapshot.pricedGroups === 0 ? `${dated} No priced groups were captured in that snapshot.` : dated
}

/** The latest-value tile's pricing caption, from the catalog pricing freshness. */
export function pricingCaption(pricing: AnalyticsDashboardPricing): string {
  if (pricing.status === 'fresh' && pricing.refreshedAtDisplay !== null) {
    return `MTG prices refreshed ${pricing.refreshedAtDisplay}.`
  }
  if (pricing.status === 'stale' && pricing.refreshedAtDisplay !== null) {
    return `MTG prices last refreshed ${pricing.refreshedAtDisplay} and may be stale.`
  }
  return 'No successful pricing refresh has completed yet.'
}

/** Shown in the latest-value tile when a pricing refresh completed after the snapshot's capture. */
export const pricesChangedCopy = 'Prices were refreshed after this snapshot was captured.'

/** Groups the snapshot could not value: no finish, or no price. */
export function missingPricing(snapshot: AnalyticsDashboardSnapshot): number {
  return snapshot.missingFinishGroups + snapshot.missingPriceGroups
}

/** The movers and losers empty message, which depends on whether two snapshots exist yet. */
export function movementEmptyMessage(comparisonWindowReady: boolean): string {
  return comparisonWindowReady
    ? 'No priced positions changed between your latest two snapshots yet.'
    : 'Need at least two daily snapshots before movers and losers can stabilize.'
}

export const concentrationEmptyMessage = 'Add priced positions to see concentration share instead of an empty state.'

export const historyEmptyMessage = 'No snapshots are available yet.'

export type DeltaSign = 'gain' | 'loss' | 'none'

/**
 * The sign of a raw decimal string, read as text: a leading `-` with a nonzero digit is a loss,
 * any other nonzero digit a gain, and every zero (`0`, `0.00`, `-0.00`) no change.
 */
export function deltaSign(raw: string): DeltaSign {
  const value = raw.trim()
  if (!/[1-9]/u.test(value)) {
    return 'none'
  }
  return value.startsWith('-') ? 'loss' : 'gain'
}

const deltaWords: Readonly<Record<DeltaSign, string>> = {
  gain: 'increase',
  loss: 'decrease',
  none: 'no change',
}

/** Read after the signed amount, so the sign is never carried by color alone. */
export function deltaWord(sign: DeltaSign): string {
  return deltaWords[sign]
}

const finishLabels: Readonly<Record<string, string>> = {
  unknown: 'Unknown',
  nonfoil: 'Nonfoil',
  foil: 'Foil',
  etched: 'Etched',
}

const conditionLabels: Readonly<Record<string, string>> = {
  mint: 'Mint',
  near_mint: 'Near Mint',
  light_played: 'Light Played',
  moderately_played: 'Moderately Played',
  heavily_played: 'Heavily Played',
  damaged: 'Damaged',
}

function present(part: string | null | undefined): part is string {
  return part !== null && part !== undefined && part.trim() !== ''
}

type Position = Pick<AnalyticsDashboardConcentration, 'setCode' | 'collectorNumber' | 'finish' | 'condition'>

/** Set code and collector number, then finish and condition, joined by bullets. */
export function positionDetail(position: Position): string {
  const printing = [position.setCode, position.collectorNumber].filter(present)
  const finish = present(position.finish) ? (finishLabels[position.finish] ?? position.finish) : null
  const condition = present(position.condition) ? (conditionLabels[position.condition] ?? position.condition) : null
  return [printing.length === 0 ? '—' : printing.join(' • '), finish, condition].filter(present).join(' • ')
}

/** A mover or loser's detail, with the snapshot it is compared to. */
export function movementDetail(row: AnalyticsDashboardMovement): string {
  return `${positionDetail(row)} • Compared to ${row.previousSnapshotDateDisplay}`
}
