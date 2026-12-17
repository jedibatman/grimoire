import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { CollectionImportPreview } from '@/api'

import { notices } from '@/shared/notices'
import { hasUnsavedWork } from '@/shared/unsavedWork'

import AppShell from './AppShell.vue'
import { collectionCard, listResponse } from './collectionFixtures'
import {
  antiforgeryAnswer,
  backupApplied,
  backupChange,
  backupFile,
  backupIssue,
  backupPreview,
  fingerprint,
  multipartFields,
  problem,
  refusedBackupPreview,
  sessionAnswer,
  type BackupPreviewParts,
} from './collectionImportExportFixtures'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'

const previewUrl = '/app-api/collection/import/grimoire-backup/preview'
const applyUrl = '/app-api/collection/import/grimoire-backup/apply'

const anotherAccountMergeNote =
  'This backup came from another Grimoire account, so its copies will be added as new copies. Merging it again will add them again. If it is your own backup from an older account, Replace makes your collection match it instead.'
const iphoneSentence =
  "To keep the iPhone in step with this account, replace the iPhone's collection with a backup exported here."

/** Answers each preview from the parts, with the mode the request sent. */
let previewParts: (mode: 'merge' | 'replace', noAccountIds: string) => BackupPreviewParts | CollectionImportPreview = () => ({})
let previewAnswer: ((fields: Record<string, string>) => Response) | null = null
let applyAnswer: () => Response = () => HttpResponse.json(backupApplied())
let previewed: Record<string, string>[] = []
let applied: Record<string, string>[] = []

function answerPreview(fields: Record<string, string>): Response {
  if (previewAnswer) {
    return previewAnswer(fields)
  }
  const mode = fields['mode'] === 'replace' ? 'replace' : 'merge'
  const parts = previewParts(mode, fields['noAccountIds'] ?? '')
  return HttpResponse.json('format' in parts ? parts : backupPreview({ mode, ...parts }))
}

