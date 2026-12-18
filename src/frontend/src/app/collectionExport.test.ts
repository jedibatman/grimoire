import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import { collectionExportPath, type CollectionExportSummary } from '@/api'

import AppShell from './AppShell.vue'
import { collectionCard, listResponse } from './collectionFixtures'
import { antiforgeryAnswer, problem, sessionAnswer } from './collectionImportExportFixtures'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'

const summaryUrl = '/app-api/collection/export/:format/summary'

const summaries: Record<string, CollectionExportSummary> = {
  'grimoire-backup': { format: 'grimoire-backup', copies: 120, copiesIncluded: 120, leftOut: [] },
  'manabox-csv': {
    format: 'manabox-csv',
    copies: 120,
    copiesIncluded: 100,
    leftOut: [
      { reason: 'not_magic', copies: 12 },
      { reason: 'no_print', copies: 8 },
    ],
  },
}
let summaryAnswer: (format: string) => Promise<Response> | Response = (format) => HttpResponse.json(summaries[format] ?? null)
let asked: string[] = []

const server = setupServer(
  http.get('/app-api/account/session', () => sessionAnswer()),
  http.get('/app-api/account/antiforgery', () => antiforgeryAnswer()),
  http.get('/app-api/collection/cards', () => HttpResponse.json(listResponse([collectionCard()]))),
  http.get(summaryUrl, ({ params }) => {
    const format = String(params['format'])
    asked.push(format)
    return summaryAnswer(format)
  }),
  http.post('/app-api/analytics/events', () => new HttpResponse(null, { status: 204 })),
)
const histories: RouterHistory[] = []

await loadRouteViews(['collection', 'collection-import-export'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  summaryAnswer = (format) => HttpResponse.json(summaries[format] ?? null)
  asked = []
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
})
afterAll(() => server.close())

async function renderExport() {
  window.history.replaceState(null, '', '/cards/import-export')
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  await screen.findByRole('heading', { level: 1, name: 'Import And Export' })
  return screen.getByRole('region', { name: 'Export To A File' })
}

function exportAs(section: HTMLElement) {
  return within(section).getByRole('group', { name: 'Export as' })
}

describe('the export section', () => {
  it('defaults to a Grimoire backup, counts its copies, and links the download to the adapter path', async () => {
    const section = await renderExport()
    expect(within(section).getByRole('heading', { level: 2, name: 'Export To A File' })).toBeTruthy()
    const options = within(exportAs(section)).getAllByRole('radio') as HTMLInputElement[]
    expect(options.map((option) => option.checked)).toEqual([true, false])
    expect(exportAs(section).textContent).toContain(
      'Every copy in your collection, with notes and dates. Restore it here or in the Grimoire iPhone app.',
    )
    expect(exportAs(section).textContent).toContain(
      'Magic copies with a catalog print, counted by print, finish, and condition. Notes are not included.',
    )

    expect(await within(section).findByText('120 copies go into this file.')).toBeTruthy()
    expect(asked).toEqual(['grimoire-backup'])
    const download = within(section).getByRole('link', { name: 'Download Backup' })
    expect(download.getAttribute('href')).toBe(collectionExportPath('grimoire-backup'))
    expect(download.hasAttribute('download')).toBe(true)
    expect(within(section).queryByText(/left out/u)).toBeNull()
  })

  it('fetches the ManaBox CSV summary when it is chosen and shows what is left out', async () => {
    const section = await renderExport()
    await within(section).findByText('120 copies go into this file.')
    await fireEvent.click(within(exportAs(section)).getByRole('radio', { name: 'ManaBox CSV' }))

    expect(await within(section).findByText('100 copies go into this file.')).toBeTruthy()
    expect(within(section).getByText('20 copies are left out: 12 not Magic cards, 8 without a catalog print.')).toBeTruthy()
    expect(asked).toEqual(['grimoire-backup', 'manabox-csv'])
    const download = within(section).getByRole('link', { name: 'Download ManaBox CSV' })
    expect(download.getAttribute('href')).toBe(collectionExportPath('manabox-csv'))
    expect(download.hasAttribute('download')).toBe(true)
    expect(within(section).queryByRole('link', { name: 'Download Backup' })).toBeNull()
  })

  it('keeps the download working while the summary loads', async () => {
    let release = () => {}
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    summaryAnswer = async (format) => {
      await held
      return HttpResponse.json(summaries[format] ?? null)
    }
    const section = await renderExport()
    expect(await within(section).findByText('Counting your copies…')).toBeTruthy()
    const download = within(section).getByRole('link', { name: 'Download Backup' })
    expect(download.getAttribute('href')).toBe(collectionExportPath('grimoire-backup'))
    expect(download.getAttribute('aria-disabled')).toBeNull()
    release()
    expect(await within(section).findByText('120 copies go into this file.')).toBeTruthy()
  })

  it('keeps the download working after the summary fails', async () => {
    summaryAnswer = () => HttpResponse.error()
    const section = await renderExport()
    expect(await within(section).findByText('The copy count could not be read just now.')).toBeTruthy()
    const download = within(section).getByRole('link', { name: 'Download Backup' })
    expect(download.getAttribute('href')).toBe(collectionExportPath('grimoire-backup'))
  })

  it('shows the collection-unavailable state for the page', async () => {
    summaryAnswer = () => problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent' })
    await renderExport()
    expect(await screen.findByRole('heading', { level: 2, name: 'Collection Not Set Up' })).toBeTruthy()
    expect(screen.queryByRole('region', { name: 'Export To A File' })).toBeNull()
    expect(screen.queryByRole('region', { name: 'Import From A File' })).toBeNull()
    expect(document.querySelector('.collection-status')?.textContent?.trim()).toBe('The collection cannot be used right now.')
  })

  it('shows the collection-unavailable state again when Check Again remounts the section over the cached answer', async () => {
    summaryAnswer = () => problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent' })
    await renderExport()
    await fireEvent.click(await screen.findByRole('button', { name: 'Check Again' }))
    expect(await screen.findByRole('heading', { level: 2, name: 'Collection Not Set Up' })).toBeTruthy()
    expect(screen.queryByRole('region', { name: 'Export To A File' })).toBeNull()
  })
})
