import type {
  AdminCardDataSection,
  AdminCatalogJobSummary,
  AdminConsole,
  AdminPricingSection,
  AdminRefreshHealth,
  AdminSignalEvidence,
} from '@/api'

/** A queued seed refresh job; every audit member empty. */
export function jobSummary(overrides: Partial<AdminCatalogJobSummary> = {}): AdminCatalogJobSummary {
  return {
    id: 12,
    domain: 'card_data',
    domainLabel: 'Card Data',
    operation: 'catalog_refresh',
    operationLabel: 'Seed refresh',
    queue: 'catalog',
    worker: 'catalog.refresh',
    state: 'available',
    stateLabel: 'Queued',
    sourceKind: 'seed',
    attempt: 0,
    maxAttempts: 5,
    conflict: false,
    insertedAt: '2026-11-21T09:30:00Z',
    scheduledAt: '2026-11-21T09:30:00Z',
    attemptedAt: null,
    cancelledAt: null,
    completedAt: null,
    discardedAt: null,
    lastError: null,
    importId: null,
    importStatus: null,
    importStartedAt: null,
    importFinishedAt: null,
    importSourceUpdatedAt: null,
    importSetsUpdatedAt: null,
    importErrorSummary: null,
    importWarningSummary: null,
    importCardCount: null,
    importOracleCount: null,
    importPrintCount: null,
    importSetCount: null,
    importSkippedCount: null,
    pricingRefreshId: null,
    pricingRefreshStatus: null,
    pricingRefreshStartedAt: null,
    pricingRefreshFinishedAt: null,
    pricingRefreshErrorSummary: null,
    pricingRefreshMatchedPrintCount: null,
    pricingRefreshUpdatedPrintCount: null,
    pricingRefreshMissingPrintCount: null,
    ...overrides,
  }
}

/** A discarded pricing job that used every attempt. */
export function pricingJob(overrides: Partial<AdminCatalogJobSummary> = {}): AdminCatalogJobSummary {
  return jobSummary({
    id: 30,
    domain: 'pricing',
    domainLabel: 'Pricing',
    operation: 'pricing_refresh',
    operationLabel: 'Pricing refresh',
    queue: 'pricing',
    worker: 'catalog.pricing_refresh',
    state: 'discarded',
    stateLabel: 'Discarded',
    sourceKind: null,
    attempt: 5,
    discardedAt: '2026-11-20T08:00:00Z',
    lastError: 'upstream timed out',
    ...overrides,
  })
}

export function signalEvidence(overrides: Partial<AdminSignalEvidence> = {}): AdminSignalEvidence {
  return {
    id: '7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d',
    decision: 'skip',
    signalKeys: [],
    reasonSummary: 'No upstream change since the last snapshot.',
    errorSummary: null,
    observedBulkUpdatedAt: '2026-11-21T06:00:00Z',
    observedBulkSize: 2048,
    observedSetsUpdatedAt: null,
    observedSetCodes: [],
    snapshotJobId: null,
    snapshotJob: null,
    evaluatedAt: '2026-11-21T06:05:00Z',
    insertedAt: '2026-11-21T06:05:00Z',
    ...overrides,
  }
}

export function refreshHealth(): AdminRefreshHealth {
  return {
    domains: [
      {
        domain: 'card_data',
        domainLabel: 'Card Data',
        refreshLabel: 'Snapshot refresh',
        freshnessStatus: 'missing',
        latestSuccessAt: null,
        latestSuccessSourceUpdatedAt: null,
        latestSuccessRecordStatus: null,
        openFailureCount: 0,
        openFailures: [],
        queueState: { queuedCount: 1, scheduledCount: 0, runningCount: 0, activeCount: 1 },
      },
      {
        domain: 'pricing',
        domainLabel: 'Pricing',
        refreshLabel: 'Pricing refresh',
        freshnessStatus: 'stale',
        latestSuccessAt: '2026-11-19T04:00:00Z',
        latestSuccessSourceUpdatedAt: '2026-11-19T03:00:00Z',
        latestSuccessRecordStatus: 'completed',
        openFailureCount: 3,
        openFailures: [pricingJob()],
        queueState: { queuedCount: 0, scheduledCount: 0, runningCount: 0, activeCount: 0 },
      },
    ],
  }
}

export function cardData(overrides: Partial<AdminCardDataSection> = {}): AdminCardDataSection {
  return {
    snapshotFreshness: {
      status: 'missing',
      lastRefreshedAt: null,
      staleAt: null,
      staleAfterSeconds: 604800,
      importId: null,
      importStatus: null,
      sourceKind: null,
      sourceUpdatedAt: null,
      setsUpdatedAt: null,
      oracleCount: null,
      printCount: null,
      setCount: null,
      warningSummary: null,
    },
    latestSnapshotAttempt: null,
    recentJobs: [jobSummary()],
    snapshotScheduleCron: '0 4 * * 0',
    signalScheduleCron: '0 6 * * *',
    signalEvidence: { recentEvaluations: [signalEvidence()], degraded: false },
    ...overrides,
  }
}

export function pricingSection(overrides: Partial<AdminPricingSection> = {}): AdminPricingSection {
  return {
    catalogReady: true,
    freshness: {
      status: 'stale',
      refreshId: null,
      refreshStatus: null,
      lastRefreshedAt: '2026-11-19T04:00:00Z',
      staleAt: '2026-11-20T04:00:00Z',
      staleAfterSeconds: 86400,
      sourceUpdatedAt: null,
    },
    scheduleCron: '0 5 * * *',
    latestAttempt: null,
    recentJobs: [pricingJob()],
    ...overrides,
  }
}

/** A console with every section loaded. */
export function adminConsole(overrides: Partial<AdminConsole> = {}): AdminConsole {
  return {
    refreshHealth: { value: refreshHealth(), degraded: false },
    cardData: { value: cardData(), degraded: false },
    pricing: { value: pricingSection(), degraded: false },
    ...overrides,
  }
}
