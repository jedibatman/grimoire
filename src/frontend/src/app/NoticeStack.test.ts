import { cleanup, fireEvent, render, screen, within } from '@testing-library/vue'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { h, nextTick } from 'vue'
import { createMemoryHistory, createRouter, type Router } from 'vue-router'

import { linkNoticeLifetimeMs, noticeLifetimeMs, notices, notify } from '@/shared/notices'

import { setBottomBarBlockSize } from './bottomBar'
import NoticeStack from './NoticeStack.vue'
import noticeStackSource from './NoticeStack.vue?raw'
import { declarations, styleText } from './styleSources'

const page = () => h('p', 'A page')

/** The stack beside a view with a focusable heading and a control, as the shell renders it. */
const shell = () =>
  h('div', [
    h('main', { tabindex: -1 }, [h('h1', { tabindex: -1 }, 'Deck'), h('button', { type: 'button' }, 'Outside')]),
    h(NoticeStack),
  ])

let router: Router
let visibility: DocumentVisibilityState = 'visible'

async function mountStack(): Promise<void> {
  router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', component: page },
      { path: '/cards/:id', name: 'collection-card', component: page },
    ],
  })
  await router.push('/')
  render(shell, { global: { plugins: [router] } })
}

/** Lets watchers, the render, and the dialog observer's callback run. */
async function settle(): Promise<void> {
  for (let turn = 0; turn < 4; turn += 1) {
    await nextTick()
  }
}

async function advance(ms: number): Promise<void> {
  await vi.advanceTimersByTimeAsync(ms)
  await settle()
}

function stack(): HTMLElement | null {
  return screen.queryByRole('region', { name: 'Notices' })
}

function shown(): string[] {
  return notices.value.map((notice) => notice.text)
}

function card(text: string): HTMLElement {
  const element = screen.getByText(text).closest<HTMLElement>('[data-tone]')
  if (element === null) {
    throw new Error(`No notice shows "${text}".`)
  }
  return element
}

function dismissButton(text: string): HTMLElement {
  return within(card(text)).getByRole('button', { name: 'Dismiss' })
}

function outside(): HTMLElement {
  return screen.getByRole('button', { name: 'Outside' })
}

/**
 * Focuses `element` as the keyboard or a pointer press would. jsdom does not track which one moved
 * focus, so the answer to `:focus-visible` is set here.
 */
function focusBy(how: 'keyboard' | 'pointer', element: HTMLElement): void {
  const matches = element.matches.bind(element)
  vi.spyOn(element, 'matches').mockImplementation((selector) =>
    selector === ':focus-visible' ? how === 'keyboard' : matches(selector),
  )
  element.focus()
}

function setVisibility(state: DocumentVisibilityState): void {
  visibility = state
  document.dispatchEvent(new Event('visibilitychange'))
}

function openDialog(): HTMLDialogElement {
  const dialog = document.createElement('dialog')
  document.body.append(dialog)
  dialog.setAttribute('open', '')
  return dialog
}

function undoAction(run: () => Promise<void> = () => Promise.resolve()) {
  return { kind: 'undo' as const, run }
}

beforeEach(() => {
  vi.useFakeTimers()
  visibility = 'visible'
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => visibility })
})
afterEach(() => {
  cleanup()
  document.querySelectorAll('dialog').forEach((dialog) => dialog.remove())
  Reflect.deleteProperty(document, 'visibilityState')
  vi.useRealTimers()
})

