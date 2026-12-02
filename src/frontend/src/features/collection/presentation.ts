import type {
  CollectionCardSummary,
  CollectionCondition,
  CollectionFinish,
  CollectionGame,
  CollectionImportApplyResult,
  CollectionImportIssue,
  CollectionPricing,
  CollectionStats,
} from '@/api'
import type { CollectionGame as ManualGame } from '@/shared/collectionUrlContext'

/** The games the manual form offers, in display order; MTG comes only from the catalog. */
export const manualGames: readonly { value: ManualGame; label: string }[] = [
  { value: 'pokemon', label: 'Pokemon' },
  { value: 'lorcana', label: 'Disney Lorcana' },
  { value: 'yugioh', label: 'Yu-Gi-Oh!' },
  { value: 'other', label: 'Other' },
]

export const conditions: readonly { value: CollectionCondition; label: string }[] = [
  { value: 'mint', label: 'Mint' },
  { value: 'near_mint', label: 'Near Mint' },
  { value: 'light_played', label: 'Light Played' },
  { value: 'moderately_played', label: 'Moderately Played' },
  { value: 'heavily_played', label: 'Heavily Played' },
  { value: 'damaged', label: 'Damaged' },
]

/** The concrete finishes, in the order the catalog advertises them. */
export const concreteFinishes: readonly CollectionFinish[] = ['nonfoil', 'foil', 'etched']

const finishLabels: Readonly<Record<CollectionFinish, string>> = {
  unknown: 'Unknown',
  nonfoil: 'Nonfoil',
  foil: 'Foil',
  etched: 'Etched',
}

const gameLabels: Readonly<Record<CollectionGame, string>> = {
  mtg: 'MTG',
  pokemon: 'Pokemon',
  lorcana: 'Disney Lorcana',
  yugioh: 'Yu-Gi-Oh!',
  other: 'Other',
}

export function finishLabel(finish: CollectionFinish): string {
  return finishLabels[finish]
}

export function gameLabel(game: CollectionGame): string {
  return gameLabels[game]
}

export function conditionLabel(condition: CollectionCondition): string {
  return conditions.find((option) => option.value === condition)?.label ?? condition
}

export function copyCount(count: number): string {
  return `${String(count)} ${count === 1 ? 'copy' : 'copies'}`
}

/** Set code and collector number joined by a bullet; a dash when both are blank. */
export function printingLabel(card: Pick<CollectionCardSummary, 'set_code' | 'collector_number'>): string {
  const parts = [card.set_code, card.collector_number].filter((part): part is string => part !== null && part !== '')
  return parts.length === 0 ? '—' : parts.join(' • ')
}

export function sourceLabel(card: Pick<CollectionCardSummary, 'catalog_print_id'>, long = false): string {
  if (card.catalog_print_id === null) {
    return 'Manual'
  }
  return long ? 'Catalog-backed' : 'Catalog'
}

/** The estimated value, or why there is none. */
export function valueLabel(card: Pick<CollectionCardSummary, 'valuation_status' | 'estimated_value_usd_display'>): string {
  switch (card.valuation_status) {
    case 'missing_finish':
      return 'Need finish'
    case 'missing_price':
      return 'Unavailable'
    default:
      return card.estimated_value_usd_display ?? '—'
  }
}

/** The caption under the collection value, in four variants. */
export function valueCaption(stats: CollectionStats, pricing: CollectionPricing): string {
  if (stats.priced_groups === 0) {
    return 'No priced groups yet. Add catalog-backed cards with finish and price data to build a collection value.'
  }
  if (pricing.status === 'fresh' && pricing.refreshed_at_display !== null) {
    return `Based on MTG prices refreshed ${pricing.refreshed_at_display}.`
  }
  if (pricing.status === 'stale' && pricing.refreshed_at_display !== null) {
    return `Based on MTG prices last refreshed ${pricing.refreshed_at_display} and may be stale.`
  }
  return 'No successful pricing refresh has completed yet.'
}

/** "Delete all 3 copies of Wastes?" */
export function deleteQuestion(card: Pick<CollectionCardSummary, 'name' | 'copy_count'>): string {
  return card.copy_count === 1
    ? `Delete 1 copy of ${card.name}?`
    : `Delete all ${String(card.copy_count)} copies of ${card.name}?`
}

/** "Deleted 3 copies of Wastes." */
export function deletedMessage(card: Pick<CollectionCardSummary, 'name' | 'copy_count'>): string {
  return `Deleted ${copyCount(card.copy_count)} of ${card.name}.`
}

export const conflictMessage = 'Someone else changed this collection at the same moment. Try again.'

export type EntryContext = 'single_card' | 'pack' | 'manual'

export const entryContextTitles: Readonly<Record<EntryContext, string>> = {
  single_card: 'Single-card add',
  pack: 'Pack add',
  manual: 'Manual add',
}

