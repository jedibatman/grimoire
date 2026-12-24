import type { CatalogPrint, CollectionCardSummary, CollectionCardWrite, CollectionFinish, CollectionPrint } from '@/api'
import type { CollectionGame as ManualGame } from '@/shared/collectionUrlContext'

import { concreteFinishes } from './presentation'

/** What the form shows about a catalog print and which finishes it offers. */
export interface PrintSummary {
  id: string
  name: string
  setName: string
  setCode: string
  collectorNumber: string
  /** Advertised finishes in nonfoil, foil, etched order; empty when the print advertises none. */
  availableFinishes: readonly CollectionFinish[]
  /** The Oracle card, for the catalog detail link. */
  oracleCardId: string
  iconSvgUri: string | null
  /** The print's rarity; null when the read does not give it. */
  rarity: string | null
}

/**
 * Which form is showing:
 * - `catalog-create`: the add-print dialog, locked to a print;
 * - `manual-create`: `/cards/new`, for non-MTG and fallback entries;
 * - `edit`: `/cards/:id/edit`, locked to a print when one is resolved, manual otherwise.
 */
export type FormMode = 'catalog-create' | 'manual-create' | 'edit'

/** The form's own values, as the inputs hold them. */
export interface CardFormValues {
  game: string
  name: string
  setCode: string
  collectorNumber: string
  quantity: string
  finish: string
  condition: string
  notes: string
}

function knownFinishes(values: readonly string[]): CollectionFinish[] {
  return concreteFinishes.filter((finish) => values.includes(finish))
}

/** A catalog print read, as the form needs it. */
export function summaryFromCatalogPrint(print: CatalogPrint): PrintSummary {
  return {
    id: print.id,
    name: print.name,
    setName: print.set_name,
    setCode: print.set_code.toUpperCase(),
    collectorNumber: print.collector_number,
    availableFinishes: knownFinishes(print.available_finishes),
    oracleCardId: print.oracle_card_id,
    iconSvgUri: print.icon_svg_uri,
    rarity: print.rarity,
  }
}

/** A collection item's print, with the identity the group stores (the server forces them equal). */
export function summaryFromItem(card: CollectionCardSummary, print: CollectionPrint): PrintSummary | null {
  if (card.catalog_print_id === null) {
    return null
  }
  return {
    id: card.catalog_print_id,
    name: card.name,
    setName: print.set_name,
    setCode: card.set_code ?? '',
    collectorNumber: card.collector_number ?? '',
    availableFinishes: knownFinishes(print.available_finishes),
    oracleCardId: print.oracle_card_id,
    iconSvgUri: null,
    rarity: null,
  }
}

/** The finishes a print offers; a print that advertises none accepts all three. */
export function finishChoices(print: PrintSummary | null): readonly CollectionFinish[] {
  return print === null || print.availableFinishes.length === 0 ? concreteFinishes : print.availableFinishes
}

export function defaultFinish(print: PrintSummary | null): CollectionFinish {
  return finishChoices(print)[0] ?? 'nonfoil'
}

const blankValues: CardFormValues = {
  game: 'mtg',
  name: '',
  setCode: '',
  collectorNumber: '',
  quantity: '1',
  finish: 'unknown',
  condition: 'near_mint',
  notes: '',
}

/** The add-print dialog's starting values: one copy, the print's default finish, near mint. */
export function catalogCreateValues(print: PrintSummary): CardFormValues {
  return { ...blankValues, game: 'mtg', finish: defaultFinish(print) }
}

/** The manual form's starting values; the finish starts on "Select a finish". */
export function manualCreateValues(game: ManualGame | null): CardFormValues {
  return { ...blankValues, game: game ?? 'other' }
}

/**
 * The edit form's starting values. When the print changes while editing (OD-1), quantity,
 * condition, and notes are kept, and the finish is kept only when the new print offers it.
 */
