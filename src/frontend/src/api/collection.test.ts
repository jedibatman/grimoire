import { http, HttpResponse, type JsonBodyType } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import {
  applyCollectionImport,
  collectionExportPath,
  collectionExportRunningHeader,
  createCollectionCard,
  deleteCollectionCard,
  getCollectionCard,
  getCollectionExportSummary,
  getCollectionOwnedCounts,
  listCollectionCards,
  onCollectionExportRunning,
  previewCollectionImport,
  undoCollectionAdd,
  updateCollectionCard,
  type CollectionImportApplied,
  type CollectionImportPreview,
} from './collection'
import * as api from './index'

const cardsUrl = '/app-api/collection/cards'
const cardUrl = '/app-api/collection/cards/:id'
const ownedCountsUrl = '/app-api/collection/owned-counts'
const undoUrl = '/app-api/collection/undo-add'
const id = '71000000-0000-4000-8000-000000000001'
const traceId = '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01'

const summary = {
  id,
  catalog_print_id: null,
  game: 'pokemon',
  name: 'Pikachu',
  set_code: null,
  collector_number: null,
  copy_count: 1,
  quantity: 1,
  finish: 'nonfoil',
  condition: 'near_mint',
  notes: null,
  unit_price_usd: null,
  unit_price_usd_display: null,
  estimated_value_usd: null,
  estimated_value_usd_display: null,
  valuation_status: null,
} as const
const meta = {
  sort: 'name_identity',
  stats: {
    total_value_usd: null,
    total_value_usd_display: null,
    total_copies: 1,
    unique_cards: 1,
    different_cards: 1,
    priced_groups: 0,
    missing_finish_groups: 0,
    missing_price_groups: 0,
  },
  pricing: { status: 'missing', refreshed_at: null, refreshed_at_display: null },
} as const

const server = setupServer(
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
)

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

