import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, onTestFinished } from 'vitest'

import { loadRouteViews } from '@/app/routeViews'
import { announcement } from '@/shared/announcer'
import { dismissNotice, notices } from '@/shared/notices'
import { reportPrincipalChanged } from '@/shared/session'

import {
  atraxaDeckId,
  burnDeckId,
  card,
  commander,
  entry,
  entryIds,
  oracle,
  populatedWorkspace,
  report,
  workspace,
} from './testing/fixtures'
import { currentUrl, destroyHistories, problem, renderDeckRoute, resetStore, server, store, writes } from './testing/harness'

const deckPath = `/decks/${atraxaDeckId}`

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['deck'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  resetStore([populatedWorkspace(), workspace({}, { id: burnDeckId, name: 'Mono Red Burn', format: 'modern' })])
})
afterEach(() => {
  cleanup()
  destroyHistories()
  server.resetHandlers()
})
afterAll(() => server.close())

function status(): string {
  return document.querySelector('.deck-status')?.textContent?.trim() ?? ''
}

function reads(path: string): number {
  return store.calls.filter((call) => call.method === 'GET' && call.path === path).length
}

async function openWorkspace(path = deckPath, options: { playtest?: boolean } = {}) {
  const rendered = await renderDeckRoute(path, options)
  await screen.findByRole('heading', { level: 2, name: 'Cards' })
  return rendered
}

type ShownNotice = (typeof notices.value)[number]

function noticeWith(text: string): ShownNotice | undefined {
  return notices.value.find((notice) => notice.text === text)
}

/** Waits for a notice with `text` and checks its tone. These tests mount no shell, so they read the store. */
async function expectNotice(text: string, tone: 'success' | 'failure'): Promise<ShownNotice> {
  return waitFor(() => {
    const shown = noticeWith(text)
    expect(shown).toMatchObject({ tone })
    return shown as ShownNotice
  })
}

function canvas(): HTMLElement {
  return screen.getByRole('region', { name: 'Cards' })
}

async function chooseFromMenu(cardName: string, item: string): Promise<HTMLElement> {
  const button = screen.getByRole('button', { name: `Actions for ${cardName}` })
  await fireEvent.click(button)
  await fireEvent.click(await screen.findByRole('menuitem', { name: item }))
  return button
}

