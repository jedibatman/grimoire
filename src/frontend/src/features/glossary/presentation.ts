import type {
  GlossaryCatalogState,
  GlossaryCoverage,
  GlossaryEngineStatus,
  GlossaryKind,
  GlossaryMatch,
  GlossaryParserRecognition,
  GlossaryRulesMeta,
  GlossaryRulesState,
} from '@/api'

export const kindLabels: Readonly<Record<GlossaryKind, string>> = {
  keyword_ability: 'Keyword ability',
  keyword_action: 'Keyword action',
}

/** The kind choices, in the order the list offers them; `''` is all. */
export const kindChoices: readonly { value: GlossaryKind | ''; label: string }[] = [
  { value: '', label: 'All' },
  { value: 'keyword_ability', label: 'Keyword abilities' },
  { value: 'keyword_action', label: 'Keyword actions' },
]

export const engineStatusLabels: Readonly<Record<GlossaryEngineStatus, string>> = {
  implemented: 'Implemented',
  partial: 'Partly implemented',
  no_capability_needed: 'No engine support needed',
  not_implemented: 'Not implemented',
}

/** The engine status options, in the order the list offers them. */
export const engineStatusOrder: readonly GlossaryEngineStatus[] = ['implemented', 'partial', 'no_capability_needed', 'not_implemented']

/** One sentence per engine status, saying what it means. */
export const engineStatusExplanations: Readonly<Record<GlossaryEngineStatus, string>> = {
  implemented: 'The rules engine has every capability this mechanic needs.',
  partial: 'The rules engine has some of the capabilities this mechanic needs, but not all of them.',
  no_capability_needed:
    'The card parser handles this mechanic without any engine capability; this does not mark any card as supported.',
  not_implemented: 'The rules engine does not yet have what this mechanic needs.',
}

export const parserRecognitionLabels: Readonly<Record<GlossaryParserRecognition, string>> = {
  lowerable: 'The card parser can turn this keyword into rules engine instructions.',
  recognized: 'The card parser recognizes this keyword but cannot yet turn it into rules engine instructions.',
  catalog_only: 'The card parser does not recognize this keyword; it appears only in catalog data.',
}

export const matchLabels: Readonly<Record<GlossaryMatch, string>> = {
  name: 'Matched the name',
  keyword: 'Matched a catalog keyword',
  rule_number: 'Matched a rule number',
  rule_text: 'Matched the rule text',
}

const numbers = new Intl.NumberFormat('en-US')

/** "covered of total cards", or "Coverage unknown" when the counts could not be read. */
export function coverageText(coverage: GlossaryCoverage | null, available: boolean): string {
  if (!available || coverage === null) {
    return 'Coverage unknown'
  }
  return `${numbers.format(coverage.covered)} of ${numbers.format(coverage.total)} cards`
}

export function formatCount(value: number): string {
  return numbers.format(value)
}

/** The edition a glossary read comes from, such as "Rules edition e2e-1, effective 2026-01-01". */
export function editionText(rules: GlossaryRulesMeta): string | null {
  if (rules.rules_version === null) {
    return null
  }
  return rules.effective_date === null
    ? `Rules edition ${rules.rules_version}`
    : `Rules edition ${rules.rules_version}, effective ${rules.effective_date}`
}

const examplePrefix = /^Example:\s?/u

/** A stored example without its leading `Example:` and the space after it; the view labels it once. */
export function exampleText(stored: string): string {
  return stored.replace(examplePrefix, '')
}

interface StateCopy {
  heading: string
  body: string
}

const ingestCommand = 'pnpm rules:ingest --file <name>'

/** What each rules state other than `available` tells the reader, and how the owner fixes it. */
export const rulesStateCopy: Readonly<Record<Exclude<GlossaryRulesState, 'available'>, StateCopy>> = {
  no_ruleset: {
    heading: 'No Rules Loaded',
    body:
      'No rules edition has been loaded yet, so the glossary has nothing to show. The owner loads ' +
      `the rules text with ${ingestCommand} from a hand-downloaded rules file.`,
  },
  no_text: {
    heading: 'Rules Text Not Loaded',
    body:
      'The latest rules edition was loaded without its text, so the glossary has nothing to show. ' +
      `The owner loads the rules text with ${ingestCommand} from a hand-downloaded rules file.`,
  },
  unavailable: {
    heading: 'Rules Not Set Up',
    body: 'The rules tables in the database are missing or out of date. Run migrate, then check again.',
  },
}

/** What an example-card catalog state other than `available` tells the reader. */
export const catalogStateCopy: Readonly<Record<Exclude<GlossaryCatalogState, 'available'>, string>> = {
  absent: 'The catalog is not set up in this database, so no example cards can be shown. Run migrate, then check again.',
  incompatible:
    'The catalog in this database cannot be read by this build, so no example cards can be shown. Run migrate, then check again.',
  not_ready:
    'The catalog has not been imported yet, so no example cards can be shown. Run pnpm catalog:bootstrap, then check again.',
}