describe('collection adapter', () => {
  it('lists by name without a sort parameter, and sends only the value sort', async () => {
    const searches: string[] = []
    server.use(
      http.get(cardsUrl, ({ request }) => {
        searches.push(new URL(request.url).search)
        return HttpResponse.json({ data: [summary], meta })
      }),
    )

    expect(await listCollectionCards()).toEqual({ ok: true, data: { data: [summary], meta } })
    await listCollectionCards('value_desc')
    expect(searches).toEqual(['', '?sort=value_desc'])
  })

  it('sends a search with either sort, trimmed, and leaves a blank search out', async () => {
    const searches: string[] = []
    server.use(
      http.get(cardsUrl, ({ request }) => {
        searches.push(new URL(request.url).search)
        return HttpResponse.json({ data: [summary], meta })
      }),
    )

    expect(await listCollectionCards('name_identity', {}, 'bolt')).toEqual({ ok: true, data: { data: [summary], meta } })
    await listCollectionCards('value_desc', {}, ' m10 ')
    await listCollectionCards('name_identity', {}, '   ')
    await listCollectionCards('value_desc', {}, '')
    expect(searches).toEqual(['?q=bolt', '?sort=value_desc&q=m10', '', '?sort=value_desc'])
  })

  it('treats a malformed list answer as unexpected', async () => {
    let body: JsonBodyType = { data: [summary] }
    server.use(http.get(cardsUrl, () => HttpResponse.json(body)))

    for (body of [{ data: [summary] }, { meta }, [summary], { data: {}, meta }]) {
      expect(await listCollectionCards('name_identity', {}, 'bolt')).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    }
  })

  it('reads owned counts for comma-separated Oracle card ids, and treats a malformed answer as unexpected', async () => {
    const oracleCardIds = ['72000000-0000-4000-8000-000000000001', '72000000-0000-4000-8000-000000000002']
    const counts = {
      data: [
        { oracle_card_id: oracleCardIds[0], copies: 5, prints: [{ catalog_print_id: id, copies: 3 }] },
        { oracle_card_id: oracleCardIds[1], copies: 0, prints: [] },
      ],
    }
    const seen: (string | null)[] = []
    let body: JsonBodyType = counts
    server.use(
      http.get(ownedCountsUrl, ({ request }) => {
        seen.push(new URL(request.url).searchParams.get('oracle_card_ids'))
        return HttpResponse.json(body)
      }),
    )

    expect(await getCollectionOwnedCounts(oracleCardIds)).toEqual({ ok: true, data: counts })
    expect(seen).toEqual([oracleCardIds.join(',')])
    for (body of [
      {},
      { data: {} },
      { data: [{ copies: 1, prints: [] }] },
      { data: [{ oracle_card_id: oracleCardIds[0], copies: '1', prints: [] }] },
      { data: [{ oracle_card_id: oracleCardIds[0], copies: 1 }] },
      { data: [{ oracle_card_id: oracleCardIds[0], copies: 1, prints: [{ catalog_print_id: id }] }] },
      { data: [{ oracle_card_id: oracleCardIds[0], copies: 1, prints: [{ copies: 1 }] }] },
    ]) {
      expect(await getCollectionOwnedCounts(oracleCardIds)).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    }
  })

  it('classifies owned count problems', async () => {
    server.use(
      http.get(ownedCountsUrl, () =>
        problem(400, {
          type: 'urn:grimoire:problem:validation',
          errors: { oracle_card_ids: ['should have at most 50 item(s)'] },
        }),
      ),
    )
    expect(await getCollectionOwnedCounts([id])).toMatchObject({
      ok: false,
      problem: { kind: 'validation', errors: { oracle_card_ids: ['should have at most 50 item(s)'] } },
    })

    server.use(
      http.get(ownedCountsUrl, () =>
        problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent' }),
      ),
    )
    expect(await getCollectionOwnedCounts([id])).toMatchObject({
      ok: false,
      problem: { kind: 'collection-unavailable', collectionState: 'absent' },
    })
  })

  it('undoes an add with the copy ids and the antiforgery header, and treats a malformed answer as unexpected', async () => {
    const copyIds = [id, '71000000-0000-4000-8000-000000000002']
    const undone = { removed_copies: 1, changed_copies: 1, missing_copies: 0 }
    const seen: { token: string | null; body: unknown }[] = []
    let body: JsonBodyType = undone
    server.use(
      http.post(undoUrl, async ({ request }) => {
        seen.push({ token: request.headers.get('X-XSRF-TOKEN'), body: await request.json() })
        return HttpResponse.json(body)
      }),
    )

    expect(await undoCollectionAdd(copyIds)).toEqual({ ok: true, data: undone })
    expect(seen).toEqual([{ token: 'token-1', body: { copy_ids: copyIds } }])
    for (body of [
      {},
      { removed_copies: 1, changed_copies: 0 },
      { removed_copies: '1', changed_copies: 0, missing_copies: 0 },
      { removed_copies: 1, changed_copies: null, missing_copies: 0 },
      [undone],
    ]) {
      expect(await undoCollectionAdd(copyIds)).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    }
  })

  it('classifies undo problems', async () => {
    server.use(http.post(undoUrl, () => problem(409, { type: 'urn:grimoire:problem:collection-conflict' })))
    expect(await undoCollectionAdd([id])).toMatchObject({ ok: false, problem: { kind: 'collection-conflict' } })

    server.use(
      http.post(undoUrl, () =>
        problem(400, { type: 'urn:grimoire:problem:validation', errors: { copy_ids: ["can't be blank"] } }),
      ),
    )
    expect(await undoCollectionAdd([])).toMatchObject({
      ok: false,
      problem: { kind: 'validation', errors: { copy_ids: ["can't be blank"] } },
    })

    server.use(http.post(undoUrl, () => problem(413, { type: 'urn:grimoire:problem:payload-too-large' })))
    expect(await undoCollectionAdd([id])).toMatchObject({ ok: false, problem: { kind: 'payload-too-large' } })
  })

  it('reads a group with its print and treats a malformed success as unexpected', async () => {
    let body: Record<string, unknown> = { data: summary, print: null }
    server.use(http.get(cardUrl, () => HttpResponse.json(body)))

    expect(await getCollectionCard(id)).toEqual({ ok: true, data: { data: summary, print: null } })
    body = { data: summary }
    expect(await getCollectionCard(id)).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
  })

  it('creates and updates with the card member and the antiforgery header', async () => {
    const seen: { method: string; token: string | null; body: unknown }[] = []
    const created = { data: summary, added_copy_ids: [id], print_copy_count: null }
    const answer = async ({ request }: { request: Request }) => {
      seen.push({ method: request.method, token: request.headers.get('X-XSRF-TOKEN'), body: await request.json() })
      return request.method === 'POST' ? HttpResponse.json(created, { status: 201 }) : HttpResponse.json(summary)
    }
    server.use(http.post(cardsUrl, answer), http.patch(cardUrl, answer))

    expect(await createCollectionCard({ game: 'pokemon', name: 'Pikachu', quantity: 1, finish: 'nonfoil' })).toEqual({
      ok: true,
      data: created,
    })
    await updateCollectionCard(id, { quantity: 2 })
    expect(seen).toEqual([
      { method: 'POST', token: 'token-1', body: { card: { game: 'pokemon', name: 'Pikachu', quantity: 1, finish: 'nonfoil' } } },
      { method: 'PATCH', token: 'token-1', body: { card: { quantity: 2 } } },
    ])
  })

  it('reads the create answer with its added copies and print count, and treats a bare summary as unexpected', async () => {
    let body: Record<string, unknown> = { data: summary, added_copy_ids: [id, '71000000-0000-4000-8000-000000000002'], print_copy_count: 5 }
    server.use(http.post(cardsUrl, () => HttpResponse.json(body, { status: 201 })))
    const card = { catalog_print_id: id, quantity: 2, finish: 'nonfoil' } as const

    expect(await createCollectionCard(card)).toEqual({ ok: true, data: body })
    for (body of [
      summary,
      { data: summary, print_copy_count: 5 },
      { data: summary, added_copy_ids: [1], print_copy_count: 5 },
      { data: summary, added_copy_ids: [id], print_copy_count: '5' },
      { data: summary, added_copy_ids: [id] },
      { data: {}, added_copy_ids: [id], print_copy_count: null },
    ]) {
      expect(await createCollectionCard(card)).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    }
  })

  it('deletes with no body, and classifies the collection problems', async () => {
    server.use(http.delete(cardUrl, () => new HttpResponse(null, { status: 204 })))
    expect(await deleteCollectionCard(id)).toMatchObject({ ok: true })

    server.use(http.delete(cardUrl, () => problem(409, { type: 'urn:grimoire:problem:collection-conflict' })))
    expect(await deleteCollectionCard(id)).toMatchObject({ ok: false, problem: { kind: 'collection-conflict' } })

    server.use(
      http.get(cardsUrl, () =>
        problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'incompatible' }),
      ),
    )
    expect(await listCollectionCards()).toMatchObject({
      ok: false,
      problem: { kind: 'collection-unavailable', collectionState: 'incompatible' },
    })

    server.use(
      http.patch(cardUrl, () =>
        problem(400, { type: 'urn:grimoire:problem:validation', errors: { quantity: ['must be greater than 0'] } }),
      ),
    )
    expect(await updateCollectionCard(id, { quantity: 0 })).toMatchObject({
      ok: false,
      problem: { kind: 'validation', errors: { quantity: ['must be greater than 0'] } },
    })
  })
})