describe('deck workspace states', () => {
  it('shows a loading status, then the deck header, sections, and actions', async () => {
    await renderDeckRoute(deckPath)

    expect(status()).toBe('Loading deck…')
    expect(await screen.findByRole('heading', { level: 1, name: 'Atraxa Superfriends' })).toBeTruthy()
    expect(status()).toBe('')
    expect(screen.getByText('Commander deck · 35 copies')).toBeTruthy()
    const actions = screen.getByRole('navigation', { name: 'Deck actions' })
    expect(within(actions).getByRole('link', { name: 'All decks' }).getAttribute('href')).toBe('/decks')
    expect(within(actions).getByRole('link', { name: 'Edit deck' }).getAttribute('href')).toBe(`${deckPath}/edit`)
    for (const name of ['Command Zone', 'Cards', 'Add Cards', 'Import A Deck List', 'Ownership And Value']) {
      expect(screen.getByRole('heading', { level: 2, name })).toBeTruthy()
    }
  })

  it('shows an empty construction with the empty command zone', async () => {
    resetStore([workspace()])
    await openWorkspace()

    expect(screen.getByRole('heading', { level: 3, name: 'No Cards Yet' })).toBeTruthy()
    expect(screen.getByText('Commander deck · 0 copies')).toBeTruthy()
    expect(screen.getByText(/No commander yet/u)).toBeTruthy()
  })

  it('leaves the command zone out of a non-Commander deck without commanders', async () => {
    await openWorkspace(`/decks/${burnDeckId}`)
    expect(screen.queryByRole('heading', { level: 2, name: 'Command Zone' })).toBeNull()
  })

  it('shows not-found for a deck that is not the owner’s', async () => {
    await renderDeckRoute('/decks/80000000-0000-4000-8000-0000000000aa')

    expect(await screen.findByRole('heading', { level: 1, name: 'Deck Not Found' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Back To Decks' }).getAttribute('href')).toBe('/decks')
    expect(status()).toBe('The deck could not be shown.')
  })

  it('shows not-found for a malformed id without a request', async () => {
    await renderDeckRoute('/decks/not-a-deck')

    expect(await screen.findByRole('heading', { level: 1, name: 'Deck Not Found' })).toBeTruthy()
    expect(store.calls).toEqual([])
  })

  it('shows the deck-unavailable state and checks again', async () => {
    server.use(
      http.get('/app-api/decks/:id', () =>
        problem(503, { type: 'urn:grimoire:problem:decks-unavailable', decksState: 'incompatible' }),
        { once: true },
      ),
    )
    await renderDeckRoute(deckPath)

    expect(await screen.findByRole('heading', { level: 2, name: 'Decks Not Readable' })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 1, name: 'Deck' })).toBeTruthy()
    await fireEvent.click(screen.getByRole('button', { name: 'Check Again' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Atraxa Superfriends' })).toBeTruthy()
  })

  it('shows an unexpected answer with Try Again', async () => {
    server.use(http.get('/app-api/decks/:id', () => HttpResponse.json({ deck: null })))
    await renderDeckRoute(deckPath)

    expect(await screen.findByRole('heading', { level: 2, name: 'Decks Could Not Be Shown' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Try Again' })).toBeTruthy()
  })
})

describe('deck workspace view state', () => {
  it('drops an invalid view or group from the URL and applies the default', async () => {
    const { router } = await openWorkspace(`${deckPath}?view=tiles&group=type`)

    await waitFor(() => expect(currentUrl()).toBe(`${deckPath}?group=type`))
    expect((screen.getByRole('radio', { name: 'Stacks' }) as HTMLInputElement).checked).toBe(true)
    expect((screen.getByLabelText('Group by') as HTMLSelectElement).value).toBe('type')
    // A replace, not a new history entry.
    expect(router.options.history.state['back']).toBeNull()
  })

  it('drops an invalid group and keeps a valid view', async () => {
    await openWorkspace(`${deckPath}?view=grid&group=rarity`)

    await waitFor(() => expect(currentUrl()).toBe(`${deckPath}?view=grid`))
    expect((screen.getByRole('radio', { name: 'Grid' }) as HTMLInputElement).checked).toBe(true)
    expect((screen.getByLabelText('Group by') as HTMLSelectElement).value).toBe('role')
  })

  it('writes a chosen view and group to the URL and regroups the canvas', async () => {
    await openWorkspace()
    const groups = () => within(canvas()).getAllByRole('heading', { level: 3 }).map((heading) => heading.firstChild?.textContent?.trim())
    expect(groups()).toEqual(['Finisher', 'Creature', 'Artifact', 'Land'])

    await fireEvent.click(screen.getByRole('radio', { name: 'List' }))
    await waitFor(() => expect(currentUrl()).toBe(`${deckPath}?view=list`))
    expect(within(canvas()).getByRole('list', { name: 'Sol Ring details' })).toBeTruthy()

    await fireEvent.update(screen.getByLabelText('Group by'), 'section')
    await waitFor(() => expect(currentUrl()).toBe(`${deckPath}?view=list&group=section`))
    expect(groups()).toEqual(['Mainboard', 'Sideboard'])

    await fireEvent.update(screen.getByLabelText('Group by'), 'role')
    await waitFor(() => expect(currentUrl()).toBe(`${deckPath}?view=list`))
    await fireEvent.click(screen.getByRole('radio', { name: 'Stacks' }))
    await waitFor(() => expect(currentUrl()).toBe(deckPath))
  })

  it('shows report facts per card outside the stacks view', async () => {
    await openWorkspace(`${deckPath}?view=grid`)
    const facts = within(canvas()).getByRole('list', { name: 'Craterhoof Behemoth details' })
    expect(within(facts).getByText('Banned')).toBeTruthy()
    expect(within(facts).getByText('0 of 1 owned')).toBeTruthy()
    expect(within(facts).getByText('$20.00')).toBeTruthy()
  })
})

describe('deck workspace playtest link', () => {
  it('links a Commander deck to its playtest when that route is registered', async () => {
    await openWorkspace(deckPath, { playtest: true })
    expect(screen.getByRole('link', { name: 'Playtest' }).getAttribute('href')).toBe(`${deckPath}/playtest`)
  })

  it('leaves the link out while only the catch-all route would match', async () => {
    await openWorkspace()
    expect(screen.queryByRole('link', { name: 'Playtest' })).toBeNull()
  })

  it('leaves the link out of a non-Commander deck', async () => {
    await openWorkspace(`/decks/${burnDeckId}`, { playtest: true })
    expect(screen.queryByRole('link', { name: 'Playtest' })).toBeNull()
  })
})

describe('deck card menu', () => {
  it('opens from the keyboard, moves through items, and returns focus on Escape', async () => {
    await openWorkspace()
    const button = screen.getByRole('button', { name: 'Actions for Sol Ring' })
    expect(button.getAttribute('aria-haspopup')).toBe('menu')
    expect(button.getAttribute('aria-expanded')).toBe('false')

    button.focus()
    await fireEvent.keyDown(button, { key: 'ArrowDown' })
    const menu = await screen.findByRole('menu', { name: 'Actions for Sol Ring' })
    expect(button.getAttribute('aria-expanded')).toBe('true')
    const items = within(menu).getAllByRole('menuitem')
    expect(items.map((item) => item.textContent?.trim())).toEqual([
      'Add one copy',
      'Remove one copy',
      'Set as commander',
      'Remove from deck',
    ])
    await waitFor(() => expect(document.activeElement).toBe(items[0]))
    expect(items[1]?.getAttribute('aria-disabled')).toBe('true')
    const reason = document.getElementById(items[1]?.getAttribute('aria-describedby') ?? '')
    expect(reason?.textContent).toBe('Only one copy is in the deck. Use Remove from deck.')

    await fireEvent.keyDown(menu, { key: 'ArrowDown' })
    expect(document.activeElement).toBe(items[1])
    await fireEvent.keyDown(menu, { key: 'End' })
    expect(document.activeElement).toBe(items[3])
    await fireEvent.keyDown(menu, { key: 'ArrowDown' })
    expect(document.activeElement).toBe(items[0])
    await fireEvent.keyDown(menu, { key: 'ArrowUp' })
    expect(document.activeElement).toBe(items[3])
    await fireEvent.keyDown(menu, { key: 'Home' })
    expect(document.activeElement).toBe(items[0])

    await fireEvent.keyDown(menu, { key: 'Escape' })
    expect(screen.queryByRole('menu')).toBeNull()
    expect(document.activeElement).toBe(button)

    await fireEvent.keyDown(button, { key: 'ArrowUp' })
    await waitFor(() => expect(document.activeElement?.textContent).toContain('Remove from deck'))
    await fireEvent.pointerDown(document.body)
    expect(screen.queryByRole('menu')).toBeNull()
  })

  it('leaves Set as commander out of a non-Commander deck and ignores a disabled item', async () => {
    resetStore([
      workspace(
        { entries: populatedWorkspace().entries, report: populatedWorkspace().report },
        { id: burnDeckId, name: 'Mono Red Burn', format: 'modern' },
      ),
    ])
    await openWorkspace(`/decks/${burnDeckId}`)
    await fireEvent.click(screen.getByRole('button', { name: 'Actions for Sol Ring' }))
    const menu = screen.getByRole('menu')
    expect(within(menu).queryByRole('menuitem', { name: 'Set as commander' })).toBeNull()
    await fireEvent.click(within(menu).getByRole('menuitem', { name: 'Remove one copy' }))
    expect(writes()).toEqual([])
  })

  it('adds and removes one copy with announcements', async () => {
    await openWorkspace()
    const button = await chooseFromMenu('Sol Ring', 'Add one copy')
    expect(document.activeElement).toBe(button)

    await waitFor(() => expect(announcement.value).toBe('Sol Ring: 2 copies. Undo is available in Notices.'))
    await expectNotice('Sol Ring: 2 copies.', 'success')
    expect(writes()).toEqual([{ method: 'PATCH', path: `/app-api/decks/${atraxaDeckId}/entries/${entryIds.solRing}`, body: { quantity: 2 } }])
    await waitFor(() => expect(screen.getByText('Commander deck · 36 copies')).toBeTruthy())

    await chooseFromMenu('Sol Ring', 'Remove one copy')
    await waitFor(() => expect(announcement.value).toBe('Sol Ring: 1 copy. Undo is available in Notices.'))
  })

  it('sets a card as commander', async () => {
    await openWorkspace()
    await chooseFromMenu('Sol Ring', 'Set as commander')

    await waitFor(() => expect(announcement.value).toBe('Sol Ring is now a commander.'))
    await expectNotice('Sol Ring is now a commander.', 'success')
    expect(writes()).toEqual([
      { method: 'POST', path: `/app-api/decks/${atraxaDeckId}/commanders`, body: { oracleCardId: oracle.solRing, catalogPrintId: null, role: null } },
    ])
    const zone = screen.getByRole('region', { name: 'Command Zone' })
    await waitFor(() => expect(within(zone).getByRole('button', { name: 'Remove Sol Ring as commander' })).toBeTruthy())
  })

  it('removes a card after confirmation and moves focus to the next card, then the previous', async () => {
    await openWorkspace()
    const button = await chooseFromMenu('Sol Ring', 'Remove from deck')

    const dialog = screen.getByRole('dialog', { name: 'Remove Sol Ring from the deck?' })
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))
    expect(document.activeElement).toBe(button)
    expect(writes()).toEqual([])

    await chooseFromMenu('Sol Ring', 'Remove from deck')
    const visited = trackFocus()
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Remove' }))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Actions for Forest' })))
    expect(screen.queryByRole('button', { name: 'Actions for Sol Ring' })).toBeNull()
    // Focus goes from the card's menu button to its neighbor without a detour through a heading.
    expect(visited.filter((element) => /^H[1-6]$/u.test(element.tagName))).toEqual([])
    await waitFor(() => expect(announcement.value).toBe('Removed Sol Ring from the deck. Undo is available in Notices.'))
    await expectNotice('Removed Sol Ring from the deck.', 'success')

    await chooseFromMenu('Forest', 'Remove from deck')
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Remove' }))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Actions for Llanowar Elves' })))
  })

  it('moves focus to the Cards heading when the last card leaves', async () => {
    const single = populatedWorkspace()
    single.entries = single.entries.slice(0, 1)
    resetStore([single])
    await openWorkspace()
    await chooseFromMenu('Sol Ring', 'Remove from deck')
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Remove' }))

    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'Cards' })))
    expect(screen.getByRole('heading', { level: 3, name: 'No Cards Yet' })).toBeTruthy()
  })

  it('keeps the dialog open on a conflict with focus on Confirm', async () => {
    server.use(
      http.delete('/app-api/decks/:id/entries/:entryId', () => problem(409, { type: 'urn:grimoire:problem:deck-conflict' })),
    )
    await openWorkspace()
    await chooseFromMenu('Sol Ring', 'Remove from deck')
    const dialog = screen.getByRole('dialog')
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm Remove' }))

    expect((await within(dialog).findByRole('alert')).textContent).toContain('The deck changed while saving. Try again.')
    expect(document.activeElement).toBe(within(dialog).getByRole('button', { name: 'Confirm Remove' }))
    // The dialog shows this failure itself, so no notice repeats it.
    expect(notices.value).toEqual([])
  })

  it('raises the server’s own message when it refuses a copies change', async () => {
    server.use(
      http.patch('/app-api/decks/:id/entries/:entryId', () =>
        problem(400, { type: 'urn:grimoire:problem:validation', errors: { quantity: ['must be at most 1 in Commander'] } }),
      ),
    )
    await openWorkspace()
    await chooseFromMenu('Sol Ring', 'Add one copy')

    await expectNotice('must be at most 1 in Commander', 'failure')
  })

  it('raises the server’s own message when it refuses a commander', async () => {
    server.use(
      http.post('/app-api/decks/:id/commanders', () =>
        problem(400, { type: 'urn:grimoire:problem:validation', errors: { oracleCardId: ['is not a legal commander'] } }),
      ),
    )
    await openWorkspace()
    await chooseFromMenu('Sol Ring', 'Set as commander')

    await expectNotice('is not a legal commander', 'failure')
  })

  it('refreshes and announces a card already gone', async () => {
    await openWorkspace()
    const before = reads(`/app-api/decks/${atraxaDeckId}`)
    const deck = store.decks.get(atraxaDeckId)
    if (deck) {
      deck.entries = deck.entries.filter((entry) => entry.id !== entryIds.solRing)
    }
    await chooseFromMenu('Sol Ring', 'Add one copy')

    await waitFor(() => expect(announcement.value).toBe('That card is no longer in the deck. The deck was refreshed.'))
    await expectNotice('That card is no longer in the deck. The deck was refreshed.', 'failure')
    expect(reads(`/app-api/decks/${atraxaDeckId}`)).toBe(before + 1)
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Actions for Sol Ring' })).toBeNull())
  })

  it('refreshes and announces a concurrent change', async () => {
    server.use(
      http.patch('/app-api/decks/:id/entries/:entryId', () => problem(409, { type: 'urn:grimoire:problem:deck-conflict' })),
    )
    await openWorkspace()
    const before = reads(`/app-api/decks/${atraxaDeckId}`)
    await chooseFromMenu('Sol Ring', 'Add one copy')

    await waitFor(() => expect(announcement.value).toBe('The deck changed while saving. Try again.'))
    await expectNotice('The deck changed while saving. Try again.', 'failure')
    expect(reads(`/app-api/decks/${atraxaDeckId}`)).toBe(before + 1)
  })

  it('raises the caller’s failure text when the server answers something unexpected', async () => {
    server.use(http.patch('/app-api/decks/:id/entries/:entryId', () => HttpResponse.json({ title: 'Boom' }, { status: 500 })))
    await openWorkspace()
    await chooseFromMenu('Sol Ring', 'Add one copy')

    await expectNotice('The card could not be changed. Try again.', 'failure')
    expect(announcement.value).toBe('The card could not be changed. Try again.')
  })

  it('replaces the workspace when the deck is gone', async () => {
    await openWorkspace()
    store.decks.delete(atraxaDeckId)
    await chooseFromMenu('Sol Ring', 'Add one copy')

    expect(await screen.findByRole('heading', { level: 1, name: 'Deck Not Found' })).toBeTruthy()
  })
})