export const entryContextCopy: Readonly<Record<EntryContext, string>> = {
  pack: 'This stays in the same print-selection flow: pick the opened set, confirm the print, then save the collection details here.',
  single_card:
    'This is the direct one-card flow: search the catalog, confirm the print, then save the owned-copy details here.',
  manual: 'Use the manual form for fallback records and non-MTG entries that do not come from the catalog flow.',
}

/** The form's subtitle, chosen by entry context, print, and mode. */
export function formSubtitle(options: { context: EntryContext | null; hasPrint: boolean; editing: boolean }): string {
  if (options.context === 'pack') {
    return 'Pack add keeps the exact print locked while you capture quantity, finish, condition, and notes.'
  }
  if (options.context === 'single_card') {
    return 'Single-card add keeps the exact print locked while you finish the collection details.'
  }
  if (options.hasPrint) {
    return 'The print identity is derived from the local MTG catalog. Only collection-specific fields stay editable.'
  }
  if (options.editing) {
    return 'Manual entries remain available for unsupported games and fallback records.'
  }
  return 'Use the MTG catalog for Magic cards, or capture a manual fallback entry for other games.'
}

/** Import preview rows shown per page. */
export const importPageSize = 100

const importIssueLabels: Readonly<Record<string, string>> = {
  file_too_large: 'File too large',
  invalid_encoding: 'Not UTF-8 text',
  malformed_csv: 'Not valid CSV',
  unsupported_csv_header: 'Not a ManaBox export',
  too_many_rows: 'Too many rows',
  empty_import: 'No card rows',
  catalog_not_synced: 'Catalog not synchronized',
  import_too_large: 'Too many copies',
  no_importable_rows: 'Nothing to import',
  malformed_row: 'Malformed row',
  invalid_quantity: 'Invalid quantity',
  invalid_finish: 'Invalid foil value',
  invalid_condition: 'Invalid condition',
  print_not_found: 'Print not found',
  ambiguous_print: 'Ambiguous print',
  print_name_mismatch: 'Name mismatch',
  finish_unavailable: 'Finish unavailable',
  scryfall_id_not_in_catalog: 'Matched by set and number',
  language_not_recorded: 'Language not recorded',
  attribute_not_recorded: 'Attributes not recorded',
}

const importDetailLabels: Readonly<Record<string, string>> = {
  missing: 'Missing columns',
  duplicated: 'Repeated columns',
  language: 'Language',
  attributes: 'Attributes',
}

/** A short title for an import issue code; an unknown code reads as itself. */
export function importIssueLabel(issue: Pick<CollectionImportIssue, 'code'>): string {
  return importIssueLabels[issue.code] ?? issue.code
}

/** "Line 4" for a row issue, "File" for a file-level one. */
export function importIssueWhere(issue: Pick<CollectionImportIssue, 'lineNumber'>): string {
  return issue.lineNumber === null ? 'File' : `Line ${String(issue.lineNumber)}`
}

/** The issue's non-empty details, such as the missing columns of a refused header. */
export function importIssueDetails(issue: Pick<CollectionImportIssue, 'details'>): string[] {
  return Object.entries(issue.details)
    .filter(([, value]) => value !== '')
    .map(([key, value]) => `${importDetailLabels[key] ?? key}: ${value}`)
}

/** A finish token the preview names, labelled when it is one the collection knows. */
export function importFinishLabel(finish: string | null): string {
  return finish !== null && Object.hasOwn(finishLabels, finish) ? finishLabel(finish as CollectionFinish) : (finish ?? '—')
}

/** A condition token the preview names, labelled when it is one the collection knows. */
export function importConditionLabel(condition: string | null): string {
  return condition === null ? '—' : conditionLabel(condition as CollectionCondition)
}

function rows(count: number): string {
  return `${String(count)} ${count === 1 ? 'row' : 'rows'}`
}

/** "Save will skip 3 rows." */
export function importSkipNotice(skipped: number): string {
  return `Save will skip ${rows(skipped)}.`
}

/** "Imported 5 copies into 2 groups and skipped 1 row." */
export function importedMessage(result: CollectionImportApplyResult): string {
  const groups = `${String(result.groupsTouched)} ${result.groupsTouched === 1 ? 'group' : 'groups'}`
  const skipped = result.rowsSkipped > 0 ? ` and skipped ${rows(result.rowsSkipped)}` : ''
  return `Imported ${copyCount(result.copiesAdded)} into ${groups}${skipped}.`
}

/** "Showing rows 101 to 200 of 250." */
export function importPageText(page: number, total: number): string {
  const first = page * importPageSize + 1
  const last = Math.min(total, (page + 1) * importPageSize)
  return `Showing rows ${String(first)} to ${String(last)} of ${String(total)}.`
}

export const staleImportMessage =
  'The catalog changed since this preview, so nothing was saved. Choose the file again to preview it with the current catalog.'
