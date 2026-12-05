import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'

import { loadRouteViews } from '@/app/routeViews'
import { announcement } from '@/shared/announcer'
import { notices } from '@/shared/notices'

import { atraxaDeckId, burnDeckId, elvesDeckId, workspace } from './testing/fixtures'
import { destroyHistories, problem, renderDeckRoute, resetStore, server, store, writes } from './testing/harness'

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['decks'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  resetStore([
    workspace({}, { id: atraxaDeckId, name: 'Atraxa Superfriends', updatedAt: '2026-11-23T10:00:00Z' }),
    workspace({}, { id: burnDeckId, name: 'Mono Red Burn', format: 'modern', updatedAt: '2026-11-22T10:00:00Z' }),
    workspace({}, { id: elvesDeckId, name: 'Elves', format: 'pauper', updatedAt: '2026-11-21T10:00:00Z' }),
  ])
})
afterEach(() => {
  cleanup()
  destroyHistories()
  server.resetHandlers()
})
afterAll(() => server.close())

/** Waits for a notice with `text` and checks its tone. These tests mount no shell, so they read the store. */
async function expectNotice(text: string, tone: 'success' | 'failure'): Promise<void> {
  await waitFor(() => expect(notices.value.find((shown) => shown.text === text)).toMatchObject({ tone }))
}

function status(): string {
  return document.querySelector('[role="status"]')?.textContent?.trim() ?? ''
}

