import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import { collectionRoutes } from '@/features/collection'
import { notices } from '@/shared/notices'
import { hasUnsavedWork } from '@/shared/unsavedWork'

import AppShell from './AppShell.vue'
import { collectionCard, listResponse } from './collectionFixtures'
import {
  antiforgeryAnswer,
  csv,
  fingerprint,
  manaBoxApplied,
  manaBoxPreview,
  manaBoxRow,
  multipartFields,
  problem,
  refusedManaBoxPreview,
  sessionAnswer,
} from './collectionImportExportFixtures'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'

const previewUrl = '/app-api/collection/import/manabox-csv/preview'
const applyUrl = '/app-api/collection/import/manabox-csv/apply'

let previewAnswer: () => Response = () => HttpResponse.json(manaBoxPreview())
let applyAnswer: () => Response = () => HttpResponse.json(manaBoxApplied)
let applied: Record<string, string>[] = []
let previews = 0

const server = setupServer(
  http.get('/app-api/account/session', () => sessionAnswer()),
  http.get('/app-api/account/antiforgery', () => antiforgeryAnswer()),
  http.get('/app-api/collection/cards', () => HttpResponse.json(listResponse([collectionCard()]))),
  http.get('/app-api/collection/export/:format/summary', ({ params }) =>
    HttpResponse.json({ format: params['format'], copies: 3, copiesIncluded: 3, leftOut: [] }),
  ),
  http.post(previewUrl, () => {
    previews++
    return previewAnswer()
  }),
  http.post(applyUrl, async ({ request }) => {
    applied.push(multipartFields(await request.text()))
    return applyAnswer()
  }),
  http.post('/app-api/analytics/events', () => new HttpResponse(null, { status: 204 })),
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['collection', 'collection-import-export'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  previewAnswer = () => HttpResponse.json(manaBoxPreview())
  applyAnswer = () => HttpResponse.json(manaBoxApplied)
  applied = []
  previews = 0
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  vi.restoreAllMocks()
})
afterAll(() => server.close())

async function renderPage(path = '/cards/import-export') {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  await screen.findByRole('heading', { level: 1, name: 'Import And Export' })
  return router
}

function fileInput(): HTMLInputElement {
  return screen.getByLabelText('ManaBox CSV export')
}

async function choose(file: File | null, input: HTMLInputElement = fileInput()) {
  Object.defineProperty(input, 'files', { value: file === null ? [] : [file], configurable: true })
  await fireEvent.change(input)
}

function importFrom() {
  return screen.getByRole('group', { name: 'Import from' })
}

function announcement() {
  return screen.getByTestId('app-announcer').textContent?.trim() ?? ''
}

function noticeTexts(): string[] {
  return notices.value.map((shown) => shown.text)
}

function notice() {
  return screen.queryByTestId('import-notice')?.textContent?.trim() ?? null
}