describe('the Notices region', () => {
  it('does not render while no notice shows', async () => {
    await mountStack()
    expect(stack()).toBeNull()
    expect(screen.queryByTestId('notice-stack')).toBeNull()

    const id = notify({ tone: 'failure', text: 'Sign-out did not complete. Try again.' })
    await settle()
    expect(stack()).not.toBeNull()
    expect(screen.getByTestId('notice-stack')).toBe(stack())

    await fireEvent.click(dismissButton('Sign-out did not complete. Try again.'))
    await settle()
    expect(notices.value.some((notice) => notice.id === id)).toBe(false)
    expect(stack()).toBeNull()
  })

  it('is named Notices and holds no live region', async () => {
    await mountStack()
    notify({ tone: 'success', text: 'Deck created.' })
    notify({ tone: 'failure', text: 'The deck changed while saving. Try again.' })
    notify({ tone: 'success', text: 'Removed Sol Ring from the deck.', action: undoAction() })
    await settle()

    const region = stack()
    expect(region?.tagName).toBe('SECTION')
    expect(region?.getAttribute('aria-label')).toBe('Notices')
    const live = [region, ...(region?.querySelectorAll('*') ?? [])].filter(
      (element) =>
        element?.hasAttribute('aria-live') === true || ['status', 'alert'].includes(element?.getAttribute('role') ?? ''),
    )
    expect(live).toEqual([])
  })

  it('lists notices oldest first and marks each with its tone', async () => {
    await mountStack()
    notify({ tone: 'success', text: 'Deck created.' })
    notify({ tone: 'failure', text: 'The deck changed while saving. Try again.' })
    await settle()

    const cards = [...(stack()?.querySelectorAll<HTMLElement>('[data-tone]') ?? [])]
    expect(cards.map((element) => element.dataset['tone'])).toEqual(['success', 'failure'])
    expect(cards[0]?.textContent).toContain('Deck created.')
  })
})

describe('lifetimes', () => {
  it('removes a success after its lifetime', async () => {
    await mountStack()
    notify({ tone: 'success', text: 'Deck created.' })
    await settle()

    await advance(noticeLifetimeMs - 1)
    expect(shown()).toEqual(['Deck created.'])
    await advance(1)
    expect(shown()).toEqual([])
    expect(stack()).toBeNull()
  })

  it('removes a success with a link after the longer lifetime', async () => {
    await mountStack()
    notify({
      tone: 'success',
      text: 'Card created successfully.',
      action: { kind: 'link', label: 'View Card', to: { name: 'collection-card', params: { id: '7' } } },
    })
    await settle()

    await advance(noticeLifetimeMs)
    expect(shown()).toEqual(['Card created successfully.'])
    await advance(linkNoticeLifetimeMs - noticeLifetimeMs - 1)
    expect(shown()).toEqual(['Card created successfully.'])
    await advance(1)
    expect(shown()).toEqual([])
  })

  it('never removes a failure, a success that stays, or a notice with Undo', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'failure' })
    notify({ tone: 'success', text: 'stays', stays: true })
    notify({ tone: 'success', text: 'undo', action: undoAction() })
    await settle()

    await advance(linkNoticeLifetimeMs * 6)
    expect(shown()).toEqual(['failure', 'stays', 'undo'])
  })
})

describe('a replaced notice', () => {
  it('gets a fresh timer when a notice with its key replaces it', async () => {
    await mountStack()
    notify({ tone: 'success', text: 'Deck updated.', key: 'deck' })
    await settle()
    await advance(4000)

    notify({ tone: 'success', text: 'Deck created.', key: 'deck' })
    await settle()
    await advance(noticeLifetimeMs - 1)
    expect(shown()).toEqual(['Deck created.'])
    await advance(1)
    expect(shown()).toEqual([])
  })

  it('gets a fresh timer when the same message is raised again', async () => {
    await mountStack()
    notify({ tone: 'success', text: 'Deck updated.' })
    await settle()
    await advance(4000)

    notify({ tone: 'success', text: 'Deck updated.' })
    await settle()
    expect(stack()?.querySelectorAll('[data-tone]')).toHaveLength(1)
    await advance(noticeLifetimeMs - 1)
    expect(shown()).toEqual(['Deck updated.'])
    await advance(1)
    expect(shown()).toEqual([])
  })
})

