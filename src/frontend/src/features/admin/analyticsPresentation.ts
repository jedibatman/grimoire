import type {
  AdminUsageActivity,
  AdminUsageProductEvent,
  AdminUsageProductEvents,
  AdminUsageSnapshot,
  AdminUsageSnapshots,
  AdminUsageSourceStatus,
  ProductAccessSubject,
} from '@/api'

import { formatInstant } from './presentation'

// Copy for the console's product-access and usage sections. Instants show in UTC, as the rest of
// the console does.

// Product access.

export const productTierOptions = [
  { value: 'free', label: 'Free' },
  { value: 'premium', label: 'Premium' },
] as const

export const adminStateOptions = [
  { value: false, label: 'Standard user' },
  { value: true, label: 'Internal admin' },
] as const

export function productTierLabel(tier: string): string {
  return tier === 'premium' ? 'Premium' : 'Free'
}

export function adminStateLabel(isAdministrator: boolean): string {
  return isAdministrator ? 'Admin' : 'Standard user'
}

export function adminStateCopy(isAdministrator: boolean): string {
  return isAdministrator ? 'Internal admin access enabled.' : 'No internal admin access.'
}

function capabilityLabel(capability: string): string {
  return capability.charAt(0).toUpperCase() + capability.slice(1).toLowerCase()
}

export function capabilitiesCopy(subject: Pick<ProductAccessSubject, 'capabilities'>): string {
  return subject.capabilities.length === 0
    ? 'No premium-only capabilities enabled.'
    : subject.capabilities.map(capabilityLabel).join(', ')
}

export const lookupInvalidCopy = 'Enter a valid user email to inspect product access.'
export const updateInvalidCopy = 'Product access could not be updated. Fix the highlighted fields and try again.'
export const lookupFailedCopy = 'Product access could not be loaded right now.'
export const updateFailedCopy = 'Product access could not be updated right now.'
/** A lookup body over the server's limit, which only an over-long email can reach. */
export const emailTooLongCopy = 'should be at most 160 character(s)'

export function lookupSuccessCopy(email: string): string {
  return `Loaded product access for ${email}.`
}

export function lookupMissingCopy(email: string): string {
  return `No user was found for ${email}.`
}

/** An update whose account is gone since the lookup. */
export function updateMissingCopy(email: string): string {
  return `No user was found for ${email}. Load a user before saving product access changes.`
}

export function updateSuccessCopy(email: string): string {
  return `Updated product access for ${email}.`
}

export function selfDemotionCopy(email: string): string {
  return `Updated product access for ${email}. Your admin access was removed, so the admin console is closing.`
}

// Usage.

/** The seven-day window the server counts over. */
const usageWindowDays = 7

export type UsageSource = 'productEvents' | 'analyticsSnapshots'

export function usageSourceLabel(source: UsageSource): string {
  return source === 'productEvents' ? 'Product events' : 'Analytics snapshots'
}

export function usageStatusLabel(status: AdminUsageSourceStatus): string {
  return status === 'ok' ? 'Available' : 'Unavailable'
}

export function usageStatusTone(status: AdminUsageSourceStatus): 'success' | 'warning' {
  return status === 'ok' ? 'success' : 'warning'
}

/** Names the failed sources; the rest of the section still renders. */
export function usageDegradedCopy(failed: readonly UsageSource[]): string {
  return `${failed.map(usageSourceLabel).join(' and ')} could not be loaded. The remaining usage data is still shown below.`
}

/** The whole usage read is unavailable (the analytics feature cannot be used). */
export const usageUnavailableCopy =
  'Usage telemetry is degraded right now. Retry the page or inspect the server logs before trusting usage counts.'

/** A count, or an em dash for a failed source, whose zeroed fields are not zero activity. */
export function usageCountCopy(status: AdminUsageSourceStatus, count: number): string {
  return status === 'error' ? '—' : String(count)
}

export function usageLatestCopy(source: Pick<AdminUsageProductEvents, 'status' | 'latestAt'>): string {
  if (source.status === 'error') {
    return 'Unavailable'
  }
  return source.latestAt === null ? 'No recent activity' : formatInstant(source.latestAt)
}

function plural(count: number, singular: string): string {
  return `${count} ${count === 1 ? singular : `${singular}s`}`
}

export function productEventsUsageCopy(source: AdminUsageProductEvents): string {
  if (source.status === 'error') {
    return 'Collection-interaction telemetry is unavailable right now. Inspect server logs before trusting this card.'
  }
  if (source.count === 0) {
    return `No product events were recorded in the last ${usageWindowDays} days.`
  }
  return `${plural(source.count, 'product event')} across ${plural(source.distinctUsers, 'user')} in the last ${usageWindowDays} days.`
}

