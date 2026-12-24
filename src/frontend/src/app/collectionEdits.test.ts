import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { CollectionCardSummary, CollectionCardWrite } from '@/api'
import { clearNotices, notices } from '@/shared/notices'
import { hasUnsavedWork } from '@/shared/unsavedWork'

import AppShell from './AppShell.vue'
import { filterOptions, individualPrint, print, searchPage, summary } from './catalogFixtures'
import {
  boltGroupId,
  boltPrintId,
  collectionCard,
  collectionPrint,
  createResponse,
  itemResponse,
  listResponse,
  manualCard,
  ownedCountsHandler,
  pikachuGroupId,
} from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews, loadShellSlots } from './routeViews'

const cardsUrl = '/app-api/collection/cards'
const cardUrl = '/app-api/collection/cards/:id'
const m10PrintId = '0c5a3f9e-8a4d-4b1c-9f63-2f0a3d7e5b22'
const ownerId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const printChanged = "This card's printing changed in another window, so nothing was saved. Check the form, then save again."

let groups: CollectionCardSummary[] = []
/** The body of every write, in order. */
let writes: unknown[] = []
/** The name of every product event, in order. */
let events: unknown[] = []
/** The app's query cache, for a test that checks what stays in it. */
let client: QueryClient
/** How many times an item was read. */
let reads = 0
/** While set, an item read waits for it before answering. */
let holdItem: Promise<void> | null = null
/** While set, an update waits for it before answering. */
let holdUpdate: Promise<void> | null = null

function problem(status: number, type: string, extra: Record<string, unknown> = {}) {
  return HttpResponse.json(
    { type: `urn:grimoire:problem:${type}`, title: 'Problem', status, ...extra },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

function identity(group: CollectionCardSummary): string {
  return JSON.stringify([group.catalog_print_id, group.game, group.name, group.finish, group.condition, group.notes])
}

/** Resizes the group, writes its details, and combines it with a group it now matches, as the server does. */
function update(group: CollectionCardSummary, { quantity, ...details }: CollectionCardWrite): CollectionCardSummary {
  const changed = { ...group, ...details, copy_count: quantity ?? 0 } as CollectionCardSummary
  const matching = groups.filter((other) => other.id !== group.id && identity(other) === identity(changed))
  changed.copy_count += matching.reduce((sum, other) => sum + other.copy_count, 0)
  changed.quantity = changed.copy_count
  groups = groups.filter((other) => !matching.includes(other)).map((other) => (other.id === group.id ? changed : other))
  return changed
}

const server = setupServer(
  http.get('/app-api/account/session', () =>
    HttpResponse.json({
      authenticated: true,
      userId: ownerId,
      email: 'collector@example.test',
      recentAuthenticationExpiresAt: null,
      providers: [],
    }),
  ),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.get(cardsUrl, () => HttpResponse.json(listResponse(groups))),
  http.get(cardUrl, async ({ params }) => {
    reads += 1
    await holdItem
    const found = groups.find((group) => group.id === params['id'])
    return found ? HttpResponse.json(itemResponse(found)) : problem(404, 'collection-card-not-found')
  }),
  http.post(cardsUrl, async ({ request }) => {
    writes.push(await request.json())
    return HttpResponse.json(createResponse(manualCard()), { status: 201 })
  }),
  http.patch(cardUrl, async ({ request, params }) => {
    const body = (await request.json()) as { card: CollectionCardWrite }
    writes.push(body)
    await holdUpdate
    const found = groups.find((group) => group.id === params['id'])
    if (!found) {
      return problem(404, 'collection-card-not-found')
    }
    if (!Number.isInteger(body.card.quantity) || (body.card.quantity ?? 0) < 1) {
      return problem(422, 'validation', { errors: { quantity: ['must be greater than 0'] } })
    }
    return HttpResponse.json(update(found, body.card))
  }),
  http.get('/app-api/catalog/mtg/prints/:id', ({ params }) =>
    HttpResponse.json({
      data: individualPrint(
        params['id'] === boltPrintId
          ? print()
          : print({ id: m10PrintId, set_code: 'm10', set_name: 'Magic 2010', available_finishes: ['nonfoil'] }),
      ),
    }),
  ),
  http.post('/app-api/analytics/events', async ({ request }) => {
    events.push(((await request.json()) as { eventName: string }).eventName)
    return new HttpResponse(null, { status: 204 })
  }),
)
const histories: RouterHistory[] = []

await loadRouteViews(['catalog', 'collection', 'collection-card', 'collection-new'])
await loadShellSlots()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  // jsdom does not implement scrolling; the router's scrollBehavior calls it on navigation.
  window.scrollTo = () => {}
})
beforeEach(() => {
  groups = [bolts()]
  writes = []
  events = []
  reads = 0
  holdItem = null
  holdUpdate = null
})
afterEach(() => {
  cleanup()
  clearNotices()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
})
afterAll(() => server.close())

/** Three near mint foil Lightning Bolts in one entry. */
function bolts(overrides: Partial<CollectionCardSummary> = {}): CollectionCardSummary {
  return collectionCard({ copy_count: 3, quantity: 3, ...overrides })
}

async function renderApp(path: string) {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  client = queryClient
  const router = createAppRouter(history, queryClient)
  render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  return router
}

/** Opens the edit form and waits for its fields. */
async function openEdit(id = boltGroupId, query = '') {
  const router = await renderApp(`/cards/${id}/edit${query}`)
  await screen.findByRole('spinbutton', { name: 'Quantity' })
  return router
}

const quantity = () => screen.getByRole('spinbutton', { name: 'Quantity' }) as HTMLInputElement
const condition = () => screen.getByRole('combobox', { name: 'Condition' }) as HTMLSelectElement
const finish = () => screen.getByRole('combobox', { name: 'Finish' }) as HTMLSelectElement
const notes = () => screen.getByRole('textbox', { name: 'Notes' }) as HTMLTextAreaElement
const saveButton = () => screen.getByRole('button', { name: /^Sav/u }) as HTMLButtonElement
const noticeTexts = () => notices.value.map((notice) => notice.text)

/** Presses Save Card as a keyboard or most browsers' pointers do: the button takes focus first. */
async function pressSave(): Promise<void> {
  saveButton().focus()
  await fireEvent.click(saveButton())
}

/** Presses Save Card and answers the dialog it opens. */
async function saveAndAsk(name: string): Promise<HTMLElement> {
  await pressSave()
  return screen.findByRole('dialog', { name })
}

const detail = (dialog: HTMLElement) =>
  document.getElementById(dialog.getAttribute('aria-describedby') ?? '')?.textContent?.trim()

/** Closes the dialog as the browser does on Escape; jsdom has no modal dialogs. */
async function pressEscape(dialog: HTMLElement): Promise<void> {
  if (dialog.dispatchEvent(new Event('cancel', { cancelable: true }))) {
    dialog.removeAttribute('open')
    await fireEvent(dialog, new Event('close'))
  }
}

/**
 * This tab becomes visible again, which refetches the item. A window beside another one stays
 * visible, so returning to it refetches nothing.
 */
function showTab(): void {
  window.dispatchEvent(new Event('visibilitychange'))
}

/** Another user signs in to this browser in another tab, and this window notices when it regains focus. */
function switchUser(): void {
  server.use(
    http.get('/app-api/account/session', () =>
      HttpResponse.json({
        authenticated: true,
        userId: '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5b',
        email: 'other@example.test',
        recentAuthenticationExpiresAt: null,
        providers: [],
      }),
    ),
  )
  window.dispatchEvent(new Event('focus'))
}

