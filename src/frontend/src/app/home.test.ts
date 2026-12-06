import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import { installTheme, themeStorageKey } from '@/shared/theme'

import AppShell from './AppShell.vue'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'
import { findSignedIn, openAccountMenu, pressSignOut } from './shellTesting'

const sessionUrl = '/app-api/account/session'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

let signedIn = true
const requests: string[] = []

const server = setupServer(
  http.get(sessionUrl, () =>
    signedIn
      ? HttpResponse.json({
          authenticated: true,
          userId,
          email: 'reader@example.test',
          recentAuthenticationExpiresAt: null,
          providers: [],
        })
      : HttpResponse.json({ authenticated: false, providers: [] }),
  ),
)
server.events.on('request:start', ({ request }) => {
  requests.push(`${request.method} ${new URL(request.url).pathname}${new URL(request.url).search}`)
})
const histories: RouterHistory[] = []
let uninstallTheme: (() => void) | null = null

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['home'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  vi.stubGlobal(
    'matchMedia',
    vi.fn(() => ({ matches: false, addEventListener() {}, removeEventListener() {} })),
  )
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  uninstallTheme?.()
  uninstallTheme = null
  localStorage.clear()
  requests.splice(0)
  signedIn = true
  vi.unstubAllGlobals()
})
afterAll(() => server.close())

async function renderApp(path: string) {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  uninstallTheme = installTheme()
  render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  return router
}

describe('home page', () => {
  it('offers the catalog to a signed-in user, the API docs to everyone, and no probe copy', async () => {
    await renderApp('/')

    expect(await screen.findByRole('heading', { level: 1, name: 'Build from the cards you own.' })).toBeTruthy()
    const main = screen.getByRole('main')
    expect((await within(main).findByRole('link', { name: 'Open The Catalog' })).getAttribute('href')).toBe(
      '/catalog/mtg/cards',
    )
    expect(within(main).getByRole('link', { name: 'Open Your Collection' }).getAttribute('href')).toBe('/cards')
    const nav = screen.getByRole('navigation', { name: 'Primary Navigation' })
    expect(within(nav).getByRole('link', { name: 'Collection' }).getAttribute('href')).toBe('/cards')
    expect(within(nav).getByRole('link', { name: 'Decks' }).getAttribute('href')).toBe('/decks')
    expect(within(main).getByRole('link', { name: 'Explore The API Docs' }).getAttribute('href')).toBe('/api/docs')
    expect(within(main).queryByRole('link', { name: 'Access Your Account' })).toBeNull()
    expect(document.body.textContent).not.toMatch(/probe|bootstrap/i)
    expect(document.title).toBe('Home · Grimoire')
  })

  it('offers sign-in to an anonymous visitor', async () => {
    signedIn = false
    await renderApp('/')

    const main = screen.getByRole('main')
    expect((await within(main).findByRole('link', { name: 'Access Your Account' })).getAttribute('href')).toBe(
      '/users/log-in',
    )
    expect(within(main).queryByRole('link', { name: 'Open The Catalog' })).toBeNull()
    expect(within(main).queryByRole('link', { name: 'Open Your Collection' })).toBeNull()
    // A signed-out visitor has no navigation: the header holds the brand, the theme control, and Sign In.
    expect(screen.queryByRole('navigation', { name: 'Primary Navigation' })).toBeNull()
    expect(screen.queryByRole('navigation', { name: 'Account' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Account' })).toBeNull()
    const header = screen.getByRole('banner')
    expect(within(header).getAllByRole('link').map((link) => link.textContent.trim())).toEqual(['Grimoire', 'Sign In'])
    expect(within(header).queryByRole('link', { name: 'API Docs' })).toBeNull()
    expect(within(header).getByRole('group', { name: 'Theme' })).toBeTruthy()
  })

  it('returns home from an unknown page', async () => {
    await renderApp('/no-such-page')

    expect(screen.getByRole('heading', { level: 1, name: 'Page Not Found' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Return Home' }).getAttribute('href')).toBe('/')
  })
})

describe('theme control', () => {
  it('is a labelled radio group in the account menu that stores only the theme key, and never on the server', async () => {
    await renderApp('/')
    await screen.findByRole('link', { name: 'Open The Catalog' })

    const header = screen.getByRole('banner')
    // Signed in, the control is in the account menu, which is in the header.
    expect(within(header).queryByRole('group', { name: 'Theme' })).toBeNull()
    const menu = await openAccountMenu()
    expect(header.contains(menu)).toBe(true)
    const group = within(menu).getByRole('group', { name: 'Theme' })
    const system = within(group).getByRole('radio', { name: 'System' }) as HTMLInputElement
    const dark = within(group).getByRole('radio', { name: 'Dark' }) as HTMLInputElement
    expect(system.checked).toBe(true)
    expect(document.documentElement.getAttribute('data-theme')).toBe('light')

    const before = requests.length
    await fireEvent.click(dark)
    expect(dark.checked).toBe(true)
    expect(document.documentElement.getAttribute('data-theme')).toBe('dark')
    expect(document.documentElement.getAttribute('data-theme-preference')).toBe('dark')
    expect(localStorage.getItem(themeStorageKey)).toBe('dark')
    expect(Object.keys(localStorage)).toEqual([themeStorageKey])

    await fireEvent.click(system)
    expect(localStorage.length).toBe(0)
    expect(document.documentElement.getAttribute('data-theme')).toBe('light')
    expect(requests.slice(before)).toEqual([])
  })

  it('keeps the choice across sign-out', async () => {
    server.use(
      http.delete(sessionUrl, () => {
        signedIn = false
        return new HttpResponse(null, { status: 204 })
      }),
      http.get('/app-api/account/antiforgery', () =>
        HttpResponse.json({ token: 't', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
      ),
    )
    localStorage.setItem(themeStorageKey, 'dark')
    await renderApp('/')
    await screen.findByRole('link', { name: 'Open The Catalog' })
    await findSignedIn()
    expect((within(await openAccountMenu()).getByRole('radio', { name: 'Dark' }) as HTMLInputElement).checked).toBe(true)

    await pressSignOut()

    await waitFor(() => expect(screen.queryByRole('button', { name: 'Account' })).toBeNull())
    // Signed out, the control is back in the header.
    expect((within(screen.getByRole('banner')).getByRole('radio', { name: 'Dark' }) as HTMLInputElement).checked).toBe(true)
    expect(localStorage.getItem(themeStorageKey)).toBe('dark')
    expect(document.documentElement.getAttribute('data-theme')).toBe('dark')
  })
})
