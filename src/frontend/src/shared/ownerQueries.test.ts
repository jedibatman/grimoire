import { describe, expect, it, vi } from 'vitest'
import { ref } from 'vue'

import type { SessionOutcome } from './session'

const session = vi.hoisted(() => ({ current: null as unknown }))
vi.mock('./session', async () => {
  const { ref: makeRef } = await import('vue')
  session.current = makeRef<SessionOutcome | null>(null)
  return { currentSession: session.current }
})
vi.mock('@/api', () => ({
  listDecks: vi.fn(() => Promise.resolve({ ok: true, data: { data: [] } })),
  listCollectionCards: vi.fn(() => Promise.resolve({ ok: true, data: { data: [] } })),
}))

const api = await import('@/api')
const { collectionListQuery, collectionQueryKeys, deckListQuery, deckQueryKeys, useOwner } = await import('./ownerQueries')

const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const current = session.current as ReturnType<typeof ref<SessionOutcome | null>>

describe('owner query keys', () => {
  it('keeps the deck keys', () => {
    expect(deckQueryKeys.all('owner-1')).toEqual(['decks', 'owner-1'])
    expect(deckQueryKeys.list('owner-1')).toEqual(['decks', 'owner-1', 'list'])
    expect(deckQueryKeys.workspace('owner-1', 'deck-1')).toEqual(['decks', 'owner-1', 'workspace', 'deck-1'])
  })

  it('keeps the collection keys', () => {
    expect(collectionQueryKeys.all('owner-1')).toEqual(['collection', 'owner-1'])
    expect(collectionQueryKeys.list('owner-1', 'name_identity')).toEqual(['collection', 'owner-1', 'list', 'name_identity'])
    expect(collectionQueryKeys.item('owner-1', 'card-1')).toEqual(['collection', 'owner-1', 'item', 'card-1'])
  })
})

describe('owner list queries', () => {
  it('reads the deck list under the list key, passing the signal on', async () => {
    const query = deckListQuery('owner-1')
    expect(query.queryKey).toEqual(['decks', 'owner-1', 'list'])
    expect(Object.keys(query).sort()).toEqual(['queryFn', 'queryKey'])
    const signal = new AbortController().signal
    await query.queryFn({ signal })
    expect(api.listDecks).toHaveBeenCalledWith({ signal })
  })

  it('reads the collection list under the list key for its sort, passing the signal on', async () => {
    const query = collectionListQuery('owner-1', 'name_identity')
    expect(query.queryKey).toEqual(['collection', 'owner-1', 'list', 'name_identity'])
    expect(Object.keys(query).sort()).toEqual(['queryFn', 'queryKey'])
    const signal = new AbortController().signal
    await query.queryFn({ signal })
    expect(api.listCollectionCards).toHaveBeenCalledWith('name_identity', { signal })
  })
})

describe('useOwner', () => {
  it('is empty while the session is unknown, a problem, or signed out, and the user id when signed in', () => {
    const owner = useOwner()
    current.value = null
    expect(owner.value).toBe('')
    current.value = { ok: false, problem: { kind: 'network' } } as unknown as SessionOutcome
    expect(owner.value).toBe('')
    current.value = { ok: true, data: { authenticated: false, providers: [] } } as unknown as SessionOutcome
    expect(owner.value).toBe('')
    current.value = { ok: true, data: { authenticated: true, userId } } as unknown as SessionOutcome
    expect(owner.value).toBe(userId)
  })
})