/** The text of the elements that describe a control, in order. */
function descriptions(element: HTMLElement): (string | undefined)[] {
  return (element.getAttribute('aria-describedby') ?? '')
    .split(' ')
    .filter((id) => id !== '')
    .map((id) => document.getElementById(id)?.textContent?.trim())
}

async function pause(ms = 50): Promise<void> {
  await new Promise((resolve) => setTimeout(resolve, ms))
}

function held() {
  let release = () => {}
  const promise = new Promise<void>((resolve) => {
    release = resolve
  })
  return { promise, release: () => release() }
}

describe('what an edit covers', () => {
  it('says that an edit applies to every copy, only for an entry with more than one', async () => {
    await openEdit()
    const hint = screen.getByText('Changes here apply to all 3 copies.')
    expect(hint.compareDocumentPosition(quantity()) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    cleanup()

    groups = [bolts({ copy_count: 1_000 })]
    await openEdit()
    expect(screen.getByText('Changes here apply to all 1,000 copies.')).toBeTruthy()
    cleanup()

    groups = [bolts({ copy_count: 1 })]
    await openEdit()
    expect(screen.queryByText(/Changes here apply/u)).toBeNull()
    cleanup()

    await renderApp('/cards/new')
    await screen.findByRole('spinbutton', { name: 'Quantity' })
    expect(screen.queryByText(/Changes here apply/u)).toBeNull()
  })
})

describe('the quantity’s description', () => {
  it('holds the hint about every copy, beside the field’s error', async () => {
    await openEdit()
    expect(descriptions(quantity())).toEqual(['Changes here apply to all 3 copies.'])
    await fireEvent.update(quantity(), '0')
    await pressSave()
    await screen.findByRole('link', { name: 'Quantity: must be greater than 0' })
    expect(descriptions(quantity())).toEqual(['Changes here apply to all 3 copies.', 'must be greater than 0'])
    cleanup()

    groups = [bolts({ copy_count: 1 })]
    await openEdit()
    expect(quantity().getAttribute('aria-describedby')).toBeNull()
  })
})

describe('the form’s subtitle', () => {
  const lede = () => document.querySelector('.collection-header .lede')?.textContent?.trim()

  it('waits for the form, so a catalog card is never called one added by hand', async () => {
    const reading = held()
    holdItem = reading.promise
    await renderApp(`/cards/${boltGroupId}/edit`)
    await screen.findByText('Loading card…')
    expect(lede()).toBeUndefined()
    reading.release()
    await screen.findByRole('spinbutton', { name: 'Quantity' })
    expect(lede()).toBe('The card and printing come from the catalog. You can change everything else here.')
  })

  it.each([
    ['a missing entry', () => problem(404, 'collection-card-not-found'), 'Card Not Found'],
    ['a server error', () => problem(500, 'server-error'), 'Edit Card'],
  ])('is not shown with %s', async (_, answer, heading) => {
    server.use(http.get(cardUrl, answer))
    await renderApp(`/cards/${boltGroupId}/edit`)
    await screen.findByTestId('collection-problem')
    expect(screen.getByRole('heading', { level: 1, name: heading })).toBeTruthy()
    expect(lede()).toBeUndefined()
  })

  it('is not shown when the chosen print is not found', async () => {
    server.use(http.get('/app-api/catalog/mtg/prints/:id', () => problem(404, 'catalog-print-not-found')))
    await renderApp(`/cards/${boltGroupId}/edit?catalog_print_id=${m10PrintId}`)
    expect(await screen.findByRole('heading', { level: 1, name: 'Print Not Found' })).toBeTruthy()
    expect(lede()).toBeUndefined()
  })
})

describe('asking before an edit removes copies', () => {
  it('asks, sends one request with the form’s details only on the named button, and says what it removed', async () => {
    const router = await openEdit()
    await fireEvent.update(quantity(), '1')
    await fireEvent.update(condition(), 'damaged')
    const dialog = await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')

    expect(detail(dialog)).toBe(
      '1 copy stays, with the details on this form. The other 2 are removed, not kept as they were. This cannot be undone.',
    )
    expect(document.activeElement).toBe(within(dialog).getByRole('heading'))
    expect(within(dialog).getAllByRole('button').map((button) => button.textContent?.trim())).toEqual([
      'Remove 2 Copies',
      'Keep Editing',
    ])
    await pause()
    expect(writes).toEqual([])

    await fireEvent.click(within(dialog).getByRole('button', { name: 'Remove 2 Copies' }))
    expect(screen.queryByRole('dialog')).toBeNull()
    // The refetch after the save has finished by the time the notice shows, and the entry holds one copy.
    await waitFor(() => expect(noticeTexts()).toEqual(['Updated Lightning Bolt and removed 2 copies.']))
    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
    expect(writes).toEqual([
      { card: { catalog_print_id: boltPrintId, quantity: 1, finish: 'foil', condition: 'damaged', notes: null } },
    ])
  })

  it('says that the kept copies stay as they are when only the quantity changed', async () => {
    await openEdit()
    await fireEvent.update(quantity(), '2')
    const dialog = await saveAndAsk('Remove 1 of 3 copies of Lightning Bolt?')
    expect(detail(dialog)).toBe('2 copies stay as they are. This cannot be undone.')
    expect(within(dialog).getByRole('button', { name: 'Remove 1 Copy' })).toBeTruthy()
  })

  it('names the entry as it is stored, not as the form renames it', async () => {
    groups = [manualCard({ copy_count: 2 })]
    await openEdit(pikachuGroupId)
    await fireEvent.update(screen.getByRole('textbox', { name: 'Card name' }), 'Raichu')
    await fireEvent.update(quantity(), '1')
    const dialog = await saveAndAsk('Remove 1 of 2 copies of Pikachu?')
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Remove 1 Copy' }))
    await waitFor(() => expect(noticeTexts()).toEqual(['Updated Raichu and removed 1 copy.']))
  })

  it.each(['Escape', 'Keep Editing'])('%s closes it, keeps the form, returns focus, and sends nothing', async (way) => {
    await openEdit()
    await fireEvent.update(quantity(), '1')
    await fireEvent.update(condition(), 'damaged')
    const dialog = await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    if (way === 'Escape') {
      await pressEscape(dialog)
    } else {
      await fireEvent.click(within(dialog).getByRole('button', { name: way }))
    }

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(saveButton())
    expect([quantity().value, condition().value]).toEqual(['1', 'damaged'])
    await pause()
    expect(writes).toEqual([])
    // Saving again asks again.
    await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
  })

  it('asks on Enter in a field too, and returns focus to that field', async () => {
    await openEdit()
    await fireEvent.update(quantity(), '1')
    quantity().focus()
    // Enter in a field submits the form.
    await fireEvent.submit(quantity().form as HTMLFormElement)
    const dialog = await screen.findByRole('dialog', { name: 'Remove 2 of 3 copies of Lightning Bolt?' })
    await pressEscape(dialog)
    expect(document.activeElement).toBe(quantity())
    await pause()
    expect(writes).toEqual([])
  })

  it('returns focus to Save Card in a browser that does not focus a clicked button', async () => {
    await openEdit()
    await fireEvent.update(quantity(), '1')
    expect(document.activeElement).not.toBe(saveButton())
    ;(document.activeElement as HTMLElement | null)?.blur()
    await fireEvent.click(saveButton())
    await fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Keep Editing' }))
    expect(document.activeElement).toBe(saveButton())
  })

  it('returns focus to the field the owner moved to while the entry was read', async () => {
    await openEdit()
    await fireEvent.update(quantity(), '1')
    const reading = held()
    holdItem = reading.promise
    await pressSave()
    await waitFor(() => expect(reads).toBe(2))
    condition().focus()
    reading.release()
    const dialog = await screen.findByRole('dialog', { name: 'Remove 2 of 3 copies of Lightning Bolt?' })
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Keep Editing' }))
    expect(document.activeElement).toBe(condition())
  })

  it('asks for a changed print, whose details the kept copies take', async () => {
    await openEdit(boltGroupId, `?catalog_print_id=${m10PrintId}`)
    expect(quantity().value).toBe('3')
    await fireEvent.update(quantity(), '2')
    const dialog = await saveAndAsk('Remove 1 of 3 copies of Lightning Bolt?')
    expect(detail(dialog)).toBe(
      '2 copies stay, with the details on this form. The other 1 is removed, not kept as it was. This cannot be undone.',
    )
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Remove 1 Copy' }))
    await waitFor(() => expect(writes).toHaveLength(1))
    expect(writes).toEqual([
      { card: { catalog_print_id: m10PrintId, quantity: 2, finish: 'nonfoil', condition: 'near_mint', notes: null } },
    ])
  })
})

describe('an entry that changes in another window', () => {
  it('follows the count while the form is open', async () => {
    await openEdit()
    groups = [bolts({ copy_count: 5 })]
    showTab()
    expect(await screen.findByText('Changes here apply to all 5 copies.')).toBeTruthy()
    // The form still holds the three copies it opened with.
    expect(quantity().value).toBe('3')
  })

  it.each([
    ['with no event here at all', () => {}],
    ['and this window only regains focus', () => window.dispatchEvent(new Event('focus'))],
  ])('compares with what the entry holds when Save is pressed, %s', async (_, comeBack) => {
    await openEdit()
    groups = [bolts({ copy_count: 5 })]
    comeBack()
    await pause()
    expect(reads).toBe(1)
    const dialog = await saveAndAsk('Remove 2 of 5 copies of Lightning Bolt?')
    expect(detail(dialog)).toBe('3 copies stay as they are. This cannot be undone.')
    expect(screen.getByText('Changes here apply to all 5 copies.')).toBeTruthy()
    await pause()
    expect(writes).toEqual([])
  })

  it('says that the kept copies take the form’s details when the entry’s own changed', async () => {
    await openEdit()
    groups = [bolts({ condition: 'damaged' })]
    await fireEvent.update(quantity(), '1')
    const dialog = await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    expect(detail(dialog)).toBe(
      '1 copy stays, with the details on this form. The other 2 are removed, not kept as they were. This cannot be undone.',
    )
  })

  it('does not decide on, or fall back to, a refetch that was already running', async () => {
    await openEdit()
    const older = held()
    let itemReads = 0
    server.use(
      http.get(cardUrl, async () => {
        itemReads += 1
        const answer = itemResponse(groups[0] as CollectionCardSummary)
        if (itemReads === 1) {
          await older.promise
        }
        return HttpResponse.json(answer)
      }),
    )
    showTab()
    await waitFor(() => expect(itemReads).toBe(1))
    groups = [bolts({ copy_count: 5 })]
    const dialog = await saveAndAsk('Remove 2 of 5 copies of Lightning Bolt?')
    older.release()
    await pause()
    expect(screen.getByRole('dialog', { name: 'Remove 2 of 5 copies of Lightning Bolt?' })).toBe(dialog)
    expect(writes).toEqual([])
  })

  describe('that has another print', () => {
    async function expectPrintChanged(): Promise<void> {
      const box = await screen.findByRole('group', { name: 'Card Not Saved' })
      expect(within(box).getByText(printChanged)).toBeTruthy()
      await waitFor(() => expect(document.activeElement).toBe(box))
      await pause()
      expect(screen.queryByRole('dialog')).toBeNull()
      expect(saveButton().textContent?.trim()).toBe('Save Card')
      expect(writes).toEqual([])
    }

    /** The entry's new print, which offers only these finishes. */
    function serveNewPrint(finishes: ('nonfoil' | 'foil' | 'etched')[], overrides: Partial<CollectionCardSummary> = {}): void {
      groups = [bolts({ catalog_print_id: m10PrintId, set_code: 'M10', ...overrides })]
      server.use(
        http.get(cardUrl, () =>
          HttpResponse.json(
            itemResponse(groups[0] as CollectionCardSummary, collectionPrint({ set_name: 'Magic 2010', available_finishes: finishes })),
          ),
        ),
      )
    }

    it('keeps what the owner changed, takes the rest from the entry, says why nothing was saved, and saves next time', async () => {
      const router = await openEdit()
      await fireEvent.update(notes(), 'Water stain')
      groups = [bolts({ catalog_print_id: m10PrintId, copy_count: 4, condition: 'light_played', set_code: 'M10' })]
      await pressSave()
      await expectPrintChanged()
      expect(screen.getByRole('region', { name: 'Catalog print' }).textContent).toContain('M10')
      // An untouched quantity takes the fresh count: the old one would remove a copy.
      expect([quantity().value, condition().value, notes().value]).toEqual(['4', 'light_played', 'Water stain'])
      expect(hasUnsavedWork()).toBe(true)

      await pressSave()
      await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
      expect(writes).toEqual([
        { card: { catalog_print_id: m10PrintId, quantity: 4, finish: 'foil', condition: 'light_played', notes: 'Water stain' } },
      ])
    })

    it('keeps a changed quantity and condition, and asks on the next press', async () => {
      await openEdit()
      await fireEvent.update(quantity(), '1')
      await fireEvent.update(condition(), 'damaged')
      groups = [bolts({ catalog_print_id: m10PrintId, copy_count: 4 })]
      await pressSave()
      await expectPrintChanged()
      expect([quantity().value, condition().value]).toEqual(['1', 'damaged'])
      await saveAndAsk('Remove 3 of 4 copies of Lightning Bolt?')
      expect(screen.queryByRole('group', { name: 'Card Not Saved' })).toBeNull()
      expect(writes).toEqual([])
    })

    it('keeps a changed finish only when the new print offers it', async () => {
      await openEdit()
      await fireEvent.update(finish(), 'nonfoil')
      serveNewPrint(['nonfoil', 'foil'])
      await pressSave()
      await expectPrintChanged()
      expect(finish().value).toBe('nonfoil')
      expect(hasUnsavedWork()).toBe(true)
      cleanup()
      server.resetHandlers()

      groups = [bolts()]
      await openEdit()
      await fireEvent.update(finish(), 'nonfoil')
      serveNewPrint(['etched'], { finish: 'etched' })
      await pressSave()
      await expectPrintChanged()
      expect(finish().value).toBe('etched')
      expect(hasUnsavedWork()).toBe(false)
    })

    it('keeps the changes through a refetch, which stopped no save and says nothing', async () => {
      await openEdit()
      await fireEvent.update(notes(), 'Water stain')
      for (const [printId, copies] of [[m10PrintId, 4], [boltPrintId, 5]] as const) {
        groups = [bolts({ catalog_print_id: printId, copy_count: copies })]
        showTab()
        await waitFor(() => expect(quantity().value).toBe(String(copies)))
        expect(notes().value).toBe('Water stain')
        expect(hasUnsavedWork()).toBe(true)
      }
      expect(screen.queryByRole('group', { name: 'Card Not Saved' })).toBeNull()
      expect(writes).toEqual([])
    })

    it.each([
      ['still removes copies', 4],
      ['would remove nothing', 1],
    ])('closes an open dialog, says why, and sends nothing, when the kept quantity %s', async (_, copies) => {
      await openEdit()
      await fireEvent.update(quantity(), '1')
      await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
      groups = [bolts({ catalog_print_id: m10PrintId, copy_count: copies })]
      showTab()
      await expectPrintChanged()
      expect(quantity().value).toBe('1')
    })

    it('says so too when the address names the entry’s old print, which the form then has to load', async () => {
      await openEdit(boltGroupId, `?catalog_print_id=${boltPrintId}`)
      await fireEvent.update(notes(), 'Water stain')
      groups = [bolts({ catalog_print_id: m10PrintId })]
      await pressSave()
      await expectPrintChanged()
      expect(notes().value).toBe('Water stain')
    })

    it('starts afresh for a print the owner chose, as before', async () => {
      const router = await openEdit()
      await fireEvent.update(notes(), 'Water stain')
      await router.push(`/cards/${boltGroupId}/edit?catalog_print_id=${m10PrintId}`)
      await waitFor(() => expect(finish().value).toBe('nonfoil'))
      expect(notes().value).toBe('')
      expect(screen.queryByRole('group', { name: 'Card Not Saved' })).toBeNull()
    })
  })

  it('follows a refetch while it is open, and the notice counts what was last shown', async () => {
    await openEdit()
    await fireEvent.update(quantity(), '1')
    const dialog = await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    expect(detail(dialog)).toBe('1 copy stays as it is. This cannot be undone.')

    groups = [bolts({ copy_count: 5, condition: 'damaged' })]
    showTab()
    await waitFor(() => expect(screen.getByRole('dialog', { name: 'Remove 4 of 5 copies of Lightning Bolt?' })).toBe(dialog))
    expect(detail(dialog)).toBe(
      '1 copy stays, with the details on this form. The other 4 are removed, not kept as they were. This cannot be undone.',
    )
    expect(writes).toEqual([])
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Remove 4 Copies' }))
    await waitFor(() => expect(noticeTexts()).toEqual(['Updated Lightning Bolt and removed 4 copies.']))
    expect(writes).toHaveLength(1)
  })

  it('closes and sends nothing when a refetch leaves nothing to remove', async () => {
    await openEdit()
    await fireEvent.update(quantity(), '1')
    await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    groups = [bolts({ copy_count: 1 })]
    showTab()
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(document.activeElement).toBe(saveButton())
    expect(quantity().value).toBe('1')
    await pause()
    expect(writes).toEqual([])
  })

  it('leaves with the form when the entry is gone, and sends nothing', async () => {
    await openEdit()
    await fireEvent.update(quantity(), '1')
    await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    groups = []
    showTab()
    const heading = await screen.findByRole('heading', { level: 1, name: 'Card Not Found' })
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(writes).toEqual([])
  })
})

describe('what the dialog announces', () => {
  const status = (dialog: HTMLElement) => within(dialog).getByRole('status')

  it('says a question that changes while it is open, and nothing on opening or after closing', async () => {
    await openEdit()
    await fireEvent.update(quantity(), '1')
    const dialog = await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    await pause()
    expect(status(dialog).textContent?.trim()).toBe('')
    expect(status(dialog).classList.contains('visually-hidden')).toBe(true)

    groups = [bolts({ copy_count: 5 })]
    showTab()
    await waitFor(() => expect(status(dialog).textContent?.trim()).toBe('Remove 4 of 5 copies of Lightning Bolt?'))
    await pressEscape(dialog)
    await pause()
    expect(dialog.querySelector('[role="status"]')?.textContent?.trim()).toBe('')

    // The count changes between two openings: the new question is read from the heading alone.
    groups = [bolts({ copy_count: 6 })]
    expect(await saveAndAsk('Remove 5 of 6 copies of Lightning Bolt?')).toBe(dialog)
    await pause()
    expect(status(dialog).textContent?.trim()).toBe('')
  })

  it('says nothing beside the question of a delete, for one entry after another', async () => {
    groups = [bolts(), manualCard()]
    await renderApp('/cards')
    for (const [name, question] of [
      ['Lightning Bolt', 'Delete all 3 copies of Lightning Bolt?'],
      ['Pikachu', 'Delete 1 copy of Pikachu?'],
    ] as const) {
      await fireEvent.click(await screen.findByRole('button', { name: `Delete ${name}` }))
      const dialog = await screen.findByRole('dialog', { name: question })
      await pause()
      expect(status(dialog).textContent?.trim()).toBe('')
      await fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))
    }
  })
})