const previewUrl = '/app-api/collection/import/manabox-csv/preview'
const applyUrl = '/app-api/collection/import/manabox-csv/apply'
const importPreview: CollectionImportPreview = {
  format: 'manabox-csv',
  mode: 'add',
  complete: true,
  previewFingerprint: 'f'.repeat(64),
  sourceHash: 'a'.repeat(64),
  manaBoxCsv: {
    totals: { rowsRead: 1, importableRows: 1, skippedRows: 0, copiesToAdd: 2, importGroups: 1 },
    rows: [],
    issues: [],
  },
  grimoireBackup: null,
}
const importApplied: CollectionImportApplied = {
  format: 'manabox-csv',
  manaBoxCsv: { copiesAdded: 2, groupsTouched: 1, rowsSkipped: 0 },
  grimoireBackup: null,
}

/** The multipart parts of a body, each as its headers and value. */
const multipartParts = (body: string) =>
  body
    .split(/--[-\w]+/u)
    .filter((part) => part.includes('Content-Disposition'))
    .map((part) => part.replace(/^\r\n/u, '').replace(/\r\n$/u, ''))

describe('collection import adapter', () => {
  it('previews one file and the mode as a multipart body to the format route, with the antiforgery header', async () => {
    const seen: { contentType: string | null; token: string | null; body: string }[] = []
    server.use(
      http.post(previewUrl, async ({ request }) => {
        seen.push({
          contentType: request.headers.get('Content-Type'),
          token: request.headers.get('X-XSRF-TOKEN'),
          body: await request.text(),
        })
        return HttpResponse.json(importPreview)
      }),
    )

    const file = new File(['Name,Set code\n'], 'export.csv', { type: 'text/csv' })
    expect(await previewCollectionImport('manabox-csv', file, 'export.csv', 'add')).toEqual({ ok: true, data: importPreview })
    expect(seen[0]?.contentType).toMatch(/^multipart\/form-data; boundary=/u)
    expect(seen[0]?.token).toBe('token-1')
    const parts = multipartParts(String(seen[0]?.body))
    // The file part's header only: the test runtime's multipart encoder cannot read jsdom's File.
    expect(parts).toHaveLength(2)
    expect(parts[0]).toMatch(/name="file"; filename="[^"]+"\r\n/u)
    expect(parts[1]).toMatch(/^Content-Disposition: form-data; name="mode"\r\n\r\nadd$/u)
  })

  it('treats a malformed preview as unexpected and classifies the size and file problems', async () => {
    let answer = () => HttpResponse.json({ complete: true })
    server.use(http.post(previewUrl, () => answer()))
    const file = new File(['x'], 'export.csv')
    const preview = () => previewCollectionImport('manabox-csv', file, file.name, 'add')

    expect(await preview()).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    // Today's flat preview, and an envelope with no section, are not envelopes.
    answer = () => HttpResponse.json(importPreview.manaBoxCsv)
    expect(await preview()).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    answer = () => HttpResponse.json({ ...importPreview, manaBoxCsv: null })
    expect(await preview()).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    answer = () => problem(413, { type: 'urn:grimoire:problem:payload-too-large' })
    expect(await preview()).toMatchObject({ ok: false, problem: { kind: 'payload-too-large' } })
    answer = () => problem(400, { type: 'urn:grimoire:problem:validation', errors: { file: ['Upload one file at a time.'] } })
    expect(await preview()).toMatchObject({
      ok: false,
      problem: { kind: 'validation', errors: { file: ['Upload one file at a time.'] } },
    })
  })

  it('applies the file again with the mode and fingerprint, and classifies stale and incomplete answers', async () => {
    const seen: { contentType: string | null; body: string }[] = []
    let answer = () => HttpResponse.json(importApplied)
    server.use(
      http.post(applyUrl, async ({ request }) => {
        seen.push({ contentType: request.headers.get('Content-Type'), body: await request.text() })
        return answer()
      }),
    )
    const file = new File(['Name,Set code\n'], 'export.csv', { type: 'text/csv' })
    const fingerprint = 'f'.repeat(64)
    const apply = () => applyCollectionImport('manabox-csv', file, 'export.csv', 'add', fingerprint)

    expect(await apply()).toEqual({ ok: true, data: importApplied })
    expect(seen[0]?.contentType).toMatch(/^multipart\/form-data; boundary=/u)
    const parts = multipartParts(String(seen[0]?.body))
    expect(parts).toHaveLength(3)
    expect(parts[0]).toMatch(/name="file"; filename="[^"]+"\r\n/u)
    expect(parts[1]).toMatch(/^Content-Disposition: form-data; name="mode"\r\n\r\nadd$/u)
    expect(parts[2]).toMatch(new RegExp(`^Content-Disposition: form-data; name="previewFingerprint"\\r\\n\\r\\n${fingerprint}$`, 'u'))

    answer = () => HttpResponse.json(importApplied.manaBoxCsv)
    expect(await apply()).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    answer = () => problem(409, { type: 'urn:grimoire:problem:collection-import-stale' })
    expect(await apply()).toMatchObject({ ok: false, problem: { kind: 'collection-import-stale' } })
    const incomplete = { ...importPreview, complete: false }
    answer = () => problem(422, { type: 'urn:grimoire:problem:collection-import-incomplete', preview: incomplete })
    expect(await apply()).toMatchObject({
      ok: false,
      problem: { kind: 'collection-import-incomplete', preview: incomplete },
    })
    answer = () => problem(422, { type: 'urn:grimoire:problem:collection-import-incomplete' })
    expect(await apply()).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
  })
})

