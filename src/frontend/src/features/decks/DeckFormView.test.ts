import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'

import { loadRouteViews } from '@/app/routeViews'
import { announcement } from '@/shared/announcer'
import { notices } from '@/shared/notices'
import { hasUnsavedWork } from '@/shared/unsavedWork'

import { atraxaDeckId, workspace } from './testing/fixtures'
import { currentUrl, destroyHistories, problem, renderDeckRoute, resetStore, server, store, writes } from './testing/harness'

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['deck', 'deck-new'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  resetStore([workspace({}, { notes: 'Proliferate.' })])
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

function field(label: string | RegExp): HTMLInputElement {
  return screen.getByLabelText(label)
}

describe('new deck form', () => {
  it('creates a deck with the chosen values, then opens it', async () => {
    await renderDeckRoute('/decks/new')

    expect(screen.getByRole('heading', { level: 1, name: 'New Deck' })).toBeTruthy()
    expect(field('Format').value).toBe('commander')
    expect(hasUnsavedWork()).toBe(false)
    await fireEvent.update(field('Name'), 'Burn')
    await fireEvent.update(field('Format'), 'modern')
    expect(hasUnsavedWork()).toBe(true)
    await fireEvent.click(screen.getByRole('button', { name: 'Create Deck' }))

    await waitFor(() => expect(currentUrl()).toMatch(/^\/decks\/80000000-0000-4000-8000-\d{12}$/u))
    expect(await screen.findByRole('heading', { level: 1, name: 'Burn' })).toBeTruthy()
    expect(writes()).toEqual([
      { method: 'POST', path: '/app-api/decks', body: { name: 'Burn', format: 'modern', notes: null, importText: null } },
    ])
    await waitFor(() => expect(announcement.value).toBe('Deck created.'))
    await expectNotice('Deck created.', 'success')
    expect(hasUnsavedWork()).toBe(false)
  })

  it('shows field errors in a summary that links to the field', async () => {
    await renderDeckRoute('/decks/new')
    await fireEvent.click(screen.getByRole('button', { name: 'Create Deck' }))

    const summary = await screen.findByRole('heading', { level: 2, name: 'Deck Not Saved' })
    await waitFor(() => expect(document.activeElement).toBe(summary.closest('[tabindex="-1"]')))
    expect(within(summary.parentElement as HTMLElement).getByRole('link', { name: "Name: can't be blank" })).toBeTruthy()
    expect(field('Name').getAttribute('aria-invalid')).toBe('true')
    expect(currentUrl()).toBe('/decks/new')
  })

  it('renders an incomplete create-time import in place, keeps the values, and creates nothing', async () => {
    await renderDeckRoute('/decks/new')
    await fireEvent.update(field('Name'), 'Mystery')
    await fireEvent.update(field(/Deck list/u), '1 Nowhere Card')
    await fireEvent.click(screen.getByRole('button', { name: 'Create Deck' }))

    const heading = await screen.findByRole('heading', { level: 2, name: 'Import Needs Attention' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(screen.getByText(/Nothing has been saved yet\. Fix the deck list and try again\./u)).toBeTruthy()
    expect(screen.getByText('No catalog card matches this name.')).toBeTruthy()
    expect(field('Name').value).toBe('Mystery')
    expect(field(/Deck list/u).value).toBe('1 Nowhere Card')
    expect(store.decks.size).toBe(1)
    expect(currentUrl()).toBe('/decks/new')
    expect(announcement.value).toBe('The deck was not created. The deck list needs attention.')
    // The preview takes focus and shows the problem, so no notice repeats it.
    expect(notices.value).toEqual([])

    // The preview described the text as it was; editing it drops the preview.
    await fireEvent.update(field(/Deck list/u), '1 Sol Ring')
    expect(screen.queryByRole('heading', { name: 'Import Needs Attention' })).toBeNull()
  })

  it('shows a too-large deck list on the deck-list field', async () => {
    server.use(http.post('/app-api/decks', () => problem(413, { type: 'urn:grimoire:problem:payload-too-large' })))
    await renderDeckRoute('/decks/new')
    await fireEvent.update(field('Name'), 'Huge')
    await fireEvent.update(field(/Deck list/u), '1 Sol Ring')
    await fireEvent.click(screen.getByRole('button', { name: 'Create Deck' }))

    expect(await screen.findByRole('link', { name: /Deck list: This deck list is too large/u })).toBeTruthy()
    expect(field(/Deck list/u).getAttribute('aria-invalid')).toBe('true')
  })

  it.each([
    ['urn:grimoire:problem:deck-import-stale', 'The deck or catalog changed since the preview. Import the deck list again.'],
    ['urn:grimoire:problem:deck-conflict', 'The deck changed while saving. Try again.'],
  ])('shows %s in the summary', async (type, message) => {
    server.use(http.post('/app-api/decks', () => problem(409, { type })))
    await renderDeckRoute('/decks/new')
    await fireEvent.update(field('Name'), 'Burn')
    await fireEvent.click(screen.getByRole('button', { name: 'Create Deck' }))

    await screen.findByRole('heading', { level: 2, name: 'Deck Not Saved' })
    expect(screen.getByText(message)).toBeTruthy()
  })

  it('replaces the form when decks are unavailable on save', async () => {
    server.use(
      http.post('/app-api/decks', () =>
        problem(503, { type: 'urn:grimoire:problem:decks-unavailable', decksState: 'absent' }),
      ),
    )
    await renderDeckRoute('/decks/new')
    await fireEvent.update(field('Name'), 'Burn')
    await fireEvent.click(screen.getByRole('button', { name: 'Create Deck' }))

    expect(await screen.findByRole('heading', { level: 2, name: 'Decks Not Set Up' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Create Deck' })).toBeNull()
  })
})

describe('edit deck form', () => {
  it('loads the deck, saves the change, and returns to the workspace', async () => {
    await renderDeckRoute(`/decks/${atraxaDeckId}/edit`)

    expect(screen.getByRole('heading', { level: 1, name: 'Edit Deck' })).toBeTruthy()
    await waitFor(() => expect(field('Name').value).toBe('Atraxa Superfriends'))
    expect(field('Notes').value).toBe('Proliferate.')
    expect(screen.queryByLabelText(/Deck list/u)).toBeNull()
    expect(hasUnsavedWork()).toBe(false)

    await fireEvent.update(field('Name'), 'Atraxa Counters')
    await fireEvent.update(field('Notes'), '')
    expect(hasUnsavedWork()).toBe(true)
    await fireEvent.click(screen.getByRole('button', { name: 'Save Deck' }))

    await waitFor(() => expect(currentUrl()).toBe(`/decks/${atraxaDeckId}`))
    expect(await screen.findByRole('heading', { level: 1, name: 'Atraxa Counters' })).toBeTruthy()
    expect(writes()).toEqual([
      {
        method: 'PATCH',
        path: `/app-api/decks/${atraxaDeckId}`,
        body: { name: 'Atraxa Counters', format: 'commander', notes: '' },
      },
    ])
    // Clearing the field clears the notes; a null would have left them unchanged.
    expect(store.decks.get(atraxaDeckId)?.deck.notes).toBeNull()
    expect(screen.queryByText('Proliferate.')).toBeNull()
    await waitFor(() => expect(announcement.value).toBe('Deck updated.'))
    await expectNotice('Deck updated.', 'success')
  })

  it('shows Cancel back to the workspace', async () => {
    await renderDeckRoute(`/decks/${atraxaDeckId}/edit`)
    await waitFor(() => expect(field('Name').value).toBe('Atraxa Superfriends'))
    expect(screen.getByRole('link', { name: 'Cancel' }).getAttribute('href')).toBe(`/decks/${atraxaDeckId}`)
  })

  it('shows a too-large edit on the notes field', async () => {
    server.use(http.patch('/app-api/decks/:id', () => problem(413, { type: 'urn:grimoire:problem:payload-too-large' })))
    await renderDeckRoute(`/decks/${atraxaDeckId}/edit`)
    await waitFor(() => expect(field('Name').value).toBe('Atraxa Superfriends'))
    await fireEvent.click(screen.getByRole('button', { name: 'Save Deck' }))

    expect(await screen.findByRole('link', { name: /Notes: This deck list is too large/u })).toBeTruthy()
  })

  it('shows not-found for a deck that is not the owner’s, and for a malformed id without a request', async () => {
    await renderDeckRoute('/decks/80000000-0000-4000-8000-0000000000aa/edit')
    expect(await screen.findByRole('heading', { level: 1, name: 'Deck Not Found' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Back To Decks' }).getAttribute('href')).toBe('/decks')
    cleanup()
    destroyHistories()

    store.calls = []
    await renderDeckRoute('/decks/not-a-deck/edit')
    expect(await screen.findByRole('heading', { level: 1, name: 'Deck Not Found' })).toBeTruthy()
    expect(store.calls).toEqual([])
  })

  it('shows an unexpected read with Try Again, then the form once it answers', async () => {
    server.use(http.get('/app-api/decks/:id', () => HttpResponse.json({ deck: null }), { once: true }))
    await renderDeckRoute(`/decks/${atraxaDeckId}/edit`)

    expect(await screen.findByRole('heading', { level: 2, name: 'Decks Could Not Be Shown' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Save Deck' })).toBeNull()
    await fireEvent.click(screen.getByRole('button', { name: 'Try Again' }))
    await waitFor(() => expect(field('Name').value).toBe('Atraxa Superfriends'))
  })

  it('shows an unexpected save answer in the summary and keeps the edits', async () => {
    server.use(http.patch('/app-api/decks/:id', () => HttpResponse.json({ nope: true }, { status: 500 })))
    await renderDeckRoute(`/decks/${atraxaDeckId}/edit`)
    await waitFor(() => expect(field('Name').value).toBe('Atraxa Superfriends'))
    await fireEvent.update(field('Name'), 'Atraxa Counters')
    await fireEvent.click(screen.getByRole('button', { name: 'Save Deck' }))

    await screen.findByRole('heading', { level: 2, name: 'Deck Not Saved' })
    expect(screen.getByText('The deck could not be saved. Check your connection, then try again.')).toBeTruthy()
    expect(field('Name').value).toBe('Atraxa Counters')
    expect(hasUnsavedWork()).toBe(true)
  })

  it('shows not-found when the deck is deleted before the save', async () => {
    await renderDeckRoute(`/decks/${atraxaDeckId}/edit`)
    await waitFor(() => expect(field('Name').value).toBe('Atraxa Superfriends'))
    store.decks.clear()
    await fireEvent.click(screen.getByRole('button', { name: 'Save Deck' }))

    expect(await screen.findByRole('heading', { level: 2, name: 'Deck Not Found' })).toBeTruthy()
  })
})
