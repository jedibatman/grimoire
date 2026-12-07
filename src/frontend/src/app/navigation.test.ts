import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import { installTheme } from '@/shared/theme'

import AppShell from './AppShell.vue'
import { bottomBarBlockSize } from './bottomBar'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'
import { findSignedIn, openAccountMenu, pressSignOut } from './shellTesting'
import { styles } from './styleSources'

const sessionUrl = '/app-api/account/session'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const deckId = '7a1d2c3b-4e5f-4a6b-8c7d-9e0f1a2b3c4d'

type Who = 'anonymous' | 'member' | 'analyst' | 'administrator'
let who: Who = 'member'

function problem(status: number) {
  return HttpResponse.json(
    { type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1', title: 'Problem', status, traceId: 'trace-1' },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

/** The reads the pages under the shell make in these tests. */
const PAGE_READS: readonly string[] = [
  '/app-api/collection/cards',
  '/app-api/decks',
  '/app-api/decks/:id',
  '/app-api/rules/mtg/mechanics',
  '/app-api/account/settings',
]

const server = setupServer(
  http.get(sessionUrl, () =>
    who === 'anonymous'
      ? HttpResponse.json({ authenticated: false, providers: [] })
      : HttpResponse.json({
          authenticated: true,
          userId,
          email: 'reader@example.test',
          isAdministrator: who === 'administrator',
          hasAnalyticsCapability: who === 'analyst',
          recentAuthenticationExpiresAt: new Date(Date.now() + 5 * 60 * 1000).toISOString(),
          providers: [],
        }),
  ),
  http.delete(sessionUrl, () => {
    who = 'anonymous'
    return new HttpResponse(null, { status: 204 })
  }),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 't', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  // These tests read the shell. Each read a page under it makes gets a problem answer, so the page
  // shows its own problem state, with its heading. A request not listed here fails the test.
  ...PAGE_READS.map((path) => http.get(path, () => problem(500))),
)
const unhandled: string[] = []
server.events.on('request:unhandled', ({ request }) => {
  unhandled.push(`${request.method} ${new URL(request.url).pathname}`)
})
const histories: RouterHistory[] = []
let uninstallTheme: (() => void) | null = null

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['home', 'collection', 'decks', 'deck', 'glossary', 'settings', 'log-in'])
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
  expect(unhandled.splice(0)).toEqual([])
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  uninstallTheme?.()
  uninstallTheme = null
  localStorage.clear()
  who = 'member'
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

function primaryNavigation(): HTMLElement {
  return screen.getByRole('navigation', { name: 'Primary Navigation' })
}

function linkNames(container: HTMLElement): string[] {
  return within(container)
    .getAllByRole('link')
    .map((link) => link.textContent.trim())
}

/** The site header. A page may hold `header` elements of its own, so the role alone is not unique. */
function banner(): HTMLElement {
  const element = document.querySelector<HTMLElement>('header.site-header')
  if (element === null) {
    throw new Error('The site header is not rendered.')
  }
  return element
}

function shell(): HTMLElement {
  const element = document.querySelector<HTMLElement>('.app-shell')
  if (element === null) {
    throw new Error('The shell is not rendered.')
  }
  return element
}

describe('primary navigation', () => {
  it('shows a member Collection, Decks, and Catalog, and no Home, Analytics, or API Docs link', async () => {
    await renderApp('/')
    await findSignedIn()

    const navigation = primaryNavigation()
    expect(navigation.closest('header')).toBe(banner())
    expect(linkNames(navigation)).toEqual(['Collection', 'Decks', 'Catalog'])
    expect(within(navigation).getByRole('link', { name: 'Collection' }).getAttribute('href')).toBe('/cards')
    expect(within(navigation).getByRole('link', { name: 'Decks' }).getAttribute('href')).toBe('/decks')
    expect(within(navigation).getByRole('link', { name: 'Catalog' }).getAttribute('href')).toBe('/catalog/mtg/cards')
    expect(within(navigation).queryByRole('link', { name: 'Home' })).toBeNull()
    expect(within(navigation).queryByRole('link', { name: 'Analytics' })).toBeNull()
    expect(within(navigation).queryByRole('link', { name: 'API Docs' })).toBeNull()
    expect(screen.getAllByRole('navigation', { name: 'Primary Navigation' })).toHaveLength(1)
    expect(screen.getAllByRole('navigation', { name: 'Account' })).toHaveLength(1)
  })

  it('shows Analytics last to a user with the analytics capability', async () => {
    who = 'analyst'
    await renderApp('/')
    await findSignedIn()

    expect(linkNames(primaryNavigation())).toEqual(['Collection', 'Decks', 'Catalog', 'Analytics'])
  })

  it('goes home from the brand, with focus on the page heading', async () => {
    await renderApp('/decks')
    await findSignedIn()

    const brand = within(banner()).getByRole('link', { name: 'Grimoire' })
    expect(brand.getAttribute('href')).toBe('/')
    expect(primaryNavigation().contains(brand)).toBe(false)

    await fireEvent.click(brand)

    await waitFor(() => expect(window.location.pathname).toBe('/'))
    const heading = await screen.findByRole('heading', { level: 1, name: 'Home' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
  })

  it('shows a signed-out visitor the brand, the theme control, and Sign In, with no navigation', async () => {
    who = 'anonymous'
    await renderApp('/')
    // The page offers sign-in only once the session status says no one is signed in. Sign In in
    // the header shows before that, so it does not prove the status arrived.
    await within(screen.getByRole('main')).findByRole('link', { name: 'Access Your Account' })
    const header = banner()
    const signIn = within(header).getByRole('link', { name: 'Sign In' })

    expect(signIn.getAttribute('href')).toBe('/users/log-in')
    expect(within(header).getByRole('link', { name: 'Grimoire' }).getAttribute('href')).toBe('/')
    expect(within(header).getByRole('group', { name: 'Theme' })).toBeTruthy()
    expect(screen.queryByRole('navigation', { name: 'Primary Navigation' })).toBeNull()
    expect(screen.queryByRole('navigation', { name: 'Account' })).toBeNull()
    expect(screen.queryByRole('navigation')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Account' })).toBeNull()
    expect(within(header).getAllByRole('link').map((link) => link.textContent.trim())).toEqual(['Grimoire', 'Sign In'])
  })

  it('carries has-primary-nav exactly while Primary Navigation is rendered', async () => {
    who = 'anonymous'
    await renderApp('/')
    await within(screen.getByRole('main')).findByRole('link', { name: 'Access Your Account' })
    expect(screen.queryByRole('navigation', { name: 'Primary Navigation' })).toBeNull()
    expect(shell().classList.contains('has-primary-nav')).toBe(false)
    cleanup()

    who = 'member'
    await renderApp('/')
    await findSignedIn()
    expect(primaryNavigation()).toBeTruthy()
    expect(shell().classList.contains('has-primary-nav')).toBe(true)

    await pressSignOut()
    await waitFor(() => expect(screen.queryByRole('navigation', { name: 'Primary Navigation' })).toBeNull())
    expect(shell().classList.contains('has-primary-nav')).toBe(false)
  })

  it('marks Decks as the section of a deck workspace and as the page of the deck list', async () => {
    const router = await renderApp(`/decks/${deckId}`)
    await findSignedIn()

    const decks = within(primaryNavigation()).getByRole('link', { name: 'Decks' })
    expect(decks.getAttribute('aria-current')).toBe('true')
    expect(within(primaryNavigation()).getByRole('link', { name: 'Collection' }).hasAttribute('aria-current')).toBe(false)
    expect(within(primaryNavigation()).getByRole('link', { name: 'Catalog' }).hasAttribute('aria-current')).toBe(false)
    expect(screen.getByRole('button', { name: 'Account' }).hasAttribute('data-current')).toBe(false)

    await router.push('/decks')
    await waitFor(() => expect(decks.getAttribute('aria-current')).toBe('page'))
    expect(primaryNavigation().querySelectorAll('[aria-current]')).toHaveLength(1)
  })
})

describe('account menu in the shell', () => {
  it('puts the theme control in the menu for a signed-in user', async () => {
    await renderApp('/')
    await findSignedIn()

    expect(within(banner()).queryByRole('group', { name: 'Theme' })).toBeNull()
    const menu = await openAccountMenu()
    expect(within(menu).getByRole('group', { name: 'Theme' })).toBeTruthy()
    expect(screen.getAllByRole('group', { name: 'Theme' })).toHaveLength(1)
    expect(within(menu).getByText('Signed in as reader@example.test')).toBeTruthy()
  })

  it('shows a member no Admin link in the open menu', async () => {
    await renderApp('/')
    const menu = await openAccountMenu()

    expect(linkNames(menu)).toEqual(['Glossary', 'Engine Coverage', 'API Docs', 'Settings'])
    expect(within(menu).queryByRole('link', { name: 'Admin' })).toBeNull()
    expect(within(menu).getByRole('link', { name: 'API Docs' }).getAttribute('href')).toBe('/api/docs')
    expect(within(menu).getByRole('button', { name: 'Sign Out' })).toBeTruthy()
  })

  it('shows an administrator Admin between API Docs and Settings', async () => {
    who = 'administrator'
    await renderApp('/')
    const menu = await openAccountMenu()

    expect(linkNames(menu)).toEqual(['Glossary', 'Engine Coverage', 'API Docs', 'Admin', 'Settings'])
    expect(within(menu).getByRole('link', { name: 'Admin' }).getAttribute('href')).toBe('/admin')
  })

  it('marks the Account button on the settings page, and Settings in the open menu', async () => {
    await renderApp('/users/settings')
    const button = await findSignedIn()

    await waitFor(() => expect(button.getAttribute('data-current')).toBe('true'))
    expect(button.hasAttribute('aria-current')).toBe(false)
    expect(primaryNavigation().querySelector('[aria-current]')).toBeNull()
    const menu = await openAccountMenu()
    expect(within(menu).getByRole('link', { name: 'Settings' }).getAttribute('aria-current')).toBe('page')
  })

  it('leaves the Account button unmarked on a primary page', async () => {
    await renderApp('/decks')
    const button = await findSignedIn()

    expect(button.hasAttribute('data-current')).toBe(false)
  })

  it('closes the menu and focuses the page heading when Glossary is followed', async () => {
    await renderApp('/')
    const menu = await openAccountMenu()
    const glossary = within(menu).getByRole('link', { name: 'Glossary' })
    glossary.focus()

    await fireEvent.click(glossary)

    const heading = await screen.findByRole('heading', { level: 1, name: 'Glossary' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(window.location.pathname).toBe('/glossary')
    const button = screen.getByRole('button', { name: 'Account' })
    expect(button.getAttribute('aria-expanded')).toBe('false')
    expect(within(menu).queryByRole('link', { name: 'Glossary' })).toBeNull()
    expect(button.getAttribute('data-current')).toBe('true')
  })

  it('signs out through the menu, leaving focus on the page heading and no Account button', async () => {
    await renderApp('/')
    const menu = await openAccountMenu()
    const signOut = within(menu).getByRole('button', { name: 'Sign Out' })
    signOut.focus()

    await fireEvent.click(signOut)

    await waitFor(() => expect(screen.queryByRole('button', { name: 'Account' })).toBeNull())
    const heading = screen.getByRole('heading', { level: 1 })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(screen.queryByRole('navigation', { name: 'Account' })).toBeNull()
    expect(await within(banner()).findByRole('link', { name: 'Sign In' })).toBeTruthy()
  })
})

describe('sign out in the shell', () => {
  it('closes the menu and focuses Account when sign-out fails, so the notice covers nothing', async () => {
    server.use(http.delete(sessionUrl, () => problem(500)))
    await renderApp('/')
    const menu = await openAccountMenu()
    const signOut = within(menu).getByRole('button', { name: 'Sign Out' })
    signOut.focus()

    await fireEvent.click(signOut)

    await screen.findByText('Sign-out did not complete. Try again.')
    const button = screen.getByRole('button', { name: 'Account' })
    await waitFor(() => expect(button.getAttribute('aria-expanded')).toBe('false'))
    await waitFor(() => expect(document.activeElement).toBe(button))
    expect(screen.queryByRole('button', { name: 'Sign Out' })).toBeNull()
  })

  it('marks Sign Out busy while the request is open, and a second press sends nothing', async () => {
    let deletes = 0
    let release = () => {}
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    server.use(
      http.delete(sessionUrl, async () => {
        deletes += 1
        await held
        who = 'anonymous'
        return new HttpResponse(null, { status: 204 })
      }),
    )
    await renderApp('/')
    const menu = await openAccountMenu()
    const signOut = within(menu).getByRole('button', { name: 'Sign Out' })
    expect(signOut.hasAttribute('aria-disabled')).toBe(false)

    await fireEvent.click(signOut)

    await waitFor(() => expect(signOut.getAttribute('aria-disabled')).toBe('true'))
    await waitFor(() => expect(deletes).toBe(1))
    expect(signOut.textContent.trim()).toBe('Sign Out')
    // The second press: the count is read after sign-out completes, when a second request would
    // have been sent.
    await fireEvent.click(signOut)
    // The panel stays open until the session changes.
    expect(signOut.isConnected).toBe(true)

    release()
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Account' })).toBeNull())
    expect(deletes).toBe(1)
  })
})

describe('bottom bar measurement', () => {
  const property = '--bottom-bar-block-size'
  // jsdom has no ResizeObserver and lays nothing out: stand in for both. The observer reports
  // once when it starts observing, as a browser does, and again when a test calls `resizeAll`.
  class ManualResizeObserver {
    static live = new Set<ManualResizeObserver>()
    private readonly callback: () => void
    constructor(callback: () => void) {
      this.callback = callback
    }
    observe(): void {
      ManualResizeObserver.live.add(this)
      this.callback()
    }
    disconnect(): void {
      ManualResizeObserver.live.delete(this)
    }
    static resizeAll(): void {
      for (const observer of ManualResizeObserver.live) {
        observer.callback()
      }
    }
  }
  let navPosition = 'fixed'
  let navHeight = 56.2

  function measured(): string {
    return document.documentElement.style.getPropertyValue(property)
  }

  beforeEach(() => {
    navPosition = 'fixed'
    navHeight = 56.2
    ManualResizeObserver.live.clear()
    vi.stubGlobal('ResizeObserver', ManualResizeObserver)
    const computed = window.getComputedStyle.bind(window)
    vi.spyOn(window, 'getComputedStyle').mockImplementation((element, pseudo) => {
      const style = computed(element, pseudo)
      if (!(element instanceof HTMLElement) || !element.matches('nav[aria-label="Primary Navigation"]')) {
        return style
      }
      return new Proxy(style, {
        get: (target, key) => (key === 'position' ? navPosition : (Reflect.get(target, key) as unknown)),
      })
    })
    const rect = HTMLElement.prototype.getBoundingClientRect
    vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function (this: HTMLElement) {
      return this.matches('nav[aria-label="Primary Navigation"]') ? new DOMRect(0, 788, 390, navHeight) : rect.call(this)
    })
  })
  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('sets the property once the navigation renders, for a user who signs in after the shell mounted', async () => {
    who = 'anonymous'
    await renderApp('/')
    await within(screen.getByRole('main')).findByRole('link', { name: 'Access Your Account' })
    expect(measured()).toBe('')
    expect(bottomBarBlockSize.value).toBeNull()

    who = 'member'
    window.dispatchEvent(new Event('focus'))

    await findSignedIn()
    // The fixed bar's height in whole pixels, rounded up.
    await waitFor(() => expect(measured()).toBe('57px'))
    expect(bottomBarBlockSize.value).toBe(57)
  })

  it('follows the bar as its height changes', async () => {
    await renderApp('/')
    await findSignedIn()
    await waitFor(() => expect(measured()).toBe('57px'))

    navHeight = 80
    ManualResizeObserver.resizeAll()

    expect(measured()).toBe('80px')
    expect(bottomBarBlockSize.value).toBe(80)
  })

  it('leaves the property off while the navigation is not fixed', async () => {
    navPosition = 'static'
    await renderApp('/')
    await findSignedIn()
    await waitFor(() => expect(ManualResizeObserver.live.size).toBe(2))
    expect(measured()).toBe('')
    expect(bottomBarBlockSize.value).toBeNull()

    // The viewport narrows to a phone: the navigation becomes the fixed bar.
    navPosition = 'fixed'
    ManualResizeObserver.resizeAll()
    expect(measured()).toBe('57px')

    navPosition = 'static'
    ManualResizeObserver.resizeAll()
    expect(measured()).toBe('')
    expect(bottomBarBlockSize.value).toBeNull()
  })

  it('removes the property on sign-out', async () => {
    await renderApp('/')
    await findSignedIn()
    await waitFor(() => expect(measured()).toBe('57px'))

    await pressSignOut()

    await waitFor(() => expect(screen.queryByRole('navigation', { name: 'Primary Navigation' })).toBeNull())
    await waitFor(() => expect(measured()).toBe(''))
    expect(bottomBarBlockSize.value).toBeNull()
    // Only the header's observer is left.
    expect(ManualResizeObserver.live.size).toBe(1)
  })

  it('removes the property when the shell unmounts', async () => {
    await renderApp('/')
    await findSignedIn()
    await waitFor(() => expect(measured()).toBe('57px'))

    cleanup()

    expect(measured()).toBe('')
    expect(bottomBarBlockSize.value).toBeNull()
    expect(ManualResizeObserver.live.size).toBe(0)
  })

  it('never sets the property for a shell that stays signed out', async () => {
    who = 'anonymous'
    await renderApp('/')
    await within(screen.getByRole('main')).findByRole('link', { name: 'Access Your Account' })
    ManualResizeObserver.resizeAll()

    expect(measured()).toBe('')
    expect(bottomBarBlockSize.value).toBeNull()
    expect(ManualResizeObserver.live.size).toBe(1)
  })
})

describe('bottom bar styles', () => {
  /** The body of one rule inside the narrow media block of styles.css. */
  function narrowRule(selector: string): string {
    const narrow = styles.slice(styles.indexOf('@media (width <= 34rem) {'))
    const start = narrow.indexOf(`\n  ${selector} {`)
    expect(start, `no rule for ${selector} in the narrow block`).toBeGreaterThan(-1)
    return narrow.slice(start, narrow.indexOf('}', start))
  }

  it('lets a link shrink to its share of the bar and break a long word inside it', () => {
    const link = narrowRule('.primary-nav a')
    expect(link).toMatch(/\n\s+min-width: 0;/u)
    expect(link).toMatch(/\n\s+overflow-wrap: anywhere;/u)
  })

  it('keeps the bar height free for keyboard focus, under a shell that shows the bar', () => {
    expect(narrowRule('html:has(.app-shell.has-primary-nav)')).toMatch(
      /\n\s+scroll-padding-bottom: var\(--bottom-bar-block-size, var\(--bottom-bar-height\)\);/u,
    )
  })
})