const backupPreviewUrl = '/app-api/collection/import/grimoire-backup/preview'
const backupApplyUrl = '/app-api/collection/import/grimoire-backup/apply'
const backupPreview: CollectionImportPreview = {
  format: 'grimoire-backup',
  mode: 'merge',
  complete: true,
  previewFingerprint: 'b'.repeat(64),
  sourceHash: 'c'.repeat(64),
  manaBoxCsv: null,
  grimoireBackup: {
    document: { version: 1, exportedAt: '2026-12-08T12:00:00Z', source: 'web', account: 'none', copies: 1 },
    totals: {
      copiesRead: 1,
      copiesToCreate: 1,
      copiesToUpdate: 0,
      copiesUnchanged: 0,
      copiesKeptNewer: 0,
      copiesSkipped: 0,
      copiesToDelete: 0,
    },
    issueCounts: [],
    issues: [],
    issuesTruncated: false,
    changes: [],
    changesTruncated: false,
  },
}
const backupApplied: CollectionImportApplied = {
  format: 'grimoire-backup',
  manaBoxCsv: null,
  grimoireBackup: { copiesCreated: 1, copiesUpdated: 0, copiesDeleted: 0, copiesUnchanged: 0, copiesKeptNewer: 0, copiesSkipped: 0 },
}

