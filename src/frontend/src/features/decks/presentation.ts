import type { LocationQuery, LocationQueryRaw, Router } from 'vue-router'

import type {
  CatalogSymbolToken,
  DeckCard,
  DeckEntry,
  DeckEntryReport,
  DeckEntrySection,
  DeckImportIncompletePreview,
  DeckImportMode,
  DeckWorkspace,
} from '@/api'

/** The thirteen deck formats, in the order the server lists them; `commander` is the default. */
export const deckFormats = [
  'commander',
  'standard',
  'pioneer',
  'modern',
  'legacy',
  'vintage',
  'pauper',
  'explorer',
  'historic',
  'timeless',
  'alchemy',
  'brawl',
  'oathbreaker',
] as const

export const defaultDeckFormat = 'commander'

/** A format token's label: the token with its first letter capitalized ("Commander"). */
export function formatLabel(format: string): string {
  const words = format.replace(/_/gu, ' ')
  return words.charAt(0).toUpperCase() + words.slice(1)
}

export const entrySections: readonly { value: DeckEntrySection; label: string }[] = [
  { value: 'mainboard', label: 'Mainboard' },
  { value: 'sideboard', label: 'Sideboard' },
  { value: 'maybeboard', label: 'Maybeboard' },
]

export function sectionLabel(section: string): string {
  return section === 'commander' ? 'Commander' : (entrySections.find((entry) => entry.value === section)?.label ?? section)
}

export function plural(count: number, singular: string, pluralForm = `${singular}s`): string {
  return `${String(count)} ${count === 1 ? singular : pluralForm}`
}

const updatedFormat = new Intl.DateTimeFormat('en-US', { dateStyle: 'medium', timeZone: 'UTC' })

/** "Nov 21, 2026", in UTC so the label does not depend on the browser's zone. */
export function dateLabel(iso: string): string {
  const date = new Date(iso)
  return Number.isNaN(date.getTime()) ? '' : updatedFormat.format(date)
}

const usd = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' })

/** A decimal string as US dollars, or `null` when there is none. */
export function money(value: string | null | undefined): string | null {
  if (value === null || value === undefined || value.trim() === '') {
    return null
  }
  const amount = Number(value)
  return Number.isFinite(amount) ? usd.format(amount) : null
}

// ---- Workspace view state (the URL query) ----

export type DeckView = 'stacks' | 'grid' | 'list'
export type DeckGroup = 'role' | 'type' | 'mana_value' | 'color_identity' | 'section'

export const deckViews: readonly { value: DeckView; label: string }[] = [
  { value: 'stacks', label: 'Stacks' },
  { value: 'grid', label: 'Grid' },
  { value: 'list', label: 'List' },
]

export const deckGroups: readonly { value: DeckGroup; label: string }[] = [
  { value: 'role', label: 'Role' },
  { value: 'type', label: 'Card type' },
  { value: 'mana_value', label: 'Mana value' },
  { value: 'color_identity', label: 'Color identity' },
  { value: 'section', label: 'Section' },
]

export const defaultView: DeckView = 'stacks'
export const defaultGroup: DeckGroup = 'role'

function single(value: LocationQuery[string] | undefined): string | null {
  const first = Array.isArray(value) ? value[0] : value
  return typeof first === 'string' ? first : null
}

function oneOf<T extends string>(options: readonly { value: T }[], raw: string | null): T | null {
  return options.find((option) => option.value === raw)?.value ?? null
}

/** The view state the query asks for; a missing or invalid value falls back to its default. */
export function workspaceViewState(query: LocationQuery): { view: DeckView; group: DeckGroup } {
  return {
    view: oneOf(deckViews, single(query['view'])) ?? defaultView,
    group: oneOf(deckGroups, single(query['group'])) ?? defaultGroup,
  }
}

/**
 * The query with an invalid `view` or `group` dropped, or `null` when it is already canonical.
 * A valid value stays as written, and every other parameter is kept as it is.
 */
export function canonicalWorkspaceQuery(query: LocationQuery): LocationQueryRaw | null {
  const dropped = (['view', 'group'] as const).filter((key) => {
    if (!(key in query)) {
      return false
    }
    const raw = query[key]
    const options = key === 'view' ? deckViews : deckGroups
    return typeof raw !== 'string' || oneOf(options, raw) === null
  })
  if (dropped.length === 0) {
    return null
  }
  return Object.fromEntries(Object.entries(query).filter(([key]) => !(dropped as string[]).includes(key)))
}