describe('holding the timers', () => {
  /** Two timed notices, the second raised part-way through the first one's lifetime. */
  async function twoTimed(): Promise<void> {
    await mountStack()
    notify({ tone: 'success', text: 'first' })
    await settle()
    await advance(2000)
    notify({ tone: 'success', text: 'second' })
    await settle()
    await advance(1000)
  }

  /** Every timer was held, and each timed notice now runs its full lifetime again. */
  async function expectFullRestart(): Promise<void> {
    expect(shown()).toEqual(['first', 'second'])
    await advance(noticeLifetimeMs - 1)
    expect(shown()).toEqual(['first', 'second'])
    await advance(1)
    expect(shown()).toEqual([])
  }

  it('holds every timer while the pointer is over the stack', async () => {
    await twoTimed()
    const region = stack() as HTMLElement

    await fireEvent.pointerEnter(region)
    await advance(noticeLifetimeMs * 3)
    expect(shown()).toEqual(['first', 'second'])

    await fireEvent.pointerLeave(region)
    await settle()
    await expectFullRestart()
  })

  it('stops holding the timers when a dismissal by pointer leaves nothing under the pointer', async () => {
    await twoTimed()
    notify({ tone: 'failure', text: 'failed' })
    await settle()
    const region = stack() as HTMLElement
    await fireEvent.pointerEnter(region)

    // The card under the pointer leaves and the pointer does not move, so no pointerleave
    // arrives. jsdom never matches `:hover`, which is what a browser answers here.
    await fireEvent.click(dismissButton('failed'))
    await settle()
    await advance(noticeLifetimeMs)
    expect(shown()).toEqual([])
  })

  it('keeps holding the timers when a notice leaves and the pointer is still over another', async () => {
    await twoTimed()
    notify({ tone: 'failure', text: 'failed' })
    await settle()
    const region = stack() as HTMLElement
    const matches = region.matches.bind(region)
    // jsdom cannot say where the pointer is, so the answer to `:hover` is set here.
    vi.spyOn(region, 'matches').mockImplementation((selector) => (selector === ':hover' ? true : matches(selector)))
    await fireEvent.pointerEnter(region)

    await fireEvent.click(dismissButton('failed'))
    await settle()
    await advance(noticeLifetimeMs * 3)
    expect(shown()).toEqual(['first', 'second'])
  })

  it('holds every timer while focus is inside the stack', async () => {
    await twoTimed()

    dismissButton('second').focus()
    await settle()
    await advance(noticeLifetimeMs * 3)
    expect(shown()).toEqual(['first', 'second'])

    outside().focus()
    await settle()
    await expectFullRestart()
  })

  it('holds every timer while the document is hidden', async () => {
    await twoTimed()

    setVisibility('hidden')
    await settle()
    await advance(noticeLifetimeMs * 3)
    expect(shown()).toEqual(['first', 'second'])

    setVisibility('visible')
    await settle()
    await expectFullRestart()
  })

  it('starts the timer of a notice raised while the document is hidden when it is visible again', async () => {
    await mountStack()
    setVisibility('hidden')
    await settle()
    notify({ tone: 'success', text: 'Deck created.' })
    await settle()

    await advance(noticeLifetimeMs * 3)
    expect(shown()).toEqual(['Deck created.'])

    setVisibility('visible')
    await settle()
    await advance(noticeLifetimeMs - 1)
    expect(shown()).toEqual(['Deck created.'])
    await advance(1)
    expect(shown()).toEqual([])
  })

  it('holds every timer while a dialog is open', async () => {
    await twoTimed()

    const dialog = openDialog()
    await settle()
    await advance(noticeLifetimeMs * 3)
    expect(shown()).toEqual(['first', 'second'])

    dialog.removeAttribute('open')
    await settle()
    await expectFullRestart()
  })

  it('gives a notice a full lifetime more when a dialog opened part-way through and closed after it would have ended', async () => {
    await mountStack()
    notify({ tone: 'success', text: 'Deck created.' })
    await settle()
    await advance(3000)

    const dialog = openDialog()
    await settle()
    await advance(noticeLifetimeMs)
    expect(shown()).toEqual(['Deck created.'])

    // A dialog that leaves the document is closed too.
    dialog.remove()
    await settle()
    await advance(noticeLifetimeMs - 1)
    expect(shown()).toEqual(['Deck created.'])
    await advance(1)
    expect(shown()).toEqual([])
  })

  it('starts the timer of a notice raised under an open dialog when the dialog closes', async () => {
    await mountStack()
    const dialog = openDialog()
    await settle()
    notify({ tone: 'success', text: 'Card created successfully.' })
    await settle()

    await advance(noticeLifetimeMs * 3)
    expect(shown()).toEqual(['Card created successfully.'])

    dialog.removeAttribute('open')
    await settle()
    await advance(noticeLifetimeMs - 1)
    expect(shown()).toEqual(['Card created successfully.'])
    await advance(1)
    expect(shown()).toEqual([])
  })
})

