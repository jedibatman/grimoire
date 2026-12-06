import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { defineComponent, h, nextTick, shallowRef } from 'vue'
import { createMemoryHistory, createRouter, type Router } from 'vue-router'

import AccountMenu from './AccountMenu.vue'
import accountMenuSource from './AccountMenu.vue?raw'
import type { MenuItem } from './features'
import { declarations, styleText } from './styleSources'

const page = defineComponent({ render: () => h('p', 'A page') })

const items: readonly MenuItem[] = [
  { kind: 'route', entry: { label: 'Glossary', to: { name: 'glossary' }, visibility: 'signedIn', placement: 'menu', order: 10 } },
  { kind: 'href', link: { label: 'API Docs', href: '/api/docs', visibility: 'signedIn', order: 30 } },
  { kind: 'route', entry: { label: 'Settings', to: { name: 'settings' }, visibility: 'signedIn', placement: 'menu', order: 50 } },
]

interface MenuProps {
  items?: readonly MenuItem[]
  email?: string | null
  signingOut?: boolean
}

let router: Router
/** When set, the items the mounted menu shows; a test replaces it to change them while mounted. */
const liveItems = shallowRef<readonly MenuItem[] | null>(null)
/** When set, whether the mounted menu is signing out; a test replaces it while mounted. */
const liveSigningOut = shallowRef<boolean | null>(null)
let signOuts = 0

/** The menu in a header beside a page with a focusable control, as the shell renders it. */
async function mountMenu(props: MenuProps = {}, path = '/'): Promise<void> {
  signOuts = 0
  router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: page },
      { path: '/glossary', name: 'glossary', component: page },
      { path: '/glossary/:id', name: 'glossary-mechanic', component: page, meta: { navSection: 'glossary' } },
      { path: '/users/settings', name: 'settings', component: page },
    ],
  })
  await router.push(path)
  render(
    () =>
      h('div', [
        h('header', [
          h(AccountMenu, {
            items: liveItems.value ?? props.items ?? items,
            email: props.email === undefined ? 'reader@example.test' : props.email,
            signingOut: liveSigningOut.value ?? props.signingOut ?? false,
            onSignOut: () => {
              signOuts += 1
            },
          }),
        ]),
        h('main', [h('button', { type: 'button' }, 'Outside'), h('p', { 'data-testid': 'plain' }, 'Plain text')]),
      ]),
    { global: { plugins: [router] } },
  )
  await router.isReady()
}

function menu(): HTMLElement {
  return screen.getByRole('navigation', { name: 'Account' })
}

function accountButton(): HTMLElement {
  return within(menu()).getByRole('button', { name: 'Account' })
}

function panel(): HTMLElement | null {
  const id = accountButton().getAttribute('aria-controls')
  return id === null ? null : document.getElementById(id)
}

function openPanel(): HTMLElement {
  const element = panel()
  if (element === null) {
    throw new Error('The account menu is closed.')
  }
  return element
}

async function open(): Promise<HTMLElement> {
  await fireEvent.click(accountButton())
  return openPanel()
}

afterEach(() => {
  cleanup()
  liveItems.value = null
  liveSigningOut.value = null
  vi.restoreAllMocks()
})

