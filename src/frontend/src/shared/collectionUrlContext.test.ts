import { describe, expect, it } from 'vitest'

import {
  collectionCatalogDetailKeys,
  collectionCatalogKeys,
  collectionUrlContext,
  normalize,
  normalizeAcquisitionContext,
  normalizeAddPrint,
  normalizeCollectionQuery,
  normalizeGame,
  normalizeReturnTo,
  normalizeSort,
  normalizeUuid,
  withholdResults,
} from './collectionUrlContext'

const cardId = '0b9f3c1e-6d2a-4c11-9b7e-2f5a8d4c6e10'
const printId = '7d1e2f3a-4b5c-4d6e-8f70-81a2b3c4d5e6'

describe('collection URL context', () => {
  it('lists the catalog keys to preserve, with the dialog keys only on the current detail URL', () => {
    expect(collectionCatalogKeys).toEqual(['acquisition_context', 'return_to_card_id', 'return_to'])
    expect(collectionCatalogDetailKeys).toEqual(['add_print', 'catalog_print_id'])
    expect(collectionUrlContext.keys).toEqual(collectionCatalogKeys)
    expect(collectionUrlContext.keys).not.toContain('add_print')
    expect(collectionUrlContext.keys).not.toContain('catalog_print_id')
  })

  it('keeps only each parameter’s allowed values', () => {
    expect(normalizeAcquisitionContext('single_card')).toBe('single_card')
    expect(normalizeAcquisitionContext('pack')).toBe('pack')
    for (const raw of ['PACK', 'Pack', ' pack', 'manual', '', null]) {
      expect(normalizeAcquisitionContext(raw), String(raw)).toBeNull()
    }
    expect(normalizeAcquisitionContext('manual', true)).toBe('manual')
    expect(normalizeAcquisitionContext('MANUAL', true)).toBeNull()

    expect(normalizeReturnTo('show')).toBe('show')
    expect(normalizeReturnTo('index')).toBe('index')
    expect(normalizeReturnTo('edit')).toBeNull()

    expect(normalizeAddPrint('true')).toBe('true')
    expect(normalizeAddPrint('1')).toBe('1')
    for (const raw of ['TRUE', 'yes', '0', 'false', '']) {
      expect(normalizeAddPrint(raw), raw).toBeNull()
    }

    for (const game of ['pokemon', 'lorcana', 'yugioh', 'other'] as const) {
      expect(normalizeGame(game)).toBe(game)
    }
    for (const raw of ['mtg', 'Pokemon', 'magic', '']) {
      expect(normalizeGame(raw), raw).toBeNull()
    }

    expect(normalizeSort('value_desc')).toBe('value_desc')
    expect(normalizeSort('name_identity')).toBeNull()
    expect(normalizeSort('VALUE_DESC')).toBeNull()
  })

  it('accepts only hyphenated UUIDs, written in lower case', () => {
    expect(normalizeUuid(cardId)).toBe(cardId)
    expect(normalizeUuid(cardId.toUpperCase())).toBe(cardId)
    for (const raw of [cardId.replaceAll('-', ''), `{${cardId}}`, `${cardId} `, '123', '', null]) {
      expect(normalizeUuid(raw), String(raw)).toBeNull()
    }
  })

  it('normalizes a catalog URL, reading the first of repeated values', () => {
    expect(
      normalize({
        q: 'bolt',
        acquisition_context: ['pack', 'single_card'],
        return_to_card_id: cardId.toUpperCase(),
        return_to: 'show',
        add_print: '1',
        catalog_print_id: printId,
        utm: 'x',
      }),
    ).toEqual({
      acquisition_context: 'pack',
      return_to_card_id: cardId,
      return_to: 'show',
      add_print: '1',
      catalog_print_id: printId,
    })
    expect(
      normalize({ acquisition_context: 'PACK', return_to_card_id: 'x', return_to: 'edit', add_print: 'yes', catalog_print_id: 'x' }),
    ).toEqual({})
    expect(normalize({ acquisition_context: [null, 'pack'] })).toEqual({ acquisition_context: 'pack' })
  })

  it('keeps a catalog_print_id only when it names a print on the current detail page', () => {
    expect(normalize({ catalog_print_id: printId }, { pagePrintIds: [printId.toUpperCase()] })).toEqual({
      catalog_print_id: printId,
    })
    expect(normalize({ add_print: 'true', catalog_print_id: printId }, { pagePrintIds: [cardId] })).toEqual({
      add_print: 'true',
    })
    expect(normalize({ catalog_print_id: printId }, { pagePrintIds: [] })).toEqual({})
  })

  it('normalizes each collection route’s parameters', () => {
    expect(normalizeCollectionQuery({ sort: 'value_desc', game: 'pokemon' }, 'list')).toEqual({ sort: 'value_desc' })
    expect(normalizeCollectionQuery({ sort: 'name' }, 'list')).toEqual({})

    expect(
      normalizeCollectionQuery({ game: 'other', acquisition_context: 'manual', catalog_print_id: printId, sort: 'value_desc' }, 'new'),
    ).toEqual({ game: 'other', acquisition_context: 'manual' })
    expect(normalizeCollectionQuery({ game: 'mtg', acquisition_context: 'shop' }, 'new')).toEqual({})

    expect(
      normalizeCollectionQuery(
        { catalog_print_id: printId.toUpperCase(), return_to: 'index', acquisition_context: 'pack', game: 'other' },
        'edit',
      ),
    ).toEqual({ catalog_print_id: printId, return_to: 'index', acquisition_context: 'pack' })
    expect(normalizeCollectionQuery({ acquisition_context: 'manual', return_to: 'list' }, 'edit')).toEqual({})
  })

  it('withholds results in the pack context while no opened set is chosen', () => {
    expect(withholdResults({ acquisition_context: 'pack' }, [])).toBe(true)
    expect(withholdResults({ acquisition_context: 'pack' }, ['LEA'])).toBe(false)
    expect(withholdResults({ acquisition_context: 'single_card' }, [])).toBe(false)
    expect(withholdResults({}, [])).toBe(false)
    expect(collectionUrlContext.withholdResults({ acquisition_context: 'pack' }, [])).toBe(true)
  })

  it('serves the catalog its normalize function without a page print check', () => {
    expect(collectionUrlContext.normalize({ acquisition_context: 'pack', catalog_print_id: printId })).toEqual({
      acquisition_context: 'pack',
      catalog_print_id: printId,
    })
  })
})
