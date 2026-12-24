import { QueryClient } from '@tanstack/vue-query'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { createMemoryHistory, createRouter, type RouteLocationRaw } from 'vue-router'

import type { CollectionCardSummary } from '@/api'
import { installSession, sessionQueryKey } from '@/shared/session'

import { findReturnedRow, listReturn, rememberListVisit, rememberSavedCard, takeListReturn } from './listReturn'

const owner = 'user-a'
const plain = { name: 'collection' }
const search = { q: 'bolt', sort: 'value_desc' }

function card(overrides: Partial<CollectionCardSummary> = {}): CollectionCardSummary {
  return {
    id: 'card-1',
    catalog_print_id: 'print-1',
    game: 'mtg',
    name: 'Lightning Bolt',
    set_code: 'LEA',
    collector_number: '161',
    copy_count: 1,
    quantity: 1,
    finish: 'foil',
    condition: 'near_mint',
    notes: null,
    unit_price_usd: null,
    unit_price_usd_display: null,
    estimated_value_usd: null,
    estimated_value_usd_display: null,
    valuation_status: null,
    ...overrides,
  }
}

/** The key a returned location carries in history state. */
function markOf(location: RouteLocationRaw): unknown {
  return typeof location === 'string' ? undefined : location.state?.['collectionReturn']
}

afterEach(() => {
  takeListReturn(owner, null)
  vi.useRealTimers()
})

describe('the way back to the list', () => {
  it('is the plain list when nothing is remembered', () => {
    expect(listReturn(owner, 'card-1')).toEqual(plain)
  })

  it('carries the list’s search and order in the address, and only the visit’s key in history state', () => {
    rememberListVisit(owner, search, card())
    const back = listReturn(owner, 'card-1')
    expect(back).toEqual({ name: 'collection', query: search, state: { collectionReturn: expect.any(String) } })
    // Asking again, for the other link on a page, answers the same place.
    expect(listReturn(owner, 'card-1')).toEqual(back)
  })

  it('is the plain list for another owner or another card', () => {
    rememberListVisit(owner, search, card())
    expect(listReturn('user-b', 'card-1')).toEqual(plain)
    expect(listReturn(owner, 'card-2')).toEqual(plain)
    expect(listReturn(owner, '')).toEqual(plain)
  })
})

describe('taking the visit', () => {
  it('answers the card once', () => {
    rememberListVisit(owner, search, card())
    const mark = markOf(listReturn(owner, 'card-1'))
    expect(takeListReturn(owner, mark)).toEqual(card())
    expect(takeListReturn(owner, mark)).toBeNull()
    expect(listReturn(owner, 'card-1')).toEqual(plain)
  })

  it.each([
    ['no mark', undefined],
    ['a mark that is not a key', { collectionReturn: true }],
  ])('answers nothing and forgets the visit with %s', (_, mark) => {
    rememberListVisit(owner, search, card())
    expect(takeListReturn(owner, mark)).toBeNull()
    expect(listReturn(owner, 'card-1')).toEqual(plain)
  })

  it('answers nothing and forgets the visit with an earlier visit’s mark, even for the same card at the same moment', () => {
    vi.useFakeTimers({ now: 1_000 })
    rememberListVisit(owner, search, card())
    const earlier = markOf(listReturn(owner, 'card-1'))
    rememberListVisit(owner, search, card())
    expect(markOf(listReturn(owner, 'card-1'))).not.toBe(earlier)
    expect(takeListReturn(owner, earlier)).toBeNull()
    expect(listReturn(owner, 'card-1')).toEqual(plain)
  })

  it('does not repeat a key after a reload, which starts the counter again', async () => {
    vi.useFakeTimers({ now: 1_000 })
    rememberListVisit(owner, search, card())
    const before = markOf(listReturn(owner, 'card-1'))
    vi.resetModules()
    vi.setSystemTime(2_000)
    const reloaded = await import('./listReturn')
    reloaded.rememberListVisit(owner, search, card())
    expect(reloaded.takeListReturn(owner, before)).toBeNull()
  })

  it('answers nothing and forgets the visit for another owner', () => {
    rememberListVisit(owner, search, card())
    const mark = markOf(listReturn(owner, 'card-1'))
    expect(takeListReturn('user-b', mark)).toBeNull()
    expect(takeListReturn(owner, mark)).toBeNull()
  })
})

describe('a saved card', () => {
  it('replaces the remembered details and keeps the place', () => {
    rememberListVisit(owner, search, card())
    const back = listReturn(owner, 'card-1')
    rememberSavedCard(owner, card({ condition: 'damaged' }))
    expect(listReturn(owner, 'card-1')).toEqual(back)
    expect(takeListReturn(owner, markOf(back))).toEqual(card({ condition: 'damaged' }))
  })

  it('is ignored for another owner, another card, or no visit', () => {
    rememberSavedCard(owner, card())
    expect(listReturn(owner, 'card-1')).toEqual(plain)
    rememberListVisit(owner, search, card())
    rememberSavedCard('user-b', card({ notes: 'theirs' }))
    rememberSavedCard(owner, card({ id: 'card-2', notes: 'another' }))
    expect(takeListReturn(owner, markOf(listReturn(owner, 'card-1')))).toEqual(card())
  })
})

describe('a change of signed-in user', () => {
  it('forgets the visit, even when the first user comes back', () => {
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [{ path: '/', name: 'home', component: { template: '<p />' } }],
    })
    const queryClient = new QueryClient()
    const signIn = (userId: string) =>
      queryClient.setQueryData(sessionQueryKey, {
        ok: true,
        data: { authenticated: true, userId, email: null, recentAuthenticationDeadline: null, providers: [] },
      })
    installSession(router, queryClient)
    signIn(owner)
    rememberListVisit(owner, search, card())
    signIn(owner)
    expect(listReturn(owner, 'card-1')).not.toEqual(plain)
    signIn('user-b')
    signIn(owner)
    expect(listReturn(owner, 'card-1')).toEqual(plain)
  })
})

describe('finding the returned row', () => {
  it('finds a row by id first, whatever its details are now', () => {
    const same = card({ condition: 'damaged', notes: 'changed' })
    expect(findReturnedRow([card({ id: 'card-2' }), same], card())).toBe(same)
  })

  it('finds a row under another id by all eight identity fields, whatever its count and price are', () => {
    const merged = card({ id: 'card-2', copy_count: 5, quantity: 5, unit_price_usd: '1.00' })
    expect(findReturnedRow([card({ id: 'card-3', finish: 'nonfoil' }), merged], card())).toBe(merged)
  })

  it.each([
    ['game', { game: 'other' }],
    ['name', { name: 'Shock' }],
    ['set code', { set_code: 'LEB' }],
    ['collector number', { collector_number: '162' }],
    ['print', { catalog_print_id: 'print-2' }],
    ['finish', { finish: 'nonfoil' }],
    ['condition', { condition: 'damaged' }],
    ['notes', { notes: 'signed' }],
  ] satisfies [string, Partial<CollectionCardSummary>][])('does not take a row with another %s for it', (_, other) => {
    expect(findReturnedRow([card({ id: 'card-2', ...other })], card())).toBeNull()
  })

  it('finds nothing in an empty list', () => {
    expect(findReturnedRow([], card())).toBeNull()
  })
})
