import { cleanup, fireEvent, render, screen, within } from '@testing-library/vue'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { h, nextTick } from 'vue'
import { createMemoryHistory, createRouter, type Router } from 'vue-router'

import { linkNoticeLifetimeMs, noticeLifetimeMs, notices, notify } from '@/shared/notices'

import NoticeStack from './NoticeStack.vue'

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
    second.focus()
    await fireEvent.click(second)
    await settle()
    // The next notice's first control is its action.
    expect(document.activeElement).toBe(within(card('three')).getByRole('button', { name: 'Undo' }))

    await fireEvent.click(dismissButton('three'))
    await settle()
    expect(document.activeElement).toBe(dismissButton('one'))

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

  it('moves focus to the notice that replaced the one holding it', async () => {
    await mountStack()
    notify({ tone: 'success', text: 'Removed Sol Ring from the deck.', key: 'deck-undo', action: undoAction() })
    await settle()
    within(card('Removed Sol Ring from the deck.')).getByRole('button', { name: 'Undo' }).focus()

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

  beforeEach(() => {
    ImmediateResizeObserver.live = 0
    vi.stubGlobal('ResizeObserver', ImmediateResizeObserver)
    vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function (this: HTMLElement) {
      const top = this.dataset['testid'] === 'notice-stack' ? window.innerHeight - 180.2 : 0
      return new DOMRect(0, top, 320, 180.2)
    })
  })
  afterEach(() => {
    vi.restoreAllMocks()
    vi.unstubAllGlobals()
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
