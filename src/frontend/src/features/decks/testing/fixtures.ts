/**
 * Deck wire records for the deck feature's Vitest suites. Each builder returns a complete record
 * in the generated contract's shape, so a test overrides only the fields it is about. No app code
 * imports this module.
 */
import type {
  CatalogOracleCardSummary,
  CatalogSearchResponse,
  DeckCard,
  DeckCommander,
  DeckEntry,
  DeckEntryReport,
  DeckImportPreview,
  DeckImportPreviewRow,
  DeckReport,
  DeckSummary,
  DeckWorkspace,
} from '@/api'

export const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
export const atraxaDeckId = '80000000-0000-4000-8000-000000000001'
export const burnDeckId = '80000000-0000-4000-8000-000000000002'
export const elvesDeckId = '80000000-0000-4000-8000-000000000003'

export const oracle = {
  solRing: '83000000-0000-4000-8000-000000000001',
  forest: '83000000-0000-4000-8000-000000000002',
  craterhoof: '83000000-0000-4000-8000-000000000003',
  llanowar: '83000000-0000-4000-8000-000000000004',
  bolt: '83000000-0000-4000-8000-000000000005',
  atraxa: '83000000-0000-4000-8000-000000000006',
  thrasios: '83000000-0000-4000-8000-000000000007',
} as const

export const entryIds = {
  solRing: '81000000-0000-4000-8000-000000000001',
  forest: '81000000-0000-4000-8000-000000000002',
  craterhoof: '81000000-0000-4000-8000-000000000003',
  llanowar: '81000000-0000-4000-8000-000000000004',
} as const

export function card(overrides: Partial<DeckCard> = {}): DeckCard {
  return {
    name: 'Sol Ring',
    layout: 'normal',
    manaCost: '{1}',
    typeLine: 'Artifact',
    manaValue: 1,
    colorIdentity: [],
    faces: [],
    displayPrint: {
      id: '84000000-0000-4000-8000-000000000001',
      oracleCardId: oracle.solRing,
      setCode: 'cmm',
      setName: 'Commander Masters',
      collectorNumber: '410',
      rarity: 'uncommon',
      iconSvgUri: null,
      imageUri: null,
      priceUsd: '1.50',
    },
    ...overrides,
  }
}

export function entry(overrides: Partial<DeckEntry> & Pick<DeckEntry, 'id'>): DeckEntry {
  return {
    section: 'mainboard',
    oracleCardId: oracle.solRing,
    catalogPrintId: null,
    quantity: 1,
    card: card(),
    ...overrides,
  }
}

export function entryReport(overrides: Partial<DeckEntryReport> & Pick<DeckEntryReport, 'entryId'>): DeckEntryReport {
  return {
    displayPrintId: null,
    requiredQuantity: 1,
    ownedQuantity: 1,
    missingQuantity: 0,
    unitPriceUsd: '1.50',
    ownedValueUsd: '1.50',
    missingValueUsd: '0.00',
    manaValue: 1,
    curveBucket: '1',
    colorIdentity: ['C'],
    formatLegalityStatus: 'legal',
    formatLegalityLabel: 'Legal',
    ...overrides,
  }
}

