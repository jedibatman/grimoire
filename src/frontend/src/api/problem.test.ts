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