/** The parts of a multipart body by name, a file part as its file name. */
const partsByName = (body: string) =>
  Object.fromEntries(
    multipartParts(body).map((part) => {
      const match = /name="([^"]+)"(?:; filename="[^"]*")?\r\n(?:[^\r]+\r\n)*\r\n([\s\S]*)$/u.exec(part)
      return [match?.[1] ?? '', /filename=/u.test(part) ? '(file)' : (match?.[2] ?? '')]
    }),
  )

describe('the no-account choice on the import calls', () => {
  it('sends noAccountIds only for a grimoire-backup preview, use when omitted', async () => {
    const seen: Record<string, string>[] = []
    server.use(
      http.post(backupPreviewUrl, async ({ request }) => {
        seen.push(partsByName(await request.text()))
        return HttpResponse.json(backupPreview)
      }),
      http.post(previewUrl, async ({ request }) => {
        seen.push(partsByName(await request.text()))
        return HttpResponse.json(importPreview)
      }),
    )
    const file = new File(['{}'], 'grimoire.grimoirebackup')

    expect(await previewCollectionImport('grimoire-backup', file, file.name, 'merge')).toEqual({ ok: true, data: backupPreview })
    await previewCollectionImport('grimoire-backup', file, file.name, 'replace', 'new')
    await previewCollectionImport('grimoire-backup', file, file.name, 'merge', 'use')
    await previewCollectionImport('manabox-csv', file, file.name, 'add', 'new')
    await previewCollectionImport('manabox-csv', file, file.name, 'add')

    expect(seen).toEqual([
      { file: '(file)', mode: 'merge', noAccountIds: 'use' },
      { file: '(file)', mode: 'replace', noAccountIds: 'new' },
      { file: '(file)', mode: 'merge', noAccountIds: 'use' },
      { file: '(file)', mode: 'add' },
      { file: '(file)', mode: 'add' },
    ])
  })

  it('sends noAccountIds only for a grimoire-backup apply, use when omitted', async () => {
    const seen: Record<string, string>[] = []
    server.use(
      http.post(backupApplyUrl, async ({ request }) => {
        seen.push(partsByName(await request.text()))
        return HttpResponse.json(backupApplied)
      }),
      http.post(applyUrl, async ({ request }) => {
        seen.push(partsByName(await request.text()))
        return HttpResponse.json(importApplied)
      }),
    )
    const file = new File(['{}'], 'grimoire.grimoirebackup')
    const fingerprint = 'b'.repeat(64)

    expect(await applyCollectionImport('grimoire-backup', file, file.name, 'merge', fingerprint)).toEqual({
      ok: true,
      data: backupApplied,
    })
    await applyCollectionImport('grimoire-backup', file, file.name, 'replace', fingerprint, 'new')
    await applyCollectionImport('manabox-csv', file, file.name, 'add', fingerprint, 'new')

    expect(seen).toEqual([
      { file: '(file)', mode: 'merge', previewFingerprint: fingerprint, noAccountIds: 'use' },
      { file: '(file)', mode: 'replace', previewFingerprint: fingerprint, noAccountIds: 'new' },
      { file: '(file)', mode: 'add', previewFingerprint: fingerprint },
    ])
  })

  it('reads a grimoire-backup envelope and refuses one whose section is not the backup shape', async () => {
    let answer = () => HttpResponse.json(backupPreview)
    server.use(http.post(backupPreviewUrl, () => answer()))
    const file = new File(['{}'], 'grimoire.grimoirebackup')
    const preview = () => previewCollectionImport('grimoire-backup', file, file.name, 'merge')

    expect(await preview()).toEqual({ ok: true, data: backupPreview })
    answer = () => HttpResponse.json({ ...backupPreview, grimoireBackup: null })
    expect(await preview()).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    answer = () => HttpResponse.json({ ...backupPreview, manaBoxCsv: importPreview.manaBoxCsv })
    expect(await preview()).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    answer = () => HttpResponse.json({ ...backupPreview, grimoireBackup: { ...backupPreview.grimoireBackup, changes: null } })
    expect(await preview()).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
  })

  it('reads a grimoire-backup applied envelope and refuses a malformed one', async () => {
    let answer = () => HttpResponse.json(backupApplied)
    server.use(http.post(backupApplyUrl, () => answer()))
    const file = new File(['{}'], 'grimoire.grimoirebackup')
    const apply = () => applyCollectionImport('grimoire-backup', file, file.name, 'merge', 'b'.repeat(64))

    expect(await apply()).toEqual({ ok: true, data: backupApplied })
    answer = () => HttpResponse.json({ ...backupApplied, grimoireBackup: { copiesCreated: 1 } })
    expect(await apply()).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    answer = () => HttpResponse.json({ ...backupApplied, manaBoxCsv: importApplied.manaBoxCsv })
    expect(await apply()).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
  })
})

