/**
 * Mounts the playtest route on a test router, as the app registers it, with an in-memory
 * playtest server behind MSW. Tests replace single handlers with `server.use` to answer problems.
 */
import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { render } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { h } from 'vue'
import { createRouter, createWebHistory, RouterView, type RouteRecordRaw, type RouterHistory } from 'vue-router'

import type { PlaytestReadiness, PlaytestSession, PlaytestSetup } from '@/api'
import { announce } from '@/shared/announcer'
import { ensureSession, installSession } from '@/shared/session'

import { playtestStorageKey } from '../handle'
import { playtestRoutes } from '../index'
import { deckId, mainPhase, readyReport, session, setup, userId } from './fixtures'

export const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'

export interface Call {
  method: string
  path: string
  body: unknown
}

/** The playtest server's state and the calls made against it, reset before each test. */
export const store = {
  setup: setup() as PlaytestSetup,
  readiness: readyReport() as PlaytestReadiness,
  /** Live sessions by handle. */
  sessions: new Map<string, PlaytestSession>(),
  /** What a start answers. */
  started: session() as PlaytestSession,
  /** What the next action or continue answers, given the session it was sent to. */
  next: (current: PlaytestSession): { session: PlaytestSession; stopReason: string | null; aiSteps: number } => ({
    session: mainPhase({ sessionId: current.sessionId }),
    stopReason: 'human_choice',
    aiSteps: 3,
  }),
  calls: [] as Call[],
}

export function resetStore(): void {
  void announce('')
  window.sessionStorage.clear()
  store.setup = setup()
  store.readiness = readyReport()
  store.sessions = new Map()
  store.started = session()
  store.next = (current) => ({ session: mainPhase({ sessionId: current.sessionId }), stopReason: 'human_choice', aiSteps: 3 })
  store.calls = []
}

export function calls(method?: string, path?: string): Call[] {
  return store.calls.filter((call) => (method === undefined || call.method === method) && (path === undefined || call.path === path))
}

export function problem(status: number, body: Record<string, unknown>, headers: Record<string, string> = {}) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, instance: '/app-api', ...body },
    { status, headers: { 'Content-Type': 'application/problem+json', ...headers } },
  )
}

export const playtestProblem = (name: string, status: number, members: Record<string, unknown> = {}, headers: Record<string, string> = {}) =>
  problem(status, { type: `urn:grimoire:problem:${name}`, ...members }, headers)

const sessionNotFound = () => playtestProblem('playtest-session-not-found', 404)

async function record(request: Request): Promise<unknown> {
  const url = new URL(request.url)
  let body: unknown = null
  if (request.method !== 'GET' && request.method !== 'DELETE') {
    const text = await request.text()
    body = text === '' ? null : JSON.parse(text)
  }
  store.calls.push({ method: request.method, path: url.pathname, body })
  return body
}

function command(request: Request, sessionKey: string) {
  return async () => {
    await record(request)
    const current = store.sessions.get(sessionKey)
    if (!current) {
      return sessionNotFound()
    }
    const next = store.next(current)
    store.sessions.set(sessionKey, next.session)
    return HttpResponse.json({ session: next.session, stopReason: next.stopReason, aiSteps: next.aiSteps, replayed: false, aiFailureReason: null })
  }
}

export const server = setupServer(
  http.get('/app-api/account/session', () =>
    HttpResponse.json({
      authenticated: true,
      isAdministrator: false,
      hasAnalyticsCapability: false,
      userId,
      email: 'player@example.test',
      recentAuthenticationExpiresAt: null,
      providers: [],
    }),
  ),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.get('/app-api/playtests/decks/:deckId', async ({ request }) => {
    await record(request)
    return HttpResponse.json(store.setup)
  }),
  http.post('/app-api/playtests/decks/:deckId/readiness', async ({ request }) => {
    await record(request)
    return HttpResponse.json(store.readiness)
  }),
  http.post('/app-api/playtests/decks/:deckId/sessions', async ({ request }) => {
    await record(request)
    if (!store.readiness.ready) {
      return playtestProblem('playtest-not-ready', 422, { readiness: store.readiness })
    }
    store.sessions.set(store.started.sessionId, store.started)
    return HttpResponse.json(store.started, { status: 201 })
  }),
  http.get('/app-api/playtests/sessions/:sessionId', async ({ request, params }) => {
    await record(request)
    const found = store.sessions.get(String(params['sessionId']))
    return found ? HttpResponse.json(found) : sessionNotFound()
  }),
  http.post('/app-api/playtests/sessions/:sessionId/actions', ({ request, params }) => command(request, String(params['sessionId']))()),
  http.post('/app-api/playtests/sessions/:sessionId/advance', ({ request, params }) => command(request, String(params['sessionId']))()),
  http.delete('/app-api/playtests/sessions/:sessionId', async ({ request, params }) => {
    await record(request)
    return store.sessions.delete(String(params['sessionId'])) ? new HttpResponse(null, { status: 204 }) : sessionNotFound()
  }),
)

const histories: RouterHistory[] = []

export function destroyHistories(): void {
  histories.splice(0).forEach((history) => history.destroy())
}

/** Stands in for routes other features own. */
const Placeholder = { render: () => h('h1', { tabindex: -1 }, 'Elsewhere') }

export const playtestPath = `/decks/${deckId}/playtest`

/** Mounts the playtest route at `path`, like a fresh page load (a reload keeps Session Storage). */
export async function renderPlaytestRoute(path: string = playtestPath) {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const routes: RouteRecordRaw[] = [
    ...playtestRoutes,
    { path: '/decks', name: 'decks', component: Placeholder },
    { path: '/decks/new', name: 'deck-new', component: Placeholder },
    { path: '/decks/:id', name: 'deck', component: Placeholder },
    { path: '/users/log-in', name: 'log-in', component: Placeholder },
    { path: '/:pathMatch(.*)*', name: 'not-found', component: Placeholder },
  ]
  const router = createRouter({ history, routes })
  installSession(router, queryClient)
  await ensureSession()

  const rendered = render(RouterView, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  return { router, queryClient, ...rendered }
}

/** The stored handle, parsed, or `null`. */
export function storedHandle(): unknown {
  const raw = window.sessionStorage.getItem(playtestStorageKey)
  return raw === null ? null : (JSON.parse(raw) as unknown)
}

export function storeHandle(handle: { deckId: string; sessionId: string }): void {
  window.sessionStorage.setItem(playtestStorageKey, JSON.stringify(handle))
}

export function currentUrl(): string {
  return decodeURI(`${window.location.pathname}${window.location.search}${window.location.hash}`)
}
