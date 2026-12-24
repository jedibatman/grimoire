import type {
  CollectionCardSummary,
  CollectionCondition,
  CollectionFinish,
  CollectionGame,
  CollectionImportIssue,
  CollectionPricing,
  CollectionStats,
} from '@/api'
import type { CollectionGame as ManualGame } from '@/shared/collectionUrlContext'
import { formatCount } from '@/shared/numbers'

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
  return `${formatCount(count)} ${count === 1 ? 'copy' : 'copies'}`
}

/** "5,552 entries". An entry is a set of matching copies, which the code calls a group. */
export function entryCount(count: number): string {
  return `${formatCount(count)} ${count === 1 ? 'entry' : 'entries'}`
}

/** Set code and collector number joined by a bullet; a dash when both are blank. */
export function printingLabel(card: Pick<CollectionCardSummary, 'set_code' | 'collector_number'>): string {
  const parts = [card.set_code, card.collector_number].filter((part): part is string => part !== null && part !== '')
  return parts.length === 0 ? '—' : parts.join(' • ')
}

/** Marks an entry added by hand; one with a catalog print carries no mark. */
export function sourceLabel(card: Pick<CollectionCardSummary, 'catalog_print_id'>): 'Manual' | null {
  return card.catalog_print_id === null ? 'Manual' : null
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
    return 'No prices yet. Add cards from the catalog, with a finish, to see what your collection is worth.'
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
    : `Delete all ${formatCount(card.copy_count)} copies of ${card.name}?`
}

/** "Deleted 3 copies of Wastes." */
export function deletedMessage(card: Pick<CollectionCardSummary, 'name' | 'copy_count'>): string {
  return `Deleted ${copyCount(card.copy_count)} of ${card.name}.`
}

/** "Remove 2 of 3 copies of Lightning Bolt?" */
export function removeQuestion(name: string, copyCount: number, removed: number): string {
  return `Remove ${formatCount(removed)} of ${formatCount(copyCount)} copies of ${name}?`
}

/** What happens to the copies an edit keeps and to the ones it removes. */
export function removeDetail(kept: number, removed: number, detailsChanged: boolean): string {
  if (!detailsChanged) {
    return `${copyCount(kept)} ${kept === 1 ? 'stays as it is' : 'stay as they are'}. This cannot be undone.`
  }
  const stays = `${copyCount(kept)} ${kept === 1 ? 'stays' : 'stay'}, with the details on this form.`
  const goes = removed === 1 ? 'is removed, not kept as it was' : 'are removed, not kept as they were'
  return `${stays} The other ${formatCount(removed)} ${goes}. This cannot be undone.`
}

/** "Remove 2 Copies" */
export function removeLabel(removed: number): string {
  return `Remove ${formatCount(removed)} ${removed === 1 ? 'Copy' : 'Copies'}`
}

/**
 * The notice after a saved edit. An answered count above the quantity sent means the entry now
 * includes matching copies the owner already had.
 */
export function savedMessage(saved: CollectionCardSummary, sentQuantity: number, removed: number): string {
  const combined = saved.copy_count - sentQuantity
  if (removed === 0 && combined <= 0) {
    return 'Card updated successfully.'
  }
  const updated = removed > 0 ? `Updated ${saved.name} and removed ${copyCount(removed)}.` : `Updated ${saved.name}.`
  if (combined <= 0) {
    return updated
  }
  const matching = `${formatCount(combined)} matching ${combined === 1 ? 'copy' : 'copies'}`
  return `${updated} Combined with ${matching} you already had, for ${copyCount(saved.copy_count)} in all.`
}

export const conflictMessage = 'Someone else changed this collection at the same moment. Try again.'

export const printChangedMessage =
  "This card's printing changed in another window, so nothing was saved. Check the form, then save again."

export type EntryContext = 'single_card' | 'pack' | 'manual'

export const entryContextTitles: Readonly<Record<EntryContext, string>> = {
  single_card: 'Single-card add',
  pack: 'Pack add',
  manual: 'Manual add',
}

export const entryContextCopy: Readonly<Record<EntryContext, string>> = {
  pack: 'Pick the set you opened, choose the print, then fill in the details here.',
  single_card: 'Find the card in the catalog, choose the print, then fill in the details here.',
  manual: 'For other games, or a card the catalog does not have.',
}

/** The form's subtitle, chosen by entry context, print, and mode. */
export function formSubtitle(options: { context: EntryContext | null; hasPrint: boolean; editing: boolean }): string {
  const otherwise = 'Use the catalog for Magic cards, and this form for other games.'
  if (options.context === 'pack' || options.context === 'single_card') {
    return options.hasPrint ? 'The print is set. Fill in quantity, finish, condition, and notes.' : otherwise
  }
  if (options.hasPrint) {
    return 'The card and printing come from the catalog. You can change everything else here.'
  }
  return options.editing ? 'You added this card by hand, so you can change all of its details.' : otherwise
}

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

/** "3 rows". */
export function rows(count: number): string {
  return `${formatCount(count)} ${count === 1 ? 'row' : 'rows'}`
}

/** "Save will skip 3 rows." */
export function importSkipNotice(skipped: number): string {
  return `Save will skip ${rows(skipped)}.`
}