const server = setupServer(
  http.get('/app-api/account/session', () => sessionAnswer()),
  http.get('/app-api/account/antiforgery', () => antiforgeryAnswer()),
  http.get('/app-api/collection/cards', () => HttpResponse.json(listResponse([collectionCard()]))),
  http.get('/app-api/collection/export/:format/summary', ({ params }) =>
    HttpResponse.json({ format: params['format'], copies: 3, copiesIncluded: 3, leftOut: [] }),
  ),
  http.post(previewUrl, async ({ request }) => {
    const fields = multipartFields(await request.text())
    previewed.push(fields)
    return answerPreview(fields)
  }),
  http.post(applyUrl, async ({ request }) => {
    applied.push(multipartFields(await request.text()))
    return applyAnswer()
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
  previewParts = () => ({})
  previewAnswer = null
  applyAnswer = () => HttpResponse.json(backupApplied())
  previewed = []
  applied = []
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  vi.restoreAllMocks()
})
afterAll(() => server.close())

async function renderBackup() {
  window.history.replaceState(null, '', '/cards/import-export')
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  await screen.findByRole('heading', { level: 1, name: 'Import And Export' })
  await fireEvent.click(within(screen.getByRole('group', { name: 'Import from' })).getByRole('radio', { name: 'Grimoire backup' }))
  return router
}

function fileInput(): HTMLInputElement {
  return screen.getByLabelText('Grimoire backup file')
}

async function choose(file: File | null) {
  const input = fileInput()
  Object.defineProperty(input, 'files', { value: file === null ? [] : [file], configurable: true })
  await fireEvent.change(input)
}

async function choosePreviewed(file: File = backupFile()) {
  await choose(file)
  return screen.findByRole('heading', { level: 3, name: 'Preview' })
}

/** Holds every preview answer until the returned function is called. */
function holdPreviews(): () => void {
  let release = () => {}
  const held = new Promise<void>((resolve) => {
    release = resolve
  })
  server.use(
    http.post(previewUrl, async ({ request }) => {
      const fields = multipartFields(await request.text())
      previewed.push(fields)
      await held
      return answerPreview(fields)
    }),
  )
  return release
}

function fileError() {
  return document.getElementById('collection-backup-file-error')?.textContent?.trim() ?? null
}

function modes() {
  return screen.getByRole('group', { name: 'How to restore' })
}

async function pickMode(name: 'Merge' | 'Replace') {
  await fireEvent.click(within(modes()).getByRole('radio', { name }))
}

function noAccountChoice() {
  return screen.queryByRole('group', { name: "This backup doesn't name a Grimoire account" })
}

function result() {
  return screen.getByTestId('backup-preview')
}

function note() {
  return result().querySelector('.backup-note')?.textContent?.replace(/\s+/gu, ' ').trim() ?? null
}

function announcement() {
  return screen.getByTestId('app-announcer').textContent?.trim() ?? ''
}

function noticeTexts(): string[] {
  return notices.value.map((shown) => shown.text)
}

function escape(dialog: HTMLElement) {
  return fireEvent(dialog, new Event('cancel', { cancelable: true }))
}

describe('the Grimoire backup import', () => {
  it('offers the two modes, Merge first, and says Merge brings deleted copies back', async () => {
    await renderBackup()
    const options = within(modes()).getAllByRole('radio') as HTMLInputElement[]
    expect(options.map((option) => option.checked)).toEqual([true, false])
    expect(modes().textContent).toContain(
      'add new copies and update changed ones. Nothing is removed, so copies you deleted since the backup come back.',
    )
    expect(modes().textContent).toContain(
      'make your collection match the backup exactly. Copies not in the backup are deleted.',
    )
    expect(fileInput().getAttribute('accept')).toBe(
      '.grimoirebackup,.json,application/json,application/vnd.grimoire.collection-backup+json',
    )
    expect(screen.getByText('One .grimoirebackup or .json file of at most 64 MiB. Choosing a file previews it.')).toBeTruthy()
    expect(noAccountChoice()).toBeNull()
  })

  it('previews a chosen file at once in the chosen mode, and again when the mode changes', async () => {
    await renderBackup()
    await pickMode('Replace')
    await choosePreviewed()
    expect(previewed).toEqual([{ file: expect.any(String), mode: 'replace', noAccountIds: 'use' }])

    await pickMode('Merge')
    await waitFor(() => expect(previewed).toHaveLength(2))
    expect(previewed[1]).toEqual({ file: expect.any(String), mode: 'merge', noAccountIds: 'use' })
    await waitFor(() => expect(screen.getByRole('button', { name: 'Merge Into Collection' })).toBeTruthy())
  })

  it('shows the preview: totals, issue counts and lines, changes, and the mode save', async () => {
    previewParts = () => ({
      section: {
        issueCounts: [
          { severity: 'warning', code: 'print_not_in_catalog', count: 1 },
          { severity: 'error', code: 'invalid_name', count: 2 },
        ],
        issues: [
          backupIssue(),
          backupIssue({ severity: 'error', code: 'invalid_name', index: 4, message: 'The name is missing.' }),
        ],
      },
    })
    await renderBackup()
    const heading = await choosePreviewed()
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(announcement()).toBe('Preview ready: 1 to add, 1 to update. Nothing has been saved.')
    expect(hasUnsavedWork()).toBe(true)
    expect(noticeTexts()).toEqual([])

    const totals = [...result().querySelectorAll('.backup-totals li')].map((item) => item.textContent?.trim())
    expect(totals).toEqual(['3 copies in the backup', '1 to add', '1 to update', '1 unchanged'])

    expect(within(result()).getByRole('heading', { level: 4, name: 'Issues' })).toBeTruthy()
    const counts = [...result().querySelectorAll('.backup-issue-counts li')].map((item) => item.textContent?.trim())
    expect(counts).toEqual(['Warning: print_not_in_catalog, 1 copy', 'Error: invalid_name, 2 copies'])
    const lines = [...result().querySelectorAll('.backup-issue-lines li')].map((item) =>
      item.textContent?.replace(/\s+/gu, ' ').trim(),
    )
    expect(lines).toEqual([
      "Warning: copy 2: This print isn't in the card catalog. The copy is restored without a print and has no price. print_not_in_catalog",
      'Error: copy 5: The name is missing. invalid_name',
    ])
    expect(result().querySelector('.backup-issue-lines code')?.textContent).toBe('print_not_in_catalog')

    expect(within(result()).getByRole('heading', { level: 4, name: 'Changes' })).toBeTruthy()
    const table = within(result()).getByRole('table', { name: 'Changes' })
    const headers = within(table)
      .getAllByRole('columnheader')
      .map((cell) => cell.textContent?.trim())
    expect(headers).toEqual(['Action', 'Card', 'Set', 'Number', 'Finish', 'Condition', 'Copies'])
    const cells = within(table)
      .getAllByRole('row')
      .slice(1)
      .map((row) => [...row.children].map((cell) => cell.textContent?.trim()))
    expect(cells).toEqual([
      ['Add', 'Lightning Bolt', 'STA', '105', 'Foil', 'Near Mint', '1'],
      ['Update', 'Counterspell', '', '', 'Foil', 'Near Mint', '1'],
    ])
    expect(within(result()).queryByRole('navigation', { name: 'Change pages' })).toBeNull()
    expect(within(result()).getByRole('button', { name: 'Merge Into Collection' })).toBeTruthy()
    expect(within(result()).getByRole('button', { name: 'Discard Preview' })).toBeTruthy()
  })

  it('names the replace save', async () => {
    await renderBackup()
    await pickMode('Replace')
    await choosePreviewed()
    expect(within(result()).getByRole('button', { name: 'Replace Collection' })).toBeTruthy()
  })

  it('shows a refused file with its message, no Save, and nothing held', async () => {
    previewParts = () => refusedBackupPreview()
    await renderBackup()
    await choose(backupFile())

    const heading = await screen.findByRole('heading', { level: 3, name: "This File Can't Be Restored" })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    const refused = screen.getByTestId('backup-refused')
    expect(refused.textContent).toContain(
      'This backup was made by a newer version of Grimoire. Update Grimoire, then try again.',
    )
    expect(within(refused).queryByRole('button')).toBeNull()
    await waitFor(() => expect(announcement()).toBe('The file was not restored. Nothing has been saved.'))
    expect(hasUnsavedWork()).toBe(false)
    expect(screen.queryByTestId('backup-preview')).toBeNull()
  })

  it('heads an incomplete preview Preview, without Save', async () => {
    previewParts = () => ({
      complete: false,
      section: {
        issueCounts: [{ severity: 'error', code: 'row_errors_block_replace', count: 1 }],
        issues: [
          backupIssue({
            severity: 'error',
            code: 'row_errors_block_replace',
            index: null,
            copyId: null,
            message: 'Replace needs every copy in the backup to be valid. Fix or remove the copies with errors, or use Merge.',
          }),
        ],
      },
    })
    await renderBackup()
    await choosePreviewed()
    await waitFor(() => expect(announcement()).toBe('The backup needs attention. Nothing has been saved.'))
    expect(within(result()).queryByRole('button', { name: 'Merge Into Collection' })).toBeNull()
    expect(within(result()).getByRole('button', { name: 'Discard Preview' })).toBeTruthy()
    expect(result().querySelector('.backup-issue-lines li')?.textContent?.replace(/\s+/gu, ' ').trim()).toBe(
      'Error: Replace needs every copy in the backup to be valid. Fix or remove the copies with errors, or use Merge. row_errors_block_replace',
    )
  })

  it('notes when the issues or the changes were cut short', async () => {
    previewParts = () => ({
      section: {
        issueCounts: [
          { severity: 'warning', code: 'print_not_in_catalog', count: 1200 },
          { severity: 'error', code: 'invalid_name', count: 34 },
        ],
        issuesTruncated: true,
        changesTruncated: true,
      },
    })
    await renderBackup()
    await choosePreviewed()
    expect(within(result()).getByText('Showing the first 1,000 of 1,234 issues.')).toBeTruthy()
    expect(within(result()).getByText('Showing the first 2,000 changes.')).toBeTruthy()
  })

  it('pages 250 change groups by 100 with Previous Changes and Next Changes', async () => {
    const changes = Array.from({ length: 250 }, (_, index) => backupChange({ name: `Card ${String(index + 1)}` }))
    previewParts = () => ({ section: { changes } })
    await renderBackup()
    await choosePreviewed()

    const table = within(result()).getByRole('table', { name: 'Changes' })
    expect(within(table).getAllByRole('row')).toHaveLength(101)
    const pages = within(result()).getByRole('navigation', { name: 'Change pages' })
    expect(within(result()).getByText('Showing changes 1 to 100 of 250.')).toBeTruthy()
    const previous = within(pages).getByRole('button', { name: 'Previous Changes' })
    const next = within(pages).getByRole('button', { name: 'Next Changes' })
    expect(previous.getAttribute('aria-disabled')).toBe('true')
    await fireEvent.click(next)
    expect(within(result()).getByText('Showing changes 101 to 200 of 250.')).toBeTruthy()
    await fireEvent.click(next)
    expect(within(result()).getByText('Showing changes 201 to 250 of 250.')).toBeTruthy()
    expect(within(table).getAllByRole('row')).toHaveLength(51)
    expect(next.getAttribute('aria-disabled')).toBe('true')
    await waitFor(() => expect(announcement()).toBe('Showing changes 201 to 250 of 250.'))
  })

  it('shows the page line but no pager for 100 change groups', async () => {
    const changes = Array.from({ length: 100 }, (_, index) => backupChange({ name: `Card ${String(index + 1)}` }))
    previewParts = () => ({ section: { changes } })
    await renderBackup()
    await choosePreviewed()
    expect(within(result()).getByText('Showing changes 1 to 100 of 100.')).toBeTruthy()
    expect(within(result()).queryByRole('navigation', { name: 'Change pages' })).toBeNull()
    expect(within(result()).queryByRole('button', { name: 'Next Changes' })).toBeNull()
  })

  it('saves a merge, says so while it works, and returns to the list with the saved message', async () => {
    let release = () => {}
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    applyAnswer = () => HttpResponse.json(backupApplied())
    server.use(
      http.post(applyUrl, async ({ request }) => {
        applied.push(multipartFields(await request.text()))
        await held
        return applyAnswer()
      }),
    )
    const router = await renderBackup()
    const chosen = backupFile()
    await choosePreviewed(chosen)

    const appended = vi.spyOn(FormData.prototype, 'append')
    const save = within(result()).getByRole('button', { name: 'Merge Into Collection' })
    await fireEvent.click(save)
    await waitFor(() => expect(document.querySelector('.collection-status')?.textContent?.trim()).toBe('Saving the import…'))
    expect(save.getAttribute('aria-disabled')).toBe('true')
    release()

    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
    expect(appended.mock.calls.filter(([name]) => name === 'file').map(([, value]) => value)).toEqual([chosen])
    expect(applied).toEqual([
      { file: expect.any(String), mode: 'merge', previewFingerprint: fingerprint, noAccountIds: 'use' },
    ])
    const saved = await within(await screen.findByRole('region', { name: 'Notices' })).findByText(
      'Backup merged: 1 added, 1 updated.',
    )
    expect(saved.closest('[data-tone]')?.getAttribute('data-tone')).toBe('success')
    expect(hasUnsavedWork()).toBe(false)
  })

  it('discards a stale preview and asks for the file again', async () => {
    applyAnswer = () => problem(409, { type: 'urn:grimoire:problem:collection-import-stale' })
    const router = await renderBackup()
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Merge Into Collection' }))

    const shown = await screen.findByTestId('backup-notice')
    expect(shown.textContent?.trim()).toBe(
      'Your collection or the catalog changed since the preview. Choose the file again to see a fresh preview.',
    )
    await waitFor(() => expect(document.activeElement).toBe(shown))
    expect(screen.queryByTestId('backup-preview')).toBeNull()
    expect(router.currentRoute.value.name).toBe('collection-import-export')
    expect(hasUnsavedWork()).toBe(false)
    expect(noticeTexts()).toEqual([])
  })

  it('refuses a file over 64 MiB before sending it, and says the same for a 413', async () => {
    await renderBackup()
    const large = backupFile()
    Object.defineProperty(large, 'size', { value: 67_108_865 })
    await choose(large)
    await waitFor(() => expect(fileInput().getAttribute('aria-invalid')).toBe('true'))
    expect(fileError()).toBe('The file is larger than 64 MiB.')
    expect(fileInput().getAttribute('aria-describedby')).toBe('collection-backup-file-hint collection-backup-file-error')
    expect(previewed).toEqual([])
    await waitFor(() => expect(document.activeElement).toBe(fileInput()))

    previewAnswer = () => problem(413, { type: 'urn:grimoire:problem:payload-too-large' })
    await choose(backupFile())
    await waitFor(() => expect(previewed).toHaveLength(1))
    await waitFor(() => expect(fileError()).toBe('The file is larger than 64 MiB.'))
  })

  it('holds the mode while the first preview uploads, so the preview matches the chosen mode', async () => {
    const release = holdPreviews()
    await renderBackup()
    await pickMode('Replace')
    await choose(backupFile())
    await waitFor(() => expect(previewed).toHaveLength(1))
    expect((modes() as HTMLFieldSetElement).disabled).toBe(true)
    // A browser ignores a click inside a disabled fieldset. jsdom does not, so the click changes
    // the mode mid-upload, and the page must drop the replace answer and preview again as a merge.
    await pickMode('Merge')
    expect((within(modes()).getByRole('radio', { name: 'Merge' }) as HTMLInputElement).checked).toBe(true)

    release()
    await waitFor(() => expect(within(result()).getByRole('button', { name: 'Merge Into Collection' })).toBeTruthy())
    await waitFor(() => expect((modes() as HTMLFieldSetElement).disabled).toBe(false))
    expect(previewed).toEqual([
      { file: expect.any(String), mode: 'replace', noAccountIds: 'use' },
      { file: expect.any(String), mode: 'merge', noAccountIds: 'use' },
    ])
    await fireEvent.click(within(result()).getByRole('button', { name: 'Merge Into Collection' }))
    await waitFor(() => expect(applied).toHaveLength(1))
    expect(applied[0]?.['mode']).toBe('merge')
  })

  it('holds both choices while a new choice previews the file again', async () => {
    previewParts = () => ({ account: 'none' })
    await renderBackup()
    await choosePreviewed()
    const release = holdPreviews()
    await fireEvent.click(within(noAccountChoice() as HTMLElement).getByRole('radio', { name: 'Add every copy as new' }))
    await waitFor(() => expect(previewed).toHaveLength(2))
    expect((modes() as HTMLFieldSetElement).disabled).toBe(true)
    expect((noAccountChoice() as HTMLFieldSetElement).disabled).toBe(true)

    release()
    await waitFor(() => expect((noAccountChoice() as HTMLFieldSetElement).disabled).toBe(false))
    expect((modes() as HTMLFieldSetElement).disabled).toBe(false)
  })

  it('shows the rebuilt preview of an incomplete apply', async () => {
    applyAnswer = () =>
      problem(422, {
        type: 'urn:grimoire:problem:collection-import-incomplete',
        preview: backupPreview({
          complete: false,
          section: {
            issueCounts: [{ severity: 'error', code: 'invalid_name', count: 1 }],
            issues: [backupIssue({ severity: 'error', code: 'invalid_name', index: 2, message: 'The name is missing.' })],
          },
        }),
      })
    await renderBackup()
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Merge Into Collection' }))

    await waitFor(() => expect(announcement()).toBe('The backup needs attention. Nothing has been saved.'))
    const heading = screen.getByRole('heading', { level: 3, name: 'Preview' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(within(result()).queryByRole('button', { name: 'Merge Into Collection' })).toBeNull()
    expect(noticeTexts()).toEqual([])
  })

  it('keeps the preview on a conflict with the retry message', async () => {
    applyAnswer = () => problem(409, { type: 'urn:grimoire:problem:collection-conflict' })
    await renderBackup()
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Merge Into Collection' }))

    await waitFor(() =>
      expect(screen.getByTestId('backup-notice').textContent?.trim()).toBe(
        'Someone else changed this collection at the same moment. Try again.',
      ),
    )
    expect(screen.getByRole('heading', { level: 3, name: 'Preview' })).toBeTruthy()
    expect(hasUnsavedWork()).toBe(true)
    expect(noticeTexts()).toEqual([])
  })

  it('replaces the view when a preview finds the collection unavailable, and checks again', async () => {
    previewAnswer = () => problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent' })
    await renderBackup()
    fileInput().focus()
    await choose(backupFile())

    await screen.findByRole('heading', { level: 2, name: 'Collection Not Set Up' })
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1, name: 'Import And Export' })),
    )
    expect(document.querySelector('.collection-status')?.textContent?.trim()).toBe('The import cannot be used right now.')
    await fireEvent.click(screen.getByRole('button', { name: 'Check Again' }))
    expect(screen.getByLabelText('Grimoire backup file')).toBeTruthy()
  })

  it('replaces the view when a save finds the collection unavailable', async () => {
    applyAnswer = () => problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'incompatible' })
    await renderBackup()
    await choosePreviewed()
    const save = within(result()).getByRole('button', { name: 'Merge Into Collection' })
    save.focus()
    await fireEvent.click(save)

    await screen.findByRole('heading', { level: 2, name: 'Collection Not Readable' })
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1, name: 'Import And Export' })),
    )
  })

  it('discards the preview on request with focus on the file control', async () => {
    await renderBackup()
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Discard Preview' }))
    expect(screen.queryByTestId('backup-preview')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(fileInput()))
    await waitFor(() => expect(announcement()).toBe('Preview discarded. Nothing was saved.'))
    expect(hasUnsavedWork()).toBe(false)
  })
})