/** Holds every DELETE to `path` until `release`, then answers an unexpected failure. */
function holdFailure(path: string): () => void {
  let release: () => void = () => {}
  const gate = new Promise<void>((resolve) => {
    release = resolve
  })
  server.use(
    http.delete(path, async () => {
      await gate
      return HttpResponse.json({ title: 'Boom' }, { status: 500 })
    }),
  )
  return release
}

/** Records every element that takes focus from now on. */
function trackFocus(): HTMLElement[] {
  const visited: HTMLElement[] = []
  const listener = (event: FocusEvent) => {
    if (event.target instanceof HTMLElement) {
      visited.push(event.target)
    }
  }
  document.addEventListener('focusin', listener)
  onTestFinished(() => document.removeEventListener('focusin', listener))
  return visited
}

describe('deck workspace busy and late answers', () => {
  it('refuses a card action while another change is saving, and says so', async () => {
    let release: () => void = () => {}
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    let patches = 0
    server.use(
      http.patch(
        '/app-api/decks/:id/entries/:entryId',
        async () => {
          patches += 1
          await gate
          return problem(409, { type: 'urn:grimoire:problem:deck-conflict' })
        },
      ),
    )
    await openWorkspace()
    await chooseFromMenu('Sol Ring', 'Add one copy')
    await chooseFromMenu('Forest', 'Add one copy')

    await waitFor(() => expect(announcement.value).toBe('Another change is still saving. Try again in a moment.'))
    await expectNotice('Another change is still saving. Try again in a moment.', 'failure')
    expect(patches).toBe(1)
    release()
    await waitFor(() => expect(announcement.value).toBe('The deck changed while saving. Try again.'))
  })

  it('announces a removal failure that returns after the dialog was cancelled', async () => {
    const release = holdFailure('/app-api/decks/:id/entries/:entryId')
    await openWorkspace()
    await chooseFromMenu('Sol Ring', 'Remove from deck')
    const dialog = screen.getByRole('dialog')
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm Remove' }))
    expect(within(dialog).getByRole('button', { name: /Confirm Remove/u }).textContent).toContain('(working)')
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))
    expect(announcement.value).toBe('')
    release()

    await waitFor(() => expect(announcement.value).toBe('The card could not be removed. Try again.'))
    await expectNotice('The card could not be removed. Try again.', 'failure')
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('announces a commander removal failure that returns after the dialog was cancelled', async () => {
    const release = holdFailure('/app-api/decks/:id/commanders/:commanderId')
    await openWorkspace()
    await fireEvent.click(screen.getByRole('button', { name: "Remove Atraxa, Praetors' Voice as commander" }))
    const dialog = screen.getByRole('dialog', { name: "Remove Atraxa, Praetors' Voice as commander?" })
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm Remove' }))
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))
    expect(announcement.value).toBe('')
    release()

    await waitFor(() => expect(announcement.value).toBe('The commander could not be removed. Try again.'))
    await expectNotice('The commander could not be removed. Try again.', 'failure')
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('refuses to open a commander removal while another is saving', async () => {
    const deck = populatedWorkspace()
    deck.commanders.push(
      commander({
        id: '82000000-0000-4000-8000-000000000002',
        position: 1,
        oracleCardId: oracle.thrasios,
        card: card({ name: 'Thrasios, Triton Hero', displayPrint: null }),
      }),
    )
    resetStore([deck])
    const release = holdFailure('/app-api/decks/:id/commanders/:commanderId')
    await openWorkspace()
    await fireEvent.click(screen.getByRole('button', { name: "Remove Atraxa, Praetors' Voice as commander" }))
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Remove' }))
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel' }))

    await fireEvent.click(screen.getByRole('button', { name: 'Remove Thrasios, Triton Hero as commander' }))
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(announcement.value).toBe('Another change is still saving. Try again in a moment.')
    await expectNotice('Another change is still saving. Try again in a moment.', 'failure')
    release()
    await waitFor(() => expect(announcement.value).toBe('The commander could not be removed. Try again.'))
  })

  it('starts a fresh workspace when the route moves to another deck', async () => {
    const { router } = await openWorkspace()
    await fireEvent.update(screen.getByLabelText('Deck list'), '1 Sol Ring')
    await fireEvent.click(screen.getByRole('button', { name: 'Preview Import' }))
    await screen.findByRole('heading', { name: 'Pending Import Ready' })

    await router.push(`/decks/${burnDeckId}`)
    expect(await screen.findByRole('heading', { level: 1, name: 'Mono Red Burn' })).toBeTruthy()
    expect(screen.queryByRole('heading', { name: 'Pending Import Ready' })).toBeNull()
    expect((screen.getByLabelText('Deck list') as HTMLTextAreaElement).value).toBe('')
  })
})