/** The query for a chosen view state: a default value is left out, so the plain URL is the default. */
export function workspaceQueryFor(query: LocationQuery, view: DeckView, group: DeckGroup): LocationQueryRaw {
  const rest = Object.fromEntries(Object.entries(query).filter(([key]) => key !== 'view' && key !== 'group'))
  return {
    ...rest,
    ...(view === defaultView ? {} : { view }),
    ...(group === defaultGroup ? {} : { group }),
  }
}

// ---- Playtest link ----

export function playtestPath(deckId: string): string {
  return `/decks/${deckId}/playtest`
}

/**
 * True when `path` resolves to a registered route other than the catch-all not-found route, so a
 * link to it never leads to a not-found page. A route lookup, not an import of that feature.
 */
export function resolvesToRegisteredRoute(router: Pick<Router, 'resolve'>, path: string): boolean {
  const resolved = router.resolve(path)
  return (
    resolved.matched.length > 0 &&
    resolved.name !== 'not-found' &&
    !resolved.matched.some((record) => record.path.includes('(.*)'))
  )
}

// ---- Mana symbols ----

const spokenSymbols: Readonly<Record<string, string>> = {
  W: 'one white mana',
  U: 'one blue mana',
  B: 'one black mana',
  R: 'one red mana',
  G: 'one green mana',
  C: 'one colorless mana',
  X: 'X generic mana',
}

/** A mana cost such as `{2}{W}{U}` as symbol tokens for `ManaSymbols`; text symbols, no images. */
export function manaTokens(manaCost: string | null | undefined): CatalogSymbolToken[] {
  if (!manaCost) {
    return []
  }
  return [...manaCost.matchAll(/\{[^{}]+\}/gu)].map(([symbol]) => {
    const inner = symbol.slice(1, -1)
    const english = /^\d+$/u.test(inner) ? `${inner} generic mana` : (spokenSymbols[inner] ?? null)
    return { symbol, svg_uri: null, english, represents_mana: true, cmc: null }
  })
}

// ---- Canvas cards and groups ----

/** One entry on the canvas, with its report row when the report is available. */
export interface CanvasCard {
  entry: DeckEntry
  report: DeckEntryReport | null
  name: string
  typeLine: string
  /** Truncated mana value, or `null` when unavailable. */
  manaValue: number | null
  /** Report colors: `['C']` for colorless, `[]` when unavailable. */
  colors: readonly string[]
}

export interface CanvasGroup {
  id: string
  label: string
  cards: CanvasCard[]
  copies: number
}

const knownColors = ['W', 'U', 'B', 'R', 'G'] as const

/** The report's color rule for a card without a report row: `[]` is colorless, `null` is unavailable. */
function cardColors(card: DeckCard | null): string[] {
  const raw = card?.colorIdentity
  if (raw === null || raw === undefined) {
    return []
  }
  if (raw.length === 0) {
    return ['C']
  }
  return knownColors.filter((color) => raw.includes(color))
}

function cardManaValue(card: DeckCard | null): number | null {
  const value = card?.manaValue
  return typeof value === 'number' && Number.isFinite(value) && value >= 0 ? Math.trunc(value) : null
}

export function canvasCards(workspace: DeckWorkspace): CanvasCard[] {
  const reports = new Map((workspace.report?.entries ?? []).map((report) => [report.entryId, report]))
  return workspace.entries.map((entry) => {
    const report = reports.get(entry.id) ?? null
    return {
      entry,
      report,
      name: entry.card?.name ?? 'Unknown card',
      typeLine: entry.card?.typeLine ?? '',
      manaValue: report ? report.manaValue : cardManaValue(entry.card),
      colors: report ? report.colorIdentity : cardColors(entry.card),
    }
  })
}

interface GroupSpec {
  id: string
  label: string
  order: number
  matches: (card: CanvasCard, commanders: ReadonlySet<string>) => boolean
}

const hasType = (pattern: string) => (card: CanvasCard) => card.typeLine.toLowerCase().includes(pattern)