describe('the replace dialog', () => {
  it('saves a replace that deletes nothing at once', async () => {
    previewParts = () => ({ totals: { copiesToDelete: 0 } })
    await renderBackup()
    await pickMode('Replace')
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Replace Collection' }))
    await waitFor(() => expect(applied).toHaveLength(1))
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('names the deletions, and Escape or Cancel close it, return focus to Save, and send nothing', async () => {
    previewParts = () => ({ totals: { copiesToDelete: 12 } })
    await renderBackup()
    await pickMode('Replace')
    await choosePreviewed()
    const save = within(result()).getByRole('button', { name: 'Replace Collection' })

    await fireEvent.click(save)
    let dialog = screen.getByRole('dialog', { name: 'Replace your collection?' })
    expect(dialog.textContent).toContain("This deletes 12 copies that are not in the backup. It can't be undone.")
    await escape(dialog)
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(save))

    await fireEvent.click(save)
    dialog = screen.getByRole('dialog', { name: 'Replace your collection?' })
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(save))
    expect(applied).toEqual([])
  })

  it('ignores Escape and Cancel while the replace is saving', async () => {
    let release = () => {}
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    server.use(
      http.post(applyUrl, async ({ request }) => {
        applied.push(multipartFields(await request.text()))
        await held
        return HttpResponse.json(backupApplied({ copiesDeleted: 2 }))
      }),
    )
    previewParts = () => ({ totals: { copiesToDelete: 2 } })
    const router = await renderBackup()
    await pickMode('Replace')
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Replace Collection' }))
    const dialog = screen.getByRole('dialog', { name: 'Replace your collection?' })
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Delete 2 Copies And Replace' }))
    await waitFor(() => expect(applied).toHaveLength(1))

    const cancel = within(dialog).getByRole('button', { name: 'Cancel' })
    expect(cancel.getAttribute('aria-disabled')).toBe('true')
    await escape(dialog)
    expect(screen.getByRole('dialog', { name: 'Replace your collection?' })).toBeTruthy()
    await fireEvent.click(cancel)
    expect(screen.getByRole('dialog', { name: 'Replace your collection?' })).toBeTruthy()
    // Chromium closes a modal dialog on a second Escape without a cancel event; it reopens.
    if (typeof (dialog as HTMLDialogElement).close === 'function') {
      ;(dialog as HTMLDialogElement).close()
    } else {
      dialog.removeAttribute('open')
    }
    await fireEvent(dialog, new Event('close'))
    expect(screen.getByRole('dialog', { name: 'Replace your collection?' })).toBeTruthy()
    expect(dialog.contains(document.activeElement)).toBe(true)

    release()
    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(applied).toHaveLength(1)
  })

  it('applies only on confirm, and says what the replace did', async () => {
    previewParts = () => ({ totals: { copiesToDelete: 1 } })
    applyAnswer = () => HttpResponse.json(backupApplied({ copiesDeleted: 1 }))
    const router = await renderBackup()
    await pickMode('Replace')
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Replace Collection' }))
    const dialog = screen.getByRole('dialog', { name: 'Replace your collection?' })
    expect(dialog.textContent).toContain("This deletes 1 copy that is not in the backup. It can't be undone.")
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Delete 1 Copy And Replace' }))

    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
    expect(applied).toEqual([
      { file: expect.any(String), mode: 'replace', previewFingerprint: fingerprint, noAccountIds: 'use' },
    ])
    expect(
      await within(await screen.findByRole('region', { name: 'Notices' })).findByText(
        'Collection replaced: 1 added, 1 updated, 1 deleted.',
      ),
    ).toBeTruthy()
  })
})