/** The notices under the key every Undo notice and Undo result shares. */
function undoNotices(): ShownNotice[] {
  return notices.value.filter((notice) => notice.key === 'deck-undo')
}

/** Presses Undo the way the notice stack does: these tests mount no shell. */
async function pressUndo(): Promise<void> {
  const action = undoNotices()[0]?.action
  if (action?.kind !== 'undo') {
    throw new Error('No Undo notice is showing.')
  }
  await action.run()
}

async function removeCard(name: string): Promise<void> {
  await chooseFromMenu(name, 'Remove from deck')
  await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Remove' }))
  await expectNotice(`Removed ${name} from the deck.`, 'success')
}

/** Holds every request `method` sends to `path` until `release`, then lets the store answer. */
function hold(method: 'put' | 'patch', path: string): () => void {
  let release: () => void = () => {}
  const gate = new Promise<void>((resolve) => {
    release = resolve
  })
  server.use(
    http[method](path, async () => {
      await gate
      // No answer here: the request falls through to the store's own handler.
      return undefined
    }),
  )
  return release
}

const entriesPath = '/app-api/decks/:id/entries'

describe('deck undo of a removal', () => {
  it('offers Undo on a notice that stays, under the shared key', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')

    expect(undoNotices()).toHaveLength(1)
    expect(undoNotices()[0]).toMatchObject({
      tone: 'success',
      text: 'Removed Llanowar Elves from the deck.',
      timed: false,
      action: { kind: 'undo' },
    })
    expect(announcement.value).toBe('Removed Llanowar Elves from the deck. Undo is available in Notices.')
  })

  it('puts the removed entry back and says so on a timed notice without an action', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    await waitFor(() => expect(screen.getByText('Commander deck · 33 copies')).toBeTruthy())
    await pressUndo()

    expect(writes().at(-1)).toEqual({
      method: 'PUT',
      path: `/app-api/decks/${atraxaDeckId}/entries`,
      body: { section: 'sideboard', oracleCardId: oracle.llanowar, catalogPrintId: null, quantity: 2 },
    })
    await waitFor(() => expect(screen.getByText('Commander deck · 35 copies')).toBeTruthy())
    expect(undoNotices()).toHaveLength(1)
    expect(undoNotices()[0]).toMatchObject({ tone: 'success', text: 'Restored Llanowar Elves to the deck.', timed: true })
    expect(undoNotices()[0]?.action).toBeUndefined()
    expect(announcement.value).toBe('Restored Llanowar Elves to the deck.')
  })

  it('keeps the canvas busy while Undo is saving', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    const release = hold('put', entriesPath)
    const pressed = pressUndo()
    await chooseFromMenu('Forest', 'Add one copy')

    await expectNotice('Another change is still saving. Try again in a moment.', 'failure')
    expect(writes().filter((call) => call.method === 'PATCH')).toEqual([])
    release()
    await pressed
    await expectNotice('Restored Llanowar Elves to the deck.', 'success')
  })

  it('refuses Undo while another change is saving, and keeps the Undo notice', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    const release = hold('patch', `${entriesPath}/:entryId`)
    await chooseFromMenu('Forest', 'Add one copy')
    await pressUndo()

    await expectNotice('Another change is still saving. Try again in a moment.', 'failure')
    expect(writes().filter((call) => call.method === 'PUT')).toEqual([])
    expect(undoNotices()).toHaveLength(1)
    expect(undoNotices()[0]).toMatchObject({ text: 'Removed Llanowar Elves from the deck.', action: { kind: 'undo' } })
    release()
    await expectNotice('Forest: 31 copies.', 'success')
  })

  it('refreshes after a conflict and says the card was not restored, without the retry message', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    server.use(http.put(entriesPath, () => problem(409, { type: 'urn:grimoire:problem:deck-conflict' })))
    const before = reads(`/app-api/decks/${atraxaDeckId}`)
    await pressUndo()

    expect(undoNotices()).toHaveLength(1)
    expect(undoNotices()[0]).toMatchObject({
      tone: 'failure',
      text: 'The deck changed, so Llanowar Elves was not restored. Add it again from Add Cards.',
    })
    expect(undoNotices()[0]?.action).toBeUndefined()
    expect(noticeWith('The deck changed while saving. Try again.')).toBeUndefined()
    expect(reads(`/app-api/decks/${atraxaDeckId}`)).toBe(before + 1)
  })

  it.each([
    ['a validation problem', () => problem(400, { type: 'urn:grimoire:problem:validation', errors: { quantity: ['must be at most 1 in Commander'] } })],
    ['an unexpected answer', () => HttpResponse.json({ title: 'Boom' }, { status: 500 })],
  ] as const)('says the card could not be restored after %s, without a field message', async (_, answer) => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    server.use(http.put(entriesPath, answer))
    await pressUndo()

    expect(notices.value.map((notice) => ({ tone: notice.tone, text: notice.text, key: notice.key }))).toEqual([
      { tone: 'failure', text: 'Llanowar Elves could not be restored. Add it again from Add Cards.', key: 'deck-undo' },
    ])
    expect(notices.value[0]?.action).toBeUndefined()
    expect(screen.queryByText('must be at most 1 in Commander')).toBeNull()
  })

  it.each([
    ['gone', 404, { type: 'urn:grimoire:problem:deck-not-found' }, 'Deck Not Found'],
    ['unavailable', 503, { type: 'urn:grimoire:problem:decks-unavailable', decksState: 'absent' }, 'Decks Not Set Up'],
  ] as const)('shows a deck that is %s and raises no result', async (_, code, body, heading) => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    server.use(http.put(entriesPath, () => problem(code, body)))
    await pressUndo()

    expect((await screen.findAllByRole('heading', { name: heading })).length).toBeGreaterThan(0)
    // The canvas left with the deck, and its Undo notice left with it.
    expect(notices.value).toEqual([])
  })

  it('undoes the second of two removals', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    await removeCard('Sol Ring')
    expect(undoNotices().map((notice) => notice.text)).toEqual(['Removed Sol Ring from the deck.'])
    await pressUndo()

    expect(writes().at(-1)).toEqual({
      method: 'PUT',
      path: `/app-api/decks/${atraxaDeckId}/entries`,
      body: { section: 'mainboard', oracleCardId: oracle.solRing, catalogPrintId: null, quantity: 1 },
    })
    await expectNotice('Restored Sol Ring to the deck.', 'success')
  })

  it('offers no Undo for an entry without a catalog card', async () => {
    const deck = populatedWorkspace()
    deck.entries = [...deck.entries, entry({ id: '81000000-0000-4000-8000-0000000000c0', oracleCardId: oracle.bolt, card: null })]
    resetStore([deck])
    await openWorkspace()
    await removeCard('Unknown card')

    const shown = await expectNotice('Removed Unknown card from the deck.', 'success')
    expect(shown.timed).toBe(true)
    expect(shown.action).toBeUndefined()
    expect(shown.key).toBeUndefined()
    expect(announcement.value).toBe('Removed Unknown card from the deck.')
  })
})

