import type {
  CollectionCardSummary,
  CollectionCondition,
  CollectionFinish,
  CollectionGame,
  CollectionPricing,
  CollectionStats,
} from '@/api'
import type { CollectionGame as ManualGame } from '@/shared/collectionUrlContext'

/** The games the manual form offers, in Phoenix's order; MTG comes only from the catalog. */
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

/** Set code and collector number, as Phoenix joins them; a dash when both are blank. */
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

/** Phoenix's caption under the collection value, in its four variants. */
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

/** The form's subtitle, as Phoenix's `CatalogEntryForm.subtitle/3` chooses it. */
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