describe('account menu', () => {
  it('is a closed disclosure in a navigation named Account', async () => {
    await mountMenu()

    expect(menu().tagName).toBe('NAV')
    expect(menu().getAttribute('data-testid')).toBe('account-menu')
    const button = accountButton()
    expect(button.textContent.trim()).toBe('Account')
    expect(button.getAttribute('aria-expanded')).toBe('false')
    expect(panel()).toBeNull()
    expect(within(menu()).queryByRole('link')).toBeNull()
    expect(within(menu()).queryByRole('button', { name: 'Sign Out' })).toBeNull()
  })

  it('opens on a press, names its panel, and leaves focus on the button', async () => {
    await mountMenu()
    const button = accountButton()
    button.focus()

    await fireEvent.click(button)

    expect(button.getAttribute('aria-expanded')).toBe('true')
    const controlled = button.getAttribute('aria-controls')
    expect(controlled).toBeTruthy()
    expect(document.getElementById(controlled ?? '')).toBe(openPanel())
    expect(menu().contains(openPanel())).toBe(true)
    expect(document.activeElement).toBe(button)

    await fireEvent.click(button)
    expect(button.getAttribute('aria-expanded')).toBe('false')
    expect(panel()).toBeNull()
  })

  it('shows who is signed in, the items in the order passed, the theme control, then Sign Out last', async () => {
    await mountMenu()
    const opened = await open()

    expect(within(opened).getByText('Signed in as reader@example.test')).toBeTruthy()
    const list = within(opened).getByRole('list')
    expect(within(list).getAllByRole('link').map((link) => link.textContent.trim())).toEqual(['Glossary', 'API Docs', 'Settings'])
    const theme = within(opened).getByRole('group', { name: 'Theme' })
    const signOut = within(opened).getByRole('button', { name: 'Sign Out' })

    const follows = (earlier: Element, later: Element) =>
      (earlier.compareDocumentPosition(later) & Node.DOCUMENT_POSITION_FOLLOWING) !== 0
    expect(follows(within(opened).getByText('Signed in as reader@example.test'), list)).toBe(true)
    expect(follows(list, theme)).toBe(true)
    expect(follows(theme, signOut)).toBe(true)
    const controls = [...opened.querySelectorAll('a, button, input')]
    expect(controls.at(-1)).toBe(signOut)
  })

  it('shows no signed-in line without an email', async () => {
    await mountMenu({ email: null })
    const opened = await open()

    expect(opened.textContent).not.toContain('Signed in as')
    expect(within(opened).getAllByRole('link')).toHaveLength(3)
  })

  it('renders an href item as a plain anchor and a route item as a router link', async () => {
    await mountMenu({}, '/glossary')
    const opened = await open()

    const docs = within(opened).getByRole('link', { name: 'API Docs' })
    expect(docs.getAttribute('href')).toBe('/api/docs')
    expect(docs.hasAttribute('aria-current')).toBe(false)
    const glossary = within(opened).getByRole('link', { name: 'Glossary' })
    expect(glossary.getAttribute('href')).toBe('/glossary')
    // Only a router link marks its own route.
    expect(glossary.getAttribute('aria-current')).toBe('page')
    expect(within(opened).getByRole('link', { name: 'Settings' }).hasAttribute('aria-current')).toBe(false)

    // A plain anchor leaves the app: the router does not take the press.
    docs.addEventListener('click', (event) => event.preventDefault())
    await fireEvent.click(docs)
    expect(router.currentRoute.value.fullPath).toBe('/glossary')
    await fireEvent.click(within(opened).getByRole('link', { name: 'Settings' }))
    await waitFor(() => expect(router.currentRoute.value.fullPath).toBe('/users/settings'))
  })

  it('marks an item on a page of its section', async () => {
    await mountMenu({}, '/glossary/flying')
    const opened = await open()

    expect(within(opened).getByRole('link', { name: 'Glossary' }).getAttribute('aria-current')).toBe('true')
    expect(within(opened).getByRole('link', { name: 'Settings' }).hasAttribute('aria-current')).toBe(false)
  })

  it('adds no menu role', async () => {
    await mountMenu()
    await open()

    expect(document.querySelector('[role="menu"], [role="menuitem"], [role="menubar"]')).toBeNull()
  })

  it('closes on Escape from the button and focuses the button', async () => {
    await mountMenu()
    const button = accountButton()
    await open()
    button.focus()

    await fireEvent.keyDown(button, { key: 'Escape' })

    expect(panel()).toBeNull()
    expect(button.getAttribute('aria-expanded')).toBe('false')
    expect(document.activeElement).toBe(button)
  })

  it('closes on Escape from an item and focuses the button', async () => {
    await mountMenu()
    const opened = await open()
    const settings = within(opened).getByRole('link', { name: 'Settings' })
    settings.focus()

    await fireEvent.keyDown(settings, { key: 'Escape' })

    expect(panel()).toBeNull()
    expect(document.activeElement).toBe(accountButton())
  })

  it('closes on a press outside and does not focus the button', async () => {
    await mountMenu()
    await open()

    await fireEvent.pointerDown(screen.getByTestId('plain'))

    expect(panel()).toBeNull()
    expect(document.activeElement).not.toBe(accountButton())
  })

  it('stays open on a press inside', async () => {
    await mountMenu()
    const opened = await open()

    await fireEvent.pointerDown(within(opened).getByText('Signed in as reader@example.test'))
    await fireEvent.pointerDown(accountButton())

    expect(panel()).not.toBeNull()
  })

  it('closes when focus moves to an element outside it', async () => {
    await mountMenu()
    const opened = await open()
    const signOut = within(opened).getByRole('button', { name: 'Sign Out' })
    signOut.focus()

    await fireEvent.focusOut(signOut, { relatedTarget: screen.getByRole('button', { name: 'Outside' }) })

    expect(panel()).toBeNull()
  })

  it('stays open when focus leaves for the window or moves inside it', async () => {
    await mountMenu()
    const opened = await open()
    const signOut = within(opened).getByRole('button', { name: 'Sign Out' })
    signOut.focus()

    // The window lost focus, or a press landed on something that takes no focus.
    await fireEvent.focusOut(signOut, { relatedTarget: null })
    expect(panel()).not.toBeNull()

    await fireEvent.focusOut(signOut, { relatedTarget: within(opened).getByRole('link', { name: 'Settings' }) })
    expect(panel()).not.toBeNull()
    await fireEvent.focusOut(accountButton(), { relatedTarget: within(opened).getByRole('link', { name: 'Glossary' }) })
    expect(panel()).not.toBeNull()
  })

  it('closes on a path change', async () => {
    await mountMenu()
    await open()

    await router.push('/glossary')
    await nextTick()

    expect(panel()).toBeNull()
    expect(accountButton().getAttribute('aria-expanded')).toBe('false')
  })

  it('closes on a query-only change', async () => {
    await mountMenu({}, '/glossary')
    await open()

    await router.push('/glossary?q=flying')
    await nextTick()

    expect(panel()).toBeNull()
  })

  it('moves focus to the button when a followed item changes only the query', async () => {
    await mountMenu({}, '/glossary?q=flying')
    const opened = await open()
    const glossary = within(opened).getByRole('link', { name: 'Glossary' })
    glossary.focus()

    await fireEvent.click(glossary)

    await waitFor(() => expect(router.currentRoute.value.fullPath).toBe('/glossary'))
    await waitFor(() => expect(panel()).toBeNull())
    await waitFor(() => expect(document.activeElement).toBe(accountButton()))
  })

  it('closes and focuses the button when the pressed item is exactly the current address', async () => {
    await mountMenu({}, '/glossary')
    const opened = await open()
    const glossary = within(opened).getByRole('link', { name: 'Glossary' })
    glossary.focus()

    await fireEvent.click(glossary)

    expect(panel()).toBeNull()
    expect(document.activeElement).toBe(accountButton())
    expect(router.currentRoute.value.fullPath).toBe('/glossary')
  })

  it('moves focus to the button when the focused item leaves the open panel', async () => {
    liveItems.value = items
    await mountMenu()
    const opened = await open()
    const settings = within(opened).getByRole('link', { name: 'Settings' })
    settings.focus()

    liveItems.value = items.slice(0, 2)

    await waitFor(() => expect(settings.isConnected).toBe(false))
    await waitFor(() => expect(document.activeElement).toBe(accountButton()))
    expect(panel()).not.toBeNull()
  })

  it('leaves focus alone when an item leaves while another holds focus', async () => {
    liveItems.value = items
    await mountMenu()
    const opened = await open()
    const glossary = within(opened).getByRole('link', { name: 'Glossary' })
    glossary.focus()

    liveItems.value = items.slice(0, 2)

    await waitFor(() => expect(within(opened).queryByRole('link', { name: 'Settings' })).toBeNull())
    await nextTick()
    expect(document.activeElement).toBe(glossary)
  })

  it('closes on Escape while focus is outside it, and focuses the button', async () => {
    await mountMenu()
    await open()
    // A press on the button does not focus it in every browser, so the open menu may not hold focus.
    accountButton().blur()
    expect(document.activeElement).toBe(document.body)

    await fireEvent.keyDown(document.body, { key: 'Escape' })

    expect(panel()).toBeNull()
    expect(document.activeElement).toBe(accountButton())
  })

  it('stays open through the first navigation, and closes on the next', async () => {
    const cold = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: '/', name: 'home', component: page },
        { path: '/glossary', name: 'glossary', component: page },
        { path: '/users/settings', name: 'settings', component: page },
      ],
    })
    // Mounted before the router has navigated anywhere, as the shell is on a cold load.
    render(() => h('header', [h(AccountMenu, { items, email: null, signingOut: false })]), { global: { plugins: [cold] } })
    await open()

    await cold.push('/glossary')
    await cold.isReady()
    await nextTick()
    expect(panel()).not.toBeNull()

    await cold.push('/users/settings')
    await nextTick()
    expect(panel()).toBeNull()
  })

  it('closes and focuses the button when a focused item is followed before the first navigation settles', async () => {
    const cold = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: '/', name: 'home', component: page },
        { path: '/glossary', name: 'glossary', component: page },
        { path: '/users/settings', name: 'settings', component: page },
      ],
    })
    render(() => h('header', [h(AccountMenu, { items, email: null, signingOut: false })]), { global: { plugins: [cold] } })
    const opened = await open()

    const glossary = within(opened).getByRole('link', { name: 'Glossary' })
    glossary.focus()
    await fireEvent.click(glossary)

    await waitFor(() => expect(cold.currentRoute.value.fullPath).toBe('/glossary'))
    expect(panel()).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Account' })))
  })

  it('stops watching the router when it unmounts', () => {
    const cold = createRouter({ history: createMemoryHistory(), routes: [{ path: '/', name: 'home', component: page }] })
    const stop = vi.fn()
    vi.spyOn(cold, 'afterEach').mockReturnValue(stop)
    render(() => h('header', [h(AccountMenu, { items: [], email: null, signingOut: false })]), { global: { plugins: [cold] } })
    expect(stop).not.toHaveBeenCalled()

    cleanup()

    expect(stop).toHaveBeenCalledTimes(1)
  })

  it('closes when the page is hidden, so Back does not restore an open panel', async () => {
    await mountMenu()
    await open()

    window.dispatchEvent(new Event('pagehide'))
    await nextTick()

    expect(panel()).toBeNull()
  })

  it('closes and focuses the button when signing out ends with the menu still there', async () => {
    await mountMenu()
    const opened = await open()
    const signOut = within(opened).getByRole('button', { name: 'Sign Out' })
    signOut.focus()
    liveSigningOut.value = true
    await nextTick()
    expect(panel()).not.toBeNull()

    // Sign-out failed: the shell clears the flag and the menu is still mounted.
    liveSigningOut.value = false
    await nextTick()
    await nextTick()

    expect(panel()).toBeNull()
    expect(document.activeElement).toBe(accountButton())
  })

  it('stops listening to the document and the window when it unmounts', async () => {
    const removedFromDocument = vi.spyOn(document, 'removeEventListener')
    const removedFromWindow = vi.spyOn(window, 'removeEventListener')
    await mountMenu()

    cleanup()

    expect(removedFromDocument.mock.calls.map(([type]) => type).sort()).toEqual(['keydown', 'pointerdown'])
    expect(removedFromWindow.mock.calls.map(([type]) => type)).toEqual(['pagehide'])
  })

  it('does nothing on Escape while closed', async () => {
    await mountMenu()
    const outside = screen.getByRole('button', { name: 'Outside' })
    outside.focus()

    await fireEvent.keyDown(accountButton(), { key: 'Escape' })

    expect(panel()).toBeNull()
    expect(accountButton().getAttribute('aria-expanded')).toBe('false')
    expect(document.activeElement).toBe(outside)
  })

  it('stops listening for outside presses when it unmounts', async () => {
    const added = vi.spyOn(document, 'addEventListener')
    const removed = vi.spyOn(document, 'removeEventListener')
    await mountMenu()
    await open()
    const listener = added.mock.calls.find(([type]) => type === 'pointerdown')?.[1]
    expect(listener).toBeTypeOf('function')

    cleanup()

    expect(removed.mock.calls.some(([type, handler]) => type === 'pointerdown' && handler === listener)).toBe(true)
    await fireEvent.pointerDown(document.body)
  })

  it('limits the panel to the space under the header and scrolls inside it', () => {
    const styles = declarations(styleText(accountMenuSource))
    const maxHeight = styles.filter((declaration) => declaration.property === 'max-height')
    expect(maxHeight.map((declaration) => declaration.value)).toEqual([
      'calc(100dvh - var(--header-block-size, var(--header-height)))',
    ])
    expect(styles.some((declaration) => declaration.property === 'overflow-y' && declaration.value === 'auto')).toBe(true)
  })

  it('emits signOut from Sign Out', async () => {
    await mountMenu()
    const opened = await open()

    await fireEvent.click(within(opened).getByRole('button', { name: 'Sign Out' }))

    expect(signOuts).toBe(1)
    // The panel stays open until the session changes and the shell removes the menu.
    expect(panel()).not.toBeNull()
  })

  it('keeps the Sign Out label and ignores presses while signing out', async () => {
    await mountMenu({ signingOut: true })
    const opened = await open()
    const signOut = within(opened).getByRole('button', { name: 'Sign Out' })

    expect(signOut.getAttribute('aria-disabled')).toBe('true')
    expect(signOut.hasAttribute('disabled')).toBe(false)
    await fireEvent.click(signOut)

    expect(signOuts).toBe(0)
  })

  it('is not marked disabled while idle', async () => {
    await mountMenu()
    const opened = await open()

    expect(within(opened).getByRole('button', { name: 'Sign Out' }).hasAttribute('aria-disabled')).toBe(false)
  })

  it('marks the closed button while the current page is in the menu, without aria-current', async () => {
    await mountMenu({}, '/users/settings')

    const button = accountButton()
    expect(button.getAttribute('data-current')).toBe('true')
    expect(button.hasAttribute('aria-current')).toBe(false)
  })

  it('marks the closed button on a page of an item\'s section', async () => {
    await mountMenu({}, '/glossary/flying')

    expect(accountButton().getAttribute('data-current')).toBe('true')
  })

  it('leaves the button unmarked elsewhere', async () => {
    await mountMenu()

    expect(accountButton().hasAttribute('data-current')).toBe(false)
  })

  it('has no filled button', async () => {
    await mountMenu()
    await open()

    const buttons = [...menu().querySelectorAll('.button')]
    expect(buttons).toHaveLength(2)
    for (const button of buttons) {
      expect(button.classList.contains('button-secondary')).toBe(true)
    }
  })
})
