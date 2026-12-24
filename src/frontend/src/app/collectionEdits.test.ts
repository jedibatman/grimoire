import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { CollectionCardSummary, CollectionCardWrite } from '@/api'
import { clearNotices, notices } from '@/shared/notices'

import AppShell from './AppShell.vue'
import { individualPrint, print } from './catalogFixtures'
import {
  boltGroupId,
  boltPrintId,
  collectionCard,
  itemResponse,
  listResponse,
  manualCard,
  pikachuGroupId,
} from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews, loadShellSlots } from './routeViews'

const cardsUrl = '/app-api/collection/cards'
const cardUrl = '/app-api/collection/cards/:id'
const m10PrintId = '0c5a3f9e-8a4d-4b1c-9f63-2f0a3d7e5b22'

let groups: CollectionCardSummary[] = []
/** The body of every write, in order. */
let writes: unknown[] = []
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
      userId: '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a',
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
    await holdItem
    const found = groups.find((group) => group.id === params['id'])
    return found ? HttpResponse.json(itemResponse(found)) : problem(404, 'collection-card-not-found')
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
  http.get('/app-api/catalog/mtg/prints/:id', () =>
    HttpResponse.json({
      data: individualPrint(print({ id: m10PrintId, set_code: 'm10', set_name: 'Magic 2010', available_finishes: ['nonfoil'] })),
    }),
  ),
  http.post('/app-api/analytics/events', () => new HttpResponse(null, { status: 204 })),
)
const histories: RouterHistory[] = []

await loadRouteViews(['collection', 'collection-card', 'collection-new'])
await loadShellSlots()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  // jsdom does not implement scrolling; the router's scrollBehavior calls it on navigation.
  window.scrollTo = () => {}
})
beforeEach(() => {
  groups = [bolts()]
  writes = []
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
  return screen.getByRole('dialog', { name })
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

/** The window regains focus, which refetches the item. */
function refocusWindow(): void {
  window.dispatchEvent(new Event('visibilitychange'))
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
    const dialog = screen.getByRole('dialog', { name: 'Remove 2 of 3 copies of Lightning Bolt?' })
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
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Keep Editing' }))
    expect(document.activeElement).toBe(saveButton())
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
  it('compares with the count refetched after the form opened', async () => {
    await openEdit()
    groups = [bolts({ copy_count: 5 })]
    refocusWindow()
    await screen.findByText('Changes here apply to all 5 copies.')
    // The form still holds the three copies it opened with.
    expect(quantity().value).toBe('3')
    await saveAndAsk('Remove 2 of 5 copies of Lightning Bolt?')
    await pause()
    expect(writes).toEqual([])
  })

  it('says that the kept copies take the form’s details when the entry’s own changed', async () => {
    await openEdit()
    groups = [bolts({ condition: 'damaged', copy_count: 4 })]
    refocusWindow()
    await screen.findByText('Changes here apply to all 4 copies.')
    await fireEvent.update(quantity(), '1')
    const dialog = await saveAndAsk('Remove 3 of 4 copies of Lightning Bolt?')
    expect(detail(dialog)).toBe(
      '1 copy stays, with the details on this form. The other 3 are removed, not kept as they were. This cannot be undone.',
    )
  })

  it('follows a refetch while it is open, and the notice counts what was last shown', async () => {
    await openEdit()
    await fireEvent.update(quantity(), '1')
    const dialog = await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    expect(detail(dialog)).toBe('1 copy stays as it is. This cannot be undone.')

    groups = [bolts({ copy_count: 5, condition: 'damaged' })]
    refocusWindow()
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
    refocusWindow()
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
    refocusWindow()
    const heading = await screen.findByRole('heading', { level: 1, name: 'Card Not Found' })
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(writes).toEqual([])
  })
})

describe('a refetch that fails while the dialog is open', () => {
  it('replaces the form, then shows it again with its values and no dialog', async () => {
    await openEdit()
    await fireEvent.update(quantity(), '1')
    await saveAndAsk('Remove 2 of 3 copies of Lightning Bolt?')
    server.use(http.get(cardUrl, () => problem(500, 'server-error'), { once: true }))
    refocusWindow()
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
