import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { delay, http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { CollectionCardSummary } from '@/api'

import { collectionExportRunningText } from '@/shared/collectionExportNotice'
import { notices } from '@/shared/notices'

import AppShell from './AppShell.vue'
import { collectionCard, createResponse, listResponse } from './collectionFixtures'
import { backupApplied, backupFile, backupPreview } from './collectionImportExportFixtures'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'
import { pressSignOut } from './shellTesting'

const cardsUrl = '/app-api/collection/cards'
const cardUrl = '/app-api/collection/cards/:id'
const running = { 'X-Grimoire-Collection-Export-Running': 'true' }
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

let groups: CollectionCardSummary[] = []
/** The headers each change's success carries. */
let changeHeaders: Record<string, string> = running
let signedIn = true
/** Set by a delete whose answer says an export is running, until the list next answers. */
let warningDue = false

/** Resolves once the export notice is in the stack, or after a second, whichever comes first. */
async function warningRaised(): Promise<void> {
  for (let waited = 0; waited < 1000; waited += 10) {
    if (notices.value.some((notice) => notice.text === collectionExportRunningText)) {
      return
    }
    await delay(10)
  }
}

const server = setupServer(
  http.get('/app-api/account/session', () =>
    HttpResponse.json(
      signedIn
        ? { authenticated: true, userId, email: 'collector@example.test', recentAuthenticationExpiresAt: null, providers: [] }
        : { authenticated: false },
    ),
  ),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.delete('/app-api/account/session', () => {
    signedIn = false
    return new HttpResponse(null, { status: 204 })
  }),
  http.get(cardsUrl, async () => {
    // The list refetches after a change; it answers after the next frame, as a server would.
    await delay(50)
    // The list's refetch answers after the export notice is raised, as the deleted notice waits
    // for the refetch: the warning is shown first however late a busy test run draws a frame.
    if (warningDue) {
      warningDue = false
      await warningRaised()
    }
    return HttpResponse.json(listResponse(groups))
  }),
  http.post(cardsUrl, () => {
    const created = collectionCard({ id: '71000000-0000-4000-8000-0000000000ff', name: 'Pikachu', game: 'pokemon' })
    groups = [...groups, created]
    return HttpResponse.json(createResponse(created), { status: 201, headers: changeHeaders })
  }),
  http.delete(cardUrl, ({ params }) => {
    groups = groups.filter((group) => group.id !== params['id'])
    warningDue = changeHeaders['X-Grimoire-Collection-Export-Running'] === 'true'
    return new HttpResponse(null, { status: 204, headers: changeHeaders })
  }),
  http.get('/app-api/collection/export/:format/summary', ({ params }) =>
    HttpResponse.json({ format: params['format'], copies: 1, copiesIncluded: 1, leftOut: [] }),
  ),
  http.post('/app-api/collection/import/grimoire-backup/preview', () => HttpResponse.json(backupPreview())),
  http.post('/app-api/collection/import/grimoire-backup/apply', () =>
    HttpResponse.json(backupApplied(), { headers: changeHeaders }),
  ),
  http.post('/app-api/analytics/events', () => new HttpResponse(null, { status: 204 })),
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file (see loadRouteViews).
await loadRouteViews(['collection', 'collection-new', 'collection-import-export', 'log-in'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  groups = [collectionCard()]
  changeHeaders = running
  signedIn = true
  warningDue = false
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
})
afterAll(() => server.close())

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

/** The notice cards in the Notices region, oldest first, as their tone and text. */
function shownNotices(): [string | undefined, string][] {
  const region = screen.queryByRole('region', { name: 'Notices' })
  return [...(region?.querySelectorAll<HTMLElement>('[data-tone]') ?? [])].map((card) => [
    card.dataset['tone'],
    card.querySelector('.notice-text')?.textContent?.trim() ?? '',
  ])
}

async function deleteBolt(): Promise<void> {
  await fireEvent.click(await screen.findByRole('button', { name: 'Delete Lightning Bolt' }))
  const dialog = screen.getByRole('dialog', { name: 'Delete 1 copy of Lightning Bolt?' })
  await fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm Delete' }))
}

describe('the export-in-progress notice in the shell', () => {
  it('shows a warning beside the deleted notice when the delete answer says an export is running', async () => {
    await renderApp('/cards')
    await deleteBolt()

    // The list refetches before it raises its own notice, so the warning comes first.
    await waitFor(() =>
      expect(shownNotices()).toEqual([
        ['warning', collectionExportRunningText],
        ['success', 'Deleted 1 copy of Lightning Bolt.'],
      ]),
    )
    const warning = screen.getByText(collectionExportRunningText).closest<HTMLElement>('[data-tone]') as HTMLElement
    expect(within(warning).getByRole('button', { name: 'Dismiss' })).toBeTruthy()
  })

  it('shows only the deleted notice when the delete answer has no export-running header', async () => {
    changeHeaders = {}
    await renderApp('/cards')
    await deleteBolt()

    await waitFor(() => expect(shownNotices()).toEqual([['success', 'Deleted 1 copy of Lightning Bolt.']]))
    await new Promise((resolve) => setTimeout(resolve, 100))
    expect(shownNotices()).toEqual([['success', 'Deleted 1 copy of Lightning Bolt.']])
  })

  it('keeps the warning showing after the card form saves and returns to the list', async () => {
    const router = await renderApp('/cards/new?game=pokemon&acquisition_context=manual')
    await screen.findByRole('heading', { level: 1, name: 'New Card' })
    await fireEvent.update(screen.getByRole('textbox', { name: 'Card name' }), 'Pikachu')
    await fireEvent.update(screen.getByRole('combobox', { name: 'Finish' }), 'nonfoil')
    await fireEvent.click(screen.getByRole('button', { name: 'Save Card' }))

    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
    await waitFor(() => expect(shownNotices()).toContainEqual(['warning', collectionExportRunningText]))
  })

  it('shows the saved message and the warning after a Grimoire backup merge whose answer says an export is running', async () => {
    const router = await renderApp('/cards/import-export')
    await screen.findByRole('heading', { level: 1, name: 'Import And Export' })
    await fireEvent.click(within(screen.getByRole('group', { name: 'Import from' })).getByRole('radio', { name: 'Grimoire backup' }))
    const input = screen.getByLabelText<HTMLInputElement>('Grimoire backup file')
    Object.defineProperty(input, 'files', { value: [backupFile()], configurable: true })
    await fireEvent.change(input)
    await fireEvent.click(await screen.findByRole('button', { name: 'Merge Into Collection' }))

    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
    await waitFor(() => {
      expect(shownNotices()).toContainEqual(['success', 'Backup merged: 1 added, 1 updated.'])
      expect(shownNotices()).toContainEqual(['warning', collectionExportRunningText])
    })
  })

  it('clears the warning when the user signs out', async () => {
    await renderApp('/cards')
    await deleteBolt()
    await waitFor(() => expect(shownNotices()).toContainEqual(['warning', collectionExportRunningText]))

    await pressSignOut()
    await waitFor(() => expect(notices.value.map((notice) => notice.text)).not.toContain(collectionExportRunningText))
  })
})
