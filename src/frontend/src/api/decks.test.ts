import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import {
  applyDeckImport,
  createDeck,
  deleteDeck,
  designateDeckCommander,
  getDeck,
  listDecks,
  previewDeckImport,
  previewDeckImportFile,
  putDeckEntry,
  removeDeckCommander,
  removeDeckEntry,
  updateDeck,
  updateDeckEntry,
  type DeckImportPreview,
  type DeckWorkspace,
} from './decks'

const deckId = '80000000-0000-4000-8000-000000000001'
const entryId = '81000000-0000-4000-8000-000000000001'
const commanderId = '82000000-0000-4000-8000-000000000001'
const oracleId = '83000000-0000-4000-8000-000000000001'
const traceId = '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01'

const workspace: DeckWorkspace = {
  deck: {
    id: deckId,
    name: 'Atraxa',
    format: 'commander',
    notes: null,
    insertedAt: '2026-11-20T10:00:00Z',
    updatedAt: '2026-11-21T10:00:00Z',
  },
  deckFingerprint: 'deck-fp',
  catalogState: 'available',
  entries: [],
  commanders: [],
  report: null,
}

const preview: DeckImportPreview = {
  mode: 'merge_add',
  sourceText: '1 Sol Ring',
  sourceHash: 'hash',
  deckFingerprint: 'deck-fp',
  previewFingerprint: 'preview-fp',
  rows: [],
  issues: [],
  mutationSummary: {
    entriesToInsert: 1,
    entriesToUpdate: 0,
    entriesToDelete: 0,
    commandersToInsert: 0,
    commandersToDelete: 0,
    touchedSections: ['mainboard'],
  },
  complete: true,
}

interface Seen {
  method: string
  path: string
  token: string | null
  contentType: string | null
  body: unknown
}

let seen: Seen[] = []

async function record(request: Request): Promise<void> {
  const contentType = request.headers.get('Content-Type')
  let body: unknown = null
  if (contentType?.startsWith('multipart/form-data')) {
    // Read as text: jsdom's File is not the one the test runtime's multipart parser expects.
    body = await request.text()
  } else if (request.method !== 'GET' && request.method !== 'DELETE') {
    body = await request.json()
  }
  seen.push({
    method: request.method,
    path: new URL(request.url).pathname,
    token: request.headers.get('X-XSRF-TOKEN'),
    contentType,
    body,
  })
}

const server = setupServer(
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
)

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
  seen = []
})
afterAll(() => server.close())

function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

