/**
 * Rules support wire records for Vitest suites. Each builder returns a complete record in the
 * generated contract's shape, so a test overrides only the fields it is about. No app code
 * imports this module.
 */
import type {
  CatalogCardRulesSupport,
  CatalogRulesSupportBlocker,
  CatalogRulesSupportCardListResponse,
  CatalogRulesSupportFaceReason,
  CatalogRulesSupportFormat,
  CatalogRulesSupportFormatCounts,
  CatalogRulesSupportFormats,
  CatalogRulesSupportFormatSummary,
  CatalogRulesSupportListedCard,
  CatalogRulesSupportProvenance,
  CatalogRulesSupportRankedBlocker,
} from '@/api'

export function provenance(overrides: Partial<CatalogRulesSupportProvenance> = {}): CatalogRulesSupportProvenance {
  return {
    parser_version: 'oracle-parser-2',
    grammar_digest: 'b2955feb15f4cedfb435475e668d36b108f6084145c97a6e5e519171cadc2df4',
    catalog_data_as_of: '2026-11-20T23:30:00Z',
    catalog_data_as_of_display: 'Nov 20, 2026',
    ...overrides,
  }
}

/** A covered, current card with one face and no reasons. */
export function cardSupport(overrides: Partial<CatalogCardRulesSupport> = {}): CatalogCardRulesSupport {
  return {
    oracle_card_id: '6f1c1e4e-31a2-4d6c-9a49-6a2b1f0b7c11',
    name: 'Lightning Bolt',
    tier: 'covered',
    assessment: 'current',
    not_assessed_reason: null,
    outcome: 'complete',
    catalog_blocker: null,
    tier_reasons: [],
    blockers: [],
    faces: [{ index: 0, name: 'Lightning Bolt', reasons: [] }],
    provenance: provenance(),
    ...overrides,
  }
}

export function faceReason(overrides: Partial<CatalogRulesSupportFaceReason> = {}): CatalogRulesSupportFaceReason {
  return {
    code: 'unmapped_span',
    label: 'Text the parser does not understand yet',
    capability: null,
    capability_label: null,
    detail: null,
    start: null,
    end: null,
    excerpt: null,
    ...overrides,
  }
}

export function blocker(key: string, label: string, rules: string[] = []): CatalogRulesSupportBlocker {
  const colon = key.indexOf(':')
  return {
    key,
    kind: key.slice(0, colon) as CatalogRulesSupportBlocker['kind'],
    code: key.slice(colon + 1),
    label,
    rules,
  }
}

export function ranked(key: string, label: string, cards: number, rules: string[] = []): CatalogRulesSupportRankedBlocker {
  return { ...blocker(key, label, rules), cards }
}

/** A current, not-supported card whose face names `cap.trample` and has an unmapped span. */
export function notSupportedSupport(): CatalogCardRulesSupport {
  return cardSupport({
    name: 'Colossal Dreadmaw',
    tier: 'not_supported',
    outcome: 'partial',
    tier_reasons: [{ code: 'not_complete', label: "The parser does not fully understand this card's text", detail: null }],
    blockers: [
      blocker('capability:cap.trample', 'Trample', ['702.19']),
      blocker('reason:unmapped_span', 'Text the parser does not understand yet'),
    ],
    faces: [
      {
        index: 0,
        name: 'Colossal Dreadmaw',
        reasons: [
          faceReason({
            code: 'not_lowerable',
            label: 'Recognized, but the engine cannot run it yet',
            capability: 'cap.trample',
            capability_label: 'Trample',
            start: 0,
            end: 7,
            excerpt: 'Trample',
          }),
          faceReason({ start: 8, end: 40, excerpt: 'When this enters, draw a card.' }),
        ],
      },
    ],
  })
}

export function formatCounts(overrides: Partial<CatalogRulesSupportFormatCounts> = {}): CatalogRulesSupportFormatCounts {
  return {
    key: 'commander',
    label: 'Commander',
    legal_cards: 97,
    covered_cards: 14,
    verified_cards: 11,
    not_supported_cards: 42,
    stale_cards: 0,
    not_assessed_cards: 41,
    ...overrides,
  }
}

const capabilityBlockers = [
  ranked('capability:cap.lifelink', 'Lifelink', 2, ['702.15']),
  ranked('capability:cap.deathtouch', 'Deathtouch', 1, ['702.2']),
]
const otherBlockers = [
  ranked('reason:unmapped_span', 'Text the parser does not understand yet', 31),
  ranked('production:effect.some-very-long-production-identifier-that-wraps', 'Pattern without engine tests: effect.some-very-long-production-identifier-that-wraps', 3),
]

export function formatSummary(overrides: Partial<CatalogRulesSupportFormatSummary> = {}): CatalogRulesSupportFormatSummary {
  return {
    ...formatCounts(),
    top_capability_blockers: capabilityBlockers,
    top_other_blockers: otherBlockers,
    ...overrides,
  }
}

export function formats(summaries: CatalogRulesSupportFormatSummary[] = [formatSummary()]): CatalogRulesSupportFormats {
  return { provenance: provenance(), formats: summaries }
}

export function format(overrides: Partial<CatalogRulesSupportFormat> = {}): CatalogRulesSupportFormat {
  return {
    provenance: provenance(),
    format: formatCounts(),
    capability_blockers: capabilityBlockers,
    other_blockers: otherBlockers,
    ...overrides,
  }
}

export function listedCard(overrides: Partial<CatalogRulesSupportListedCard> = {}): CatalogRulesSupportListedCard {
  return {
    oracle_card_id: '7e6b9b59-cd68-4e3c-827b-38833c92d6eb',
    name: "Atraxa, Praetors' Voice",
    tier: 'not_supported',
    assessment: 'current',
    blockers: [blocker('capability:cap.deathtouch', 'Deathtouch', ['702.2']), blocker('capability:cap.lifelink', 'Lifelink', ['702.15'])],
    ...overrides,
  }
}

export function cardList(
  cards: CatalogRulesSupportListedCard[] = [listedCard()],
  meta: Partial<CatalogRulesSupportCardListResponse['meta']> = {},
): CatalogRulesSupportCardListResponse {
  return {
    data: cards,
    meta: {
      page: 1,
      page_size: 20,
      total_entries: cards.length,
      total_pages: cards.length === 0 ? 0 : 1,
      has_more: false,
      next_page: null,
      provenance: provenance(),
      ...meta,
    },
  }
}
