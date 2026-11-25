import type {
  AdminUsage,
  AdminUsageProductEvent,
  AdminUsageProductEvents,
  AdminUsageSnapshot,
  AdminUsageSnapshots,
  ProductAccessSubject,
} from '@/api'

// Test bodies for the console's product-access and usage sections.

export const subjectId = '5b6c7d8e-9f0a-4b1c-8d2e-3f4a5b6c7d8e'

/** A free-tier, non-administrator account. */
export function accessSubject(overrides: Partial<ProductAccessSubject> = {}): ProductAccessSubject {
  return {
    userId: subjectId,
    email: 'collector@example.test',
    productTier: 'free',
    capabilities: [],
    isAdministrator: false,
    ...overrides,
  }
}

export function productEvent(overrides: Partial<AdminUsageProductEvent> = {}): AdminUsageProductEvent {
  return {
    eventName: 'collection_card_created',
    surface: 'card_form',
    deviceClass: 'mobile',
    acquisitionContext: 'pack',
    valueIntent: null,
    occurredAt: '2026-11-24T10:00:00Z',
    ...overrides,
  }
}

export function snapshotRefresh(overrides: Partial<AdminUsageSnapshot> = {}): AdminUsageSnapshot {
  return {
    captureSource: 'analytics_page',
    snapshotDate: '2026-11-24',
    uniqueCards: 2,
    pricedGroups: 1,
    missingPriceGroups: 0,
    totalValueUsd: '5.00',
    occurredAt: '2026-11-24T09:00:00Z',
    ...overrides,
  }
}

/** A source that failed: zeroed counts and no rows, which must not read as zero activity. */
export const failedEvents: AdminUsageProductEvents = { status: 'error', count: 0, distinctUsers: 0, latestAt: null, recent: [] }
export const failedSnapshots: AdminUsageSnapshots = {
  status: 'error',
  count: 0,
  distinctUsers: 0,
  latestAt: null,
  recent: [],
  captureRetries: { waiting: 0, abandoned: 0 },
}

/**
 * Two product events and two snapshot refreshes from two users each this week, one waiting and
 * one abandoned retry, and the merged feed newest first. A failed source contributes no rows.
 */
export function adminUsage(overrides: Partial<Pick<AdminUsage, 'productEvents' | 'analyticsSnapshots'>> = {}): AdminUsage {
  const events = [
    productEvent(),
    productEvent({
      eventName: 'value_surface_engaged',
      surface: 'collection_index',
      deviceClass: 'desktop',
      acquisitionContext: null,
      valueIntent: 'collection_overview',
      occurredAt: '2026-11-24T08:00:00Z',
    }),
  ]
  const snapshots = [
    snapshotRefresh(),
    snapshotRefresh({
      captureSource: 'collection_update',
      snapshotDate: '2026-11-23',
      uniqueCards: 1,
      pricedGroups: 0,
      missingPriceGroups: 1,
      totalValueUsd: '0.00',
      occurredAt: '2026-11-23T09:00:00Z',
    }),
  ]
  const productEvents: AdminUsageProductEvents = overrides.productEvents ?? {
    status: 'ok',
    count: 2,
    distinctUsers: 2,
    latestAt: '2026-11-24T10:00:00Z',
    recent: events,
  }
  const analyticsSnapshots: AdminUsageSnapshots = overrides.analyticsSnapshots ?? {
    status: 'ok',
    count: 2,
    distinctUsers: 2,
    latestAt: '2026-11-24T09:00:00Z',
    recent: snapshots,
    captureRetries: { waiting: 1, abandoned: 1 },
  }
  const recentActivity = [
    ...productEvents.recent.map((row) => ({
      source: 'product_event' as const,
      occurredAt: row.occurredAt,
      productEvent: row,
      analyticsSnapshot: null,
    })),
    ...analyticsSnapshots.recent.map((row) => ({
      source: 'analytics_snapshot' as const,
      occurredAt: row.occurredAt,
      productEvent: null,
      analyticsSnapshot: row,
    })),
  ]
    .sort((left, right) => right.occurredAt.localeCompare(left.occurredAt))
    .slice(0, 8)
  return { productEvents, analyticsSnapshots, recentActivity }
}