describe('dismissal', () => {
  it('Dismiss removes its own notice', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'one' })
    notify({ tone: 'failure', text: 'two' })
    await settle()

    await fireEvent.click(dismissButton('one'))
    await settle()
    expect(shown()).toEqual(['two'])
  })

  it('Escape removes the notice that holds focus, and no other', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'one' })
    notify({ tone: 'failure', text: 'two' })
    notify({ tone: 'failure', text: 'three' })
    await settle()

    const button = dismissButton('two')
    button.focus()
    await fireEvent.keyDown(button, { key: 'Escape' })
    await settle()
    expect(shown()).toEqual(['one', 'three'])
  })
})

describe('a warning', () => {
  it('renders with the warning tone, stays past 30 seconds, and has Dismiss', async () => {
    await mountStack()
    notify({ tone: 'warning', text: 'This change was saved.' })
    await settle()

    expect(card('This change was saved.').dataset['tone']).toBe('warning')
    focusBy('pointer', outside())
    await advance(30_000)
    expect(shown()).toEqual(['This change was saved.'])

    await fireEvent.click(dismissButton('This change was saved.'))
    await settle()
    expect(shown()).toEqual([])
  })

  it('is dismissed by Escape while it holds focus', async () => {
    await mountStack()
    notify({ tone: 'warning', text: 'This change was saved.' })
    notify({ tone: 'failure', text: 'other' })
    await settle()

    const button = dismissButton('This change was saved.')
    button.focus()
    await fireEvent.keyDown(button, { key: 'Escape' })
    await settle()
    expect(shown()).toEqual(['other'])
  })

  it('has a stripe in the warning color', () => {
    const rule = /\.notice-card\[data-tone="warning"\]\s*\{([^}]*)\}/u.exec(styleText(noticeStackSource))
    expect(rule).not.toBeNull()
    expect(
      declarations(`.warning-rule { ${rule?.[1] ?? ''} }`).map(({ property, value }) => `${property}: ${value}`),
    ).toEqual(['border-inline-start-color: var(--warning)'])
  })
})

