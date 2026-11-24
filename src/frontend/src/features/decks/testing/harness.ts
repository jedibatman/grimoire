/**
 * Mounts the deck routes on a test router, the way task 6.1 registers them, with an in-memory
 * deck store behind MSW. Tests replace single handlers with `server.use` to answer problems.
 */
import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { render } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { h } from 'vue'
import { createRouter, createWebHistory, RouterView, type RouteRecordRaw, type RouterHistory } from 'vue-router'

import type { DeckCommander, DeckEntry, DeckWorkspace } from '@/api'
import { announce } from '@/shared/announcer'
import { ensureSession, installSession } from '@/shared/session'

import { deckRoutes } from '../index'
import { card, catalogSummary, incompletePreview, preview, searchPage, summary, userId, workspace } from './fixtures'

export const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'

export interface Call {
  method: string
  path: string
  body: unknown
}

/** The deck store and the calls made against it, reset before each test. */
export const store = {
  decks: new Map<string, DeckWorkspace>(),
  calls: [] as Call[],
  nextId: 1,
}

/** Resets the deck store, the call log, and the app-wide announcement, so no test reads another's. */
export function resetStore(decks: DeckWorkspace[]): void {
  void announce('')
  store.decks = new Map(decks.map((deck) => [deck.deck.id, structuredClone(deck)]))
  store.calls = []
  store.nextId = 1
}

export function writes(): Call[] {
  return store.calls.filter((call) => call.method !== 'GET')
}

export function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

const deckNotFound = () => problem(404, { type: 'urn:grimoire:problem:deck-not-found' })
const itemNotFound = () => problem(404, { type: 'urn:grimoire:problem:deck-item-not-found' })

function newId(prefix: string): string {
  const id = `${prefix}-0000-4000-8000-${String(store.nextId).padStart(12, '0')}`
  store.nextId += 1
  return id
}

async function record(request: Request): Promise<unknown> {
  const url = new URL(request.url)
  const type = request.headers.get('Content-Type') ?? ''
  let body: unknown = null
  if (type.startsWith('multipart/form-data')) {
    body = 'multipart'
  } else if (request.method !== 'GET' && request.method !== 'DELETE') {
    const text = await request.text()
    body = text === '' ? null : JSON.parse(text)
  }
  store.calls.push({ method: request.method, path: url.pathname, body })
  return body
}

function touch(deck: DeckWorkspace): DeckWorkspace {
  deck.deckFingerprint = `deck-fp-${String(store.nextId++)}`
  return structuredClone(deck)
}

function found(id: unknown): DeckWorkspace | undefined {
  return store.decks.get(String(id))
}