describe('deck list', () => {
  it('shows a loading status, then one row per deck, most recently updated first', async () => {
    await renderDeckRoute('/decks')

    expect(screen.getByRole('heading', { level: 1, name: 'Decks' })).toBeTruthy()
    expect(status()).toBe('Loading decks…')
    expect(await screen.findByRole('heading', { level: 2, name: 'Your Decks' })).toBeTruthy()
    expect(status()).toBe('Showing 3 decks, most recently updated first.')

    const names = screen.getAllByRole('heading', { level: 3 }).map((heading) => heading.textContent?.trim())
    expect(names).toEqual(['Atraxa Superfriends', 'Mono Red Burn', 'Elves'])
    expect(screen.getByRole('link', { name: 'Atraxa Superfriends' }).getAttribute('href')).toBe(`/decks/${atraxaDeckId}`)
    expect(screen.getByRole('link', { name: 'Edit Mono Red Burn' }).getAttribute('href')).toBe(`/decks/${burnDeckId}/edit`)
    expect(screen.getByRole('button', { name: 'Delete Elves' }).getAttribute('aria-haspopup')).toBe('dialog')
    expect(screen.getByText(/Modern · Updated Nov 22, 2026/u)).toBeTruthy()
    expect(screen.getByRole('link', { name: 'New deck' }).getAttribute('href')).toBe('/decks/new')
  })

  it('shows the empty state with its own heading', async () => {
    resetStore([])
    await renderDeckRoute('/decks')

    expect(await screen.findByRole('heading', { level: 2, name: 'No Decks Yet' })).toBeTruthy()
    expect(status()).toBe('You have no decks yet.')
  })

  it('returns focus to Delete when the dialog is cancelled, and deletes nothing', async () => {
    await renderDeckRoute('/decks')
    const remove = await screen.findByRole('button', { name: 'Delete Mono Red Burn' })
    await fireEvent.click(remove)

    const dialog = screen.getByRole('dialog', { name: 'Delete Mono Red Burn?' })
    expect(document.activeElement).toBe(within(dialog).getByRole('heading', { name: 'Delete Mono Red Burn?' }))
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(remove)
    expect(writes()).toEqual([])
  })

  it('moves focus to the next deck, then the previous, then the heading after confirmed deletes', async () => {
    await renderDeckRoute('/decks')

    await fireEvent.click(await screen.findByRole('button', { name: 'Delete Mono Red Burn' }))
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Delete' }))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('link', { name: 'Elves' })))
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(announcement.value).toBe('Mono Red Burn was deleted.'))
    await expectNotice('Mono Red Burn was deleted.', 'success')
    expect(writes()).toEqual([{ method: 'DELETE', path: `/app-api/decks/${burnDeckId}`, body: null }])

    await fireEvent.click(screen.getByRole('button', { name: 'Delete Elves' }))
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Delete' }))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('link', { name: 'Atraxa Superfriends' })))

    await fireEvent.click(screen.getByRole('button', { name: 'Delete Atraxa Superfriends' }))
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Delete' }))
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'No Decks Yet' })),
    )
  })

  it('treats a deck already deleted elsewhere as deleted', async () => {
    await renderDeckRoute('/decks')
    await fireEvent.click(await screen.findByRole('button', { name: 'Delete Elves' }))
    store.decks.delete(elvesDeckId)
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Delete' }))

    await waitFor(() => expect(announcement.value).toBe('Elves was already deleted.'))
    await expectNotice('Elves was already deleted.', 'success')
    await waitFor(() => expect(screen.queryByRole('link', { name: 'Elves' })).toBeNull())
  })

  it('keeps the dialog open with the retry message and focus on Confirm after a conflict', async () => {
    server.use(http.delete('/app-api/decks/:id', () => problem(409, { type: 'urn:grimoire:problem:deck-conflict' })))
    await renderDeckRoute('/decks')
    await fireEvent.click(await screen.findByRole('button', { name: 'Delete Elves' }))
    const dialog = screen.getByRole('dialog')
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm Delete' }))

    expect((await within(dialog).findByRole('alert')).textContent).toContain('The deck changed while saving. Try again.')
    expect(document.activeElement).toBe(within(dialog).getByRole('button', { name: 'Confirm Delete' }))
    // The dialog shows this failure itself, so no notice repeats it.
    expect(notices.value).toEqual([])
  })

  it('keeps the dialog open with a message when decks become unavailable during a delete', async () => {
    server.use(
      http.delete('/app-api/decks/:id', () =>
        problem(503, { type: 'urn:grimoire:problem:decks-unavailable', decksState: 'absent' }),
      ),
    )
    await renderDeckRoute('/decks')
    await fireEvent.click(await screen.findByRole('button', { name: 'Delete Elves' }))
    const dialog = screen.getByRole('dialog')
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm Delete' }))

    expect((await within(dialog).findByRole('alert')).textContent).toContain('Decks are unavailable right now. Try again later.')
  })

  it('announces a delete failure that returns after the dialog was dismissed', async () => {
    let release: () => void = () => {}
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    server.use(
      http.delete('/app-api/decks/:id', async () => {
        await gate
        return problem(409, { type: 'urn:grimoire:problem:deck-conflict' })
      }),
    )
    await renderDeckRoute('/decks')
    await fireEvent.click(await screen.findByRole('button', { name: 'Delete Elves' }))
    const dialog = screen.getByRole('dialog')
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm Delete' }))
    await fireEvent.keyDown(dialog, { key: 'Escape' })
    expect(screen.queryByRole('dialog')).toBeNull()
    release()

    await waitFor(() => expect(announcement.value).toBe('The deck changed while saving. Try again.'))
    await expectNotice('The deck changed while saving. Try again.', 'failure')
    expect(screen.getByRole('link', { name: 'Elves' })).toBeTruthy()
  })

  it('refuses to open another delete while one is saving', async () => {
    let release: () => void = () => {}
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    server.use(
      http.delete('/app-api/decks/:id', async () => {
        await gate
        return HttpResponse.json({ title: 'Boom' }, { status: 500 })
      }),
    )
    await renderDeckRoute('/decks')
    await fireEvent.click(await screen.findByRole('button', { name: 'Delete Elves' }))
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Delete' }))
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel' }))

    await fireEvent.click(screen.getByRole('button', { name: 'Delete Mono Red Burn' }))
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(announcement.value).toBe('Another change is still saving. Try again in a moment.')
    await expectNotice('Another change is still saving. Try again in a moment.', 'failure')
    release()
    await waitFor(() => expect(announcement.value).toBe('The deck could not be deleted. Try again.'))
    await expectNotice('The deck could not be deleted. Try again.', 'failure')
  })

  it('shows not-found when the list read answers a deck-not-found Problem', async () => {
    server.use(http.get('/app-api/decks', () => problem(404, { type: 'urn:grimoire:problem:deck-not-found' })))
    await renderDeckRoute('/decks')

    expect(await screen.findByRole('heading', { level: 2, name: 'Deck Not Found' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Back To Decks' }).getAttribute('href')).toBe('/decks')
    expect(status()).toBe('The decks could not be shown.')
  })

  it.each([
    ['absent', 'Decks Not Set Up'],
    ['incompatible', 'Decks Not Readable'],
  ] as const)('shows the %s decks-unavailable state with Check Again', async (decksState, heading) => {
    let reads = 0
    server.use(
      http.get('/app-api/decks', () => {
        reads += 1
        return problem(503, { type: 'urn:grimoire:problem:decks-unavailable', decksState })
      }),
    )
    await renderDeckRoute('/decks')

    expect(await screen.findByRole('heading', { level: 2, name: heading })).toBeTruthy()
    expect(status()).toBe('The decks could not be shown.')
    await fireEvent.click(screen.getByRole('button', { name: 'Check Again' }))
    await waitFor(() => expect(reads).toBe(2))
  })

  it('shows an unexpected failure with Try Again, then the list once it answers', async () => {
    server.use(http.get('/app-api/decks', () => HttpResponse.json({ nope: true }), { once: true }))
    await renderDeckRoute('/decks')

    expect(await screen.findByRole('heading', { level: 2, name: 'Decks Could Not Be Shown' })).toBeTruthy()
    await fireEvent.click(screen.getByRole('button', { name: 'Try Again' }))
    expect(await screen.findByRole('heading', { level: 2, name: 'Your Decks' })).toBeTruthy()
  })
})