describe('deck undo of a copies change', () => {
  const solRingPath = `/app-api/decks/${atraxaDeckId}/entries/${entryIds.solRing}`

  async function addOneCopy(name: string, text: string): Promise<void> {
    await chooseFromMenu(name, 'Add one copy')
    await expectNotice(text, 'success')
  }

  it('offers Undo on a notice that stays, under the shared key', async () => {
    await openWorkspace()
    await addOneCopy('Sol Ring', 'Sol Ring: 2 copies.')

    expect(undoNotices()).toHaveLength(1)
    expect(undoNotices()[0]).toMatchObject({ tone: 'success', text: 'Sol Ring: 2 copies.', timed: false, action: { kind: 'undo' } })
  })

  it('keeps one Undo notice after a second change, to the same card or another', async () => {
    await openWorkspace()
    await addOneCopy('Sol Ring', 'Sol Ring: 2 copies.')
    await addOneCopy('Sol Ring', 'Sol Ring: 3 copies.')
    expect(undoNotices().map((notice) => notice.text)).toEqual(['Sol Ring: 3 copies.'])

    await addOneCopy('Forest', 'Forest: 31 copies.')
    expect(undoNotices().map((notice) => notice.text)).toEqual(['Forest: 31 copies.'])
    expect(notices.value).toHaveLength(1)
  })

  it('sets the copies back to the number before the last change', async () => {
    await openWorkspace()
    await addOneCopy('Sol Ring', 'Sol Ring: 2 copies.')
    await addOneCopy('Sol Ring', 'Sol Ring: 3 copies.')
    await pressUndo()

    expect(writes().at(-1)).toEqual({ method: 'PATCH', path: solRingPath, body: { quantity: 2 } })
    await waitFor(() => expect(screen.getByText('Commander deck · 36 copies')).toBeTruthy())
    expect(undoNotices()).toHaveLength(1)
    expect(undoNotices()[0]).toMatchObject({ tone: 'success', text: 'Sol Ring: back to 2 copies.', timed: true })
    expect(undoNotices()[0]?.action).toBeUndefined()
    expect(announcement.value).toBe('Sol Ring: back to 2 copies.')
  })

  it('says "1 copy" when Undo leaves one', async () => {
    await openWorkspace()
    await addOneCopy('Sol Ring', 'Sol Ring: 2 copies.')
    await pressUndo()

    expect(writes().at(-1)).toEqual({ method: 'PATCH', path: solRingPath, body: { quantity: 1 } })
    await expectNotice('Sol Ring: back to 1 copy.', 'success')
  })

  it('refreshes and says the card is gone when the entry no longer exists', async () => {
    await openWorkspace()
    await addOneCopy('Sol Ring', 'Sol Ring: 2 copies.')
    const deck = store.decks.get(atraxaDeckId)
    if (deck) {
      deck.entries = deck.entries.filter((candidate) => candidate.id !== entryIds.solRing)
    }
    const before = reads(`/app-api/decks/${atraxaDeckId}`)
    await pressUndo()

    expect(notices.value.map((notice) => ({ tone: notice.tone, text: notice.text, key: notice.key }))).toEqual([
      { tone: 'failure', text: 'That card is no longer in the deck. The deck was refreshed.', key: 'deck-undo' },
    ])
    expect(notices.value[0]?.action).toBeUndefined()
    expect(reads(`/app-api/decks/${atraxaDeckId}`)).toBe(before + 1)
  })

  it('refreshes after a conflict and says the card was not changed back, without the retry message', async () => {
    await openWorkspace()
    await addOneCopy('Sol Ring', 'Sol Ring: 2 copies.')
    server.use(http.patch(`${entriesPath}/:entryId`, () => problem(409, { type: 'urn:grimoire:problem:deck-conflict' })))
    const before = reads(`/app-api/decks/${atraxaDeckId}`)
    await pressUndo()

    expect(notices.value.map((notice) => ({ tone: notice.tone, text: notice.text, key: notice.key }))).toEqual([
      {
        tone: 'failure',
        text: "The deck changed, so Sol Ring was not changed back. Set its copies from the card's menu.",
        key: 'deck-undo',
      },
    ])
    expect(reads(`/app-api/decks/${atraxaDeckId}`)).toBe(before + 1)
  })

  it.each([
    ['a validation problem', () => problem(400, { type: 'urn:grimoire:problem:validation', errors: { quantity: ['must be at most 1 in Commander'] } })],
    ['an unexpected answer', () => HttpResponse.json({ title: 'Boom' }, { status: 500 })],
  ] as const)('says the card could not be changed back after %s', async (_, answer) => {
    await openWorkspace()
    await addOneCopy('Sol Ring', 'Sol Ring: 2 copies.')
    server.use(http.patch(`${entriesPath}/:entryId`, answer))
    await pressUndo()

    expect(notices.value.map((notice) => ({ tone: notice.tone, text: notice.text, key: notice.key }))).toEqual([
      { tone: 'failure', text: "Sol Ring could not be changed back. Set its copies from the card's menu.", key: 'deck-undo' },
    ])
    expect(notices.value[0]?.action).toBeUndefined()
  })

  it('replaces a removal’s Undo notice', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    await addOneCopy('Sol Ring', 'Sol Ring: 2 copies.')

    expect(undoNotices().map((notice) => notice.text)).toEqual(['Sol Ring: 2 copies.'])
  })
})

