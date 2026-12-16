import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { CollectionImportPreview, CollectionImportRow, CollectionManaBoxCsvPreview } from '@/api'

import { notices } from '@/shared/notices'
import { hasUnsavedWork } from '@/shared/unsavedWork'

import AppShell from './AppShell.vue'
import { collectionCard, listResponse } from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'

const previewUrl = '/app-api/collection/import/manabox-csv/preview'
const applyUrl = '/app-api/collection/import/manabox-csv/apply'
const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'
const sourceText = 'Name,Set code,Collector number,Foil,Quantity,Scryfall ID\nLightning Bolt,STA,105,foil,2,b14fae63\n'
const fingerprint = 'f'.repeat(64)

function row(overrides: Partial<CollectionImportRow> = {}): CollectionImportRow {
  return {
    lineNumber: 2,
    status: 'importable',
    sourceName: 'Lightning Bolt',
    sourceSetCode: 'sta',
    sourceCollectorNumber: '105',
    print: { id: 'b14fae63-2e82-49c1-8e62-d84a65f27479', name: 'Lightning Bolt', setCode: 'sta', collectorNumber: '105' },
    finish: 'foil',
    condition: 'near_mint',
    copies: 2,
    ...overrides,
  }
}

/** The parts of a preview a test changes: its completeness and its `manaBoxCsv` section. */
type PreviewParts = Partial<Pick<CollectionImportPreview, 'complete'> & CollectionManaBoxCsvPreview>

/** A complete ManaBox CSV preview envelope of one importable row and one skipped row. */
function preview({ complete = true, ...section }: PreviewParts = {}): CollectionImportPreview {
  return {
    format: 'manabox-csv',
    mode: 'add',
    complete,
    previewFingerprint: fingerprint,
    sourceHash: 'a'.repeat(64),
    manaBoxCsv: manaBoxCsv(section),
    grimoireBackup: null,
  }
}

function manaBoxCsv(overrides: Partial<CollectionManaBoxCsvPreview>): CollectionManaBoxCsvPreview {
  return {
    totals: { rowsRead: 2, importableRows: 1, skippedRows: 1, copiesToAdd: 2, importGroups: 1 },
    rows: [
      row(),
      row({
        lineNumber: 3,
        status: 'skipped',
        sourceName: 'Nonexistent Card',
        sourceSetCode: 'zzz',
        sourceCollectorNumber: '9',
        print: null,
        copies: 1,
      }),
    ],
    issues: [
      {
        severity: 'error',
        code: 'print_not_found',
        message: 'No catalog printing matches this row.',
        lineNumber: 3,
        details: {},
      },
    ],
    ...overrides,
  }
}

/**
 * The parts of a multipart body by name: a file part as its file name, any other as its value.
 * The test runtime's multipart encoder cannot read jsdom's File, so neither a file's bytes nor its
 * name are compared here; the save test checks the File appended instead.
 */
function multipartFields(body: string): Record<string, string> {
  const fields: Record<string, string> = {}
  for (const part of body.split(/--[-\w]+/u)) {
    const match = /name="([^"]+)"(?:; filename="([^"]*)")?\r\n(?:[^\r]+\r\n)*\r\n([\s\S]*)\r\n$/u.exec(part)
    if (match?.[1] !== undefined) {
      fields[match[1]] = match[2] ?? match[3] ?? ''
    }
  }
  return fields
}

const refusedPreview = preview({
  complete: false,
  totals: { rowsRead: 0, importableRows: 0, skippedRows: 0, copiesToAdd: 0, importGroups: 0 },
  rows: [],
  issues: [
    {
      severity: 'error',
      code: 'unsupported_csv_header',
      message: 'The file is not a ManaBox export: its header is missing or repeats a required column.',
      lineNumber: null,
      details: { duplicated: '', missing: 'Collector number, Foil, Scryfall ID' },
    },
  ],
})

let previewAnswer: () => Response = () => HttpResponse.json(preview())
const appliedEnvelope = {
  format: 'manabox-csv',
  manaBoxCsv: { copiesAdded: 2, groupsTouched: 1, rowsSkipped: 1 },
  grimoireBackup: null,
}
let applyAnswer: () => Response = () => HttpResponse.json(appliedEnvelope)
let applied: Record<string, string>[] = []
let previews = 0