/** The deck routes' API, served from `store`. */
export const server = setupServer(
  http.get('/app-api/account/session', () =>
    HttpResponse.json({
      authenticated: true,
      isAdministrator: false,
      userId,
      email: 'builder@example.test',
      recentAuthenticationExpiresAt: null,
      providers: [],
    }),
  ),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.get('/app-api/decks', async ({ request }) => {
    await record(request)
    const decks = [...store.decks.values()]
      .map((deck) => summary(deck.deck))
      .sort((left, right) => right.updatedAt.localeCompare(left.updatedAt))
    return HttpResponse.json({ decks })
  }),
  http.post('/app-api/decks', async ({ request }) => {
    const body = (await record(request)) as { name: string; format: string | null; notes: string | null; importText: string | null }
    if (body.name.trim() === '') {
      return problem(400, { type: 'urn:grimoire:problem:validation', errors: { name: ["can't be blank"] } })
    }
    if (body.importText?.includes('Nowhere')) {
      return problem(422, { type: 'urn:grimoire:problem:deck-import-incomplete', preview: incompletePreview({ mode: 'replace_all' }) })
    }
    const created = workspace({}, {
      id: newId('80000000'),
      name: body.name.trim(),
      format: body.format ?? 'commander',
      notes: body.notes,
    })
    store.decks.set(created.deck.id, created)
    return HttpResponse.json(structuredClone(created), { status: 201 })
  }),
  http.get('/app-api/decks/:id', async ({ request, params }) => {
    await record(request)
    const deck = found(params['id'])
    return deck ? HttpResponse.json(structuredClone(deck)) : deckNotFound()
  }),
  http.patch('/app-api/decks/:id', async ({ request, params }) => {
    const body = (await record(request)) as { name: string | null; format: string | null; notes: string | null }
    const deck = found(params['id'])
    if (!deck) {
      return deckNotFound()
    }
    if (body.name !== null && body.name.trim() === '') {
      return problem(400, { type: 'urn:grimoire:problem:validation', errors: { name: ["can't be blank"] } })
    }
    // As on the server: a null member is unchanged, and blank notes clear them.
    const notes = body.notes === null ? deck.deck.notes : body.notes.trim() === '' ? null : body.notes
    deck.deck = {
      ...deck.deck,
      name: body.name ?? deck.deck.name,
      format: body.format ?? deck.deck.format,
      notes,
      updatedAt: '2026-11-24T12:00:00Z',
    }
    return HttpResponse.json(touch(deck))
  }),
  http.delete('/app-api/decks/:id', async ({ request, params }) => {
    await record(request)
    return store.decks.delete(String(params['id'])) ? new HttpResponse(null, { status: 204 }) : deckNotFound()
  }),
  http.put('/app-api/decks/:id/entries', async ({ request, params }) => {
    const body = (await record(request)) as Pick<DeckEntry, 'section' | 'oracleCardId' | 'catalogPrintId' | 'quantity'>
    const deck = found(params['id'])
    if (!deck) {
      return deckNotFound()
    }
    const existing = deck.entries.find(
      (entry) => entry.section === body.section && entry.oracleCardId === body.oracleCardId && entry.catalogPrintId === body.catalogPrintId,
    )
    if (existing) {
      existing.quantity = body.quantity
    } else {
      const name = catalogSummary({ id: body.oracleCardId }).name
      deck.entries.push({ id: newId('81000000'), ...body, card: card({ name, manaCost: '{R}', typeLine: 'Instant', manaValue: 1 }) })
    }
    return HttpResponse.json(touch(deck))
  }),
  http.patch('/app-api/decks/:id/entries/:entryId', async ({ request, params }) => {
    const body = (await record(request)) as { quantity: number }
    const deck = found(params['id'])
    if (!deck) {
      return deckNotFound()
    }
    const existing = deck.entries.find((entry) => entry.id === params['entryId'])
    if (!existing) {
      return itemNotFound()
    }
    if (body.quantity === 0) {
      deck.entries = deck.entries.filter((entry) => entry !== existing)
    } else {
      existing.quantity = body.quantity
    }
    return HttpResponse.json(touch(deck))
  }),
  http.delete('/app-api/decks/:id/entries/:entryId', async ({ request, params }) => {
    await record(request)
    const deck = found(params['id'])
    if (!deck) {
      return deckNotFound()
    }
    const before = deck.entries.length
    deck.entries = deck.entries.filter((entry) => entry.id !== params['entryId'])
    if (deck.report) {
      deck.report.entries = deck.report.entries.filter((row) => row.entryId !== params['entryId'])
    }
    return deck.entries.length < before ? HttpResponse.json(touch(deck)) : itemNotFound()
  }),
  http.post('/app-api/decks/:id/commanders', async ({ request, params }) => {
    const body = (await record(request)) as Pick<DeckCommander, 'oracleCardId' | 'catalogPrintId'>
    const deck = found(params['id'])
    if (!deck) {
      return deckNotFound()
    }
    if (deck.commanders.some((commander) => commander.oracleCardId === body.oracleCardId)) {
      return problem(400, { type: 'urn:grimoire:problem:validation', errors: { oracleCardId: ['is already a commander'] } })
    }
    const source = deck.entries.find((entry) => entry.oracleCardId === body.oracleCardId)
    deck.entries = deck.entries.filter((entry) => entry.oracleCardId !== body.oracleCardId)
    deck.commanders.push({
      id: newId('82000000'),
      position: deck.commanders.length,
      role: 'commander',
      designationId: newId('85000000'),
      oracleCardId: body.oracleCardId,
      catalogPrintId: body.catalogPrintId,
      card: source?.card ?? card({ name: catalogSummary({ id: body.oracleCardId }).name }),
    })
    return HttpResponse.json(touch(deck))
  }),
  http.delete('/app-api/decks/:id/commanders/:commanderId', async ({ request, params }) => {
    await record(request)
    const deck = found(params['id'])
    if (!deck) {
      return deckNotFound()
    }
    const before = deck.commanders.length
    deck.commanders = deck.commanders.filter((commander) => commander.id !== params['commanderId'])
    return deck.commanders.length < before ? HttpResponse.json(touch(deck)) : itemNotFound()
  }),
  http.post('/app-api/decks/:id/import/preview', async ({ request, params }) => {
    const body = (await record(request)) as { mode: 'merge_add' | 'replace_touched_sections' | 'replace_all'; text: string }
    const deck = found(params['id'])
    if (!deck) {
      return deckNotFound()
    }
    const answer = body.text.includes('Nowhere')
      ? incompletePreview({ mode: body.mode, sourceText: body.text, deckFingerprint: deck.deckFingerprint })
      : preview({ mode: body.mode, sourceText: body.text, deckFingerprint: deck.deckFingerprint })
    return HttpResponse.json(answer)
  }),
  http.post('/app-api/decks/:id/import/preview-file', async ({ request, params }) => {
    await record(request)
    const deck = found(params['id'])
    return deck ? HttpResponse.json(preview({ sourceText: '1 Sol Ring\n', deckFingerprint: deck.deckFingerprint })) : deckNotFound()
  }),
  http.post('/app-api/decks/:id/import/apply', async ({ request, params }) => {
    const body = (await record(request)) as { deckFingerprint: string }
    const deck = found(params['id'])
    if (!deck) {
      return deckNotFound()
    }
    if (body.deckFingerprint !== deck.deckFingerprint) {
      return problem(409, { type: 'urn:grimoire:problem:deck-import-stale' })
    }
    deck.entries.push({ id: newId('81000000'), section: 'mainboard', oracleCardId: '83000000-0000-4000-8000-0000000000ff', catalogPrintId: null, quantity: 1, card: card() })
    return HttpResponse.json({ workspace: touch(deck), mutationSummary: preview().mutationSummary })
  }),
  http.get('/app-api/catalog/mtg/cards', async ({ request }) => {
    await record(request)
    const q = new URL(request.url).searchParams.get('q') ?? ''
    return HttpResponse.json(searchPage(q.toLowerCase().includes('bolt') ? [catalogSummary()] : []))
  }),
)

const histories: RouterHistory[] = []

export function destroyHistories(): void {
  histories.splice(0).forEach((history) => history.destroy())
}

/** Stands in for a route another feature owns. */
const Placeholder = { render: () => h('h1', { tabindex: -1 }, 'Placeholder') }

/**
 * Mounts the deck routes at `path`, like a fresh page load. `playtest` adds a stand-in route at
 * `/decks/:id/playtest`, as the playtest feature will register.
 */
export async function renderDeckRoute(path: string, { playtest = false }: { playtest?: boolean } = {}) {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const routes: RouteRecordRaw[] = [
    ...deckRoutes,
    ...(playtest ? [{ path: '/decks/:id/playtest', name: 'deck-playtest', component: Placeholder }] : []),
    { path: '/:pathMatch(.*)*', name: 'not-found', component: Placeholder },
  ]
  const router = createRouter({ history, routes })
  installSession(router, queryClient)
  await ensureSession()

  const rendered = render(RouterView, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  return { router, queryClient, ...rendered }
}

export function currentUrl(): string {
  return decodeURI(`${window.location.pathname}${window.location.search}`)
}
