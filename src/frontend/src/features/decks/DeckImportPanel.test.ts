import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/vue'
import { http } from 'msw'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'

import { announcement } from '@/shared/announcer'
import { hasUnsavedWork } from '@/shared/unsavedWork'

import { atraxaDeckId, incompletePreview, populatedWorkspace } from './testing/fixtures'
import { destroyHistories, problem, renderDeckRoute, resetStore, server, store, writes } from './testing/harness'

const deckPath = `/decks/${atraxaDeckId}`
const importPath = `/app-api/decks/${atraxaDeckId}/import`

beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  resetStore([populatedWorkspace()])
})
afterEach(() => {
  cleanup()
  destroyHistories()
  server.resetHandlers()
})
afterAll(() => server.close())

function panel(): HTMLElement {
  return screen.getByRole('region', { name: 'Import A Deck List' })
}

function notice(): string | null {
  return screen.queryByTestId('import-notice')?.textContent?.trim() ?? null
}

async function openPanel() {
  await renderDeckRoute(deckPath)
  await screen.findByRole('heading', { level: 2, name: 'Import A Deck List' })
}

async function previewText(text: string) {
  await fireEvent.update(within(panel()).getByLabelText('Deck list'), text)
  await fireEvent.click(within(panel()).getByRole('button', { name: 'Preview Import' }))
}

async function chooseFile(name = 'atraxa.txt') {
  await fireEvent.click(within(panel()).getByRole('radio', { name: 'Upload a file' }))
  const input = within(panel()).getByLabelText('Deck-list file')
  const file = new File(['1 Sol Ring\n'], name, { type: 'text/plain' })
  Object.defineProperty(input, 'files', { value: [file], configurable: true })
  await fireEvent.change(input)
  return input
}