export function snapshotsUsageCopy(source: AdminUsageSnapshots): string {
  if (source.status === 'error') {
    return 'Persisted analytics snapshot telemetry is unavailable right now. Inspect server logs before trusting this card.'
  }
  if (source.count === 0) {
    return `No daily analytics snapshot rows were refreshed in the last ${usageWindowDays} days.`
  }
  return `${source.count} daily ${source.count === 1 ? 'snapshot row' : 'snapshot rows'} refreshed across ${plural(source.distinctUsers, 'user')} in the last ${usageWindowDays} days.`
}

const eventLabels: Readonly<Record<string, string>> = {
  collection_add_context_selected: 'Add context selected',
  pack_set_selected: 'Pack set selected',
  collection_card_created: 'Collection card saved',
  collection_add_undone: 'Collection add undone',
  repeat_maintenance_saved: 'Repeat maintenance saved',
  value_surface_engaged: 'Value surface engaged',
}

const surfaceLabels: Readonly<Record<string, string>> = {
  collection_index: 'Collection index',
  catalog_index: 'Catalog index',
  catalog_show: 'Catalog detail',
  card_form: 'Card form',
  card_show: 'Card detail',
  quick_add: 'Quick add',
}

const acquisitionContextLabels: Readonly<Record<string, string>> = {
  single_card: 'Single card',
  pack: 'Pack',
  manual: 'Manual',
}

const valueIntentLabels: Readonly<Record<string, string>> = {
  collection_overview: 'Collection overview',
  highest_value_sort: 'Highest-value sort',
  card_detail: 'Card detail',
}

const deviceClassLabels: Readonly<Record<string, string>> = {
  mobile: 'Mobile',
  tablet: 'Tablet',
  desktop: 'Desktop',
}

const captureSourceLabels: Readonly<Record<string, string>> = {
  collection_create: 'Collection create',
  collection_update: 'Collection update',
  collection_delete: 'Collection delete',
  analytics_page: 'Analytics page',
  system: 'System',
}

function label(labels: Readonly<Record<string, string>>, token: string | null): string | null {
  return token !== null && Object.hasOwn(labels, token) ? (labels[token] ?? null) : null
}

const usd = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' })

/** A decimal string as US dollars, or a note when it is not a number. */
export function usdCopy(value: string): string {
  const amount = Number(value)
  return value.trim() === '' || !Number.isFinite(amount) ? 'No value captured' : usd.format(amount)
}

export function activitySourceLabel(activity: AdminUsageActivity): string {
  return activity.source === 'product_event' ? 'Product event' : 'Analytics snapshot'
}

export function activityTitle(activity: AdminUsageActivity): string {
  if (activity.source === 'product_event') {
    return label(eventLabels, activity.productEvent?.eventName ?? null) ?? 'Collection interaction'
  }
  return 'Analytics snapshot refreshed'
}

function productEventDetail(event: AdminUsageProductEvent): string {
  const segments = [
    label(surfaceLabels, event.surface),
    label(acquisitionContextLabels, event.acquisitionContext),
    label(valueIntentLabels, event.valueIntent),
    label(deviceClassLabels, event.deviceClass),
  ].filter((segment): segment is string => segment !== null)
  return segments.length === 0 ? 'Collection interaction recorded.' : segments.join(' • ')
}

function snapshotDetail(snapshot: AdminUsageSnapshot): string {
  return [
    label(captureSourceLabels, snapshot.captureSource) ?? 'Unknown source',
    `Snapshot date ${snapshot.snapshotDate}`,
    plural(snapshot.uniqueCards, 'unique card'),
    plural(snapshot.pricedGroups, 'priced group'),
    snapshot.missingPriceGroups > 0 ? plural(snapshot.missingPriceGroups, 'missing price group') : null,
    usdCopy(snapshot.totalValueUsd),
  ]
    .filter((segment): segment is string => segment !== null)
    .join(' • ')
}

export function activityDetail(activity: AdminUsageActivity): string {
  if (activity.source === 'product_event' && activity.productEvent !== null) {
    return productEventDetail(activity.productEvent)
  }
  if (activity.source === 'analytics_snapshot' && activity.analyticsSnapshot !== null) {
    return snapshotDetail(activity.analyticsSnapshot)
  }
  return 'Usage activity recorded.'
}
