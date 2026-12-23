import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp } from 'vue'

import { boltPrintId, collectionCard, createResponse } from '@/app/collectionFixtures'

import { useAddOne, type AddedEntry } from './addOne'
import type { PrintSummary } from './formState'

const cardsUrl = '/app-api/collection/cards'
const undoUrl = '/app-api/collection/undo-add'
const eventsUrl = '/app-api/analytics/events'
const addedCopyId = '71000000-0000-4000-8000-0000000000a1'

const bolt: PrintSummary = {
  id: boltPrintId,
  name: 'Lightning Bolt',
  setName: 'Magic 2010',
  setCode: 'M10',
  collectorNumber: '146',
  availableFinishes: ['nonfoil', 'foil'],
  oracleCardId: '6f1c1e4e-31a2-4d6c-9a49-6a2b1f0b7c11',
  iconSvgUri: null,
  rarity: null,
}

let creates: unknown[] = []
let undos: unknown[] = []
let events: Record<string, unknown>[] = []

function problem(status: number, type: string, extra: Record<string, unknown> = {}) {
  return HttpResponse.json(
    { type, title: 'Problem', status, ...extra },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

/** Answers an undo with these counts. */
function undoAnswers(removed: number, changed: number, missing: number) {
  return http.post(undoUrl, async ({ request }) => {
    undos.push(await request.json())
    return HttpResponse.json({ removed_copies: removed, changed_copies: changed, missing_copies: missing })
  })
}

const server = setupServer(
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.post(cardsUrl, async ({ request }) => {
    creates.push(await request.json())
    const group = collectionCard({ catalog_print_id: boltPrintId, copy_count: 5, quantity: 5, finish: 'nonfoil' })
    return HttpResponse.json(createResponse(group, [addedCopyId], 5), { status: 201 })
  }),
  undoAnswers(1, 0, 0),
  http.post(eventsUrl, async ({ request }) => {
    events.push((await request.json()) as Record<string, unknown>)
    return new HttpResponse(null, { status: 204 })
  }),
)

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
beforeEach(() => {
  creates = []
  undos = []
  events = []
})
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

/** `useAddOne` inside an app that provides `queryClient`, as a component's setup would call it. */
function addOne(queryClient = new QueryClient()) {
  const app = createApp({})
  app.use(VueQueryPlugin, { queryClient })
  return { ...app.runWithContext(() => useAddOne()), queryClient }
}

/** The product events sent so far, once `count` of them have arrived. */
async function sentEvents(count: number): Promise<Record<string, unknown>[]> {
  await expect.poll(() => events.length).toBe(count)
  return events
}

describe('addOneCopy', () => {
  it('saves one Near Mint copy in the print’s default finish, reports the copies it added, and refreshes the collection', async () => {
    const { addOneCopy, queryClient } = addOne()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')

    const outcome = await addOneCopy(bolt, { finish: null, condition: 'near_mint', acquisitionContext: 'pack' }, 'catalog_show')

    expect(creates).toEqual([
      { card: { catalog_print_id: boltPrintId, quantity: 1, finish: 'nonfoil', condition: 'near_mint', notes: null } },
    ])
    expect(outcome).toEqual({
      kind: 'added',
      entry: {
        print: bolt,
        finish: 'nonfoil',
        condition: 'near_mint',
        addedCopyIds: [addedCopyId],
        printCopyCount: 5,
        surface: 'catalog_show',
        acquisitionContext: 'pack',
      },
    })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['collection', ''] })
    expect(await sentEvents(1)).toEqual([
      expect.objectContaining({
        eventName: 'collection_card_created',
        surface: 'catalog_show',
        acquisitionContext: 'pack',
        metadata: { cardId: collectionCard().id, catalogPrintId: boltPrintId, quantity: 5, saveMode: 'add_one' },
      }),
    ])
  })

  it('adds a foil copy with the Foil setting, and sends no acquisition context without one', async () => {
    const { addOneCopy } = addOne()

    const outcome = await addOneCopy(bolt, { finish: 'foil', condition: 'damaged' }, 'quick_add')

    expect(creates).toEqual([
      { card: { catalog_print_id: boltPrintId, quantity: 1, finish: 'foil', condition: 'damaged', notes: null } },
    ])
    expect(outcome.kind).toBe('added')
    const [event] = await sentEvents(1)
    expect(event).toMatchObject({ eventName: 'collection_card_created', surface: 'quick_add' })
    expect(event).not.toHaveProperty('acquisitionContext')
  })

  it('refuses Foil for a print with no foil finish before any request', async () => {
    const { addOneCopy } = addOne()

    const outcome = await addOneCopy({ ...bolt, availableFinishes: ['nonfoil'] }, { finish: 'foil', condition: 'near_mint' }, 'quick_add')

    expect(outcome).toEqual({ kind: 'foil-refused' })
    expect(creates).toEqual([])
  })

  it.each([
    ['conflict', () => problem(409, 'urn:grimoire:problem:collection-conflict')],
    ['unavailable', () => problem(503, 'urn:grimoire:problem:collection-unavailable', { collectionState: 'absent' })],
    ['failed', () => problem(400, 'urn:grimoire:problem:validation', { errors: { finish: ['is invalid'] } })],
    ['failed', () => HttpResponse.error()],
  ])('answers %s for a refused add, and sends no event', async (kind, respond) => {
    server.use(http.post(cardsUrl, () => respond()))
    const { addOneCopy } = addOne()

    expect(await addOneCopy(bolt, { finish: null, condition: 'near_mint' }, 'catalog_show')).toEqual({ kind })
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(events).toEqual([])
  })
})

describe('undoAdd', () => {
  const entry: AddedEntry = {
    print: bolt,
    finish: 'nonfoil',
    condition: 'near_mint',
    addedCopyIds: [addedCopyId],
    printCopyCount: 5,
    surface: 'catalog_show',
    acquisitionContext: 'single_card',
  }

  it('removes the added copies, sends the undo event on the add’s surface and context, and refreshes the collection', async () => {
    const { undoAdd, queryClient } = addOne()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')

    expect(await undoAdd(entry)).toEqual({ kind: 'removed' })

    expect(undos).toEqual([{ copy_ids: [addedCopyId] }])
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['collection', ''] })
    const [event] = await sentEvents(1)
    expect(event).toMatchObject({ eventName: 'collection_add_undone', surface: 'catalog_show', acquisitionContext: 'single_card' })
    expect(event).not.toHaveProperty('metadata')
  })

  it.each([
    ['changed', 0, 1, 0],
    ['missing', 0, 0, 1],
  ])('answers %s when the undo removed nothing, and sends no event', async (kind, removed, changed, missing) => {
    server.use(undoAnswers(removed, changed, missing))
    const { undoAdd } = addOne()

    expect(await undoAdd({ ...entry, surface: 'quick_add' })).toEqual({ kind })
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(events).toEqual([])
  })

  it('answers failed for a refused undo, and sends no event', async () => {
    server.use(http.post(undoUrl, () => problem(409, 'urn:grimoire:problem:collection-conflict')))
    const { undoAdd } = addOne()

    expect(await undoAdd(entry)).toEqual({ kind: 'failed' })
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(events).toEqual([])
  })
})