describe('when another user signs in before an answer', () => {
  it('leaves nothing of the first user’s entry in the cache, and sends nothing', async () => {
    await openEdit()
    const reading = held()
    holdItem = reading.promise
    await pressSave()
    await waitFor(() => expect(reads).toBe(2))
    switchUser()
    await waitFor(() => expect(client.getQueryCache().findAll({ queryKey: ['collection', ownerId] })).toEqual([]))
    reading.release()
    await pause(100)
    expect(client.getQueryCache().findAll({ queryKey: ['collection', ownerId] })).toEqual([])
    expect(writes).toEqual([])
  })

  it.each([
    ['an edit', `/cards/${boltGroupId}/edit`],
    ['a new card', '/cards/new?game=other'],
  ])('says, records, and opens nothing for %s', async (_, path) => {
    const answering = held()
    server.use(
      http.post(cardsUrl, async ({ request }) => {
        writes.push(await request.json())
        await answering.promise
        return HttpResponse.json(createResponse(bolts()), { status: 201 })
      }),
    )
    holdUpdate = answering.promise
    const router = await renderApp(path)
    await screen.findByRole('spinbutton', { name: 'Quantity' })
    await pressSave()
    await waitFor(() => expect(writes).toHaveLength(1))
    switchUser()
    await waitFor(() => expect(noticeTexts()).toHaveLength(1))
    const before = noticeTexts()
    answering.release()
    await pause(100)
    expect(noticeTexts()).toEqual(before)
    expect(events).toEqual([])
    expect(router.currentRoute.value.fullPath).toBe(path)
  })
})

