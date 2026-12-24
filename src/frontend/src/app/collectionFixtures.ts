/**
 * Collection wire records for Vitest suites. Each builder returns a complete record in the
 * generated contract's shape, so a test overrides only the fields it is about. No app code
 * imports this module.
 */
import { http, HttpResponse } from 'msw'

import type {
  CollectionCardSummary,
  CollectionCreateResult,
  CollectionItemResponse,
  CollectionListMeta,
  CollectionListResponse,
  CollectionOwnedCounts,
  CollectionOwnedPrintCount,
  CollectionPrint,
} from '@/api'

export const boltGroupId = '71000000-0000-4000-8000-000000000001'
export const pikachuGroupId = '71000000-0000-4000-8000-000000000004'
export const wastesGroupId = '71000000-0000-4000-8000-000000000005'
export const counterspellGroupId = '71000000-0000-4000-8000-000000000003'
export const boltPrintId = '0c5a3f9e-8a4d-4b1c-9f63-2f0a3d7e5b21'
export const boltOracleId = '6f1c1e4e-31a2-4d6c-9a49-6a2b1f0b7c11'

/** A catalog-backed Lightning Bolt group: one foil near-mint copy, priced. */
export function collectionCard(overrides: Partial<CollectionCardSummary> = {}): CollectionCardSummary {
  return {
    id: boltGroupId,
    catalog_print_id: boltPrintId,
    game: 'mtg',
    name: 'Lightning Bolt',
    set_code: 'LEA',
    collector_number: '161',
    copy_count: 1,
    quantity: 1,
    finish: 'foil',
    condition: 'near_mint',
    notes: null,
    unit_price_usd: '2.50',
    unit_price_usd_display: '$2.50',
    estimated_value_usd: '2.50',
    estimated_value_usd_display: '$2.50',
    valuation_status: 'priced',
    ...overrides,
  }
}

/** A manual Pikachu group: no print, no price. */
export function manualCard(overrides: Partial<CollectionCardSummary> = {}): CollectionCardSummary {
  return collectionCard({
    id: pikachuGroupId,
    catalog_print_id: null,
    game: 'pokemon',
    name: 'Pikachu',
    set_code: 'SVP',
    collector_number: '27',
    finish: 'nonfoil',
    unit_price_usd: null,
    unit_price_usd_display: null,
    estimated_value_usd: null,
    estimated_value_usd_display: null,
    valuation_status: null,
    ...overrides,
  })
}

/** A three-copy Wastes group with notes. */
export function wastesCard(overrides: Partial<CollectionCardSummary> = {}): CollectionCardSummary {
  return collectionCard({
    id: wastesGroupId,
    catalog_print_id: '0c5a3f9e-8a4d-4b1c-9f63-2f0a3d7e5b99',
    name: 'Wastes',
    set_code: 'FIN',
    collector_number: '309',
    copy_count: 3,
    quantity: 3,
    finish: 'nonfoil',
    notes: 'Trade binder',
    unit_price_usd: null,
    unit_price_usd_display: null,
    estimated_value_usd: null,
    estimated_value_usd_display: null,
    valuation_status: 'missing_price',
    ...overrides,
  })
}

export function listMeta(overrides: Partial<CollectionListMeta> = {}): CollectionListMeta {
  return {
    sort: 'name_identity',
    stats: {
      total_value_usd: '2.50',
      total_value_usd_display: '$2.50',
      total_copies: 5,
      unique_cards: 3,
      different_cards: 2,
      priced_groups: 1,
      missing_finish_groups: 0,
      missing_price_groups: 1,
    },
    pricing: { status: 'fresh', refreshed_at: '2026-11-20T12:00:00Z', refreshed_at_display: 'Nov 20, 2026' },
    ...overrides,
  }
}

export function listResponse(
  data: CollectionCardSummary[],
  meta: Partial<CollectionListMeta> = {},
): CollectionListResponse {
  return { data, meta: listMeta(meta) }
}

export function collectionPrint(overrides: Partial<CollectionPrint> = {}): CollectionPrint {
  return {
    oracle_card_id: boltOracleId,
    set_name: 'Limited Edition Alpha',
    available_finishes: ['nonfoil', 'foil'],
    default_finish: 'nonfoil',
    ...overrides,
  }
}

export function itemResponse(
  card: CollectionCardSummary,
  print: CollectionPrint | null = card.catalog_print_id === null ? null : collectionPrint(),
): CollectionItemResponse {
  return { data: card, print }
}

/**
 * The browser create's answer for `card`: its own id as the one added copy unless others are
 * given, and the print's copy count when the group has a print.
 */
export function createResponse(
  card: CollectionCardSummary,
  addedCopyIds: string[] = [card.id],
  printCopyCount: number | null = card.catalog_print_id === null ? null : card.copy_count,
): CollectionCreateResult {
  return { data: card, added_copy_ids: addedCopyIds, print_copy_count: printCopyCount }
}

/**
 * Answers the owned-counts read as the server does: one entry per distinct requested Oracle card,
 * lower-case, in request order, holding the prints `held` lists for it (none by default, so every
 * card answers `copies` 0). A suite whose server refuses unhandled requests adds this when it
 * renders a signed-in catalog page, whose collection extras read the counts.
 */
export function ownedCountsHandler(held: Readonly<Record<string, readonly CollectionOwnedPrintCount[]>> = {}) {
  return http.get('/app-api/collection/owned-counts', ({ request }) => {
    const ids = (new URL(request.url).searchParams.get('oracle_card_ids') ?? '').split(',')
    const body: CollectionOwnedCounts = {
      data: [...new Set(ids.map((id) => id.trim().toLowerCase()))].map((id) => {
        const prints = [...(held[id] ?? [])]
        return { oracle_card_id: id, copies: prints.reduce((sum, print) => sum + print.copies, 0), prints }
      }),
    }
    return HttpResponse.json(body)
  })
}
