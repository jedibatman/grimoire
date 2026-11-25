/**
 * Dashboard bodies for the analytics tests, shaped like the server's answer. The history
 * dashboard follows the e2e analytics fixture's history user: four snapshots, one mover (the
 * foil Lightning Bolt), one loser (Wastes), and three concentration rows.
 */
import type {
  AnalyticsDashboard,
  AnalyticsDashboardConcentration,
  AnalyticsDashboardMovement,
  AnalyticsDashboardSnapshot,
} from '@/api'

export const userId = '72000000-0000-4000-8000-00000000000a'

export function snapshot(overrides: Partial<AnalyticsDashboardSnapshot> = {}): AnalyticsDashboardSnapshot {
  return {
    snapshotDate: '2026-11-25',
    snapshotDateDisplay: 'Nov 25, 2026',
    totalValueUsd: '25.42',
    totalValueUsdDisplay: '$25.42',
    totalCopies: 8,
    uniqueCards: 5,
    pricedGroups: 3,
    missingFinishGroups: 1,
    missingPriceGroups: 1,
    ...overrides,
  }
}

export function movement(overrides: Partial<AnalyticsDashboardMovement> = {}): AnalyticsDashboardMovement {
  return {
    positionKey: 'dfd91261cd015e4129ac29143ff082308353fc0256d4302045ebd2180cc21ef6',
    name: 'Lightning Bolt',
    setCode: 'TLE',
    collectorNumber: '32',
    finish: 'foil',
    condition: 'near_mint',
    currentValueUsd: '12.85',
    currentValueUsdDisplay: '$12.85',
    deltaValueUsd: '2.85',
    deltaValueUsdDisplay: '+$2.85',
    previousSnapshotDate: '2026-11-24',
    previousSnapshotDateDisplay: 'Nov 24, 2026',
    ...overrides,
  }
}

export function concentration(overrides: Partial<AnalyticsDashboardConcentration> = {}): AnalyticsDashboardConcentration {
  return {
    positionKey: 'dfd91261cd015e4129ac29143ff082308353fc0256d4302045ebd2180cc21ef6',
    name: 'Lightning Bolt',
    setCode: 'TLE',
    collectorNumber: '32',
    finish: 'foil',
    condition: 'near_mint',
    estimatedValueUsd: '12.85',
    estimatedValueUsdDisplay: '$12.85',
    shareOfTotal: '0.5055074744295830055074744296',
    shareOfTotalDisplay: '50.6%',
    ...overrides,
  }
}

export const wastesKey = 'd50ce2b7fbdd8e06714d55da83e8c8a128e7eb3f4d68cfe20a158c167af872fb'
export const nonfoilBoltKey = 'a6679b0e491a66da80320d96bb6bbde6dfd330e61b149704b00db6acb6a56790'

/** The history user's dashboard, with today's snapshot already present. */
export function historyDashboard(overrides: Partial<AnalyticsDashboard> = {}): AnalyticsDashboard {
  const history = [
    snapshot({ snapshotDate: '2026-11-16', snapshotDateDisplay: 'Nov 16, 2026', totalValueUsd: '8.00', totalValueUsdDisplay: '$8.00', totalCopies: 2, uniqueCards: 2, pricedGroups: 1, missingFinishGroups: 0 }),
    snapshot({ snapshotDate: '2026-11-23', snapshotDateDisplay: 'Nov 23, 2026', totalValueUsd: '21.50', totalValueUsdDisplay: '$21.50' }),
    snapshot({ snapshotDate: '2026-11-24', snapshotDateDisplay: 'Nov 24, 2026', totalValueUsd: '23.08', totalValueUsdDisplay: '$23.08' }),
    snapshot(),
  ]
  return {
    snapshotStatus: 'present',
    history,
    latestSnapshot: snapshot(),
    comparisonWindowReady: true,
    movers: [movement()],
    losers: [
      movement({
        positionKey: wastesKey,
        name: 'Wastes',
        setCode: 'FIN',
        collectorNumber: '309',
        finish: 'nonfoil',
        currentValueUsd: '2.19',
        currentValueUsdDisplay: '$2.19',
        deltaValueUsd: '-0.51',
        deltaValueUsdDisplay: '-$0.51',
      }),
    ],
    concentration: [
      concentration(),
      concentration({
        positionKey: nonfoilBoltKey,
        finish: 'nonfoil',
        estimatedValueUsd: '10.38',
        estimatedValueUsdDisplay: '$10.38',
        shareOfTotal: '0.4083398898505114083398898505',
        shareOfTotalDisplay: '40.8%',
      }),
      concentration({
        positionKey: wastesKey,
        name: 'Wastes',
        setCode: 'FIN',
        collectorNumber: '309',
        finish: 'nonfoil',
        estimatedValueUsd: '2.19',
        estimatedValueUsdDisplay: '$2.19',
        shareOfTotal: '0.0861526357199055861526357199',
        shareOfTotalDisplay: '8.6%',
      }),
    ],
    valuation: {
      capturedAt: '2026-11-25T09:00:00Z',
      snapshotDate: '2026-11-25',
      isCurrentDay: true,
      pricing: { status: 'fresh', refreshedAt: '2026-11-25T06:00:00Z', refreshedAtDisplay: 'Nov 25, 2026, 6:00 AM UTC' },
      pricesChangedSinceCapture: false,
    },
    ...overrides,
  }
}

/** One snapshot of two priced groups: no prior snapshot, so no movers or losers. */
export function singleDashboard(): AnalyticsDashboard {
  const only = snapshot({ totalValueUsd: '5.92', totalValueUsdDisplay: '$5.92', totalCopies: 2, uniqueCards: 2, pricedGroups: 2, missingFinishGroups: 0, missingPriceGroups: 0 })
  return historyDashboard({
    history: [only],
    latestSnapshot: only,
    comparisonWindowReady: false,
    movers: [],
    losers: [],
    concentration: [
      concentration({ positionKey: nonfoilBoltKey, finish: 'nonfoil', estimatedValueUsd: '5.19', estimatedValueUsdDisplay: '$5.19', shareOfTotal: '0.8766891891891891891891891892', shareOfTotalDisplay: '87.7%' }),
      concentration({ positionKey: wastesKey, name: 'Wastes', setCode: 'FIN', collectorNumber: '309', finish: 'nonfoil', estimatedValueUsd: '0.73', estimatedValueUsdDisplay: '$0.73', shareOfTotal: '0.1233108108108108108108108108', shareOfTotalDisplay: '12.3%' }),
    ],
  })
}

/** One snapshot with no priced group, and no pricing refresh yet. */
export function unpricedDashboard(): AnalyticsDashboard {
  const only = snapshot({ totalValueUsd: '0', totalValueUsdDisplay: '$0.00', totalCopies: 2, uniqueCards: 2, pricedGroups: 0, missingFinishGroups: 0, missingPriceGroups: 2 })
  return historyDashboard({
    snapshotStatus: 'captured',
    history: [only],
    latestSnapshot: only,
    comparisonWindowReady: false,
    movers: [],
    losers: [],
    concentration: [],
    valuation: {
      capturedAt: '2026-11-25T09:00:00Z',
      snapshotDate: '2026-11-25',
      isCurrentDay: true,
      pricing: { status: 'missing', refreshedAt: null, refreshedAtDisplay: null },
      pricesChangedSinceCapture: false,
    },
  })
}