export function editValues(card: CollectionCardSummary, print: PrintSummary | null, printChanged: boolean): CardFormValues {
  const finish =
    printChanged && !(finishChoices(print) as readonly string[]).includes(card.finish) ? defaultFinish(print) : card.finish
  return {
    game: card.game,
    name: card.name,
    setCode: card.set_code ?? '',
    collectorNumber: card.collector_number ?? '',
    quantity: String(card.copy_count),
    finish,
    condition: card.condition,
    notes: card.notes ?? '',
  }
}

/**
 * What the owner changed since `initial`, carried onto a fresh `start` for the same entry with
 * another print. A changed finish is kept only when the new print offers it.
 */
export function keepChanges(
  values: CardFormValues,
  initial: CardFormValues,
  start: CardFormValues,
  print: PrintSummary | null,
): CardFormValues {
  const kept = { ...start }
  for (const key of ['quantity', 'condition', 'notes'] as const) {
    if (values[key] !== initial[key]) {
      kept[key] = values[key]
    }
  }
  if (values.finish !== initial.finish && (finishChoices(print) as readonly string[]).includes(values.finish)) {
    kept.finish = values.finish
  }
  return kept
}

function text(value: string): string | null {
  return value.trim() === '' ? null : value
}

/** A whole number as the number input holds it; anything else goes as typed for the server to refuse. */
function quantity(value: string): number | null {
  const trimmed = value.trim()
  if (trimmed === '') {
    return null
  }
  return /^[+-]?\d+$/u.test(trimmed) ? Number(trimmed) : (trimmed as unknown as number)
}

/** The `card` member to send. A print-backed form sends only the fields it shows. */
export function toWrite(values: CardFormValues, print: PrintSummary | null): CollectionCardWrite {
  const owned = {
    quantity: quantity(values.quantity),
    finish: (text(values.finish) as CollectionFinish | null) ?? null,
    condition: (text(values.condition) as CollectionCardWrite['condition']) ?? null,
    notes: text(values.notes),
  }
  if (print !== null) {
    return { catalog_print_id: print.id, ...owned }
  }
  return {
    game: (text(values.game) as CollectionCardWrite['game']) ?? null,
    name: text(values.name),
    set_code: text(values.setCode),
    collector_number: text(values.collectorNumber),
    ...owned,
  }
}

/** How many of an entry's copies a save with this quantity removes. A quantity the server refuses removes none. */
export function copiesRemoved(quantity: CollectionCardWrite['quantity'], copyCount: number): number {
  return typeof quantity === 'number' && Number.isInteger(quantity) && quantity >= 1 && quantity < copyCount
    ? copyCount - quantity
    : 0
}

/** True when the request gives the entry any detail, other than its quantity, that it does not have now. */
export function detailsChanged(body: CollectionCardWrite, card: CollectionCardSummary): boolean {
  return (Object.keys(body) as (keyof CollectionCardWrite)[]).some((key) => key !== 'quantity' && body[key] !== card[key])
}

export function sameValues(left: CardFormValues, right: CardFormValues): boolean {
  return (Object.keys(left) as (keyof CardFormValues)[]).every((key) => left[key] === right[key])
}

/** Field keys in the order the summary lists them, with their labels. */
export const fieldLabels: readonly (readonly [string, string])[] = [
  ['catalog_print_id', 'Catalog print'],
  ['game', 'Game'],
  ['name', 'Card name'],
  ['set_code', 'Set code'],
  ['collector_number', 'Collector number'],
  ['quantity', 'Quantity'],
  ['finish', 'Finish'],
  ['condition', 'Condition'],
  ['notes', 'Notes'],
  ['card', 'Card'],
]

export interface SummaryError {
  field: string
  label: string
  message: string
}

/** Every error, known fields first in form order, then any other key as the server sent it. */
export function summaryErrors(errors: Readonly<Record<string, readonly string[]>>): SummaryError[] {
  const known = new Map(fieldLabels)
  const order = [...fieldLabels.map(([field]) => field), ...Object.keys(errors).filter((field) => !known.has(field))]
  return order.flatMap((field) =>
    (errors[field] ?? []).map((message) => ({ field, label: known.get(field) ?? field, message })),
  )
}