describe('focus', () => {
  it('does not move focus when a notice arrives', async () => {
    await mountStack()
    outside().focus()

    notify({ tone: 'failure', text: 'one' })
    await settle()
    notify({ tone: 'success', text: 'two', action: undoAction() })
    await settle()

    expect(document.activeElement).toBe(outside())
  })

  it('moves focus to the next notice, else the previous, else where focus came from', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'one' })
    notify({ tone: 'failure', text: 'two' })
    notify({ tone: 'success', text: 'three', action: undoAction() })
    await settle()
    outside().focus()

    const second = dismissButton('two')
    focusBy('keyboard', second)
    await fireEvent.click(second)
    await settle()
    // The next notice's first control is its action.
    const undo = within(card('three')).getByRole('button', { name: 'Undo' })
    expect(document.activeElement).toBe(undo)

    focusBy('keyboard', dismissButton('three'))
    await fireEvent.click(dismissButton('three'))
    await settle()
    expect(document.activeElement).toBe(dismissButton('one'))

    focusBy('keyboard', dismissButton('one'))
    await fireEvent.keyDown(dismissButton('one'), { key: 'Escape' })
    await settle()
    expect(stack()).toBeNull()
    expect(document.activeElement).toBe(outside())
  })

  it('moves focus to the view heading when the element focus came from is gone', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'one' })
    await settle()
    const origin = outside()
    origin.focus()
    const button = dismissButton('one')
    button.focus()
    origin.remove()

    await fireEvent.click(button)
    await settle()
    expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1, name: 'Deck' }))
  })

  it('moves focus to main when the element focus came from is gone and the view has no heading', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'one' })
    await settle()
    const origin = outside()
    origin.focus()
    const button = dismissButton('one')
    button.focus()
    origin.remove()
    screen.getByRole('heading', { level: 1 }).remove()

    await fireEvent.click(button)
    await settle()
    expect(document.activeElement).toBe(screen.getByRole('main'))
  })

  it('returns focus to where it came from, not to a neighbouring notice, after a dismissal by pointer', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'one' })
    notify({ tone: 'success', text: 'two' })
    notify({ tone: 'failure', text: 'three' })
    await settle()
    outside().focus()
    const button = dismissButton('one')
    // A press with a pointer focuses the button without the keyboard focus indicator.
    focusBy('pointer', button)

    await fireEvent.click(button)
    await settle()
    expect(shown()).toEqual(['two', 'three'])
    expect(document.activeElement).toBe(outside())
    // Focus left the stack, so the timed notice is not held.
    await advance(noticeLifetimeMs)
    expect(shown()).toEqual(['three'])
  })

  it('does not scroll the page to where focus returns after a dismissal by pointer', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'one' })
    notify({ tone: 'failure', text: 'two' })
    await settle()
    const origin = outside()
    origin.focus()
    const focus = vi.spyOn(origin, 'focus')

    const first = dismissButton('one')
    focusBy('pointer', first)
    await fireEvent.click(first)
    await settle()
    // A reader who scrolled down and pressed Dismiss stays where they are.
    expect(focus).toHaveBeenLastCalledWith({ preventScroll: true })

    const second = dismissButton('two')
    focusBy('keyboard', second)
    await fireEvent.click(second)
    await settle()
    expect(focus).toHaveBeenLastCalledWith({ preventScroll: false })
    expect(focus).toHaveBeenCalledTimes(2)
  })

  it('forgets where focus came from once focus has left the stack for the page body', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'one' })
    await settle()
    outside().focus()
    const button = dismissButton('one')
    button.focus()
    // Focus leaves to the body, as after a press on the page background.
    button.blur()
    expect(document.activeElement).toBe(document.body)

    focusBy('pointer', button)
    await fireEvent.click(button)
    await settle()
    expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1, name: 'Deck' }))
  })

  it('moves focus to the next notice when the cap removes the timed notice that holds focus', async () => {
    await mountStack()
    notify({ tone: 'success', text: 'one' })
    notify({ tone: 'success', text: 'two' })
    notify({ tone: 'success', text: 'three' })
    await settle()
    focusBy('keyboard', dismissButton('one'))

    notify({ tone: 'success', text: 'four' })
    await settle()
    expect(shown()).toEqual(['two', 'three', 'four'])
    expect(document.activeElement).toBe(dismissButton('two'))
  })

  it('moves focus to the notice that replaced the one holding it', async () => {
    await mountStack()
    notify({ tone: 'success', text: 'Removed Sol Ring from the deck.', key: 'deck-undo', action: undoAction() })
    await settle()
    focusBy('keyboard', within(card('Removed Sol Ring from the deck.')).getByRole('button', { name: 'Undo' }))

    notify({ tone: 'success', text: 'Restored Sol Ring to the deck.', key: 'deck-undo' })
    await settle()
    expect(document.activeElement).toBe(dismissButton('Restored Sol Ring to the deck.'))
  })

  it('leaves focus alone when a notice that does not hold it leaves', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'one' })
    notify({ tone: 'failure', text: 'two' })
    await settle()
    const kept = dismissButton('two')
    kept.focus()

    await fireEvent.click(dismissButton('one'))
    await settle()
    expect(document.activeElement).toBe(kept)
  })
})