describe('the collection export adapter', () => {
  it('fills the format into the schema path key of the browser export', () => {
    expect(collectionExportPath('grimoire-backup')).toBe('/app-api/collection/export/grimoire-backup')
    expect(collectionExportPath('manabox-csv')).toBe('/app-api/collection/export/manabox-csv')
  })

  it('reads the export summary from the summary route, and classifies a malformed answer and the problems', async () => {
    const formats: string[] = []
    const summary = {
      format: 'manabox-csv',
      copies: 120,
      copiesIncluded: 100,
      leftOut: [
        { reason: 'not_magic', copies: 12 },
        { reason: 'no_print', copies: 8 },
      ],
    }
    let answer: () => Response = () => HttpResponse.json(summary)
    server.use(
      http.get('/app-api/collection/export/:format/summary', ({ params }) => {
        formats.push(String(params['format']))
        return answer()
      }),
    )

    expect(await getCollectionExportSummary('manabox-csv')).toEqual({ ok: true, data: summary })
    expect(formats).toEqual(['manabox-csv'])
    answer = () => HttpResponse.json({ ...summary, leftOut: [{ reason: 'not_magic' }] })
    expect(await getCollectionExportSummary('manabox-csv')).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    answer = () => HttpResponse.json({ format: 'grimoire-backup', copies: 3 })
    expect(await getCollectionExportSummary('grimoire-backup')).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
    answer = () => problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent' })
    expect(await getCollectionExportSummary('grimoire-backup')).toMatchObject({
      ok: false,
      problem: { kind: 'collection-unavailable', collectionState: 'absent' },
    })
  })

  it('exports the formats, the export calls, and the envelope types from the API module', () => {
    expect(api.collectionExportPath).toBe(collectionExportPath)
    expect(api.getCollectionExportSummary).toBe(getCollectionExportSummary)
    expect(api.previewCollectionImport).toBe(previewCollectionImport)
    expect(api.applyCollectionImport).toBe(applyCollectionImport)
    // Type exports: these compile only while the API module names them.
    const formats: [api.CollectionImportFormat, api.CollectionExportFormat] = ['grimoire-backup', 'manabox-csv']
    const envelopes: [api.CollectionImportPreview, api.CollectionImportApplied] = [backupPreview, backupApplied]
    const sections: [api.CollectionGrimoireBackupPreview | null, api.CollectionNoAccountIds] = [backupPreview.grimoireBackup, 'use']
    expect([formats, envelopes, sections]).toHaveLength(3)
  })
})

