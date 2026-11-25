import { describe, expect, it } from 'vitest'

import { classifyProblem } from './problem'

const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'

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
})

describe('deck problem classification', () => {
  const preview = {
    mode: 'merge_add',
    sourceText: '1 Nowhere Card',
    sourceHash: 'source-hash',
    deckFingerprint: 'deck-fingerprint',
    previewFingerprint: 'preview-fingerprint',
    rows: [],
    issues: [
      {
        severity: 'error',
        code: 'unresolved_card',
        message: 'No catalog card matched.',
        lineNumber: 1,
        rawLine: '1 Nowhere Card',
        details: {},
      },
    ],
    mutationSummary: {
      entriesToInsert: 0,
      entriesToUpdate: 0,
      entriesToDelete: 0,
      commandersToInsert: 0,
      commandersToDelete: 0,
      touchedSections: [],
    },
    complete: false,
  }

  it('classifies decks-unavailable with its decks state', () => {
    for (const decksState of ['absent', 'incompatible'] as const) {
      expect(
        classifyProblem(503, {
          type: 'urn:grimoire:problem:decks-unavailable',
          title: 'Decks are unavailable.',
          traceId,
          decksState,
        }),
      ).toEqual({ kind: 'decks-unavailable', status: 503, title: 'Decks are unavailable.', traceId, decksState })
    }
    // An untyped 503 with a decks state is the same Problem; an unknown state is not trusted.
    expect(classifyProblem(503, { decksState: 'absent' })).toMatchObject({ kind: 'decks-unavailable', decksState: 'absent' })
    expect(classifyProblem(503, { type: 'urn:grimoire:problem:decks-unavailable', decksState: 'bogus' }).kind).toBe(
      'unexpected',
    )
    expect(classifyProblem(503, { type: 'urn:grimoire:problem:decks-unavailable' }).kind).toBe('unexpected')
    // The identity gate's 503 stays its own kind.
    expect(classifyProblem(503, { type: 'urn:grimoire:problem:identity-unavailable' }).kind).toBe('identity-unavailable')
  })

  it('classifies deck-import-stale as its own kind', () => {
    expect(classifyProblem(409, { type: 'urn:grimoire:problem:deck-import-stale', title: 'Stale', traceId })).toEqual({
      kind: 'deck-import-stale',
      status: 409,
      title: 'Stale',
      traceId,
    })
  })

  it('classifies deck-conflict as its own kind, by type only', () => {
    expect(classifyProblem(409, { type: 'urn:grimoire:problem:deck-conflict', title: 'Conflict', traceId })).toEqual({
      kind: 'deck-conflict',
      status: 409,
      title: 'Conflict',
      traceId,
    })
    expect(classifyProblem(409, {}).kind).toBe('unexpected')
  })

  it('classifies deck-import-incomplete with its preview', () => {
    expect(
      classifyProblem(422, { type: 'urn:grimoire:problem:deck-import-incomplete', title: 'Incomplete', traceId, preview }),
    ).toEqual({ kind: 'deck-import-incomplete', status: 422, title: 'Incomplete', traceId, preview })
  })

  it('leaves deck-import-incomplete without a readable preview unexpected', () => {
    expect(classifyProblem(422, { type: 'urn:grimoire:problem:deck-import-incomplete' }).kind).toBe('unexpected')
    expect(
      classifyProblem(422, { type: 'urn:grimoire:problem:deck-import-incomplete', preview: { ...preview, issues: null } })
        .kind,
    ).toBe('unexpected')
  })

  it('classifies deck-item-not-found apart from not-found', () => {
    expect(classifyProblem(404, { type: 'urn:grimoire:problem:deck-item-not-found', title: 'Gone', traceId })).toEqual({
      kind: 'deck-item-not-found',
      status: 404,
      title: 'Gone',
      traceId,
    })
  })

  it('classifies payload-too-large by type, and a bare 413 the same way', () => {
    expect(classifyProblem(413, { type: 'urn:grimoire:problem:payload-too-large', title: 'Too large', traceId })).toEqual({
      kind: 'payload-too-large',
      status: 413,
      title: 'Too large',
      traceId,
    })
    expect(classifyProblem(413, null).kind).toBe('payload-too-large')
  })

  it('maps deck-not-found to the existing not-found kind', () => {
    expect(classifyProblem(404, { type: 'urn:grimoire:problem:deck-not-found', title: 'Not found', traceId })).toEqual({
      kind: 'not-found',
      status: 404,
      title: 'Not found',
      traceId,
    })
  })

  it('keeps deck field validation as validation with camelCase keys', () => {
    expect(
      classifyProblem(400, {
        type: 'urn:grimoire:problem:validation',
        errors: { importText: ['is invalid'], mode: ['must be merge_add'] },
      }),
    ).toMatchObject({ kind: 'validation', errors: { importText: ['is invalid'], mode: ['must be merge_add'] } })
  })
})

describe('analytics problem classification', () => {
  it('classifies the analytics-unavailable Problem with each analytics state', () => {
    for (const analyticsState of ['absent', 'incompatible', 'collection-unavailable', 'capture-failed'] as const) {
      expect(
        classifyProblem(503, {
          type: 'urn:grimoire:problem:analytics-unavailable',
          title: 'Analytics is unavailable.',
          traceId,
          analyticsState,
        }),
      ).toEqual({ kind: 'analytics-unavailable', status: 503, title: 'Analytics is unavailable.', traceId, analyticsState })
    }
  })

  it('classifies an untyped 503 with an analytics state as analytics-unavailable', () => {
    expect(classifyProblem(503, { analyticsState: 'capture-failed' })).toMatchObject({
      kind: 'analytics-unavailable',
      analyticsState: 'capture-failed',
    })
  })

  it('does not trust a missing or unknown analytics state', () => {
    expect(classifyProblem(503, { type: 'urn:grimoire:problem:analytics-unavailable' }).kind).toBe('unexpected')
    expect(classifyProblem(503, { type: 'urn:grimoire:problem:analytics-unavailable', analyticsState: 'not_ready' }).kind).toBe(
      'unexpected',
    )
    expect(classifyProblem(503, { analyticsState: 'bogus' }).kind).toBe('unexpected')
  })

  it('keeps analytics unavailability apart from the other unavailable Problems', () => {
    expect(
      classifyProblem(503, { type: 'urn:grimoire:problem:analytics-unavailable', analyticsState: 'absent', collectionState: 'absent' }).kind,
    ).toBe('analytics-unavailable')
    expect(
      classifyProblem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent', analyticsState: 'absent' }).kind,
    ).toBe('collection-unavailable')
    // The identity gate's 503 on an analytics route carries no analytics state.
    expect(classifyProblem(503, { type: 'urn:grimoire:problem:identity-unavailable', analyticsState: 'absent' }).kind).toBe(
      'identity-unavailable',
    )
  })

  it('classifies account-not-found as not-found, by type first', () => {
    expect(classifyProblem(404, { type: 'urn:grimoire:problem:account-not-found', title: 'No account matches.', traceId })).toEqual({
      kind: 'not-found',
      status: 404,
      title: 'No account matches.',
      traceId,
    })
    // The type wins over an unusual status.
    expect(classifyProblem(400, { type: 'urn:grimoire:problem:account-not-found' }).kind).toBe('not-found')
  })

  it('never reads a typed analytics-unavailable 404 as not-found', () => {
    expect(classifyProblem(404, { type: 'urn:grimoire:problem:analytics-unavailable' }).kind).toBe('unexpected')
  })
})