describe('the read before an edit is sent', () => {
  const notSent = 'The card could not be saved. Check your connection, then try again.'

  it.each([
    ['no answer', () => HttpResponse.error()],
    ['a server error', () => problem(500, 'server-error')],
  ])('sends nothing on %s, keeps the values, and reads again on the next press', async (_, answer) => {
    await openEdit()
    await fireEvent.update(condition(), 'damaged')
    server.use(http.get(cardUrl, answer, { once: true }))
    await pressSave()
    const summary = await screen.findByRole('group', { name: 'Card Not Saved' })
    expect(within(summary).getByText(notSent)).toBeTruthy()
    await waitFor(() => expect(document.activeElement).toBe(summary))
    expect([quantity().value, condition().value]).toEqual(['3', 'damaged'])
    expect(writes).toEqual([])

    await pressSave()
    await waitFor(() => expect(noticeTexts()).toEqual(['Card updated successfully.']))
    expect(writes).toHaveLength(1)
  })

  it('shows Card Not Found when the entry is gone', async () => {
    await openEdit()
    groups = []
    await pressSave()
    expect(await screen.findByRole('heading', { level: 1, name: 'Card Not Found' })).toBeTruthy()
    expect(writes).toEqual([])
  })

  it('shows the collection’s own problem when it is unavailable', async () => {
    await openEdit()
    server.use(http.get(cardUrl, () => problem(503, 'collection-unavailable', { collectionState: 'absent' })))
    await pressSave()
    expect(await screen.findByRole('heading', { level: 2, name: 'Collection Not Set Up' })).toBeTruthy()
    expect(writes).toEqual([])
  })

  it.each([
    ['the list', '/cards'],
    ['another entry’s form', `/cards/${pikachuGroupId}/edit`],
    ['another print for the same entry', `/cards/${boltGroupId}/edit?catalog_print_id=${m10PrintId}`],
  ])('sends nothing when the owner has gone to %s before the answer', async (_, path) => {
    groups = [bolts(), manualCard()]
    const router = await openEdit()
    await fireEvent.update(condition(), 'damaged')
    const reading = held()
    holdItem = reading.promise
    await pressSave()
    await waitFor(() => expect(reads).toBe(2))
    await router.push(path)
    reading.release()
    await pause(100)
    expect(writes).toEqual([])
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(noticeTexts()).toEqual([])
    expect(router.currentRoute.value.fullPath).toBe(path)
  })

  it('does not show one entry’s failed read on another entry’s form', async () => {
    groups = [bolts(), manualCard()]
    const router = await openEdit()
    const reading = held()
    server.use(
      http.get(
        cardUrl,
        async () => {
          reads += 1
          await reading.promise
          return problem(404, 'collection-card-not-found')
        },
        { once: true },
      ),
    )
    await pressSave()
    await waitFor(() => expect(reads).toBe(2))
    await router.push(`/cards/${pikachuGroupId}/edit`)
    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Card name' })).toHaveProperty('value', 'Pikachu'))
    reading.release()
    await pause(100)
    expect(screen.getByRole('heading', { level: 1, name: 'Edit Card' })).toBeTruthy()
    expect(saveButton().textContent?.trim()).toBe('Save Card')
    expect(writes).toEqual([])
  })

  it('ignores a second press', async () => {
    await openEdit()
    await fireEvent.update(condition(), 'damaged')
    const reading = held()
    holdItem = reading.promise
    await pressSave()
    expect(saveButton().getAttribute('aria-disabled')).toBe('true')
    await pressSave()
    await waitFor(() => expect(reads).toBe(2))
    await pause()
    expect(reads).toBe(2)
    reading.release()
    await waitFor(() => expect(noticeTexts()).toEqual(['Card updated successfully.']))
    expect(writes).toHaveLength(1)
  })
})