describe('actions', () => {
  it('marks Undo aria-disabled while its run is pending and ignores a second press', async () => {
    await mountStack()
    let finish: () => void = () => undefined
    const run = vi.fn(
      () =>
        new Promise<void>((resolve) => {
          finish = resolve
        }),
    )
    notify({ tone: 'success', text: 'Removed Sol Ring from the deck.', action: undoAction(run) })
    await settle()
    const undo = within(card('Removed Sol Ring from the deck.')).getByRole('button', { name: 'Undo' })
    expect(undo.hasAttribute('aria-disabled')).toBe(false)

    await fireEvent.click(undo)
    await settle()
    expect(undo.getAttribute('aria-disabled')).toBe('true')
    expect(undo.textContent?.trim()).toBe('Undo')
    await fireEvent.click(undo)
    expect(run).toHaveBeenCalledTimes(1)

    finish()
    await settle()
    expect(undo.hasAttribute('aria-disabled')).toBe(false)
    // The owner of the action replaces or withdraws the notice; the stack does not.
    expect(shown()).toEqual(['Removed Sol Ring from the deck.'])
  })

  it('dismisses a notice when its link is followed', async () => {
    await mountStack()
    notify({
      tone: 'success',
      text: 'Card created successfully.',
      action: { kind: 'link', label: 'View In Collection', to: { name: 'collection-card', params: { id: '7' } } },
    })
    await settle()
    const link = screen.getByRole('link', { name: 'View In Collection' })
    expect(link.getAttribute('href')).toBe('/cards/7')
    expect(link.classList.contains('text-link')).toBe(true)

    await fireEvent.click(link)
    await settle()
    expect(shown()).toEqual([])
    await vi.waitFor(() => expect(router.currentRoute.value.fullPath).toBe('/cards/7'))
  })

  it.each([
    ['Control', { ctrlKey: true }],
    ['Command', { metaKey: true }],
    ['Shift', { shiftKey: true }],
    ['Alt', { altKey: true }],
    ['the middle button', { button: 1 }],
  ] as const)('keeps a notice whose link is opened elsewhere with %s', async (_, modifier) => {
    await mountStack()
    notify({
      tone: 'success',
      text: 'Card created successfully.',
      action: { kind: 'link', label: 'View Card', to: { name: 'collection-card', params: { id: '7' } } },
    })
    await settle()

    // The page stays where it is, so the notice still has something to say.
    await fireEvent.click(screen.getByRole('link', { name: 'View Card' }), modifier)
    await settle()
    expect(shown()).toEqual(['Card created successfully.'])
    expect(router.currentRoute.value.fullPath).toBe('/')
  })

  it('describes Dismiss and Undo by the notice text', async () => {
    await mountStack()
    notify({ tone: 'success', text: 'Removed Sol Ring from the deck.', action: undoAction() })
    notify({ tone: 'failure', text: 'The deck changed while saving. Try again.' })
    await settle()

    for (const text of ['Removed Sol Ring from the deck.', 'The deck changed while saving. Try again.']) {
      for (const button of within(card(text)).getAllByRole('button')) {
        const described = document.getElementById(button.getAttribute('aria-describedby') ?? '')
        expect(described?.textContent?.trim()).toBe(text)
      }
    }
    expect(within(card('Removed Sol Ring from the deck.')).getAllByRole('button').map((button) => button.textContent?.trim())).toEqual([
      'Undo',
      'Dismiss',
    ])
  })

  it('has no filled button', async () => {
    await mountStack()
    notify({ tone: 'success', text: 'Removed Sol Ring from the deck.', action: undoAction() })
    notify({ tone: 'success', text: 'Card created successfully.', action: { kind: 'link', label: 'View Card', to: '/cards/7' } })
    notify({ tone: 'failure', text: 'The deck changed while saving. Try again.' })
    await settle()

    const filled = [...(stack()?.querySelectorAll('.button') ?? [])].filter(
      (control) => !control.classList.contains('button-secondary'),
    )
    expect(filled).toEqual([])
    expect(stack()?.querySelectorAll('.button.button-secondary')).toHaveLength(4)
  })
})

describe('arrival', () => {
  it('runs the enter transition for the notice that makes the stack appear', async () => {
    await mountStack()
    notify({ tone: 'success', text: 'one' })
    await settle()

    // The transition is stubbed in tests; the stub carries the props the stack passes.
    expect(stack()?.querySelector('transition-group-stub')?.getAttribute('appear')).toBe('true')
  })
})

describe('a stack taller than the viewport', () => {
  it('scrolls to its end when a notice is added, so the newest shows', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'one' })
    await settle()
    const region = stack() as HTMLElement
    // jsdom lays nothing out: give the region a content height.
    Object.defineProperty(region, 'scrollHeight', { configurable: true, value: 900 })
    region.scrollTop = 0

    notify({ tone: 'failure', text: 'two' })
    await settle()
    expect(region.scrollTop).toBe(900)

    region.scrollTop = 120
    await fireEvent.click(dismissButton('one'))
    await settle()
    expect(region.scrollTop).toBe(120)
  })
})