describe('deck undo withdrawal', () => {
  async function searchAndAdd(): Promise<void> {
    await fireEvent.update(screen.getByLabelText('Card name'), 'bolt')
    await fireEvent.click(screen.getByRole('button', { name: 'Search' }))
    await fireEvent.click(await screen.findByRole('button', { name: 'Add to Mainboard: Lightning Bolt' }))
  }

  it('withdraws the Undo notice when the canvas unmounts', async () => {
    const { router } = await openWorkspace()
    await removeCard('Llanowar Elves')
    expect(undoNotices()).toHaveLength(1)
    await router.push('/decks')

    await screen.findByRole('heading', { level: 1, name: 'Decks' })
    expect(undoNotices()).toEqual([])
  })

  it('withdraws an Undo result when the canvas unmounts', async () => {
    const { router } = await openWorkspace()
    await removeCard('Llanowar Elves')
    await pressUndo()
    expect(undoNotices().map((notice) => notice.text)).toEqual(['Restored Llanowar Elves to the deck.'])
    await router.push('/decks')

    await screen.findByRole('heading', { level: 1, name: 'Decks' })
    expect(undoNotices()).toEqual([])
  })

  it('offers no Undo for a change answered after the canvas unmounted', async () => {
    const { router } = await openWorkspace()
    const release = hold('patch', `${entriesPath}/:entryId`)
    await chooseFromMenu('Sol Ring', 'Add one copy')
    await router.push('/decks')
    await screen.findByRole('heading', { level: 1, name: 'Decks' })
    release()

    const shown = await expectNotice('Sol Ring: 2 copies.', 'success')
    expect(shown.action).toBeUndefined()
    expect(undoNotices()).toEqual([])
  })

  it('raises no Undo result answered after the canvas unmounted', async () => {
    const { router } = await openWorkspace()
    await removeCard('Llanowar Elves')
    const release = hold('put', entriesPath)
    const pressed = pressUndo()
    await router.push('/decks')
    await screen.findByRole('heading', { level: 1, name: 'Decks' })
    release()
    await pressed

    expect(writes().at(-1)?.method).toBe('PUT')
    expect(notices.value).toEqual([])
  })

  it('withdraws the Undo notice when the deck is read again by itself and has changed', async () => {
    const { queryClient } = await openWorkspace()
    await removeCard('Llanowar Elves')
    // Another tab changes the deck; this tab then reads it again, as on window focus.
    const deck = store.decks.get(atraxaDeckId)
    if (deck) {
      deck.entries = [...deck.entries, entry({ id: '81000000-0000-4000-8000-0000000000d0', oracleCardId: oracle.llanowar, section: 'sideboard', quantity: 3 })]
      deck.deckFingerprint = 'deck-fp-another-tab'
    }
    const before = reads(`/app-api/decks/${atraxaDeckId}`)
    await queryClient.invalidateQueries()

    expect(reads(`/app-api/decks/${atraxaDeckId}`)).toBe(before + 1)
    await waitFor(() => expect(undoNotices()).toEqual([]))
  })

  it('keeps the Undo notice when the deck is read again by itself and has not changed', async () => {
    const { queryClient } = await openWorkspace()
    await removeCard('Llanowar Elves')
    const before = reads(`/app-api/decks/${atraxaDeckId}`)
    await queryClient.invalidateQueries()
    await new Promise((resolve) => setTimeout(resolve, 50))

    expect(reads(`/app-api/decks/${atraxaDeckId}`)).toBe(before + 1)
    expect(undoNotices().map((notice) => notice.text)).toEqual(['Removed Llanowar Elves from the deck.'])
    await pressUndo()
    await expectNotice('Restored Llanowar Elves to the deck.', 'success')
  })

  it('withdraws the Undo notice when an import is saved', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    await fireEvent.update(screen.getByLabelText('Deck list'), '1 Sol Ring')
    await fireEvent.click(screen.getByRole('button', { name: 'Preview Import' }))
    await screen.findByRole('heading', { name: 'Pending Import Ready' })
    expect(undoNotices()).toHaveLength(1)
    await fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }))

    await waitFor(() => expect(screen.getByTestId('import-notice').textContent).toContain('Import saved'))
    // The saved deck is stored once focus has moved to the outcome.
    await waitFor(() => expect(undoNotices()).toEqual([]))
  })

  it.each([
    ['a conflict', () => problem(409, { type: 'urn:grimoire:problem:deck-conflict' }), 'The deck changed while saving. Try again.'],
    [
      'a card that is gone',
      () => problem(404, { type: 'urn:grimoire:problem:deck-item-not-found' }),
      'That card is no longer in the deck. The deck was refreshed.',
    ],
  ] as const)('withdraws the Undo notice when a later change meets %s and the deck is read again', async (_, answer, message) => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    server.use(http.patch(`${entriesPath}/:entryId`, answer))
    await chooseFromMenu('Forest', 'Add one copy')

    await expectNotice(message, 'failure')
    expect(undoNotices()).toEqual([])
  })

  it('still raises the result of an Undo whose notice was dismissed while it was saving', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    const release = hold('put', entriesPath)
    const pressed = pressUndo()
    dismissNotice(undoNotices()[0]?.id ?? -1)
    expect(notices.value).toEqual([])
    release()
    await pressed

    await expectNotice('Restored Llanowar Elves to the deck.', 'success')
  })

  it.each([
    ['an Undo', 'put', entriesPath, () => pressUndo()],
    ['a copies change', 'patch', `${entriesPath}/:entryId`, () => chooseFromMenu('Forest', 'Add one copy').then(() => undefined)],
  ] as const)('keeps the answer of %s out of another deck opened while it was saving', async (_, method, path, start) => {
    const { router } = await openWorkspace()
    await removeCard('Llanowar Elves')
    const release = hold(method, path)
    const started = start()
    // Let the press send its request, which the hold keeps unanswered.
    await new Promise((resolve) => setTimeout(resolve, 50))
    await router.push(`/decks/${burnDeckId}`)
    expect(await screen.findByRole('heading', { level: 1, name: 'Mono Red Burn' })).toBeTruthy()
    release()
    await started
    await waitFor(() => expect(writes().at(-1)?.method).toBe(method.toUpperCase()))
    // Give the late answer time to be stored.
    await new Promise((resolve) => setTimeout(resolve, 50))

    expect(screen.getByRole('heading', { level: 1, name: 'Mono Red Burn' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Actions for Forest' })).toBeNull()
    expect(undoNotices()).toEqual([])
  })

  it('withdraws the Undo notice when the signed-in user changes', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    await reportPrincipalChanged()

    expect(undoNotices()).toEqual([])
  })

  it('withdraws the Undo notice when an add from search succeeds, and keeps it when one fails', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    server.use(http.put(entriesPath, () => HttpResponse.json({ title: 'Boom' }, { status: 500 }), { once: true }))
    await searchAndAdd()
    await expectNotice('Lightning Bolt could not be added. Try again.', 'failure')
    expect(undoNotices()).toHaveLength(1)

    await fireEvent.click(screen.getByRole('button', { name: 'Add to Mainboard: Lightning Bolt' }))
    await expectNotice('Added 1 copy of Lightning Bolt to Mainboard.', 'success')
    expect(undoNotices()).toEqual([])
  })

  it('withdraws the Undo notice when a commander change succeeds, and keeps it when one fails', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    server.use(
      http.post('/app-api/decks/:id/commanders', () => HttpResponse.json({ title: 'Boom' }, { status: 500 }), { once: true }),
    )
    await chooseFromMenu('Sol Ring', 'Set as commander')
    await expectNotice('Sol Ring could not be set as commander. Try again.', 'failure')
    expect(undoNotices()).toHaveLength(1)

    await chooseFromMenu('Sol Ring', 'Set as commander')
    await expectNotice('Sol Ring is now a commander.', 'success')
    expect(undoNotices()).toEqual([])
  })

  it('withdraws the Undo notice when a commander is removed', async () => {
    await openWorkspace()
    await removeCard('Llanowar Elves')
    await fireEvent.click(screen.getByRole('button', { name: "Remove Atraxa, Praetors' Voice as commander" }))
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Remove' }))

    await expectNotice("Atraxa, Praetors' Voice is no longer a commander.", 'success')
    expect(undoNotices()).toEqual([])
  })
})