export function report(entries: DeckEntryReport[], overrides: Partial<DeckReport> = {}): DeckReport {
  const required = entries.reduce((total, row) => total + row.requiredQuantity, 0)
  return {
    entries,
    totalRequiredQuantity: required,
    totalOwnedQuantity: required,
    totalMissingQuantity: 0,
    currentValueUsd: '12.00',
    missingValueUsd: '0.00',
    ownedQuantityWithoutPrice: 0,
    missingQuantityWithoutPrice: 0,
    priceAnchorUnavailableEntryCount: 0,
    curveBuckets: ['0', '1', '2', '3', '4', '5', '6+'].map((label) => ({ label, quantity: label === '1' ? required : 0 })),
    curveUnavailableQuantity: 0,
    colorTotals: [
      { symbol: 'W', label: 'White', quantity: 0 },
      { symbol: 'U', label: 'Blue', quantity: 0 },
      { symbol: 'B', label: 'Black', quantity: 0 },
      { symbol: 'R', label: 'Red', quantity: 0 },
      { symbol: 'G', label: 'Green', quantity: 0 },
      { symbol: 'C', label: 'Colorless', quantity: required },
    ],
    colorUnavailableQuantity: 0,
    legality: {
      format: 'commander',
      label: 'Commander',
      statuses: [
        { status: 'legal', label: 'Legal', quantity: required },
        { status: 'not_legal', label: 'Not legal', quantity: 0 },
        { status: 'restricted', label: 'Restricted', quantity: 0 },
        { status: 'banned', label: 'Banned', quantity: 0 },
        { status: 'unavailable', label: 'Unavailable', quantity: 0 },
      ],
    },
    ...overrides,
  }
}

export function commander(overrides: Partial<DeckCommander> & Pick<DeckCommander, 'id'>): DeckCommander {
  return {
    position: 0,
    role: 'commander',
    designationId: '85000000-0000-4000-8000-000000000001',
    oracleCardId: oracle.atraxa,
    catalogPrintId: null,
    card: card({
      name: "Atraxa, Praetors' Voice",
      manaCost: '{G}{W}{U}{B}',
      typeLine: 'Legendary Creature — Phyrexian Angel Horror',
      manaValue: 4,
      colorIdentity: ['W', 'U', 'B', 'G'],
      displayPrint: null,
    }),
    ...overrides,
  }
}

export function workspace(overrides: Partial<DeckWorkspace> = {}, deck: Partial<DeckWorkspace['deck']> = {}): DeckWorkspace {
  return {
    deck: {
      id: atraxaDeckId,
      name: 'Atraxa Superfriends',
      format: 'commander',
      notes: null,
      insertedAt: '2026-11-20T10:00:00Z',
      updatedAt: '2026-11-21T10:00:00Z',
      ...deck,
    },
    deckFingerprint: 'deck-fp-1',
    catalogState: 'available',
    entries: [],
    commanders: [],
    report: report([]),
    ...overrides,
  }
}

/** A Commander deck with a commander and four entries across roles and sections. */
export function populatedWorkspace(): DeckWorkspace {
  const entries: DeckEntry[] = [
    entry({ id: entryIds.solRing, oracleCardId: oracle.solRing, quantity: 1 }),
    entry({
      id: entryIds.forest,
      oracleCardId: oracle.forest,
      quantity: 30,
      card: card({ name: 'Forest', manaCost: null, typeLine: 'Basic Land — Forest', manaValue: 0, colorIdentity: ['G'] }),
    }),
    entry({
      id: entryIds.craterhoof,
      oracleCardId: oracle.craterhoof,
      quantity: 1,
      card: card({
        name: 'Craterhoof Behemoth',
        manaCost: '{5}{G}{G}{G}',
        typeLine: 'Creature — Beast',
        manaValue: 8,
        colorIdentity: ['G'],
      }),
    }),
    entry({
      id: entryIds.llanowar,
      oracleCardId: oracle.llanowar,
      section: 'sideboard',
      quantity: 2,
      card: card({ name: 'Llanowar Elves', manaCost: '{G}', typeLine: 'Creature — Elf Druid', manaValue: 1, colorIdentity: ['G'] }),
    }),
  ]
  const reports = [
    entryReport({ entryId: entryIds.solRing }),
    entryReport({
      entryId: entryIds.forest,
      requiredQuantity: 30,
      ownedQuantity: 30,
      unitPriceUsd: '0.10',
      manaValue: 0,
      curveBucket: '0',
      colorIdentity: ['G'],
    }),
    entryReport({
      entryId: entryIds.craterhoof,
      ownedQuantity: 0,
      missingQuantity: 1,
      unitPriceUsd: '20.00',
      manaValue: 8,
      curveBucket: '6+',
      colorIdentity: ['G'],
      formatLegalityStatus: 'banned',
      formatLegalityLabel: 'Banned',
    }),
    entryReport({
      entryId: entryIds.llanowar,
      requiredQuantity: 2,
      ownedQuantity: 2,
      unitPriceUsd: null,
      colorIdentity: ['G'],
    }),
  ]
  return workspace({
    entries,
    commanders: [commander({ id: '82000000-0000-4000-8000-000000000001' })],
    report: report(reports),
  })
}