describe("another account's backup", () => {
  it("notes a complete merge of another account's backup above the totals", async () => {
    previewParts = () => ({ account: 'other' })
    await renderBackup()
    await choosePreviewed()
    expect(note()).toBe(anotherAccountMergeNote)
    const noteElement = result().querySelector('.backup-note')
    const totals = result().querySelector('.backup-totals')
    expect(noteElement?.compareDocumentPosition(totals as Node)).toBe(Node.DOCUMENT_POSITION_FOLLOWING)
  })

  it("adds Replace's deletion clause only when copies are deleted", async () => {
    previewParts = () => ({ account: 'other', totals: { copiesToDelete: 0 } })
    await renderBackup()
    await pickMode('Replace')
    await choosePreviewed()
    expect(note()).toBe('This backup came from another Grimoire account, so its copies will be added as new copies.')

    previewParts = () => ({ account: 'other', totals: { copiesToDelete: 2 } })
    await choosePreviewed()
    await waitFor(() =>
      expect(note()).toBe(
        'This backup came from another Grimoire account, so its copies will be added as new copies, and every copy now in your collection will be deleted.',
      ),
    )
  })

  it('adds the iPhone sentence only for a backup from the iPhone', async () => {
    previewParts = () => ({ account: 'other', source: 'ios' })
    await renderBackup()
    await choosePreviewed()
    expect(note()).toBe(`${anotherAccountMergeNote} ${iphoneSentence}`)

    previewParts = () => ({ account: 'other', source: 'web' })
    await choose(backupFile())
    await waitFor(() => expect(note()).toBe(anotherAccountMergeNote))
  })

  it.each([
    ['same', { account: 'same' }],
    ['none', { account: 'none' }],
    ['null', { document: null }],
    ['incomplete', { account: 'other', complete: false }],
  ] as const)('shows no note for a %s preview', async (_, parts) => {
    previewParts = () => parts
    await renderBackup()
    await choosePreviewed()
    expect(note()).toBeNull()
  })

  it('shows no note for a refused file', async () => {
    previewParts = () => refusedBackupPreview()
    await renderBackup()
    await choose(backupFile())
    await screen.findByTestId('backup-refused')
    expect(screen.getByTestId('backup-refused').querySelector('.backup-note')).toBeNull()
  })

  it('asks before a merge, with the count, and sends only on confirm', async () => {
    previewParts = () => ({ account: 'other', totals: { copiesToCreate: 3 } })
    const router = await renderBackup()
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Merge Into Collection' }))

    const dialog = screen.getByRole('dialog', { name: 'Add copies from another account?' })
    expect(dialog.textContent).toContain(
      'This backup came from another Grimoire account. 3 of its copies will be added as new copies, and merging this backup again will add them again.',
    )
    expect(applied).toEqual([])
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Add 3 Copies' }))
    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
    expect(applied).toHaveLength(1)
  })

  it('uses the singular for one copy', async () => {
    previewParts = () => ({ account: 'other', totals: { copiesToCreate: 1, copiesToUpdate: 0 } })
    await renderBackup()
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Merge Into Collection' }))
    const dialog = screen.getByRole('dialog', { name: 'Add copies from another account?' })
    expect(dialog.textContent).toContain(
      'This backup came from another Grimoire account. 1 of its copies will be added as a new copy, and merging this backup again will add it again.',
    )
    expect(within(dialog).getByRole('button', { name: 'Add 1 Copy' })).toBeTruthy()
  })

  it('sends nothing on Escape or Cancel and returns focus to Save', async () => {
    previewParts = () => ({ account: 'other' })
    await renderBackup()
    await choosePreviewed()
    const save = within(result()).getByRole('button', { name: 'Merge Into Collection' })

    await fireEvent.click(save)
    await escape(screen.getByRole('dialog', { name: 'Add copies from another account?' }))
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(save))

    await fireEvent.click(save)
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel' }))
    await waitFor(() => expect(document.activeElement).toBe(save))
    expect(applied).toEqual([])
  })

  it('asks with the replace text for a replace that deletes nothing', async () => {
    previewParts = () => ({ account: 'other', totals: { copiesToCreate: 3, copiesToDelete: 0 } })
    await renderBackup()
    await pickMode('Replace')
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Replace Collection' }))
    const dialog = screen.getByRole('dialog', { name: 'Add copies from another account?' })
    expect(dialog.textContent).toContain(
      'This backup came from another Grimoire account. 3 of its copies will be added as new copies.',
    )
    expect(dialog.textContent).not.toContain('merging')
  })

  it("opens the replace dialog with its another-account text for a replace that deletes, 'the 1 copy' for one", async () => {
    previewParts = () => ({ account: 'other', totals: { copiesToDelete: 4 } })
    await renderBackup()
    await pickMode('Replace')
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Replace Collection' }))
    let dialog = screen.getByRole('dialog', { name: 'Replace your collection?' })
    expect(dialog.textContent).toContain(
      "This deletes all 4 copies in your collection and adds the backup's copies as new copies. It can't be undone.",
    )
    expect(within(dialog).getByRole('button', { name: 'Delete 4 Copies And Replace' })).toBeTruthy()
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))

    previewParts = () => ({ account: 'other', totals: { copiesToDelete: 1 } })
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Replace Collection' }))
    dialog = screen.getByRole('dialog', { name: 'Replace your collection?' })
    expect(dialog.textContent).toContain(
      "This deletes the 1 copy in your collection and adds the backup's copies as new copies. It can't be undone.",
    )
  })

  it('saves at once when it adds no copies and deletes none', async () => {
    previewParts = () => ({ account: 'other', totals: { copiesToCreate: 0, copiesToDelete: 0 } })
    await renderBackup()
    await choosePreviewed()
    await fireEvent.click(within(result()).getByRole('button', { name: 'Merge Into Collection' }))
    await waitFor(() => expect(applied).toHaveLength(1))
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it.each([
    ['same', 'use'],
    ['none', 'use'],
    ['none', 'new'],
  ] as const)('saves a %s merge (%s) at once', async (account, choice) => {
    previewParts = () => ({ account })
    await renderBackup()
    await choosePreviewed()
    if (choice === 'new') {
      await fireEvent.click(within(noAccountChoice() as HTMLElement).getByRole('radio', { name: 'Add every copy as new' }))
      await waitFor(() => expect(note()).toMatch(/^Every copy in this backup will be added as a new copy\./u))
    }
    await fireEvent.click(within(result()).getByRole('button', { name: 'Merge Into Collection' }))
    await waitFor(() => expect(applied).toHaveLength(1))
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(applied[0]?.['noAccountIds']).toBe(choice)
  })
})

