import { describe, expect, it } from 'vitest'

import type { CollectionPricing, CollectionStats } from '@/api'

import {
  copyCount,
  deletedMessage,
  deleteQuestion,
  entryContextCopy,
  entryCount,
  formSubtitle,
  importSkipNotice,
  printingLabel,
  rows,
  sourceLabel,
  valueCaption,
  valueLabel,
} from './presentation'
import { packListQuery, reidentifiedEditQuery, reidentifyQuery, sameQuery } from './urlState'

const stats: CollectionStats = {
  total_value_usd: '2.50',
  total_value_usd_display: '$2.50',
  total_copies: 1,
  unique_cards: 1,
  different_cards: 1,
  priced_groups: 1,
  missing_finish_groups: 0,
  missing_price_groups: 0,
}
const pricing = (status: CollectionPricing['status'], display: string | null): CollectionPricing => ({
  status,
  refreshed_at: display === null ? null : '2026-11-20T12:00:00Z',
  refreshed_at_display: display,
})

describe('collection presentation', () => {
  it('captions the collection value in its four variants', () => {
    expect(valueCaption({ ...stats, priced_groups: 0 }, pricing('fresh', 'Nov 20, 2026'))).toBe(
      'No prices yet. Add cards from the catalog, with a finish, to see what your collection is worth.',
    )
    expect(valueCaption(stats, pricing('fresh', 'Nov 20, 2026'))).toBe('Based on MTG prices refreshed Nov 20, 2026.')
    expect(valueCaption(stats, pricing('stale', 'Nov 1, 2026'))).toBe(
      'Based on MTG prices last refreshed Nov 1, 2026 and may be stale.',
    )
    expect(valueCaption(stats, pricing('missing', null))).toBe('No successful pricing refresh has completed yet.')
  })

  it('names the copy count in the delete question and outcome', () => {
    expect(deleteQuestion({ name: 'Wastes', copy_count: 3 })).toBe('Delete all 3 copies of Wastes?')
    expect(deleteQuestion({ name: 'Bolt', copy_count: 1 })).toBe('Delete 1 copy of Bolt?')
    expect(deletedMessage({ name: 'Wastes', copy_count: 3 })).toBe('Deleted 3 copies of Wastes.')
  })

  it('counts copies, entries, and rows with their singular forms', () => {
    expect([copyCount(1), copyCount(2)]).toEqual(['1 copy', '2 copies'])
    expect([entryCount(1), entryCount(2)]).toEqual(['1 entry', '2 entries'])
    expect([rows(1), rows(2)]).toEqual(['1 row', '2 rows'])
  })

  it('separates thousands in every count', () => {
    expect(copyCount(11_718)).toBe('11,718 copies')
    expect(entryCount(5_552)).toBe('5,552 entries')
    expect(rows(1_000)).toBe('1,000 rows')
    expect(importSkipNotice(1_234)).toBe('Save will skip 1,234 rows.')
    expect(deleteQuestion({ name: 'Wastes', copy_count: 1_000 })).toBe('Delete all 1,000 copies of Wastes?')
    expect(deletedMessage({ name: 'Wastes', copy_count: 1_000 })).toBe('Deleted 1,000 copies of Wastes.')
  })

  it('labels printing, source, and value', () => {
    expect(printingLabel({ set_code: 'FIN', collector_number: '309' })).toBe('FIN • 309')
    expect(printingLabel({ set_code: null, collector_number: '' })).toBe('—')
    expect(sourceLabel({ catalog_print_id: null })).toBe('Manual')
    expect(sourceLabel({ catalog_print_id: 'x' })).toBeNull()
    expect(valueLabel({ valuation_status: 'missing_finish', estimated_value_usd_display: null })).toBe('Need finish')
    expect(valueLabel({ valuation_status: 'priced', estimated_value_usd_display: '$1.00' })).toBe('$1.00')
  })

  it('chooses the form subtitle from the context, then the print', () => {
    const printSet = 'The print is set. Fill in quantity, finish, condition, and notes.'
    const otherwise = 'Use the catalog for Magic cards, and this form for other games.'
    for (const context of ['pack', 'single_card'] as const) {
      expect(formSubtitle({ context, hasPrint: true, editing: false })).toBe(printSet)
      expect(formSubtitle({ context, hasPrint: false, editing: false })).toBe(otherwise)
    }
    expect(formSubtitle({ context: null, hasPrint: true, editing: true })).toBe(
      'The card and printing come from the catalog. You can change everything else here.',
    )
    expect(formSubtitle({ context: null, hasPrint: false, editing: true })).toBe(
      'You added this card by hand, so you can change all of its details.',
    )
    expect(formSubtitle({ context: 'manual', hasPrint: false, editing: false })).toBe(otherwise)
  })

  it('says what to do in each entry context', () => {
    expect(entryContextCopy).toEqual({
      pack: 'Pick the set you opened, choose the print, then fill in the details here.',
      single_card: 'Find the card in the catalog, choose the print, then fill in the details here.',
      manual: 'For other games, or a card the catalog does not have.',
    })
  })
})

describe('collection URL state', () => {
  it('compares a query with normalized values', () => {
    expect(sameQuery({ sort: 'value_desc' }, { sort: 'value_desc' })).toBe(true)
    expect(sameQuery({ sort: 'value_desc', page: '2' }, { sort: 'value_desc' })).toBe(false)
    expect(sameQuery({}, { sort: undefined })).toBe(true)
  })

  it('re-identifies with the name, the group, and only the catalog add contexts', () => {
    expect(reidentifyQuery({ id: 'g', name: 'Counterspell' }, 'show', 'manual')).toEqual({
      q: 'Counterspell',
      return_to_card_id: 'g',
      return_to: 'show',
    })
    expect(reidentifyQuery({ id: 'g', name: 'X' }, undefined, 'pack')).toEqual({
      q: 'X',
      return_to_card_id: 'g',
      acquisition_context: 'pack',
    })
    expect(reidentifiedEditQuery('p', { return_to: 'index', acquisition_context: 'single_card' })).toEqual({
      catalog_print_id: 'p',
      return_to: 'index',
      acquisition_context: 'single_card',
    })
  })

  it('returns to the pack search without the typed query, page, or add-print keys', () => {
    expect(
      packListQuery({
        q: 'bolt',
        page: '2',
        'sets[]': ['LEA'],
        'colors[]': ['R', 'G'],
        'rarities[]': 'rare',
        add_print: 'true',
        catalog_print_id: 'p',
        acquisition_context: 'pack',
        return_to: 'index',
      }),
    ).toEqual({ 'sets[]': ['LEA'], 'colors[]': ['R', 'G'], 'rarities[]': 'rare', acquisition_context: 'pack', return_to: 'index' })
    expect(packListQuery({ 'sets[]': 'M10', acquisition_context: 'single_card' })).toEqual({
      'sets[]': 'M10',
      acquisition_context: 'pack',
    })
  })
})