export function summary(deck: DeckWorkspace['deck']): DeckSummary {
  return { id: deck.id, name: deck.name, format: deck.format, insertedAt: deck.insertedAt, updatedAt: deck.updatedAt }
}

export function previewRow(overrides: Partial<DeckImportPreviewRow> = {}): DeckImportPreviewRow {
  return {
    lineNumber: 1,
    rawLine: '1 Sol Ring',
    section: 'mainboard',
    quantity: 1,
    name: 'Sol Ring',
    setCode: null,
    collectorNumber: null,
    role: null,
    status: 'resolved',
    oracleCard: { id: oracle.solRing, name: 'Sol Ring' },
    catalogPrintId: null,
    candidates: [],
    warnings: [],
    ...overrides,
  }
}

export function preview(overrides: Partial<DeckImportPreview> = {}): DeckImportPreview {
  return {
    mode: 'merge_add',
    sourceText: '1 Sol Ring',
    sourceHash: 'source-hash',
    deckFingerprint: 'deck-fp-1',
    previewFingerprint: 'preview-fp-1',
    rows: [previewRow()],
    issues: [],
    mutationSummary: {
      entriesToInsert: 1,
      entriesToUpdate: 0,
      entriesToDelete: 0,
      commandersToInsert: 0,
      commandersToDelete: 0,
      touchedSections: ['mainboard'],
    },
    complete: true,
    ...overrides,
  }
}

export function incompletePreview(overrides: Partial<DeckImportPreview> = {}): DeckImportPreview {
  return preview({
    rows: [previewRow({ rawLine: '1 Nowhere Card', name: 'Nowhere Card', status: 'unresolved', oracleCard: null })],
    issues: [
      {
        severity: 'error',
        code: 'unresolved_card',
        message: 'No catalog card matches this name.',
        lineNumber: 1,
        rawLine: '1 Nowhere Card',
        details: {},
      },
    ],
    mutationSummary: {
      entriesToInsert: 0,
      entriesToUpdate: 0,
      entriesToDelete: 0,
      commandersToInsert: 0,
      commandersToDelete: 0,
      touchedSections: [],
    },
    complete: false,
    ...overrides,
  })
}

export function catalogSummary(overrides: Partial<CatalogOracleCardSummary> = {}): CatalogOracleCardSummary {
  return {
    id: oracle.bolt,
    name: 'Lightning Bolt',
    face_names: ['Lightning Bolt'],
    print_count: 1,
    standard_family_print_count: 1,
    featured_print_id: null,
    display_print_id: null,
    display_print: null,
    image_uri: null,
    thumbnail_uri: null,
    scryfall_uri: null,
    mana_cost: '{R}',
    mana_symbols: [{ symbol: '{R}', svg_uri: null, english: 'one red mana', represents_mana: true, cmc: 1 }],
    type_line: 'Instant',
    oracle_text: 'Lightning Bolt deals 3 damage to any target.',
    oracle_text_segments: [],
    oracle_text_lines: [],
    keywords: [],
    color_identity: ['R'],
    color_identity_symbols: [],
    released_at: null,
    released_at_display: null,
    is_released: true,
    release_status: 'released',
    face_count: 1,
    card_faces: [],
    ...overrides,
  }
}

export function searchPage(cards: CatalogOracleCardSummary[]): CatalogSearchResponse {
  return {
    data: cards,
    meta: {
      page: 1,
      page_size: 24,
      total_entries: cards.length,
      total_pages: 1,
      has_more: false,
      next_page: null,
      mode: 'search',
    },
  }
}