describe('trying again', () => {
  it('asks after a save that combined entries lost its answer', async () => {
    groups = [bolts({ copy_count: 2 }), bolts({ id: pikachuGroupId, copy_count: 1, condition: 'damaged' })]
    server.use(
      http.patch(
        cardUrl,
        async ({ request }) => {
          const body = (await request.json()) as { card: CollectionCardWrite }
          writes.push(body)
          update(groups[0] as CollectionCardSummary, body.card)
          return HttpResponse.error()
        },
        { once: true },
      ),
    )
    await openEdit()
    await fireEvent.update(condition(), 'damaged')
    await pressSave()
    await screen.findByRole('group', { name: 'Card Not Saved' })
    expect(groups.map((group) => group.copy_count)).toEqual([3])

    const dialog = await saveAndAsk('Remove 1 of 3 copies of Lightning Bolt?')
    expect(detail(dialog)).toBe('2 copies stay as they are. This cannot be undone.')
    expect(screen.queryByRole('group', { name: 'Card Not Saved' })).toBeNull()
    await pause()
    expect(writes).toHaveLength(1)
  })

  it('asks after a conflict with a change that added copies', async () => {
    server.use(
      http.patch(
        cardUrl,
        async ({ request }) => {
          writes.push(await request.json())
          groups = [bolts({ copy_count: 5 })]
          return problem(409, 'collection-conflict')
        },
        { once: true },
      ),
    )
    await openEdit()
    await fireEvent.update(condition(), 'damaged')
    await pressSave()
    await screen.findByRole('group', { name: 'Card Not Saved' })
    await saveAndAsk('Remove 2 of 5 copies of Lightning Bolt?')
    await pause()
    expect(writes).toHaveLength(1)
  })
})

describe('the new-card form', () => {
  it('creates once when Save Card is pressed again before the page changes', async () => {
    const router = await renderApp('/cards/new?game=other')
    await screen.findByRole('spinbutton', { name: 'Quantity' })
    const leaving = held()
    router.beforeEach(async (to) => {
      if (to.name === 'collection') {
        await leaving.promise
      }
    })
    await pressSave()
    await waitFor(() => expect(noticeTexts()).toEqual(['Card created successfully.']))
    await pressSave()
    await pause()
    expect(writes).toHaveLength(1)
    // A create has no entry to read.
    expect(reads).toBe(0)
    leaving.release()
    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
  })
})

describe('a refetch that fails while the dialog is open', () => {
  it('replaces the form, then shows it again with its values and no dialog', async () => {
    await openEdit()
    await fireEvent.update(quantity(), '1')
    await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    server.use(http.get(cardUrl, () => problem(500, 'server-error'), { once: true }))
    showTab()
    const retry = await screen.findByRole('button', { name: 'Try Again' })
    expect(screen.queryByRole('dialog')).toBeNull()
    await fireEvent.click(retry)
    await screen.findByRole('spinbutton', { name: 'Quantity' })
    expect(quantity().value).toBe('1')
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(writes).toEqual([])
    await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
  })
})

describe('saves that remove nothing', () => {
  it.each([
    ['a higher quantity', '4', 'near_mint'],
    ['a changed condition', '3', 'damaged'],
  ])('sends %s with no dialog', async (_, count, grade) => {
    await openEdit()
    await fireEvent.update(quantity(), count)
    await fireEvent.update(condition(), grade)
    await pressSave()
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(noticeTexts()).toEqual(['Card updated successfully.']))
    expect(writes).toMatchObject([{ card: { quantity: Number(count), condition: grade } }])
  })

  it.each(['', '0', '-1', '1.5'])('leaves the quantity "%s" to the server’s field error', async (typed) => {
    await openEdit()
    // A number input reports text it cannot read as blank.
    await fireEvent.update(quantity(), typed)
    await pressSave()
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(await screen.findByRole('link', { name: 'Quantity: must be greater than 0' })).toBeTruthy()
    expect(writes).toHaveLength(1)
  })
})

describe('what the notice says', () => {
  it('says how many copies an edit combined with, and how many there are in all', async () => {
    groups = [bolts({ copy_count: 2 }), bolts({ id: pikachuGroupId, copy_count: 1, condition: 'damaged' })]
    await openEdit()
    await fireEvent.update(condition(), 'damaged')
    await pressSave()
    await waitFor(() =>
      expect(noticeTexts()).toEqual([
        'Updated Lightning Bolt. Combined with 1 matching copy you already had, for 3 copies in all.',
      ]),
    )
  })

  it('says both when an edit removed copies and combined the rest', async () => {
    groups = [bolts(), bolts({ id: pikachuGroupId, copy_count: 2, condition: 'damaged' })]
    await openEdit()
    await fireEvent.update(quantity(), '1')
    await fireEvent.update(condition(), 'damaged')
    const dialog = await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Remove 2 Copies' }))
    await waitFor(() =>
      expect(noticeTexts()).toEqual([
        'Updated Lightning Bolt and removed 2 copies. Combined with 2 matching copies you already had, for 3 copies in all.',
      ]),
    )
  })
})