describe('deck adapter', () => {
  it('lists decks and treats a body without decks as unexpected', async () => {
    let body: Record<string, unknown[]> = { decks: [] }
    server.use(http.get('/app-api/decks', () => HttpResponse.json(body)))

    expect(await listDecks()).toEqual({ ok: true, data: { decks: [] } })
    body = { data: [] }
    expect(await listDecks()).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
  })

  it('creates with every member, sending absent ones as null, with the antiforgery header', async () => {
    server.use(
      http.post('/app-api/decks', async ({ request }) => {
        await record(request)
        return HttpResponse.json(workspace, { status: 201 })
      }),
    )

    expect(await createDeck({ name: 'Atraxa' })).toEqual({ ok: true, data: workspace })
    await createDeck({ name: 'Atraxa', format: 'modern', notes: 'n', importText: '1 Sol Ring' })
    expect(seen.map(({ token, body }) => ({ token, body }))).toEqual([
      { token: 'token-1', body: { name: 'Atraxa', format: null, notes: null, importText: null } },
      { token: 'token-1', body: { name: 'Atraxa', format: 'modern', notes: 'n', importText: '1 Sol Ring' } },
    ])
  })

  it('answers an incomplete create-time import with its preview', async () => {
    const incomplete = { ...preview, complete: false }
    server.use(
      http.post('/app-api/decks', () =>
        problem(422, { type: 'urn:grimoire:problem:deck-import-incomplete', preview: incomplete }),
      ),
    )

    expect(await createDeck({ name: 'Atraxa', importText: 'x' })).toMatchObject({
      ok: false,
      problem: { kind: 'deck-import-incomplete', preview: incomplete },
    })
  })

  it('reads a workspace and classifies not-found and decks-unavailable', async () => {
    let answer = () => HttpResponse.json(workspace)
    server.use(http.get('/app-api/decks/:id', () => answer()))

    expect(await getDeck(deckId)).toEqual({ ok: true, data: workspace })
    answer = () => HttpResponse.json({ deck: null })
    expect(await getDeck(deckId)).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    answer = () => problem(404, { type: 'urn:grimoire:problem:deck-not-found' })
    expect(await getDeck(deckId)).toMatchObject({ ok: false, problem: { kind: 'not-found' } })
    answer = () => problem(503, { type: 'urn:grimoire:problem:decks-unavailable', decksState: 'incompatible' })
    expect(await getDeck(deckId)).toMatchObject({
      ok: false,
      problem: { kind: 'decks-unavailable', decksState: 'incompatible' },
    })
  })

  it('updates metadata and deletes with no body', async () => {
    server.use(
      http.patch('/app-api/decks/:id', async ({ request }) => {
        await record(request)
        return HttpResponse.json(workspace)
      }),
      http.delete('/app-api/decks/:id', async ({ request }) => {
        await record(request)
        return new HttpResponse(null, { status: 204 })
      }),
    )

    expect(await updateDeck(deckId, { name: 'Renamed' })).toEqual({ ok: true, data: workspace })
    expect(await deleteDeck(deckId)).toMatchObject({ ok: true })
    expect(seen.map(({ method, path, body }) => ({ method, path, body }))).toEqual([
      { method: 'PATCH', path: `/app-api/decks/${deckId}`, body: { name: 'Renamed', format: null, notes: null } },
      { method: 'DELETE', path: `/app-api/decks/${deckId}`, body: null },
    ])
  })

  it('sends the entry and commander mutations to their paths', async () => {
    const answer = async ({ request }: { request: Request }) => {
      await record(request)
      return HttpResponse.json(workspace)
    }
    server.use(
      http.put('/app-api/decks/:id/entries', answer),
      http.patch('/app-api/decks/:id/entries/:entryId', answer),
      http.delete('/app-api/decks/:id/entries/:entryId', answer),
      http.post('/app-api/decks/:id/commanders', answer),
      http.delete('/app-api/decks/:id/commanders/:commanderId', answer),
    )

    await putDeckEntry(deckId, { section: 'sideboard', oracleCardId: oracleId, catalogPrintId: null, quantity: 2 })
    await updateDeckEntry(deckId, entryId, 3)
    await removeDeckEntry(deckId, entryId)
    await designateDeckCommander(deckId, { oracleCardId: oracleId })
    expect(await removeDeckCommander(deckId, commanderId)).toEqual({ ok: true, data: workspace })

    expect(seen.map(({ method, path, body }) => ({ method, path, body }))).toEqual([
      {
        method: 'PUT',
        path: `/app-api/decks/${deckId}/entries`,
        body: { section: 'sideboard', oracleCardId: oracleId, catalogPrintId: null, quantity: 2 },
      },
      { method: 'PATCH', path: `/app-api/decks/${deckId}/entries/${entryId}`, body: { quantity: 3 } },
      { method: 'DELETE', path: `/app-api/decks/${deckId}/entries/${entryId}`, body: null },
      {
        method: 'POST',
        path: `/app-api/decks/${deckId}/commanders`,
        body: { oracleCardId: oracleId, catalogPrintId: null, role: null },
      },
      { method: 'DELETE', path: `/app-api/decks/${deckId}/commanders/${commanderId}`, body: null },
    ])
  })

  it('classifies deck-item-not-found and deck-conflict on a mutation', async () => {
    let answer = () => problem(404, { type: 'urn:grimoire:problem:deck-item-not-found' })
    server.use(http.patch('/app-api/decks/:id/entries/:entryId', () => answer()))

    expect(await updateDeckEntry(deckId, entryId, 2)).toMatchObject({ ok: false, problem: { kind: 'deck-item-not-found' } })
    answer = () => problem(409, { type: 'urn:grimoire:problem:deck-conflict' })
    expect(await updateDeckEntry(deckId, entryId, 2)).toMatchObject({ ok: false, problem: { kind: 'deck-conflict' } })
  })

  it('previews pasted text as JSON with its mode', async () => {
    server.use(
      http.post('/app-api/decks/:id/import/preview', async ({ request }) => {
        await record(request)
        return HttpResponse.json(preview)
      }),
    )

    expect(await previewDeckImport(deckId, 'replace_all', '1 Sol Ring')).toEqual({ ok: true, data: preview })
    expect(seen[0]).toMatchObject({
      contentType: 'application/json',
      body: { mode: 'replace_all', text: '1 Sol Ring' },
    })
  })

  it('previews a file as multipart with the mode and the one file part', async () => {
    server.use(
      http.post('/app-api/decks/:id/import/preview-file', async ({ request }) => {
        await record(request)
        return HttpResponse.json(preview)
      }),
    )

    const file = new File(['1 Sol Ring\n'], 'list.txt', { type: 'text/plain' })
    expect(await previewDeckImportFile(deckId, 'merge_add', file, 'list.txt')).toEqual({ ok: true, data: preview })
    expect(seen[0]?.contentType).toMatch(/^multipart\/form-data; boundary=/u)
    expect(seen[0]?.token).toBe('token-1')
    const parts = String(seen[0]?.body).split(/--[-\w]+/u).filter((part) => part.includes('Content-Disposition'))
    expect(parts).toHaveLength(2)
    expect(parts[0]).toMatch(/name="mode"\r\n\r\nmerge_add\r\n$/u)
    // Only the part itself: the test runtime's multipart encoder cannot read jsdom's File, so it
    // sends the part as an empty `blob`. A browser sends the file's bytes under the given name.
    expect(parts[1]).toMatch(/name="file"; filename="[^"]+"\r\nContent-Type: text\/plain\r\n/u)
  })

  it('classifies payload-too-large and file validation on a file preview', async () => {
    let answer = () => problem(413, { type: 'urn:grimoire:problem:payload-too-large' })
    server.use(http.post('/app-api/decks/:id/import/preview-file', () => answer()))
    const file = new File(['x'], 'list.txt')

    expect(await previewDeckImportFile(deckId, 'merge_add', file, file.name)).toMatchObject({
      ok: false,
      problem: { kind: 'payload-too-large' },
    })
    answer = () =>
      problem(400, {
        type: 'urn:grimoire:problem:validation',
        errors: { file: ['Upload a .txt, .dec, .deck, or .list deck-list file.'] },
      })
    expect(await previewDeckImportFile(deckId, 'merge_add', file, file.name)).toMatchObject({
      ok: false,
      problem: { kind: 'validation', errors: { file: ['Upload a .txt, .dec, .deck, or .list deck-list file.'] } },
    })
  })

  it('applies with both fingerprints and classifies a stale apply', async () => {
    let answer = () => HttpResponse.json({ workspace, mutationSummary: preview.mutationSummary })
    server.use(
      http.post('/app-api/decks/:id/import/apply', async ({ request }) => {
        await record(request)
        return answer()
      }),
    )
    const request = { mode: 'merge_add', text: '1 Sol Ring', deckFingerprint: 'deck-fp', previewFingerprint: 'preview-fp' } as const

    expect(await applyDeckImport(deckId, request)).toEqual({
      ok: true,
      data: { workspace, mutationSummary: preview.mutationSummary },
    })
    expect(seen[0]?.body).toEqual(request)
    answer = () => problem(409, { type: 'urn:grimoire:problem:deck-import-stale' })
    expect(await applyDeckImport(deckId, request)).toMatchObject({ ok: false, problem: { kind: 'deck-import-stale' } })
    answer = () => HttpResponse.json({ workspace: null })
    expect(await applyDeckImport(deckId, request)).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
  })
})