/**
 * Role groups from what the workspace carries: the commander designation, the type line, and the
 * mana value. Lands come after the other named roles; Other is last.
 */
const roleSpecs: readonly GroupSpec[] = [
  { id: 'commander', label: 'Commander', order: 0, matches: (card, commanders) => commanders.has(card.entry.oracleCardId) },
  { id: 'land', label: 'Land', order: 900, matches: hasType('land') },
  {
    id: 'finisher',
    label: 'Finisher',
    order: 120,
    matches: (card) => hasType('creature')(card) && (card.manaValue ?? 0) >= 6,
  },
  { id: 'creature', label: 'Creature', order: 130, matches: hasType('creature') },
  { id: 'artifact', label: 'Artifact', order: 140, matches: hasType('artifact') },
  { id: 'other', label: 'Other', order: 999, matches: () => true },
]

const typeSpecs: readonly GroupSpec[] = [
  { id: 'land', label: 'Land', order: 900, matches: hasType('land') },
  { id: 'creature', label: 'Creature', order: 10, matches: hasType('creature') },
  { id: 'planeswalker', label: 'Planeswalker', order: 20, matches: hasType('planeswalker') },
  { id: 'instant', label: 'Instant', order: 30, matches: hasType('instant') },
  { id: 'sorcery', label: 'Sorcery', order: 40, matches: hasType('sorcery') },
  { id: 'artifact', label: 'Artifact', order: 50, matches: hasType('artifact') },
  { id: 'enchantment', label: 'Enchantment', order: 60, matches: hasType('enchantment') },
  { id: 'battle', label: 'Battle', order: 70, matches: hasType('battle') },
  { id: 'other', label: 'Other', order: 999, matches: () => true },
]

const colorOrder: Readonly<Record<string, number>> = { C: 0, W: 1, U: 2, B: 3, R: 4, G: 5 }

function groupKey(group: DeckGroup, card: CanvasCard, commanders: ReadonlySet<string>): { id: string; label: string; order: number } {
  switch (group) {
    case 'section': {
      const index = entrySections.findIndex((section) => section.value === card.entry.section)
      return { id: card.entry.section, label: sectionLabel(card.entry.section), order: index * 10 }
    }
    case 'mana_value':
      if (card.manaValue === null) {
        return { id: 'unavailable', label: 'Mana value unavailable', order: 99 }
      }
      return card.manaValue >= 6
        ? { id: '6-plus', label: 'Mana value 6+', order: 6 }
        : { id: String(card.manaValue), label: `Mana value ${String(card.manaValue)}`, order: card.manaValue }
    case 'color_identity':
      if (card.colors.length === 0) {
        return { id: 'unavailable', label: 'Color unavailable', order: 99_999 }
      }
      if (card.colors.length === 1 && card.colors[0] === 'C') {
        return { id: 'colorless', label: 'Colorless', order: 0 }
      }
      return {
        id: card.colors.join('').toLowerCase(),
        label: card.colors.join('/'),
        order: card.colors.reduce((total, color) => total * 10 + (colorOrder[color] ?? 9), 0),
      }
    case 'type': {
      const spec = typeSpecs.find((candidate) => candidate.matches(card, commanders)) as GroupSpec
      return spec
    }
    case 'role': {
      const spec = roleSpecs.find((candidate) => candidate.matches(card, commanders)) as GroupSpec
      return spec
    }
  }
}

function compareCards(left: CanvasCard, right: CanvasCard): number {
  return (
    (left.manaValue ?? 99) - (right.manaValue ?? 99) ||
    left.name.toLowerCase().localeCompare(right.name.toLowerCase()) ||
    left.entry.id.localeCompare(right.entry.id)
  )
}

/** The canvas groups for a grouping, in group order, each with its cards by mana value then name. */
export function canvasGroups(cards: readonly CanvasCard[], group: DeckGroup, commanderOracleIds: Iterable<string> = []): CanvasGroup[] {
  const commanders = new Set(commanderOracleIds)
  const groups = new Map<string, CanvasGroup & { order: number }>()
  for (const card of cards) {
    const key = groupKey(group, card, commanders)
    const existing = groups.get(key.id)
    if (existing) {
      existing.cards.push(card)
      existing.copies += card.entry.quantity
    } else {
      groups.set(key.id, { id: `${group}-${key.id}`, label: key.label, order: key.order, cards: [card], copies: card.entry.quantity })
    }
  }
  return [...groups.values()]
    .sort((left, right) => left.order - right.order || left.label.toLowerCase().localeCompare(right.label.toLowerCase()))
    .map(({ id, label, cards: grouped, copies }) => ({ id, label, cards: grouped.sort(compareCards), copies }))
}