describe('deck command zone', () => {
  it('moves focus to the Cards heading when the last commander of a non-Commander deck leaves', async () => {
    const deck = populatedWorkspace()
    deck.deck = { ...deck.deck, format: 'modern' }
    resetStore([deck])
    await openWorkspace()
    await fireEvent.click(screen.getByRole('button', { name: "Remove Atraxa, Praetors' Voice as commander" }))
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Remove' }))

    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'Cards' })))
    expect(screen.queryByRole('heading', { level: 2, name: 'Command Zone' })).toBeNull()
  })

  it('removes a commander after confirmation and moves focus to the next, then the heading', async () => {
    const deck = populatedWorkspace()
    deck.commanders.push(
      commander({
        id: '82000000-0000-4000-8000-000000000002',
        position: 1,
        oracleCardId: oracle.thrasios,
        card: card({ name: 'Thrasios, Triton Hero', typeLine: 'Legendary Creature — Merfolk Wizard', displayPrint: null }),
      }),
    )
    resetStore([deck])
    await openWorkspace()
    const zone = screen.getByRole('region', { name: 'Command Zone' })
    const names = within(zone).getAllByRole('button').map((button) => button.getAttribute('aria-label'))
    expect(names).toEqual(["Remove Atraxa, Praetors' Voice as commander", 'Remove Thrasios, Triton Hero as commander'])

    await fireEvent.click(within(zone).getByRole('button', { name: "Remove Atraxa, Praetors' Voice as commander" }))
    const dialog = screen.getByRole('dialog', { name: "Remove Atraxa, Praetors' Voice as commander?" })
    const visited = trackFocus()
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm Remove' }))
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Remove Thrasios, Triton Hero as commander' })),
    )
    expect(visited.filter((element) => /^H[1-6]$/u.test(element.tagName))).toEqual([])
    await waitFor(() => expect(announcement.value).toBe("Atraxa, Praetors' Voice is no longer a commander."))
    await expectNotice("Atraxa, Praetors' Voice is no longer a commander.", 'success')

    await fireEvent.click(screen.getByRole('button', { name: 'Remove Thrasios, Triton Hero as commander' }))
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Remove' }))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'Command Zone' })))
    expect(screen.getByText(/No commander yet/u)).toBeTruthy()
  })
})