describe('the export-running signal', () => {
  const running = { [collectionExportRunningHeader]: 'true' }
  const created = { data: summary, added_copy_ids: [id], print_copy_count: null }
  const undone = { removed_copies: 1, changed_copies: 0, missing_copies: 0 }
  const file = new File(['{}'], 'grimoire.grimoirebackup')

  /** Every change call, each answering its success with `headers`. */
  function changeCalls(headers: Record<string, string>) {
    server.use(
      http.post(cardsUrl, () => HttpResponse.json(created, { status: 201, headers })),
      http.patch(cardUrl, () => HttpResponse.json(summary, { headers })),
      http.delete(cardUrl, () => new HttpResponse(null, { status: 204, headers })),
      http.post(undoUrl, () => HttpResponse.json(undone, { headers })),
      http.post(backupApplyUrl, () => HttpResponse.json(backupApplied, { headers })),
    )
    return {
      create: () => createCollectionCard({ name: 'Pikachu' }),
      update: () => updateCollectionCard(id, { notes: 'x' }),
      delete: () => deleteCollectionCard(id),
      undo: () => undoCollectionAdd([id]),
      apply: () => applyCollectionImport('grimoire-backup', file, file.name, 'merge', 'b'.repeat(64)),
    }
  }

  it('calls a listener once for each change answer that carries the header, before the outcome resolves', async () => {
    const calls = changeCalls(running)
    for (const [name, call] of Object.entries(calls)) {
      let resolved = false
      const seen: boolean[] = []
      const stop = onCollectionExportRunning(() => seen.push(resolved))
      const outcome = await call().then((answer) => {
        resolved = true
        return answer
      })
      stop()
      expect([name, seen]).toEqual([name, [false]])
      expect([name, outcome.ok]).toEqual([name, true])
    }
  })

  it('leaves each outcome as it would be without the header', async () => {
    const outcomes = async (headers: Record<string, string>) => {
      const calls = changeCalls(headers)
      return Promise.all(Object.values(calls).map((call) => call()))
    }
    const stop = onCollectionExportRunning(() => {})
    const withHeader = await outcomes(running)
    stop()
    expect(withHeader).toEqual(await outcomes({}))
  })

  it('calls no listener when the header is absent, is not exactly true, or comes with a refusal', async () => {
    let signals = 0
    const stop = onCollectionExportRunning(() => {
      signals += 1
    })
    for (const headers of [{}, { [collectionExportRunningHeader]: 'TRUE' }, { [collectionExportRunningHeader]: '1' }]) {
      const calls = changeCalls(headers)
      await Promise.all(Object.values(calls).map((call) => call()))
    }
    server.use(
      http.post(backupApplyUrl, () =>
        HttpResponse.json(
          { title: 'Problem', status: 422, type: 'urn:grimoire:problem:collection-import-incomplete', preview: backupPreview },
          { status: 422, headers: { 'Content-Type': 'application/problem+json', ...running } },
        ),
      ),
      http.post(cardsUrl, () =>
        HttpResponse.json(
          { title: 'Problem', status: 409, type: 'urn:grimoire:problem:collection-conflict' },
          { status: 409, headers: { 'Content-Type': 'application/problem+json', ...running } },
        ),
      ),
    )
    expect(await createCollectionCard({ name: 'Pikachu' })).toMatchObject({ ok: false, problem: { kind: 'collection-conflict' } })
    expect(await applyCollectionImport('grimoire-backup', file, file.name, 'merge', 'b'.repeat(64))).toMatchObject({
      ok: false,
      problem: { kind: 'collection-import-incomplete' },
    })
    stop()
    expect(signals).toBe(0)
  })

  it('never calls a listener from the reads or the import preview', async () => {
    let signals = 0
    const stop = onCollectionExportRunning(() => {
      signals += 1
    })
    server.use(
      http.get(cardsUrl, () => HttpResponse.json({ data: [summary], meta }, { headers: running })),
      http.get(cardUrl, () => HttpResponse.json({ data: summary, print: null }, { headers: running })),
      http.get(ownedCountsUrl, () => HttpResponse.json({ data: [] }, { headers: running })),
      http.post(backupPreviewUrl, () => HttpResponse.json(backupPreview, { headers: running })),
      http.get('/app-api/collection/export/:format/summary', () =>
        HttpResponse.json({ format: 'grimoire-backup', copies: 1, copiesIncluded: 1, leftOut: [] }, { headers: running }),
      ),
    )

    expect((await listCollectionCards()).ok).toBe(true)
    expect((await getCollectionCard(id)).ok).toBe(true)
    expect((await getCollectionOwnedCounts([id])).ok).toBe(true)
    expect((await previewCollectionImport('grimoire-backup', file, file.name, 'merge')).ok).toBe(true)
    expect((await getCollectionExportSummary('grimoire-backup')).ok).toBe(true)
    stop()
    expect(signals).toBe(0)
  })

  it('stops calling a listener once it unsubscribes, and ignores a listener that throws', async () => {
    const calls = changeCalls(running)
    let signals = 0
    const stop = onCollectionExportRunning(() => {
      signals += 1
    })
    const stopThrowing = onCollectionExportRunning(() => {
      throw new Error('listener failed')
    })
    expect(await calls.delete()).toEqual({ ok: true, data: undefined })
    stop()
    expect(await calls.delete()).toEqual({ ok: true, data: undefined })
    stopThrowing()
    expect(signals).toBe(1)
  })

  it('names the header, and exports it and the subscription from the API module', () => {
    expect(collectionExportRunningHeader).toBe('X-Grimoire-Collection-Export-Running')
    expect(api.collectionExportRunningHeader).toBe(collectionExportRunningHeader)
    expect(api.onCollectionExportRunning).toBe(onCollectionExportRunning)
  })
})