/** Total copies in the construction: every entry's quantity plus one per commander. */
export function deckCopies(workspace: DeckWorkspace): number {
  return workspace.entries.reduce((total, entry) => total + entry.quantity, 0) + workspace.commanders.length
}

// ---- Import ----

export const importModes: readonly { value: DeckImportMode; label: string; hint: string }[] = [
  { value: 'merge_add', label: 'Merge and add', hint: 'Add the list to the deck; matching cards add their quantities.' },
  {
    value: 'replace_touched_sections',
    label: 'Replace touched sections',
    hint: 'Replace only the sections the list names; other sections stay as they are.',
  },
  { value: 'replace_all', label: 'Replace all', hint: 'Replace every entry and commander with the list.' },
]

export function importModeLabel(mode: string): string {
  return importModes.find((option) => option.value === mode)?.label ?? mode
}

export const modeChangedMessage = 'Import the selected save mode again.'
export const listChangedMessage = 'The deck list changed during the preview. Preview it again.'
export const staleImportMessage = 'The deck or catalog changed since the preview. Import the deck list again.'
export const conflictMessage = 'The deck changed while saving. Try again.'
export const busyMessage = 'Another change is still saving. Try again in a moment.'
export const itemGoneMessage = 'That card is no longer in the deck. The deck was refreshed.'
export const payloadTooLargeMessage = 'This deck list is too large to send. Use a list under 128,000 bytes.'
export const acceptedImportFiles = '.txt,.dec,.deck,.list'

/** "2 entries added, 1 entry updated, 1 commander added", or that nothing changes. */
export function mutationSummaryText(summary: DeckImportIncompletePreview['mutationSummary']): string {
  const parts = [
    summary.entriesToInsert > 0 ? `${plural(summary.entriesToInsert, 'entry', 'entries')} added` : null,
    summary.entriesToUpdate > 0 ? `${plural(summary.entriesToUpdate, 'entry', 'entries')} updated` : null,
    summary.entriesToDelete > 0 ? `${plural(summary.entriesToDelete, 'entry', 'entries')} removed` : null,
    summary.commandersToInsert > 0 ? `${plural(summary.commandersToInsert, 'commander')} added` : null,
    summary.commandersToDelete > 0 ? `${plural(summary.commandersToDelete, 'commander')} removed` : null,
  ].filter((part): part is string => part !== null)
  return parts.length > 0 ? parts.join(', ') : 'No changes to the deck'
}

/** "Line 3 error" or "Warning", for an issue's label. */
export function issueLabel(issue: DeckImportIncompletePreview['issues'][number]): string {
  const severity = issue.severity === 'error' ? 'Error' : 'Warning'
  return issue.lineNumber === null ? severity : `Line ${String(issue.lineNumber)} ${severity.toLowerCase()}`
}

const rowWarnings: Readonly<Record<string, string>> = {
  set_without_collector: 'Set code ignored without a collector number.',
  companion_as_sideboard: 'Companion imported as sideboard.',
  multiple_prints_same_oracle: 'More than one print matched; the card was imported without a print.',
}

/** A preview row's warning token in words. */
export function rowWarningLabel(warning: string): string {
  return rowWarnings[warning] ?? 'Accepted with a warning.'
}

export function rowStatusLabel(status: string, oracleName: string | null): string {
  switch (status) {
    case 'resolved':
      return oracleName ? `Matched ${oracleName}` : 'Matched'
    case 'ambiguous':
      return 'More than one card matches'
    default:
      return 'No card matched'
  }
}

// ---- Identifiers ----

const uuidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/iu

/** A deck identifier in its 36-character form, lowercased, or `null` when malformed. */
export function normalizeDeckId(raw: unknown): string | null {
  return typeof raw === 'string' && uuidPattern.test(raw) ? raw.toLowerCase() : null
}