describe('deck catalog search', () => {
  async function searchFor(text: string) {
    await fireEvent.update(screen.getByLabelText('Card name'), text)
    await fireEvent.click(screen.getByRole('button', { name: 'Search' }))
  }

  it('finds a card and adds it to the chosen section', async () => {
    await openWorkspace()
    await fireEvent.update(screen.getByLabelText('Section'), 'sideboard')
    await fireEvent.update(screen.getByLabelText('Quantity'), '3')
    await searchFor('bolt')

    expect(await screen.findByText('1 card found. Choose one to add to Sideboard.')).toBeTruthy()
    await fireEvent.click(screen.getByRole('button', { name: 'Add to Sideboard: Lightning Bolt' }))

    await waitFor(() => expect(announcement.value).toBe('Added 3 copies of Lightning Bolt to Sideboard.'))
    await expectNotice('Added 3 copies of Lightning Bolt to Sideboard.', 'success')
    expect(writes()).toEqual([
      {
        method: 'PUT',
        path: `/app-api/decks/${atraxaDeckId}/entries`,
        body: { section: 'sideboard', oracleCardId: oracle.bolt, catalogPrintId: null, quantity: 3 },
      },
    ])
    expect(await within(canvas()).findByRole('button', { name: 'Actions for Lightning Bolt' })).toBeTruthy()
  })

  it.each([
    ['replaces the no-print entry already there', null, 'Lightning Bolt in Sideboard set to 3 copies.'],
    ['adds beside an exact-print entry', '84000000-0000-4000-8000-0000000000b0', 'Added 3 copies of Lightning Bolt to Sideboard.'],
  ] as const)('announces an add that %s', async (_, catalogPrintId, message) => {
    const deck = populatedWorkspace()
    deck.entries = [
      ...deck.entries,
      entry({
        id: '81000000-0000-4000-8000-0000000000b0',
        section: 'sideboard',
        oracleCardId: oracle.bolt,
        catalogPrintId,
        quantity: 2,
        card: card({ name: 'Lightning Bolt', manaCost: '{R}', typeLine: 'Instant', manaValue: 1, colorIdentity: ['R'] }),
      }),
    ]
    resetStore([deck])
    await openWorkspace()
    await fireEvent.update(screen.getByLabelText('Section'), 'sideboard')
    await fireEvent.update(screen.getByLabelText('Quantity'), '3')
    await searchFor('bolt')
    await fireEvent.click(await screen.findByRole('button', { name: 'Add to Sideboard: Lightning Bolt' }))

    await waitFor(() => expect(announcement.value).toBe(message))
  })

  it('says when nothing matched', async () => {
    await openWorkspace()
    await searchFor('nothing')
    expect(await screen.findByText('No cards matched “nothing”.')).toBeTruthy()
  })

  it('checks the quantity before sending and shows the server’s field errors', async () => {
    await openWorkspace()
    await searchFor('bolt')
    await fireEvent.update(screen.getByLabelText('Quantity'), '0')
    await fireEvent.click(await screen.findByRole('button', { name: 'Add to Mainboard: Lightning Bolt' }))

    expect(screen.getByText('Enter a whole number of copies, at least 1.')).toBeTruthy()
    expect(document.activeElement).toBe(screen.getByLabelText('Quantity'))
    expect(writes()).toEqual([])

    server.use(
      http.put('/app-api/decks/:id/entries', () =>
        problem(400, { type: 'urn:grimoire:problem:validation', errors: { quantity: ['must be at most 1 in Commander'] } }),
      ),
    )
    await fireEvent.update(screen.getByLabelText('Quantity'), '4')
    await fireEvent.click(screen.getByRole('button', { name: 'Add to Mainboard: Lightning Bolt' }))
    expect(await screen.findByText('must be at most 1 in Commander')).toBeTruthy()
  })

  it('sets a found card as commander and shows a commander refusal', async () => {
    await openWorkspace()
    await searchFor('bolt')
    await fireEvent.click(await screen.findByRole('button', { name: 'Set as commander: Lightning Bolt' }))
    await waitFor(() => expect(announcement.value).toBe('Lightning Bolt is now a commander.'))
    await expectNotice('Lightning Bolt is now a commander.', 'success')

    await fireEvent.click(screen.getByRole('button', { name: 'Set as commander: Lightning Bolt' }))
    expect(await screen.findByText('is already a commander')).toBeTruthy()
  })

  it('shows the catalog as unavailable from the workspace and checks again with the deck', async () => {
    resetStore([{ ...populatedWorkspace(), catalogState: 'absent', report: null }])
    await openWorkspace()
    const notice = screen.getByTestId('catalog-unavailable')
    expect(screen.queryByRole('search')).toBeNull()

    await fireEvent.click(within(notice).getByRole('button', { name: 'Check Again' }))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByTestId('catalog-unavailable')))

    const deck = store.decks.get(atraxaDeckId)
    if (deck) {
      deck.catalogState = 'available'
    }
    await fireEvent.click(within(screen.getByTestId('catalog-unavailable')).getByRole('button', { name: 'Check Again' }))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByLabelText('Card name')))
    expect(screen.queryByTestId('catalog-unavailable')).toBeNull()
  })

  it('shows an unavailable search answer, moves focus to it, and lets the owner search again', async () => {
    server.use(
      http.get(
        '/app-api/catalog/mtg/cards',
        () => problem(503, { type: 'urn:grimoire:problem:catalog-unavailable', catalogState: 'not_ready' }),
        { once: true },
      ),
    )
    await openWorkspace()
    expect(screen.queryByTestId('catalog-unavailable')).toBeNull()
    await searchFor('bolt')

    const notice = await screen.findByTestId('catalog-unavailable')
    await waitFor(() => expect(document.activeElement).toBe(notice))
    await fireEvent.click(within(notice).getByRole('button', { name: 'Check Again' }))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByLabelText('Card name')))
    await searchFor('bolt')
    expect(await screen.findByText('1 card found. Choose one to add to Mainboard.')).toBeTruthy()
  })
})

describe('deck report', () => {
  it('shows ownership, value, curve, colors, and legality', async () => {
    await openWorkspace()
    const panel = screen.getByRole('region', { name: 'Ownership And Value' })
    expect(within(panel).getByText('34 of 34')).toBeTruthy()
    expect(within(panel).getByTestId('deck-value').textContent?.trim()).toBe('$24.50 (partial)')
    expect(within(panel).getByRole('table', { name: 'Mana curve' })).toBeTruthy()
    expect(within(panel).getByRole('table', { name: 'Colors' })).toBeTruthy()
    expect(within(panel).getByRole('table', { name: 'Commander legality' })).toBeTruthy()
    expect(within(panel).queryByTestId('ownership-unknown')).toBeNull()
  })

  it('shows ownership unknown when the collection could not be read', async () => {
    const deck = populatedWorkspace()
    deck.report = report(deck.report?.entries ?? [], {
      totalOwnedQuantity: null,
      totalMissingQuantity: null,
      currentValueUsd: null,
      missingValueUsd: null,
      ownedQuantityWithoutPrice: null,
      missingQuantityWithoutPrice: null,
    })
    resetStore([deck])
    await openWorkspace()
    const panel = screen.getByRole('region', { name: 'Ownership And Value' })

    expect(within(panel).getByTestId('ownership-unknown').textContent).toContain('Ownership unknown.')
    expect(within(panel).getAllByText('Unknown')).toHaveLength(4)
    // Value needs no ownership: 1 × $1.50 + 30 × $0.10 + 1 × $20.00, with 2 unpriced copies.
    expect(within(panel).getByTestId('deck-value').textContent?.trim()).toBe('$24.50 (partial)')
    expect(within(panel).getByRole('table', { name: 'Mana curve' })).toBeTruthy()
    expect(within(panel).getByRole('table', { name: 'Colors' })).toBeTruthy()
    expect(within(panel).getByRole('table', { name: 'Commander legality' })).toBeTruthy()
  })

  it('says the report is unavailable without one', async () => {
    resetStore([{ ...populatedWorkspace(), report: null }])
    await openWorkspace()
    expect(screen.getByText('The report is unavailable while the card catalog cannot be read.')).toBeTruthy()
  })
})