describe('a confirmed save', () => {
  it('shows a conflict in the form’s summary, with the values kept', async () => {
    server.use(
      http.patch(cardUrl, async ({ request }) => {
        writes.push(await request.json())
        return problem(409, 'collection-conflict')
      }),
    )
    await openEdit()
    await fireEvent.update(quantity(), '1')
    await fireEvent.update(condition(), 'damaged')
    const dialog = await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Remove 2 Copies' }))

    const summary = await screen.findByRole('group', { name: 'Card Not Saved' })
    expect(within(summary).getByText('Someone else changed this collection at the same moment. Try again.')).toBeTruthy()
    await waitFor(() => expect(document.activeElement).toBe(summary))
    expect(screen.queryByRole('dialog')).toBeNull()
    expect([quantity().value, condition().value]).toEqual(['1', 'damaged'])
    expect(writes).toHaveLength(1)
    // Trying again asks again.
    await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    expect(writes).toHaveLength(1)
  })

  it('still says what it removed when the owner leaves the form before the answer', async () => {
    const router = await openEdit()
    await fireEvent.update(quantity(), '1')
    const updating = held()
    holdUpdate = updating.promise
    const dialog = await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Remove 2 Copies' }))
    await waitFor(() => expect(writes).toHaveLength(1))
    await router.push('/cards')
    updating.release()
    await waitFor(() => expect(noticeTexts()).toEqual(['Updated Lightning Bolt and removed 2 copies.']))
  })

  it('ignores another press until the page has changed, so a merged entry is not cut back', async () => {
    groups = [bolts({ copy_count: 2 }), bolts({ id: pikachuGroupId, copy_count: 1, condition: 'damaged' })]
    const router = await openEdit()
    await fireEvent.update(condition(), 'damaged')
    const updating = held()
    holdUpdate = updating.promise
    await pressSave()
    await waitFor(() => expect(writes).toHaveLength(1))
    await pressSave()

    // The entry now holds three copies while the form still says two, until the refetch lands.
    const reading = held()
    holdItem = reading.promise
    updating.release()
    await waitFor(() => expect(groups).toHaveLength(1))
    await pause()
    await pressSave()
    await pause()
    expect(writes).toHaveLength(1)
    expect(screen.queryByRole('dialog')).toBeNull()

    reading.release()
    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
    expect(writes).toHaveLength(1)
    expect(groups[0]?.copy_count).toBe(3)
  })
})