describe('the No-Account choice', () => {
  it('shows below the mode choice only for a backup naming no account, Match copies by ID first', async () => {
    previewParts = () => ({ account: 'none' })
    await renderBackup()
    await choosePreviewed()
    const choice = noAccountChoice() as HTMLElement
    expect(choice).toBeTruthy()
    expect(modes().compareDocumentPosition(choice)).toBe(Node.DOCUMENT_POSITION_FOLLOWING)
    const options = within(choice).getAllByRole('radio') as HTMLInputElement[]
    expect(options.map((option) => option.checked)).toEqual([true, false])
    expect(choice.textContent).toContain(
      "copies you already have are matched, so importing it again doesn't duplicate them. Choose this for a backup from your own iPhone.",
    )
    expect(choice.textContent).toContain(
      'every copy in the backup is added as a new copy, even ones you already have.',
    )
  })

  it.each([
    ['same', { account: 'same' }],
    ['other', { account: 'other' }],
    ['null', { document: null }],
  ] as const)('is not shown for a %s preview', async (_, parts) => {
    previewParts = () => parts
    await renderBackup()
    await choosePreviewed()
    expect(noAccountChoice()).toBeNull()
  })

  it('previews again with new, notes it, keeps it across a mode change, and Save sends it', async () => {
    previewParts = (_, ids) => ({ account: 'none', totals: { copiesToDelete: ids === 'new' ? 2 : 0 } })
    await renderBackup()
    await choosePreviewed()
    await fireEvent.click(within(noAccountChoice() as HTMLElement).getByRole('radio', { name: 'Add every copy as new' }))
    await waitFor(() => expect(previewed).toHaveLength(2))
    expect(previewed[1]).toEqual({ file: expect.any(String), mode: 'merge', noAccountIds: 'new' })
    await waitFor(() =>
      expect(note()).toBe('Every copy in this backup will be added as a new copy. Merging it again will add them again.'),
    )

    await pickMode('Replace')
    await waitFor(() => expect(previewed).toHaveLength(3))
    expect(previewed[2]).toEqual({ file: expect.any(String), mode: 'replace', noAccountIds: 'new' })
    await waitFor(() =>
      expect(note()).toBe(
        'Every copy in this backup will be added as a new copy, and every copy now in your collection will be deleted.',
      ),
    )
    expect((within(noAccountChoice() as HTMLElement).getByRole('radio', { name: 'Add every copy as new' }) as HTMLInputElement).checked).toBe(true)

    await fireEvent.click(within(result()).getByRole('button', { name: 'Replace Collection' }))
    const dialog = screen.getByRole('dialog', { name: 'Replace your collection?' })
    expect(dialog.textContent).toContain(
      "This deletes all 2 copies in your collection and adds the backup's copies as new copies. It can't be undone.",
    )
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Delete 2 Copies And Replace' }))
    await waitFor(() => expect(applied).toHaveLength(1))
    expect(applied[0]).toEqual({
      file: expect.any(String),
      mode: 'replace',
      previewFingerprint: fingerprint,
      noAccountIds: 'new',
    })
  })

  it('resets to Match copies by ID when another file is chosen', async () => {
    previewParts = () => ({ account: 'none' })
    await renderBackup()
    await choosePreviewed()
    await fireEvent.click(within(noAccountChoice() as HTMLElement).getByRole('radio', { name: 'Add every copy as new' }))
    await waitFor(() => expect(previewed).toHaveLength(2))

    await choose(backupFile('other.grimoirebackup'))
    await waitFor(() => expect(previewed).toHaveLength(3))
    expect(previewed[2]?.['noAccountIds']).toBe('use')
    await waitFor(() =>
      expect((within(noAccountChoice() as HTMLElement).getByRole('radio', { name: 'Match copies by ID' }) as HTMLInputElement).checked).toBe(true),
    )
  })

  it('resets to Match copies by ID when Import from changes', async () => {
    previewParts = () => ({ account: 'none' })
    await renderBackup()
    await choosePreviewed()
    await fireEvent.click(within(noAccountChoice() as HTMLElement).getByRole('radio', { name: 'Add every copy as new' }))
    await waitFor(() => expect(previewed).toHaveLength(2))

    const importFrom = screen.getByRole('group', { name: 'Import from' })
    await fireEvent.click(within(importFrom).getByRole('radio', { name: 'ManaBox CSV' }))
    await fireEvent.click(within(importFrom).getByRole('radio', { name: 'Grimoire backup' }))
    await choosePreviewed()
    expect(previewed[2]?.['noAccountIds']).toBe('use')
  })
})
