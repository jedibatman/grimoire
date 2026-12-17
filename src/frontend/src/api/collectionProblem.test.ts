import { describe, expect, it } from 'vitest'

import { isCollectionImportEnvelope } from './collectionProblem'
import { classifyProblem } from './problem'

const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'

/** An incomplete ManaBox CSV preview envelope, as the server answers it. */
const manaBoxCsvEnvelope = {
  format: 'manabox-csv',
  mode: 'add',
  complete: false,
  previewFingerprint: 'f'.repeat(64),
  sourceHash: 'a'.repeat(64),
  manaBoxCsv: {
    totals: { rowsRead: 0, importableRows: 0, skippedRows: 0, copiesToAdd: 0, importGroups: 0 },
    rows: [],
    issues: [],
  },
  grimoireBackup: null,
}

/** An incomplete Grimoire backup preview envelope: a replace blocked by a row error. */
const grimoireBackupEnvelope = {
  format: 'grimoire-backup',
  mode: 'replace',
  complete: false,
  previewFingerprint: 'b'.repeat(64),
  sourceHash: 'c'.repeat(64),
  manaBoxCsv: null,
  grimoireBackup: {
    document: { version: 1, exportedAt: '2026-12-08T12:00:00Z', source: 'ios', account: 'none', copies: 1 },
    totals: {
      copiesRead: 1,
      copiesToCreate: 0,
      copiesToUpdate: 0,
      copiesUnchanged: 0,
      copiesKeptNewer: 0,
      copiesSkipped: 1,
      copiesToDelete: 0,
    },
    issueCounts: [{ severity: 'error', code: 'invalid_name', count: 1 }],
    issues: [],
    issuesTruncated: false,
    changes: [],
    changesTruncated: false,
  },
}