describe('returning to the list', () => {
  const list = '/cards?q=bolt&sort=value_desc'
  const fireboltId = '71000000-0000-4000-8000-000000000011'
  const boltwaveId = '71000000-0000-4000-8000-000000000012'
  /** The search and order of every list read. */
  let listReads: string[] = []
  /** While set, a list read waits for it before answering. */
  let holdList: Promise<void> | null = null
  /** Every element scrolled into view, with how. */
  let scrolled: { id: string; options: unknown }[] = []
  /** The id of everything that took focus, in order. */
  let focused: string[] = []
  const trackFocus = (event: FocusEvent) => focused.push((event.target as HTMLElement).id)

  const rowLink = (id: string) => document.getElementById(`collection-card-${id}`) as HTMLAnchorElement
  const pageHeading = () => screen.getByRole('heading', { level: 1 })
  const address = () => `${window.location.pathname}${window.location.search}`
  const cancelLink = () => screen.getByRole('link', { name: 'Cancel' })
  const backLinks = () => screen.getAllByRole('link', { name: 'Back To Collection' })

  beforeEach(() => {
    groups = [
      bolts(),
      collectionCard({ id: boltwaveId, name: 'Boltwave', collector_number: '162' }),
      collectionCard({ id: fireboltId, name: 'Firebolt', collector_number: '163' }),
      manualCard(),
    ]
    listReads = []
    holdList = null
    scrolled = []
    focused = []
    document.addEventListener('focusin', trackFocus)
    // jsdom does not implement scrolling.
    Element.prototype.scrollIntoView = function (this: Element, options) {
      scrolled.push({ id: this.id, options })
    }
    server.use(
      http.get(cardsUrl, async ({ request }) => {
        const query = new URL(request.url).searchParams
        listReads.push(query.toString())
        await holdList
        const q = (query.get('q') ?? '').toLowerCase()
        return HttpResponse.json(listResponse(groups.filter((group) => group.name.toLowerCase().includes(q))))
      }),
      http.delete(cardUrl, ({ params }) => {
        groups = groups.filter((group) => group.id !== params['id'])
        return new HttpResponse(null, { status: 204 })
      }),
    )
  })
  afterEach(() => {
    document.removeEventListener('focusin', trackFocus)
    Reflect.deleteProperty(Element.prototype, 'scrollIntoView')
    vi.restoreAllMocks()
  })

  async function openList(path = list) {
    const router = await renderApp(path)
    await waitFor(() => expect(rowLink(fireboltId)).toBeTruthy())
    return router
  }

  /** Follows a link as the keyboard does: it has focus first. */
  async function follow(link: HTMLElement): Promise<void> {
    link.focus()
    await fireEvent.click(link)
  }

  async function openEditFromList(name = 'Firebolt'): Promise<void> {
    await follow(screen.getByRole('link', { name: `Edit ${name}` }))
    await screen.findByRole('spinbutton', { name: 'Quantity' })
    await waitFor(() => expect(document.activeElement).toBe(pageHeading()))
  }

  async function openCardFromList(id = fireboltId): Promise<void> {
    await follow(rowLink(id))
    await screen.findByRole('link', { name: 'Edit card' })
    await waitFor(() => expect(document.activeElement).toBe(pageHeading()))
  }

  async function atList(path = list): Promise<void> {
    await waitFor(() => expect(address()).toBe(path))
    await waitFor(() => expect(screen.getByRole('heading', { level: 1, name: 'Collection' })).toBeTruthy())
  }

  /** The list is loaded and settled, and focus is where any page change puts it. */
  async function expectOrdinaryArrival(path: string): Promise<void> {
    await atList(path)
    await pause(100)
    expect(document.activeElement).toBe(pageHeading())
    expect(scrolled).toEqual([])
  }

  it.each(['saving', 'cancelling'])('focuses the entry in the same search and order after %s', async (way) => {
    const router = await openList()
    await openEditFromList()
    const focus = vi.spyOn(HTMLElement.prototype, 'focus')
    focused = []
    if (way === 'saving') {
      await fireEvent.update(screen.getByRole('textbox', { name: 'Notes' }), 'Signed')
      await pressSave()
    } else {
      await follow(cancelLink())
    }
    await atList()
    await waitFor(() => expect(document.activeElement).toBe(rowLink(fireboltId)))
    expect(scrolled).toEqual([{ id: `collection-card-${fireboltId}`, options: { block: 'center' } }])
    // The page heading takes focus first, as on any page change, and the link shows its ring.
    expect(focused.slice(-2)).toEqual(['collection-title', `collection-card-${fireboltId}`])
    expect(focus.mock.calls.at(-1)).toEqual([{ preventScroll: true, focusVisible: true }])
    expect(document.title).toBe('Collection · Grimoire')
    expect(noticeTexts()).toEqual(way === 'saving' ? ['Card updated successfully.'] : [])
    expect(router.currentRoute.value.query).toEqual({ q: 'bolt', sort: 'value_desc' })
  })

  it('keeps nothing in the browser but the visit’s key, in history state', async () => {
    await openList()
    await openEditFromList()
    expect(address()).toBe(`/cards/${fireboltId}/edit`)
    expect(JSON.stringify(window.history.state)).not.toContain('collectionReturn')
    await follow(cancelLink())
    await atList()
    const state = window.history.state as Record<string, unknown>
    expect(state['collectionReturn']).toMatch(/^\d+-\d+$/u)
    expect([localStorage.length, sessionStorage.length]).toEqual([0, 0])
  })

  it('returns by way of the card page, after an edit there', async () => {
    await openList()
    await openCardFromList()
    expect(backLinks().map((link) => link.getAttribute('href'))).toEqual([list])
    await follow(screen.getByRole('link', { name: 'Edit card' }))
    await screen.findByRole('spinbutton', { name: 'Quantity' })
    // An edit opened from the card page returns there, saved or cancelled.
    expect(cancelLink().getAttribute('href')).toBe(`/cards/${fireboltId}`)
    await fireEvent.update(condition(), 'damaged')
    await pressSave()
    await waitFor(() => expect(address()).toBe(`/cards/${fireboltId}`))
    await screen.findByRole('link', { name: 'Edit card' })
    await follow(backLinks()[0] as HTMLElement)
    await atList()
    await waitFor(() => expect(document.activeElement).toBe(rowLink(fireboltId)))
  })

  it('focuses the entry it was combined with, listed under the other’s id', async () => {
    groups.push(collectionCard({ id: '71000000-0000-4000-8000-000000000013', name: 'Firebolt', collector_number: '163', condition: 'damaged' }))
    await openList()
    server.use(
      http.patch(cardUrl, () => {
        const merged = { ...(groups.pop() as CollectionCardSummary), copy_count: 2, quantity: 2 }
        groups = [...groups.filter((group) => group.id !== fireboltId), merged]
        return HttpResponse.json({ ...merged, id: fireboltId })
      }),
    )
    await follow(screen.getAllByRole('link', { name: 'Edit Firebolt' })[0] as HTMLElement)
    await screen.findByRole('spinbutton', { name: 'Quantity' })
    await fireEvent.update(condition(), 'damaged')
    await pressSave()
    await atList()
    await waitFor(() => expect(document.activeElement).toBe(rowLink('71000000-0000-4000-8000-000000000013')))
    expect(rowLink(fireboltId)).toBeNull()
  })

  it('returns after the catalog was used to choose a print', async () => {
    groups = [...groups.slice(0, 2), collectionCard({ id: fireboltId, name: 'Firebolt', catalog_print_id: null })]
    server.use(
      http.get('/app-api/catalog/mtg/cards', () => HttpResponse.json(searchPage([summary()]))),
      http.get('/app-api/catalog/mtg/filter-options', () => HttpResponse.json({ data: filterOptions() })),
      ownedCountsHandler(),
    )
    const router = await openList()
    await follow(screen.getByRole('link', { name: 'Edit Firebolt' }))
    await waitFor(() => expect(router.currentRoute.value.name).toBe('catalog'))
    // What a print's own action on the catalog card page opens.
    await router.push(`/cards/${fireboltId}/edit?catalog_print_id=${m10PrintId}`)
    await screen.findByRole('spinbutton', { name: 'Quantity' })
    expect(cancelLink().getAttribute('href')).toBe(list)
    await pressSave()
    await atList()
    await waitFor(() => expect(document.activeElement).toBe(rowLink(fireboltId)))
  })

  it('keeps text typed but not yet in the address', async () => {
    await openList('/cards?sort=value_desc')
    await fireEvent.update(screen.getByRole('searchbox', { name: 'Search Your Collection' }), ' bolt ')
    await openEditFromList()
    await follow(cancelLink())
    await atList()
    await waitFor(() => expect(document.activeElement).toBe(rowLink(fireboltId)))
    expect(listReads.at(-1)).toBe('sort=value_desc&q=bolt')
  })

  it.each([
    ['card page', () => rowLink(fireboltId), 2],
    ['form', () => screen.getByRole('link', { name: 'Edit Firebolt' }), 1],
  ])('goes back to the list from the %s of an entry that is gone, which focuses no row', async (_, link, links) => {
    await openList()
    groups = groups.filter((group) => group.id !== fireboltId)
    await follow(link())
    await screen.findByRole('heading', { level: 1, name: 'Card Not Found' })
    expect(backLinks().map((back) => back.getAttribute('href'))).toEqual(Array(links).fill(list))
    await follow(backLinks().at(-1) as HTMLElement)
    await expectOrdinaryArrival(list)
  })

  it('leaves focus on the heading when the saved entry no longer matches the search', async () => {
    groups = [...groups.slice(0, 2), manualCard({ id: fireboltId, name: 'Firebolt' })]
    await openList()
    await openEditFromList()
    await fireEvent.update(screen.getByRole('textbox', { name: 'Card name' }), 'Fire')
    await pressSave()
    await expectOrdinaryArrival(list)
  })

  it('waits for the refetch, then acts once', async () => {
    await openList()
    await openEditFromList()
    const reading = held()
    holdList = reading.promise
    await follow(cancelLink())
    await atList()
    await waitFor(() => expect(rowLink(fireboltId)).toBeTruthy())
    await pause()
    expect(document.activeElement).toBe(pageHeading())
    // The refetch moves the row.
    groups = [...groups].reverse()
    reading.release()
    await waitFor(() => expect(document.activeElement).toBe(rowLink(fireboltId)))

    rowLink(fireboltId).blur()
    const before = listReads.length
    showTab()
    await waitFor(() => expect(listReads.length).toBe(before + 1))
    await pause()
    expect(document.activeElement).toBe(document.body)
    expect(scrolled).toHaveLength(1)
  })

  it('does not take back focus the owner moved during the refetch', async () => {
    await openList()
    await openEditFromList()
    const reading = held()
    holdList = reading.promise
    await follow(cancelLink())
    await atList()
    await waitFor(() => expect(rowLink(boltGroupId)).toBeTruthy())
    rowLink(boltGroupId).focus()
    reading.release()
    await pause(100)
    expect(document.activeElement).toBe(rowLink(boltGroupId))
    // Nor later, when focus is free again.
    rowLink(boltGroupId).blur()
    showTab()
    await pause(100)
    expect(document.activeElement).toBe(document.body)
    expect(scrolled).toEqual([])
  })

  it('does not follow the owner into another order, chosen where a click leaves focus on the page', async () => {
    await openList()
    await openEditFromList()
    const reading = held()
    holdList = reading.promise
    await follow(cancelLink())
    await atList()
    await waitFor(() => expect(rowLink(fireboltId)).toBeTruthy())
    await fireEvent.click(screen.getByRole('radio', { name: 'Name' }))
    await waitFor(() => expect(address()).toBe('/cards?q=bolt'))
    reading.release()
    await pause(100)
    expect(document.activeElement).toBe(pageHeading())
    expect(scrolled).toEqual([])
  })

  it('leaves focus to a delete confirmed during the refetch', async () => {
    await openList()
    await openEditFromList()
    const reading = held()
    holdList = reading.promise
    await follow(cancelLink())
    await atList()
    await waitFor(() => expect(rowLink(boltGroupId)).toBeTruthy())
    await follow(screen.getByRole('button', { name: 'Delete Lightning Bolt' }))
    await fireEvent.click(screen.getByRole('button', { name: 'Confirm Delete' }))
    await waitFor(() => expect(groups).toHaveLength(3))
    reading.release()
    await waitFor(() => expect(noticeTexts()).toHaveLength(1))
    await pause()
    expect(document.activeElement).toBe(rowLink(boltwaveId))
    expect(scrolled).toEqual([])
  })

  it('waits through a failed refetch, and focuses the entry once a retry shows the list', async () => {
    await openList()
    await openEditFromList()
    server.use(http.get(cardsUrl, () => problem(500, 'server-error'), { once: true }))
    await follow(cancelLink())
    await atList()
    const retry = await screen.findByRole('button', { name: 'Try Again' })
    await pause()
    expect(document.activeElement).toBe(pageHeading())
    await follow(retry)
    await waitFor(() => expect(document.activeElement).toBe(rowLink(fireboltId)))
  })

  it('treats browser Back after a return as any page change, and forgets the second entry', async () => {
    const router = await openList()
    await openEditFromList()
    await follow(cancelLink())
    await atList()
    await waitFor(() => expect(document.activeElement).toBe(rowLink(fireboltId)))
    await openCardFromList(boltGroupId)
    scrolled = []
    router.back()
    await expectOrdinaryArrival(list)
    // Forward to the card page: the way back is now the plain list.
    router.forward()
    await screen.findByRole('link', { name: 'Edit card' })
    expect(backLinks()[0]?.getAttribute('href')).toBe('/cards')
  })

  it('treats browser Back from the form as any page change', async () => {
    const router = await openList()
    await openEditFromList()
    router.back()
    await expectOrdinaryArrival(list)
  })

  it('opens the plain list from the primary links, and forgets the place', async () => {
    const router = await openList()
    await openCardFromList()
    await follow(within(screen.getByRole('navigation', { name: 'Primary Navigation' })).getByRole('link', { name: 'Collection' }))
    await expectOrdinaryArrival('/cards')
    router.back()
    await screen.findByRole('link', { name: 'Edit card' })
    expect(backLinks()[0]?.getAttribute('href')).toBe('/cards')
  })

  it('remembers nothing for a click that opens another tab', async () => {
    const router = await openList()
    // jsdom would follow the link the app leaves to the browser.
    window.addEventListener('click', (event) => event.preventDefault(), { once: true })
    await fireEvent.click(rowLink(fireboltId), { metaKey: true })
    expect(address()).toBe(list)
    await router.push(`/cards/${fireboltId}`)
    await screen.findByRole('link', { name: 'Edit card' })
    expect(backLinks()[0]?.getAttribute('href')).toBe('/cards')
  })

  it('gives another signed-in user the plain list', async () => {
    await openList()
    await openEditFromList()
    expect(cancelLink().getAttribute('href')).toBe(list)
    switchUser()
    await waitFor(() => expect(cancelLink().getAttribute('href')).toBe('/cards'))
    await follow(cancelLink())
    await expectOrdinaryArrival('/cards')
  })

  it('keeps the pack context’s cancel', async () => {
    const router = await openList()
    await openEditFromList()
    await router.push(`/cards/${fireboltId}/edit?acquisition_context=pack`)
    await waitFor(() => expect(cancelLink().getAttribute('href')).toBe('/catalog/mtg/cards?acquisition_context=pack'))
  })

  it('stays where the owner went when the save’s answer comes after they cancelled', async () => {
    const router = await openList()
    await openEditFromList()
    await fireEvent.update(condition(), 'damaged')
    const updating = held()
    holdUpdate = updating.promise
    await pressSave()
    await waitFor(() => expect(writes).toHaveLength(1))
    await follow(cancelLink())
    await atList()
    await waitFor(() => expect(document.activeElement).toBe(rowLink(fireboltId)))
    updating.release()
    await waitFor(() => expect(noticeTexts()).toEqual(['Card updated successfully.']))
    await pause()
    expect(router.currentRoute.value.fullPath).toBe(list)
    expect(document.activeElement).toBe(rowLink(fireboltId))
  })

  describe('when browser history leads from one entry’s form straight to another’s', () => {
    /** Leaves Firebolt’s save waiting for its answer, on Boltwave’s form. */
    async function leaveSaveForAnotherForm() {
      const router = await openList()
      await openEditFromList('Boltwave')
      await follow(cancelLink())
      await atList()
      await waitFor(() => expect(document.activeElement).toBe(rowLink(boltwaveId)))
      await openEditFromList()
      await fireEvent.update(condition(), 'damaged')
      const updating = held()
      holdUpdate = updating.promise
      await pressSave()
      await waitFor(() => expect(writes).toHaveLength(1))
      router.go(-2)
      await waitFor(() => expect(address()).toBe(`/cards/${boltwaveId}/edit`))
      await waitFor(() => expect(condition().value).toBe('near_mint'))
      return updating
    }

    async function expectBoltwaveFormUntouched(): Promise<void> {
      await pause(100)
      expect(address()).toBe(`/cards/${boltwaveId}/edit`)
      expect(screen.getByRole('heading', { level: 1, name: 'Edit Card' })).toBeTruthy()
      expect(screen.queryByRole('group', { name: 'Card Not Saved' })).toBeNull()
      expect(saveButton().getAttribute('aria-disabled')).toBeNull()
      expect(condition().value).toBe('light_played')
      expect(hasUnsavedWork()).toBe(true)
    }

    it('stays there when the answer comes, and that form can be saved', async () => {
      const updating = await leaveSaveForAnotherForm()
      // The other entry’s save does not hold this form.
      expect(saveButton().textContent?.trim()).toBe('Save Card')
      await fireEvent.update(condition(), 'light_played')
      updating.release()
      await waitFor(() => expect(noticeTexts()).toEqual(['Card updated successfully.']))
      await expectBoltwaveFormUntouched()
      await pressSave()
      await waitFor(() => expect(writes).toHaveLength(2))
      await waitFor(() => expect(window.location.pathname).toBe('/cards'))
    })

    it.each([
      ['a conflict', () => problem(409, 'collection-conflict')],
      ['a field error', () => problem(422, 'validation', { errors: { quantity: ['must be greater than 0'] } })],
      ['a missing entry', () => problem(404, 'collection-card-not-found')],
    ])('does not show %s from the first form', async (_, answer) => {
      server.use(
        http.patch(cardUrl, async ({ request }) => {
          writes.push(await request.json())
          await holdUpdate
          return answer()
        }),
      )
      const updating = await leaveSaveForAnotherForm()
      await fireEvent.update(condition(), 'light_played')
      updating.release()
      await expectBoltwaveFormUntouched()
    })

    it('does not let the first form’s answer free a save of the second', async () => {
      const updating = await leaveSaveForAnotherForm()
      const second = held()
      holdUpdate = second.promise
      await fireEvent.update(condition(), 'light_played')
      await pressSave()
      await waitFor(() => expect(writes).toHaveLength(2))
      updating.release()
      await waitFor(() => expect(noticeTexts()).toHaveLength(1))
      await pause()
      expect(saveButton().getAttribute('aria-disabled')).toBe('true')
      second.release()
      await waitFor(() => expect(window.location.pathname).toBe('/cards'))
    })
  })

  it.each([
    ['form', () => screen.getByRole('link', { name: 'Edit Firebolt' }), `/cards/${fireboltId}/edit`],
    ['card page', () => rowLink(fireboltId), `/cards/${fireboltId}`],
  ])('opens the %s when a search typed just before is still waiting and the page is slow to load', async (_, link, path) => {
    const router = await openList('/cards?sort=value_desc')
    const loading = held()
    router.beforeResolve(async (to) => {
      if (to.path === path) {
        await loading.promise
      }
    })
    await fireEvent.update(screen.getByRole('searchbox', { name: 'Search Your Collection' }), 'bolt')
    await follow(link())
    // Longer than typing waits before it replaces the address.
    await pause(400)
    loading.release()
    await waitFor(() => expect(address()).toBe(path))
    const back = await screen.findByRole('link', { name: /^(Cancel|Back To Collection)$/u })
    // The way back keeps the typed search.
    expect(back.getAttribute('href')).toBe('/cards?q=bolt&sort=value_desc')
  })
})