describe('the import and export page', () => {
  it('registers lazily under its name and meta', async () => {
    const router = await renderPage()
    const route = router.currentRoute.value
    expect(route.name).toBe('collection-import-export')
    expect(route.meta).toMatchObject({ title: 'Import And Export', navSection: 'collection', requiresSession: true })
    // Lazy: the manifest's record loads the view with import(), so it is never in the initial bundle.
    const record = collectionRoutes.find((entry) => entry.name === 'collection-import-export')
    expect(record?.path).toBe('/cards/import-export')
    expect(typeof record?.component).toBe('function')
    expect(router.hasRoute('collection-import')).toBe(false)
    expect(document.title).toBe('Import And Export · Grimoire')
  })

  it('sends the old address to the new page, dropping its query and hash', async () => {
    const router = await renderPage('/cards/import?from=bookmark#top')
    expect(router.currentRoute.value.fullPath).toBe('/cards/import-export')
  })

  it("renders the design's strings, with ManaBox CSV chosen and no mode choice", async () => {
    await renderPage()
    expect(screen.getByText('Bring cards in from a file, or save your collection to one.')).toBeTruthy()
    const importSection = screen.getByRole('region', { name: 'Import From A File' })
    expect(within(importSection).getByText('Nothing changes until you select Save.')).toBeTruthy()

    const options = within(importFrom()).getAllByRole('radio')
    expect(options.map((option) => (option as HTMLInputElement).checked)).toEqual([true, false])
    expect(within(importFrom()).getByRole('radio', { name: 'ManaBox CSV' }).getAttribute('aria-describedby')).toBeTruthy()
    expect(importFrom().textContent).toContain(
      'A collection, binder, or list export from ManaBox. Adds Magic copies and never changes the ones you have.',
    )
    expect(importFrom().textContent).toContain(
      'A backup from Grimoire on the web or the iPhone app. Merges into your collection or replaces it.',
    )
    expect(screen.queryByRole('group', { name: 'How to restore' })).toBeNull()
    expect(fileInput().getAttribute('accept')).toBe('.csv,text/csv')
    expect(screen.getByText('One .csv file of at most 2 MiB, exported from ManaBox. Choosing a file previews it.')).toBeTruthy()
    expect(screen.getByRole('region', { name: 'Export To A File' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Back To Collection' }).getAttribute('href')).toBe('/cards')
  })

  it('discards a held preview and empties the file control when Import from changes', async () => {
    await renderPage()
    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })
    expect(hasUnsavedWork()).toBe(true)

    await fireEvent.click(within(importFrom()).getByRole('radio', { name: 'Grimoire backup' }))
    expect(screen.queryByRole('heading', { name: 'Import Preview Ready' })).toBeNull()
    expect(screen.queryByLabelText('ManaBox CSV export')).toBeNull()
    expect((screen.getByLabelText('Grimoire backup file') as HTMLInputElement).value).toBe('')
    expect(hasUnsavedWork()).toBe(false)

    await fireEvent.click(within(importFrom()).getByRole('radio', { name: 'ManaBox CSV' }))
    expect(fileInput().value).toBe('')
    expect(screen.queryByTestId('import-preview')).toBeNull()
  })
})

describe('the ManaBox CSV import', () => {
  it('previews a chosen file, holds it as unsaved work, then saves it and returns to the list', async () => {
    const router = await renderPage()

    const chosen = csv()
    await choose(chosen)
    const heading = await screen.findByRole('heading', { name: 'Import Preview Ready' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(announcement()).toBe('Preview ready: 2 copies to add. Nothing has been saved.')
    // The preview takes focus and says it: no action notice.
    expect(noticeTexts()).toEqual([])
    expect(hasUnsavedWork()).toBe(true)

    const result = screen.getByTestId('import-preview')
    expect(within(result).getByText(/Save will skip 1 row\./u)).toBeTruthy()
    expect(within(result).getByText(/Saving the same file again adds its copies again\./u)).toBeTruthy()
    const totals = Object.fromEntries(
      [...result.querySelectorAll('.import-totals div')].map((pair) => [
        pair.querySelector('dt')?.textContent?.trim(),
        pair.querySelector('dd')?.textContent?.trim(),
      ]),
    )
    expect(totals).toEqual({ 'Rows read': '2', 'Rows to import': '1', 'Rows skipped': '1', 'Copies to add': '2', Entries: '1' })
    expect(within(result).getByRole('list', { name: 'Issues' }).textContent).toContain(
      'Line 3, Print not found: No catalog printing matches this row.',
    )

    const table = within(result).getByRole('table', { name: 'Rows. Showing rows 1 to 2 of 2.' })
    const cells = within(table)
      .getAllByRole('row')
      .slice(1)
      .map((tableRow) => [...tableRow.children].map((cell) => cell.textContent?.replace(/\s+/gu, ' ').trim()))
    expect(cells).toEqual([
      ['2', 'Lightning Bolt', 'STA', '105', 'Foil', 'Near Mint', '2', 'Import'],
      ['3', 'Nonexistent Card', 'ZZZ', '9', 'Foil', 'Near Mint', '1', 'Skipped Print not found'],
    ])
    expect(within(result).queryByRole('navigation', { name: 'Preview pages' })).toBeNull()

    const appended = vi.spyOn(FormData.prototype, 'append')
    await fireEvent.click(within(result).getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
    // Save sends the held file again, with the mode and the preview's fingerprint.
    expect(appended.mock.calls.filter(([name]) => name === 'file').map(([, value]) => value)).toEqual([chosen])
    expect(applied).toEqual([{ file: expect.any(String), mode: 'add', previewFingerprint: fingerprint }])
    expect(announcement()).toBe('Imported 2 copies into 1 entry and skipped 1 row.')
    // The list the save lands on shows the outcome as a success notice with no link.
    const saved = await within(await screen.findByRole('region', { name: 'Notices' })).findByText(
      'Imported 2 copies into 1 entry and skipped 1 row.',
    )
    expect(saved.closest('[data-tone]')?.getAttribute('data-tone')).toBe('success')
    expect(within(saved.closest<HTMLElement>('[data-tone]') as HTMLElement).queryByRole('link')).toBeNull()
    expect(notices.value).toMatchObject([{ tone: 'success', timed: true }])
    expect(hasUnsavedWork()).toBe(false)
  })

  it('opens from the Import And Export action on the collection list', async () => {
    const router = await renderPage()
    await router.push('/cards')
    const adds = await screen.findByRole('region', { name: 'Add cards' })
    await fireEvent.click(within(adds).getByRole('link', { name: /^Import And Export/u }))
    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection-import-export'))
  })

  it('renders a refused header as the file-refused state naming the missing columns', async () => {
    previewAnswer = () => HttpResponse.json(refusedManaBoxPreview)
    await renderPage()
    await choose(csv())

    const heading = await screen.findByRole('heading', { level: 3, name: 'File Not Imported' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    const refused = screen.getByTestId('import-refused')
    expect(refused.textContent).toContain('Not a ManaBox export:')
    expect(refused.textContent).toContain('Missing columns: Collector number, Foil, Scryfall ID')
    expect(refused.textContent).not.toContain('Repeated columns')
    expect(within(refused).queryByRole('button', { name: 'Save' })).toBeNull()
    await waitFor(() => expect(announcement()).toBe('The file was not imported. Nothing has been saved.'))
    expect(hasUnsavedWork()).toBe(false)
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })

  it('offers to choose another file from the file-refused state, and previews the file chosen next', async () => {
    previewAnswer = () => HttpResponse.json(refusedManaBoxPreview)
    await renderPage()
    await choose(csv())

    const refused = await screen.findByTestId('import-refused')
    expect(refused.textContent).toContain('Resolve what is listed, then choose the file again.')
    expect(fileInput().disabled).toBe(false)
    expect(fileInput().value).toBe('')

    previewAnswer = () => HttpResponse.json(manaBoxPreview())
    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })
    expect(screen.queryByTestId('import-refused')).toBeNull()
    expect(screen.getByRole('button', { name: 'Save' })).toBeTruthy()
    expect(previews).toBe(2)
  })

  it('shows an incomplete preview without Save', async () => {
    previewAnswer = () =>
      HttpResponse.json(
        manaBoxPreview({
          complete: false,
          totals: { rowsRead: 1, importableRows: 0, skippedRows: 1, copiesToAdd: 0, importGroups: 0 },
          rows: [manaBoxRow({ status: 'skipped', print: null })],
          issues: [
            { severity: 'error', code: 'print_not_found', message: 'No catalog printing matches this row.', lineNumber: 2, details: {} },
            { severity: 'error', code: 'no_importable_rows', message: 'No row can be imported.', lineNumber: null, details: {} },
          ],
        }),
      )
    await renderPage()
    await choose(csv())

    await screen.findByRole('heading', { level: 3, name: 'Import Needs Attention' })
    expect(screen.queryByRole('button', { name: 'Save' })).toBeNull()
    expect(screen.getByRole('list', { name: 'Issues' }).textContent).toContain('File, Nothing to import: No row can be imported.')
    await waitFor(() => expect(announcement()).toBe('The import needs attention. Nothing has been saved.'))
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })

  it('discards the preview when the file changes, or on request with focus on the file control', async () => {
    await renderPage()
    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })

    await choose(null)
    expect(screen.queryByRole('heading', { name: 'Import Preview Ready' })).toBeNull()
    expect(hasUnsavedWork()).toBe(false)

    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })
    await fireEvent.click(screen.getByRole('button', { name: 'Discard Preview' }))
    expect(screen.queryByRole('heading', { name: 'Import Preview Ready' })).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(fileInput()))
    await waitFor(() => expect(announcement()).toBe('Preview discarded. Nothing was saved.'))
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })

  it('pages the rows by 100 and announces each page', async () => {
    const rows = Array.from({ length: 250 }, (_, index) => manaBoxRow({ lineNumber: index + 2 }))
    previewAnswer = () =>
      HttpResponse.json(
        manaBoxPreview({
          rows,
          issues: [],
          totals: { rowsRead: 250, importableRows: 250, skippedRows: 0, copiesToAdd: 500, importGroups: 1 },
        }),
      )
    await renderPage()
    await choose(csv())
    await screen.findByRole('table', { name: 'Rows. Showing rows 1 to 100 of 250.' })
    expect(screen.queryByText(/Save will skip/u)).toBeNull()

    const pages = screen.getByRole('navigation', { name: 'Preview pages' })
    const previous = within(pages).getByRole('button', { name: 'Previous Rows' })
    const next = within(pages).getByRole('button', { name: 'Next Rows' })
    expect(previous.getAttribute('aria-disabled')).toBe('true')
    await fireEvent.click(next)
    await fireEvent.click(next)
    expect(screen.getByRole('table', { name: 'Rows. Showing rows 201 to 250 of 250.' })).toBeTruthy()
    expect(next.getAttribute('aria-disabled')).toBe('true')
    await waitFor(() => expect(announcement()).toBe('Showing rows 201 to 250 of 250.'))
    await fireEvent.click(next)
    expect(screen.getByRole('table', { name: 'Rows. Showing rows 201 to 250 of 250.' })).toBeTruthy()
    expect(within(screen.getByTestId('import-preview')).getAllByRole('row')).toHaveLength(51)
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })

  it('separates thousands in the totals, a row of 1,000 copies, and the saved message', async () => {
    previewAnswer = () =>
      HttpResponse.json(
        manaBoxPreview({
          rows: [manaBoxRow({ copies: 1_000 })],
          issues: [],
          totals: { rowsRead: 6_001, importableRows: 5_001, skippedRows: 1_000, copiesToAdd: 11_718, importGroups: 5_552 },
        }),
      )
    applyAnswer = () =>
      HttpResponse.json({ ...manaBoxApplied, manaBoxCsv: { copiesAdded: 11_718, groupsTouched: 5_552, rowsSkipped: 1_000 } })
    await renderPage()
    await choose(csv())
    const result = await screen.findByTestId('import-preview')
    expect([...result.querySelectorAll('.import-totals dd')].map((total) => total.textContent?.trim())).toEqual([
      '6,001',
      '5,001',
      '1,000',
      '11,718',
      '5,552',
    ])
    expect(result.querySelector('.import-rows tbody tr')?.children[6]?.textContent?.trim()).toBe('1,000')

    await fireEvent.click(within(result).getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(noticeTexts()).toEqual(['Imported 11,718 copies into 5,552 entries and skipped 1,000 rows.']))
  })

  it('discards a stale preview and asks for the file again', async () => {
    applyAnswer = () => problem(409, { type: 'urn:grimoire:problem:collection-import-stale' })
    const router = await renderPage()
    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })

    await fireEvent.click(screen.getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(notice()).toMatch(/^The catalog changed since this preview, so nothing was saved\./u))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByTestId('import-notice')))
    expect(screen.queryByTestId('import-preview')).toBeNull()
    expect(router.currentRoute.value.name).toBe('collection-import-export')
    expect(hasUnsavedWork()).toBe(false)
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })

  it('shows the rebuilt preview of an incomplete apply', async () => {
    applyAnswer = () =>
      problem(422, {
        type: 'urn:grimoire:problem:collection-import-incomplete',
        preview: manaBoxPreview({
          complete: false,
          issues: [{ severity: 'error', code: 'catalog_not_synced', message: 'Not synced.', lineNumber: null, details: {} }],
        }),
      })
    await renderPage()
    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })

    await fireEvent.click(screen.getByRole('button', { name: 'Save' }))
    const heading = await screen.findByRole('heading', { level: 3, name: 'Import Needs Attention' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(screen.queryByRole('button', { name: 'Save' })).toBeNull()
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })

  it('keeps the preview on a conflict with the retry message', async () => {
    applyAnswer = () => problem(409, { type: 'urn:grimoire:problem:collection-conflict' })
    await renderPage()
    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })

    await fireEvent.click(screen.getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(notice()).toBe('Someone else changed this collection at the same moment. Try again.'))
    expect(screen.getByRole('heading', { name: 'Import Preview Ready' })).toBeTruthy()
    expect(hasUnsavedWork()).toBe(true)
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })

  it('marks the file control for an oversized body and focuses it', async () => {
    previewAnswer = () => problem(413, { type: 'urn:grimoire:problem:payload-too-large' })
    await renderPage()
    await choose(csv())

    await waitFor(() => expect(fileInput().getAttribute('aria-invalid')).toBe('true'))
    expect(screen.getByText('The file is larger than 2 MiB. Export one binder at a time.')).toBeTruthy()
    expect(fileInput().getAttribute('aria-describedby')).toBe('collection-import-file-hint collection-import-file-error')
    await waitFor(() => expect(document.activeElement).toBe(fileInput()))
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })

  it('replaces the view when the collection is unavailable, moves focus to the heading, and checks again', async () => {
    previewAnswer = () => problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent' })
    await renderPage()
    fileInput().focus()
    await choose(csv())

    await screen.findByRole('heading', { level: 2, name: 'Collection Not Set Up' })
    const heading = screen.getByRole('heading', { level: 1, name: 'Import And Export' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(document.querySelector('.collection-status')?.textContent?.trim()).toBe('The collection cannot be used right now.')
    expect(screen.queryByRole('region', { name: 'Export To A File' })).toBeNull()
    await fireEvent.click(screen.getByRole('button', { name: 'Check Again' }))
    expect(screen.getByLabelText('ManaBox CSV export')).toBeTruthy()
  })

  it('replaces the view when a save finds the collection unavailable', async () => {
    applyAnswer = () => problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'incompatible' })
    await renderPage()
    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })

    const save = screen.getByRole('button', { name: 'Save' })
    save.focus()
    await fireEvent.click(save)
    await screen.findByRole('heading', { level: 2, name: 'Collection Not Readable' })
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1, name: 'Import And Export' })),
    )
  })

  it('previews the same file again when it is chosen again, naming the file', async () => {
    await renderPage()
    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })
    expect(screen.getByText('From export.csv')).toBeTruthy()
    // The control is emptied after each choice, so the browser reports the same file as a change.
    expect(fileInput().value).toBe('')

    previewAnswer = () => HttpResponse.json(refusedManaBoxPreview)
    await choose(csv())
    await screen.findByRole('heading', { name: 'File Not Imported' })
    expect(previews).toBe(2)
  })

  it('drops the answer for a file that was replaced while it uploaded', async () => {
    let release = () => {}
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    previewAnswer = () => HttpResponse.json(refusedManaBoxPreview)
    server.use(
      http.post(previewUrl, async () => {
        previews++
        if (previews === 1) {
          await held
          return HttpResponse.json(manaBoxPreview())
        }
        return previewAnswer()
      }),
    )
    await renderPage()
    await choose(csv())
    await waitFor(() => expect(previews).toBe(1))
    await choose(new File(['x'], 'other.csv', { type: 'text/csv' }))
    await screen.findByRole('heading', { name: 'File Not Imported' })

    release()
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(screen.queryByRole('heading', { name: 'Import Preview Ready' })).toBeNull()
    expect(screen.getByText('From other.csv')).toBeTruthy()
  })

  it('reports a failed upload on the file control', async () => {
    previewAnswer = () => HttpResponse.error()
    await renderPage()
    await choose(csv())

    await waitFor(() =>
      expect(screen.getByText('The file could not be read just now. Check your connection, then choose it again.')).toBeTruthy(),
    )
    expect(fileInput().getAttribute('aria-invalid')).toBe('true')
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })
})
