import { describe, expect, it } from 'vitest'

import { print as catalogPrint } from '@/app/catalogFixtures'
import { collectionPrint } from '@/app/collectionFixtures'
import type { CollectionCardSummary, CollectionCardWrite } from '@/api'

import {
  catalogCreateValues,
  copiesRemoved,
  detailsChanged,
  editValues,
  finishChoices,
  keepChanges,
  manualCreateValues,
  sameValues,
  summaryErrors,
  summaryFromCatalogPrint,
  summaryFromItem,
  toWrite,
  type PrintSummary,
} from './formState'

const foilPrint: PrintSummary = {
  id: '0c5a3f9e-8a4d-4b1c-9f63-2f0a3d7e5b21',
  name: 'Lightning Bolt',
  setName: 'Limited Edition Alpha',
  setCode: 'LEA',
  collectorNumber: '161',
  availableFinishes: ['nonfoil', 'foil'],
  oracleCardId: '6f1c1e4e-31a2-4d6c-9a49-6a2b1f0b7c11',
  iconSvgUri: null,
  rarity: null,
}
const nonfoilPrint: PrintSummary = { ...foilPrint, id: '0c5a3f9e-8a4d-4b1c-9f63-2f0a3d7e5b22', availableFinishes: ['nonfoil'] }

const group: CollectionCardSummary = {
  id: '71000000-0000-4000-8000-000000000001',
  catalog_print_id: foilPrint.id,
  game: 'mtg',
  name: 'Lightning Bolt',
  set_code: 'LEA',
  collector_number: '161',
  copy_count: 2,
  quantity: 2,
  finish: 'foil',
  condition: 'light_played',
  notes: 'Binder',
  unit_price_usd: null,
  unit_price_usd_display: null,
  estimated_value_usd: null,
  estimated_value_usd_display: null,
  valuation_status: 'missing_price',
}

