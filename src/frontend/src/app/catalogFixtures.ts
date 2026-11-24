/**
 * Catalog wire records for Vitest suites. Each builder returns a complete record in the
 * generated contract's shape, so a test overrides only the fields it is about. No app code
 * imports this module.
 */
import type {
  CatalogCardFace,
  CatalogFilterOptions,
  CatalogGroupedPrints,
  CatalogIndividualPrint,
  CatalogOracleCardDetail,
  CatalogOracleCardSummary,
  CatalogPrint,
  CatalogSearchMeta,
  CatalogSearchResponse,
  CatalogSymbolToken,
} from '@/api'

export function symbol(code: string, english: string | null = null): CatalogSymbolToken {
  return {
    symbol: `{${code}}`,
    svg_uri: `https://svgs.scryfall.io/card-symbols/${code}.svg`,
    english,
    represents_mana: true,
    cmc: 1,
  }
}

export function face(overrides: Partial<CatalogCardFace> = {}): CatalogCardFace {
  return {
    index: 0,
    name: 'Lightning Bolt',
    mana_cost: '{R}',
    mana_symbols: [symbol('R', 'one red mana')],
    type_line: 'Instant',
    oracle_text: 'Lightning Bolt deals 3 damage to any target.',
    oracle_text_lines: [
      {
        'blank?': false,
        text: 'Lightning Bolt deals 3 damage to any target.',
        segments: [{ kind: 'text', text: 'Lightning Bolt deals 3 damage to any target.' }],
      },
    ],
    oracle_text_segments: [],
    image_uri: 'https://cards.scryfall.io/normal/front/bolt.jpg',
    modal_image_uri: 'https://cards.scryfall.io/large/front/bolt.jpg',
    thumbnail_uri: 'https://cards.scryfall.io/small/front/bolt.jpg',
    ...overrides,
  }
}

const noPrices = { usd: null, usd_foil: null, usd_etched: null, eur: null, eur_foil: null, tix: null }

export function print(overrides: Partial<CatalogPrint> = {}): CatalogPrint {
  const id = overrides.id ?? '0c5a3f9e-8a4d-4b1c-9f63-2f0a3d7e5b21'
  return {
    id,
    oracle_card_id: '6f1c1e4e-31a2-4d6c-9a49-6a2b1f0b7c11',
    name: 'Lightning Bolt',
    face_names: ['Lightning Bolt'],
    set_code: 'lea',
    set_name: 'Limited Edition Alpha',
    collector_number: '161',
    released_at: '1993-08-05',
    released_at_display: 'Aug 5, 1993',
    set_type: 'core',
    parent_set_code: null,
    standard_release_root_code: 'lea',
    type_line: 'Instant',
    mana_cost: '{R}',
    mana_symbols: [symbol('R', 'one red mana')],
    color_identity_symbols: [symbol('R', 'one red mana')],
    thumbnail_uri: 'https://cards.scryfall.io/small/front/bolt.jpg',
    layout: 'normal',
    rarity: 'common',
    prices: noPrices,
    prices_display: {},
    available_finishes: ['nonfoil'],
    image_uri: 'https://cards.scryfall.io/normal/front/bolt.jpg',
    icon_svg_uri: 'https://svgs.scryfall.io/sets/lea.svg',
    scryfall_uri: 'https://scryfall.com/card/lea/161',
    is_released: true,
    release_status: 'released',
    is_standard_family_print: true,
    is_variation: false,
    variation_of_print_id: null,
    variation_root_print_id: null,
    is_special_print: false,
    treatment_labels: [],
    printed_text: null,
    flavor_text: null,
    face_count: 1,
    card_faces: [face()],
    ...overrides,
  }
}

export function individualPrint(
  overrides: Partial<CatalogPrint> = {},
  payload: Record<string, unknown> = {},
): CatalogIndividualPrint {
  return { ...print(overrides), purchase_links: {}, payload: payload as Record<string, never> }
}

export function card(overrides: Partial<CatalogOracleCardDetail> = {}): CatalogOracleCardDetail {
  return {
    id: '6f1c1e4e-31a2-4d6c-9a49-6a2b1f0b7c11',
    name: 'Lightning Bolt',
    face_names: ['Lightning Bolt'],
    print_count: 1,
    standard_family_print_count: 1,
    featured_print_id: '0c5a3f9e-8a4d-4b1c-9f63-2f0a3d7e5b21',
    image_uri: 'https://cards.scryfall.io/normal/front/bolt.jpg',
    thumbnail_uri: 'https://cards.scryfall.io/small/front/bolt.jpg',
    scryfall_uri: 'https://scryfall.com/card/lea/161',
    mana_cost: '{R}',
    mana_symbols: [symbol('R', 'one red mana')],
    type_line: 'Instant',
    oracle_text: 'Lightning Bolt deals 3 damage to any target.',
    oracle_text_segments: [],
    oracle_text_lines: face().oracle_text_lines,
    keywords: [],
    color_identity: ['R'],
    color_identity_symbols: [symbol('R', 'one red mana')],
    released_at: '1993-08-05',
    released_at_display: 'Aug 5, 1993',
    is_released: true,
    release_status: 'released',
    legalities: [
      { key: 'standard', label: 'Standard', status: 'not_legal', display_status: 'Not legal' },
      { key: 'modern', label: 'Modern', status: 'legal', display_status: 'Legal' },
    ],
    face_count: 1,
    card_faces: [face()],
    payload: {} as Record<string, never>,
    catalog_data_as_of: null,
    catalog_data_as_of_display: null,
    ...overrides,
  }
}

export function summary(overrides: Partial<CatalogOracleCardSummary> = {}): CatalogOracleCardSummary {
  const base: Partial<CatalogOracleCardDetail> = card()
  delete base.legalities
  delete base.payload
  delete base.catalog_data_as_of
  delete base.catalog_data_as_of_display
  return {
    ...(base as Omit<CatalogOracleCardDetail, 'legalities' | 'payload' | 'catalog_data_as_of' | 'catalog_data_as_of_display'>),
    display_print_id: null,
    display_print: null,
    ...overrides,
  }
}

export function grouped(
  families: { base: CatalogPrint; variations?: CatalogPrint[] }[],
  specialPrints: CatalogPrint[] = [],
  featuredPrintId: string | null = families[0]?.base.id ?? null,
): CatalogGroupedPrints {
  return {
    oracle_card_id: families[0]?.base.oracle_card_id ?? '6f1c1e4e-31a2-4d6c-9a49-6a2b1f0b7c11',
    featured_print_id: featuredPrintId,
    print_families: families.map(({ base, variations = [] }) => ({
      root_print_id: base.id,
      base_print: base,
      variations,
    })),
    special_prints: specialPrints,
  }
}

export function searchPage(
  data: CatalogOracleCardSummary[],
  meta: Partial<CatalogSearchMeta> = {},
): CatalogSearchResponse {
  return {
    data,
    meta: {
      page: 1,
      page_size: 20,
      total_entries: data.length,
      total_pages: data.length === 0 ? 0 : 1,
      has_more: false,
      next_page: null,
      mode: 'browse',
      ...meta,
    },
  }
}

export function filterOptions(overrides: Partial<CatalogFilterOptions> = {}): CatalogFilterOptions {
  return {
    sets: [
      { code: 'lea', name: 'Limited Edition Alpha', icon_svg_uri: null, released_at: '1993-08-05' },
      { code: 'm10', name: 'Magic 2010', icon_svg_uri: null, released_at: '2009-07-17' },
    ],
    rarities: ['common', 'mythic_rare'],
    types: ['instant', 'creature'],
    ...overrides,
  }
}