describe('deck import panel', () => {
  it('previews a pasted list, holds it as unsaved work, then saves it', async () => {
    await openPanel()
    expect((within(panel()).getByRole('radio', { name: /Merge and add/u }) as HTMLInputElement).checked).toBe(true)
    await previewText('1 Sol Ring')

    const heading = await within(panel()).findByRole('heading', { level: 3, name: 'Pending Import Ready' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(announcement.value).toBe('Preview ready: 1 entry added. Nothing has been saved.')
    expect(within(panel()).getByRole('table', { name: 'Matched rows' })).toBeTruthy()
    expect(hasUnsavedWork()).toBe(true)

    await fireEvent.click(within(panel()).getByRole('button', { name: 'Save Changes' }))
    await waitFor(() => expect(notice()).toBe('Import saved: 1 entry added.'))
    expect(announcement.value).toBe('Import saved: 1 entry added.')
    expect(writes()).toEqual([
      { method: 'POST', path: `${importPath}/preview`, body: { mode: 'merge_add', text: '1 Sol Ring' } },
      {
        method: 'POST',
        path: `${importPath}/apply`,
        body: { mode: 'merge_add', text: '1 Sol Ring', deckFingerprint: 'deck-fp-1', previewFingerprint: 'preview-fp-1' },
      },
    ])
    expect(within(panel()).queryByRole('heading', { name: 'Pending Import Ready' })).toBeNull()
    expect((within(panel()).getByLabelText('Deck list') as HTMLTextAreaElement).value).toBe('')
    expect(hasUnsavedWork()).toBe(false)
    await waitFor(() => expect(screen.getByText('Commander deck · 36 copies')).toBeTruthy())
  })

  it('asks for a list before previewing', async () => {
    await openPanel()
    await fireEvent.click(within(panel()).getByRole('button', { name: 'Preview Import' }))

    const textarea = within(panel()).getByLabelText('Deck list')
    expect(within(panel()).getByText('Paste a deck list to preview.')).toBeTruthy()
    expect(textarea.getAttribute('aria-invalid')).toBe('true')
    await waitFor(() => expect(document.activeElement).toBe(textarea))
    expect(writes()).toEqual([])
  })

  it('discards the preview with a message when the save mode changes', async () => {
    await openPanel()
    await previewText('1 Sol Ring')
    await within(panel()).findByRole('heading', { name: 'Pending Import Ready' })

    await fireEvent.click(within(panel()).getByRole('radio', { name: /Replace all/u }))
    expect(within(panel()).queryByRole('heading', { name: 'Pending Import Ready' })).toBeNull()
    expect(notice()).toBe('Import the selected save mode again.')
    await waitFor(() => expect(announcement.value).toBe('Import the selected save mode again.'))
    expect(hasUnsavedWork()).toBe(false)

    await fireEvent.click(within(panel()).getByRole('button', { name: 'Preview Import' }))
    await within(panel()).findByRole('heading', { name: 'Pending Import Ready' })
    expect(writes().at(-1)?.body).toEqual({ mode: 'replace_all', text: '1 Sol Ring' })
  })

  it('discards the preview without a message when the text changes', async () => {
    await openPanel()
    await previewText('1 Sol Ring')
    await within(panel()).findByRole('heading', { name: 'Pending Import Ready' })

    await fireEvent.update(within(panel()).getByLabelText('Deck list'), '2 Sol Ring')
    expect(within(panel()).queryByRole('heading', { name: 'Pending Import Ready' })).toBeNull()
    expect(notice()).toBeNull()
  })

  it('discards the preview on request and returns focus to the list', async () => {
    await openPanel()
    await previewText('1 Sol Ring')
    await within(panel()).findByRole('heading', { name: 'Pending Import Ready' })

    await fireEvent.click(within(panel()).getByRole('button', { name: 'Discard Preview' }))
    expect(within(panel()).queryByRole('heading', { name: 'Pending Import Ready' })).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(within(panel()).getByLabelText('Deck list')))
    expect(announcement.value).toBe('Preview discarded. Nothing was saved.')
  })

  it('previews an uploaded file, saves the text the server decoded, and discards on a new file', async () => {
    await openPanel()
    await fireEvent.click(within(panel()).getByRole('radio', { name: 'Upload a file' }))
    await fireEvent.click(within(panel()).getByRole('button', { name: 'Preview Import' }))
    expect(within(panel()).getByText('Choose a .txt, .dec, .deck, or .list deck-list file.')).toBeTruthy()

    const input = await chooseFile()
    expect(input.getAttribute('accept')).toBe('.txt,.dec,.deck,.list')
    await fireEvent.click(within(panel()).getByRole('button', { name: 'Preview Import' }))
    await within(panel()).findByRole('heading', { name: 'Pending Import Ready' })
    expect(writes()).toEqual([{ method: 'POST', path: `${importPath}/preview-file`, body: 'multipart' }])

    await fireEvent.click(within(panel()).getByRole('button', { name: 'Save Changes' }))
    await waitFor(() => expect(notice()).toBe('Import saved: 1 entry added.'))
    expect(writes()[1]?.body).toMatchObject({ text: '1 Sol Ring\n' })

    await chooseFile('other.txt')
    await fireEvent.click(within(panel()).getByRole('button', { name: 'Preview Import' }))
    await within(panel()).findByRole('heading', { name: 'Pending Import Ready' })
    await chooseFile('third.txt')
    expect(within(panel()).queryByRole('heading', { name: 'Pending Import Ready' })).toBeNull()
  })

  it('shows an incomplete preview without Save Changes', async () => {
    await openPanel()
    await previewText('1 Nowhere Card')

    expect(await within(panel()).findByRole('heading', { level: 3, name: 'Import Needs Attention' })).toBeTruthy()
    expect(within(panel()).getByText('No catalog card matches this name.')).toBeTruthy()
    expect(within(panel()).queryByRole('button', { name: 'Save Changes' })).toBeNull()
    expect(announcement.value).toBe('The import needs attention. Nothing has been saved.')
  })

  it('drops a stale preview, says to import again, and refreshes the deck', async () => {
    await openPanel()
    await previewText('1 Sol Ring')
    await within(panel()).findByRole('heading', { name: 'Pending Import Ready' })
    const deck = store.decks.get(atraxaDeckId)
    if (deck) {
      deck.deckFingerprint = 'deck-fp-changed'
    }
    const reads = () => store.calls.filter((call) => call.method === 'GET' && call.path === `/app-api/decks/${atraxaDeckId}`).length
    const before = reads()

    await fireEvent.click(within(panel()).getByRole('button', { name: 'Save Changes' }))
    await waitFor(() =>
      expect(notice()).toBe('The deck or catalog changed since the preview. Import the deck list again.'),
    )
    expect(within(panel()).queryByRole('heading', { name: 'Pending Import Ready' })).toBeNull()
    await waitFor(() => expect(reads()).toBe(before + 1))
    expect(screen.getByRole('heading', { level: 2, name: 'Cards' })).toBeTruthy()
  })

  it('shows the preview an apply answers as incomplete', async () => {
    server.use(
      http.post(`${importPath}/apply`, () =>
        problem(422, { type: 'urn:grimoire:problem:deck-import-incomplete', preview: incompletePreview() }),
      ),
    )
    await openPanel()
    await previewText('1 Sol Ring')
    await within(panel()).findByRole('heading', { name: 'Pending Import Ready' })
    await fireEvent.click(within(panel()).getByRole('button', { name: 'Save Changes' }))

    const heading = await within(panel()).findByRole('heading', { name: 'Import Needs Attention' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(within(panel()).queryByRole('button', { name: 'Save Changes' })).toBeNull()
  })

  it('keeps the preview and refreshes on a conflict', async () => {
    server.use(http.post(`${importPath}/apply`, () => problem(409, { type: 'urn:grimoire:problem:deck-conflict' })))
    await openPanel()
    await previewText('1 Sol Ring')
    await within(panel()).findByRole('heading', { name: 'Pending Import Ready' })
    await fireEvent.click(within(panel()).getByRole('button', { name: 'Save Changes' }))

    await waitFor(() => expect(notice()).toBe('The deck changed while saving. Try again.'))
    expect(within(panel()).getByRole('heading', { name: 'Pending Import Ready' })).toBeTruthy()
  })

  it('shows a too-large paste on the deck-list field and a too-large file on the file control', async () => {
    const tooLarge = () => problem(413, { type: 'urn:grimoire:problem:payload-too-large' })
    server.use(http.post(`${importPath}/preview`, tooLarge), http.post(`${importPath}/preview-file`, tooLarge))
    await openPanel()
    await previewText('1 Sol Ring')

    const textarea = within(panel()).getByLabelText('Deck list')
    await waitFor(() => expect(textarea.getAttribute('aria-invalid')).toBe('true'))
    expect(within(panel()).getByText('This deck list is too large to send. Use a list under 128,000 bytes.')).toBeTruthy()
    expect(document.activeElement).toBe(textarea)

    const input = await chooseFile()
    await fireEvent.click(within(panel()).getByRole('button', { name: 'Preview Import' }))
    await waitFor(() => expect(input.getAttribute('aria-invalid')).toBe('true'))
    expect(input.getAttribute('aria-describedby')).toBe('deck-import-file-error')
  })

  it('shows server validation on the field it names', async () => {
    server.use(
      http.post(`${importPath}/preview`, () =>
        problem(400, { type: 'urn:grimoire:problem:validation', errors: { text: ['has too many lines'] } }),
      ),
    )
    await openPanel()
    await previewText('1 Sol Ring')
    expect(await within(panel()).findByText('has too many lines')).toBeTruthy()
  })

  it('replaces the workspace when the deck is gone', async () => {
    await openPanel()
    await previewText('1 Sol Ring')
    await within(panel()).findByRole('heading', { name: 'Pending Import Ready' })
    store.decks.clear()
    await fireEvent.click(within(panel()).getByRole('button', { name: 'Save Changes' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Deck Not Found' })).toBeTruthy()
  })
})