describe('collection form state', () => {
  it("carries a catalog print's rarity, and none for a collection item's print", () => {
    expect(summaryFromCatalogPrint(catalogPrint({ rarity: 'mythic' })).rarity).toBe('mythic')
    expect(summaryFromCatalogPrint(catalogPrint({ rarity: null })).rarity).toBeNull()
    expect(summaryFromItem(group, collectionPrint())?.rarity).toBeNull()
  })

  it('offers all three finishes for a print that advertises none', () => {
    expect(finishChoices({ ...foilPrint, availableFinishes: [] })).toEqual(['nonfoil', 'foil', 'etched'])
    expect(finishChoices(null)).toEqual(['nonfoil', 'foil', 'etched'])
    expect(finishChoices(nonfoilPrint)).toEqual(['nonfoil'])
  })

  it('starts the add-print dialog at one near-mint copy in the default finish', () => {
    expect(catalogCreateValues(foilPrint)).toMatchObject({ quantity: '1', finish: 'nonfoil', condition: 'near_mint', notes: '' })
  })

  it('starts the manual form on the chosen game, else Other, with no finish', () => {
    expect(manualCreateValues('pokemon')).toMatchObject({ game: 'pokemon', finish: 'unknown' })
    expect(manualCreateValues(null).game).toBe('other')
  })

  it('keeps owned fields on a print change and the finish only when the new print offers it (OD-1)', () => {
    expect(editValues(group, foilPrint, false)).toMatchObject({ quantity: '2', finish: 'foil', condition: 'light_played', notes: 'Binder' })
    expect(editValues(group, nonfoilPrint, true)).toMatchObject({
      quantity: '2',
      finish: 'nonfoil',
      condition: 'light_played',
      notes: 'Binder',
    })
    expect(editValues(group, foilPrint, true).finish).toBe('foil')
  })

  it('sends only the owned fields for a print-backed form, and blanks as null', () => {
    expect(toWrite({ ...catalogCreateValues(foilPrint), quantity: ' 3 ', notes: '  ' }, foilPrint)).toEqual({
      catalog_print_id: foilPrint.id,
      quantity: 3,
      finish: 'nonfoil',
      condition: 'near_mint',
      notes: null,
    })
  })

  it('sends the identity fields for a manual form and leaves a non-integer quantity for the server', () => {
    expect(toWrite({ ...manualCreateValues('lorcana'), name: 'Elsa', quantity: '1.5' }, null)).toEqual({
      game: 'lorcana',
      name: 'Elsa',
      set_code: null,
      collector_number: null,
      quantity: '1.5',
      finish: 'unknown',
      condition: 'near_mint',
      notes: null,
    })
    expect(toWrite({ ...manualCreateValues(null), quantity: '' }, null).quantity).toBeNull()
  })

  it('carries only what the owner changed onto a fresh start, and a finish only when the print offers it', () => {
    const initial = editValues(group, foilPrint, false)
    const start = { ...initial, quantity: '5', condition: 'damaged', notes: 'Box 4' }
    expect(keepChanges(initial, initial, start, nonfoilPrint)).toEqual(start)
    expect(keepChanges({ ...initial, notes: '' }, initial, start, nonfoilPrint)).toEqual({ ...start, notes: '' })
    expect(keepChanges({ ...initial, quantity: '1', condition: 'mint', name: 'Other' }, initial, start, nonfoilPrint)).toEqual({
      ...start,
      quantity: '1',
      condition: 'mint',
    })
    expect(keepChanges({ ...initial, finish: 'nonfoil' }, initial, start, nonfoilPrint).finish).toBe('nonfoil')
    expect(keepChanges({ ...initial, finish: 'etched' }, initial, start, nonfoilPrint).finish).toBe(start.finish)
  })

  it('counts the copies a save would remove, and none for a quantity that is not a whole number below the count', () => {
    expect(copiesRemoved(1, 3)).toBe(2)
    expect(copiesRemoved(2, 3)).toBe(1)
    const typed = (quantity: string) => toWrite({ ...manualCreateValues(null), quantity }, null).quantity
    expect(copiesRemoved(typed(' 1 '), 3)).toBe(2)
    for (const quantity of ['', '0', '-1', '1.5', '1e0', '3', '4']) {
      expect(copiesRemoved(typed(quantity), 3), `quantity "${quantity}"`).toBe(0)
    }
    expect(copiesRemoved(undefined, 3)).toBe(0)
    expect(copiesRemoved(1.5, 3)).toBe(0)
    expect(copiesRemoved(1, 1)).toBe(0)
  })

  it('says whether a request changes any detail of the entry other than the quantity', () => {
    const printBacked = toWrite(editValues(group, foilPrint, false), foilPrint)
    expect(detailsChanged(printBacked, group)).toBe(false)
    expect(detailsChanged({ ...printBacked, quantity: 1 }, group)).toBe(false)
    expect(detailsChanged(toWrite(editValues(group, nonfoilPrint, false), nonfoilPrint), group)).toBe(true)

    const manualGroup: CollectionCardSummary = { ...group, catalog_print_id: null, game: 'pokemon' }
    const manual = toWrite(editValues(manualGroup, null, false), null)
    expect(detailsChanged({ ...manual, quantity: 1 }, manualGroup)).toBe(false)
    const changes: CollectionCardWrite[] = [
      { catalog_print_id: nonfoilPrint.id },
      { game: 'lorcana' },
      { name: 'Raichu' },
      { set_code: 'SVP' },
      { collector_number: null },
      { finish: 'nonfoil' },
      { condition: 'damaged' },
      { notes: null },
    ]
    for (const change of changes) {
      expect(detailsChanged({ ...manual, ...change }, manualGroup), JSON.stringify(change)).toBe(true)
    }
  })

  it('compares every value', () => {
    const values = manualCreateValues('other')
    expect(sameValues(values, { ...values })).toBe(true)
    expect(sameValues(values, { ...values, notes: 'x' })).toBe(false)
  })

  it('orders summary errors by form field, then any other key as sent', () => {
    expect(summaryErrors({ zeta: ['odd'], quantity: ['too small'], name: ['blank', 'too short'] })).toEqual([
      { field: 'name', label: 'Card name', message: 'blank' },
      { field: 'name', label: 'Card name', message: 'too short' },
      { field: 'quantity', label: 'Quantity', message: 'too small' },
      { field: 'zeta', label: 'zeta', message: 'odd' },
    ])
  })
})