describe('scroll padding', () => {
  // jsdom has no ResizeObserver and lays nothing out: stand in for both.
  class ImmediateResizeObserver {
    static live = 0
    private readonly callback: () => void
    constructor(callback: () => void) {
      this.callback = callback
    }
    observe(): void {
      ImmediateResizeObserver.live += 1
      this.callback()
    }
    disconnect(): void {
      ImmediateResizeObserver.live -= 1
    }
  }

  /** How far the stack's bottom edge sits above the bottom of the viewport: the bar's height. */
  let raisedBy = 0

  beforeEach(() => {
    ImmediateResizeObserver.live = 0
    raisedBy = 0
    vi.stubGlobal('ResizeObserver', ImmediateResizeObserver)
    vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function (this: HTMLElement) {
      const top = this.dataset['testid'] === 'notice-stack' ? window.innerHeight - 180.2 - raisedBy : 0
      return new DOMRect(0, top, 320, 180.2)
    })
  })
  afterEach(() => {
    setBottomBarBlockSize(null)
    vi.restoreAllMocks()
    vi.unstubAllGlobals()
  })

  it('sits above the bottom bar while one shows, and is no taller than the space above it', () => {
    const source = styleText(noticeStackSource)
    const stackStyles = declarations(source).filter(
      (declaration) => declaration.property === 'bottom' || declaration.property === 'max-height',
    )
    expect(stackStyles.map(({ media, property, value }) => `${media ?? 'any width'} | ${property}: ${value}`)).toEqual([
      'any width | bottom: env(safe-area-inset-bottom)',
      'any width | max-height: calc(100dvh - env(safe-area-inset-bottom))',
      '(width <= 34rem) | bottom: var(--bottom-bar-block-size, var(--bottom-bar-height))',
      '(width <= 34rem) | max-height: calc(100dvh - var(--bottom-bar-block-size, var(--bottom-bar-height)))',
    ])
    // Only under a shell that renders the primary links, which is the state the bar shows in.
    expect(source).toMatch(/@media \(width <= 34rem\) \{\s*\.app-shell\.has-primary-nav \.notice-stack \{/u)
  })

  it('measures the padding again when the bottom bar changes height, without a resize of the stack', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'Sign-out did not complete. Try again.' })
    await settle()
    const root = document.documentElement
    expect(root.style.getPropertyValue('scroll-padding-bottom')).toBe('181px')

    // The bar appears: the stack moves up by its height and keeps its size, so no resize fires.
    raisedBy = 57
    setBottomBarBlockSize(57)
    await settle()
    expect(root.style.getPropertyValue('scroll-padding-bottom')).toBe('238px')

    raisedBy = 0
    setBottomBarBlockSize(null)
    await settle()
    expect(root.style.getPropertyValue('scroll-padding-bottom')).toBe('181px')
  })

  it('leaves the padding alone when the bottom bar changes height with no notice showing', async () => {
    await mountStack()
    setBottomBarBlockSize(57)
    await settle()
    expect(document.documentElement.style.getPropertyValue('scroll-padding-bottom')).toBe('')
  })

  it('pads the bottom of the page by the space the stack covers while notices show, and not after', async () => {
    await mountStack()
    const root = document.documentElement
    expect(root.style.getPropertyValue('scroll-padding-bottom')).toBe('')

    notify({ tone: 'failure', text: 'Sign-out did not complete. Try again.' })
    await settle()
    expect(root.style.getPropertyValue('scroll-padding-bottom')).toBe('181px')
    expect(ImmediateResizeObserver.live).toBe(1)

    await fireEvent.click(dismissButton('Sign-out did not complete. Try again.'))
    await settle()
    expect(stack()).toBeNull()
    expect(root.style.getPropertyValue('scroll-padding-bottom')).toBe('')
    expect(ImmediateResizeObserver.live).toBe(0)
  })

  it('removes the padding when the stack unmounts with a notice showing', async () => {
    await mountStack()
    notify({ tone: 'failure', text: 'Sign-out did not complete. Try again.' })
    await settle()
    expect(document.documentElement.style.getPropertyValue('scroll-padding-bottom')).toBe('181px')

    cleanup()
    expect(document.documentElement.style.getPropertyValue('scroll-padding-bottom')).toBe('')
  })
})