function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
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
  http.get('/app-api/collection/cards', () => HttpResponse.json(listResponse([collectionCard()]))),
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
await loadRouteViews(['collection', 'collection-import'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  previewAnswer = () => HttpResponse.json(preview())
  applyAnswer = () => HttpResponse.json(appliedEnvelope)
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

async function renderImport() {
  window.history.replaceState(null, '', '/cards/import')
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  await screen.findByRole('heading', { level: 1, name: 'Import Cards' })
  return router
}

function fileInput(): HTMLInputElement {
  return screen.getByLabelText('ManaBox CSV export')
}

async function choose(file: File | null) {
  const input = fileInput()
  Object.defineProperty(input, 'files', { value: file === null ? [] : [file], configurable: true })
  await fireEvent.change(input)
}

const csv = () => new File([sourceText], 'export.csv', { type: 'text/csv' })

function announcement() {
  return screen.getByTestId('app-announcer').textContent?.trim() ?? ''
}

function noticeTexts(): string[] {
  return notices.value.map((shown) => shown.text)
}

function notice() {
  return screen.queryByTestId('import-notice')?.textContent?.trim() ?? null
}

describe('collection import', () => {
  it('previews a chosen file, holds it as unsaved work, then saves it and returns to the list', async () => {
    const router = await renderImport()
    expect(document.title).toBe('Import Cards · Grimoire')
    expect(screen.getByText(/Nothing is saved until you select Save\./u)).toBeTruthy()
    expect(fileInput().getAttribute('accept')).toBe('.csv')

    const chosen = csv()
    await choose(chosen)
    const heading = await screen.findByRole('heading', { level: 2, name: 'Import Preview Ready' })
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
    expect(totals).toEqual({ 'Rows read': '2', 'Rows to import': '1', 'Rows skipped': '1', 'Copies to add': '2', Groups: '1' })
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
    expect(announcement()).toBe('Imported 2 copies into 1 group and skipped 1 row.')
    // The list the save lands on shows the outcome as a success notice with no link.
    const saved = await within(await screen.findByRole('region', { name: 'Notices' })).findByText(
      'Imported 2 copies into 1 group and skipped 1 row.',
    )
    expect(saved.closest('[data-tone]')?.getAttribute('data-tone')).toBe('success')
    expect(within(saved.closest<HTMLElement>('[data-tone]') as HTMLElement).queryByRole('link')).toBeNull()
    expect(notices.value).toMatchObject([{ tone: 'success', timed: true }])
    expect(hasUnsavedWork()).toBe(false)
  })

  it('opens from the Import action on the collection list', async () => {
    const router = await renderImport()
    await router.push('/cards')
    const adds = await screen.findByRole('region', { name: 'Add cards' })
    await fireEvent.click(within(adds).getByRole('link', { name: /^Import/u }))
    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection-import'))
  })

  it('renders a refused header as the file-refused state naming the missing columns', async () => {
    previewAnswer = () => HttpResponse.json(refusedPreview)
    await renderImport()
    await choose(csv())

    const heading = await screen.findByRole('heading', { level: 2, name: 'File Not Imported' })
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

  it('shows an incomplete preview without Save', async () => {
    previewAnswer = () =>
      HttpResponse.json(
        preview({
          complete: false,
          totals: { rowsRead: 1, importableRows: 0, skippedRows: 1, copiesToAdd: 0, importGroups: 0 },
          rows: [row({ status: 'skipped', print: null })],
          issues: [
            { severity: 'error', code: 'print_not_found', message: 'No catalog printing matches this row.', lineNumber: 2, details: {} },
            { severity: 'error', code: 'no_importable_rows', message: 'No row can be imported.', lineNumber: null, details: {} },
          ],
        }),
      )
    await renderImport()
    await choose(csv())

    await screen.findByRole('heading', { level: 2, name: 'Import Needs Attention' })
    expect(screen.queryByRole('button', { name: 'Save' })).toBeNull()
    expect(screen.getByRole('list', { name: 'Issues' }).textContent).toContain('File, Nothing to import: No row can be imported.')
    await waitFor(() => expect(announcement()).toBe('The import needs attention. Nothing has been saved.'))
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })

  it('discards the preview when the file changes, or on request with focus on the file control', async () => {
    await renderImport()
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
    const rows = Array.from({ length: 250 }, (_, index) => row({ lineNumber: index + 2 }))
    previewAnswer = () =>
      HttpResponse.json(
        preview({ rows, issues: [], totals: { rowsRead: 250, importableRows: 250, skippedRows: 0, copiesToAdd: 500, importGroups: 1 } }),
      )
    await renderImport()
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
    expect(screen.getAllByRole('row')).toHaveLength(51)
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })

  it('discards a stale preview and asks for the file again', async () => {
    applyAnswer = () => problem(409, { type: 'urn:grimoire:problem:collection-import-stale' })
    const router = await renderImport()
    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })

    await fireEvent.click(screen.getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(notice()).toMatch(/^The catalog changed since this preview, so nothing was saved\./u))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByTestId('import-notice')))
    expect(screen.queryByTestId('import-preview')).toBeNull()
    expect(router.currentRoute.value.name).toBe('collection-import')
    expect(hasUnsavedWork()).toBe(false)
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })

  it('shows the rebuilt preview of an incomplete apply', async () => {
    applyAnswer = () =>
      problem(422, {
        type: 'urn:grimoire:problem:collection-import-incomplete',
        preview: preview({
          complete: false,
          issues: [{ severity: 'error', code: 'catalog_not_synced', message: 'Not synced.', lineNumber: null, details: {} }],
        }),
      })
    await renderImport()
    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })

    await fireEvent.click(screen.getByRole('button', { name: 'Save' }))
    const heading = await screen.findByRole('heading', { level: 2, name: 'Import Needs Attention' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(screen.queryByRole('button', { name: 'Save' })).toBeNull()
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })

  it('keeps the preview on a conflict with the retry message', async () => {
    applyAnswer = () => problem(409, { type: 'urn:grimoire:problem:collection-conflict' })
    await renderImport()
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
    await renderImport()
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
    await renderImport()
    fileInput().focus()
    await choose(csv())

    await screen.findByRole('heading', { level: 2, name: 'Collection Not Set Up' })
    const heading = screen.getByRole('heading', { level: 1, name: 'Import Cards' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(document.querySelector('.collection-status')?.textContent?.trim()).toBe('The import cannot be used right now.')
    await fireEvent.click(screen.getByRole('button', { name: 'Check Again' }))
    expect(screen.getByLabelText('ManaBox CSV export')).toBeTruthy()
  })

  it('replaces the view when a save finds the collection unavailable', async () => {
    applyAnswer = () => problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'incompatible' })
    await renderImport()
    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })

    const save = screen.getByRole('button', { name: 'Save' })
    save.focus()
    await fireEvent.click(save)
    await screen.findByRole('heading', { level: 2, name: 'Collection Not Readable' })
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1, name: 'Import Cards' })))
  })

  it('previews the same file again when it is chosen again, naming the file', async () => {
    await renderImport()
    await choose(csv())
    await screen.findByRole('heading', { name: 'Import Preview Ready' })
    expect(screen.getByText('From export.csv')).toBeTruthy()
    // The control is emptied after each choice, so the browser reports the same file as a change.
    expect(fileInput().value).toBe('')

    previewAnswer = () => HttpResponse.json(refusedPreview)
    await choose(csv())
    await screen.findByRole('heading', { name: 'File Not Imported' })
    expect(previews).toBe(2)
  })

  it('drops the answer for a file that was replaced while it uploaded', async () => {
    let release = () => {}
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    previewAnswer = () => HttpResponse.json(refusedPreview)
    server.use(
      http.post(previewUrl, async () => {
        previews++
        if (previews === 1) {
          await held
          return HttpResponse.json(preview())
        }
        return previewAnswer()
      }),
    )
    await renderImport()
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
    await renderImport()
    await choose(csv())

    await waitFor(() =>
      expect(screen.getByText('The file could not be read just now. Check your connection, then choose it again.')).toBeTruthy(),
    )
    expect(fileInput().getAttribute('aria-invalid')).toBe('true')
    // The page shows this itself: no action notice.
    expect(noticeTexts()).toEqual([])
  })
})