describe('collection problem classification', () => {
  it('classifies the collection-unavailable Problem with its collection state', () => {
    for (const collectionState of ['absent', 'incompatible'] as const) {
      expect(
        classifyProblem(503, {
          type: 'urn:grimoire:problem:collection-unavailable',
          title: 'Collection unavailable',
          traceId,
          collectionState,
        }),
      ).toEqual({ kind: 'collection-unavailable', status: 503, title: 'Collection unavailable', traceId, collectionState })
    }
  })

  it('classifies an untyped 503 with a collection state as collection-unavailable', () => {
    expect(classifyProblem(503, { collectionState: 'absent' })).toMatchObject({
      kind: 'collection-unavailable',
      collectionState: 'absent',
    })
  })

  it('does not trust an unknown collection state', () => {
    expect(
      classifyProblem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'not_ready' }).kind,
    ).toBe('unexpected')
    expect(classifyProblem(503, { type: 'urn:grimoire:problem:collection-unavailable' }).kind).toBe('unexpected')
    expect(classifyProblem(503, { collectionState: 'bogus' }).kind).toBe('unexpected')
  })

  it('keeps the catalog and collection unavailable Problems apart', () => {
    expect(
      classifyProblem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent', catalogState: 'absent' }).kind,
    ).toBe('collection-unavailable')
    expect(
      classifyProblem(503, { type: 'urn:grimoire:problem:catalog-unavailable', catalogState: 'absent', collectionState: 'absent' }).kind,
    ).toBe('unavailable')
  })

  it('classifies the collection-conflict Problem as its own kind', () => {
    expect(
      classifyProblem(409, { type: 'urn:grimoire:problem:collection-conflict', title: 'Conflict', traceId }),
    ).toEqual({ kind: 'collection-conflict', status: 409, title: 'Conflict', traceId })
  })

  it('leaves an untyped 409 unexpected', () => {
    expect(classifyProblem(409, {}).kind).toBe('unexpected')
    expect(classifyProblem(409, { type: 'urn:grimoire:problem:something-else' }).kind).toBe('unexpected')
  })

  it('classifies the collection-card-not-found Problem as not-found, by type first', () => {
    expect(
      classifyProblem(404, { type: 'urn:grimoire:problem:collection-card-not-found', title: 'Not found', traceId }),
    ).toEqual({ kind: 'not-found', status: 404, title: 'Not found', traceId })
    // The type wins over an unusual status.
    expect(classifyProblem(400, { type: 'urn:grimoire:problem:collection-card-not-found' }).kind).toBe('not-found')
  })

  it('keeps the browser validation Problem as validation with snake_case field keys', () => {
    expect(
      classifyProblem(400, {
        type: 'urn:grimoire:problem:validation',
        errors: { quantity: ['must be greater than 0'], catalog_print_id: ['is invalid'] },
      }),
    ).toMatchObject({
      kind: 'validation',
      errors: { quantity: ['must be greater than 0'], catalog_print_id: ['is invalid'] },
    })
  })

  it('classifies collection-import-stale as its own kind', () => {
    expect(classifyProblem(409, { type: 'urn:grimoire:problem:collection-import-stale', title: 'Stale', traceId })).toEqual({
      kind: 'collection-import-stale',
      status: 409,
      title: 'Stale',
      traceId,
    })
  })

  it('classifies collection-import-incomplete with a manabox-csv envelope as its preview', () => {
    expect(
      classifyProblem(422, { type: 'urn:grimoire:problem:collection-import-incomplete', traceId, preview: manaBoxCsvEnvelope }),
    ).toEqual({ kind: 'collection-import-incomplete', status: 422, title: null, traceId, preview: manaBoxCsvEnvelope })
  })

  it('classifies collection-import-incomplete with a grimoire-backup envelope as its preview', () => {
    expect(
      classifyProblem(422, { type: 'urn:grimoire:problem:collection-import-incomplete', traceId, preview: grimoireBackupEnvelope }),
    ).toEqual({ kind: 'collection-import-incomplete', status: 422, title: null, traceId, preview: grimoireBackupEnvelope })
    const incomplete = (preview: unknown) =>
      classifyProblem(422, { type: 'urn:grimoire:problem:collection-import-incomplete', preview }).kind
    // The backup section must be the object, and the ManaBox CSV section null.
    expect(incomplete({ ...grimoireBackupEnvelope, grimoireBackup: null })).toBe('unexpected')
    expect(incomplete({ ...grimoireBackupEnvelope, manaBoxCsv: manaBoxCsvEnvelope.manaBoxCsv })).toBe('unexpected')
    expect(incomplete({ ...grimoireBackupEnvelope, grimoireBackup: { ...grimoireBackupEnvelope.grimoireBackup, totals: null } })).toBe(
      'unexpected',
    )
  })

  it('keeps an unrelated 409 principal-changed', () => {
    expect(classifyProblem(409, { type: 'urn:grimoire:problem:principal-changed', traceId }).kind).toBe('principal-changed')
  })

  it('classifies an incomplete Problem whose preview is no envelope as unexpected', () => {
    const incomplete = (preview: unknown) =>
      classifyProblem(422, { type: 'urn:grimoire:problem:collection-import-incomplete', preview }).kind
    expect(incomplete(undefined)).toBe('unexpected')
    expect(incomplete({})).toBe('unexpected')
    // Both sections null: no format's section to show.
    expect(incomplete({ ...manaBoxCsvEnvelope, manaBoxCsv: null })).toBe('unexpected')
    // The section the format names must be the object; the other must be null.
    expect(incomplete({ ...manaBoxCsvEnvelope, grimoireBackup: {} })).toBe('unexpected')
    expect(incomplete({ ...manaBoxCsvEnvelope, format: 'zip' })).toBe('unexpected')
    expect(incomplete({ ...manaBoxCsvEnvelope, manaBoxCsv: { ...manaBoxCsvEnvelope.manaBoxCsv, rows: null } })).toBe('unexpected')
    // Today's flat preview is no envelope.
    expect(incomplete(manaBoxCsvEnvelope.manaBoxCsv)).toBe('unexpected')
  })
})

describe('the collection import envelope guard', () => {
  it('accepts a manabox-csv envelope and refuses one with both sections null', () => {
    expect(isCollectionImportEnvelope(manaBoxCsvEnvelope)).toBe(true)
    expect(isCollectionImportEnvelope({ ...manaBoxCsvEnvelope, manaBoxCsv: null, grimoireBackup: null })).toBe(false)
    expect(isCollectionImportEnvelope({ ...manaBoxCsvEnvelope, complete: 'no' })).toBe(false)
    expect(isCollectionImportEnvelope({ ...manaBoxCsvEnvelope, previewFingerprint: undefined })).toBe(false)
  })
})
