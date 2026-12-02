import { describe, expect, it } from 'vitest'

import {
  blockerRoute,
  isCanonicalRulesSupportQuery,
  pageRoute,
  parseRulesSupportQuery,
  statusRoute,
  toRulesSupportQuery,
  withoutBlockerRoute,
} from './urlState'

const state = { status: '', blocker: 'capability:cap.trample', page: 3 }

describe('rules support URL state', () => {
  it('reads the defaults as empty and keeps any other value as written', () => {
    expect(parseRulesSupportQuery({})).toEqual({ status: '', blocker: '', page: 1 })
    expect(parseRulesSupportQuery({ status: 'not_supported', page: '1' })).toEqual({ status: '', blocker: '', page: 1 })
    expect(parseRulesSupportQuery({ status: 'bogus', blocker: 'nope', page: 'x' })).toEqual({ status: 'bogus', blocker: 'nope', page: 1 })
    expect(parseRulesSupportQuery({ status: ['covered', 'stale'], page: '2' })).toEqual({ status: 'covered', blocker: '', page: 2 })
  })

  it('writes one canonical form: not supported, no blocker, and page 1 omitted', () => {
    expect(toRulesSupportQuery({ status: 'not_supported', blocker: '', page: 1 })).toEqual({})
    expect(toRulesSupportQuery({ status: 'covered', blocker: '', page: 2 })).toEqual({ status: 'covered', page: '2' })
    expect(toRulesSupportQuery(state)).toEqual({ blocker: 'capability:cap.trample', page: '3' })
    expect(isCanonicalRulesSupportQuery({ blocker: 'capability:cap.trample', page: '3' })).toBe(true)
    expect(isCanonicalRulesSupportQuery({ status: 'not_supported' })).toBe(false)
    expect(isCanonicalRulesSupportQuery({ page: '1' })).toBe(false)
    expect(isCanonicalRulesSupportQuery({ blocker: '' })).toBe(false)
    expect(isCanonicalRulesSupportQuery({ other: 'x' })).toBe(false)
  })

  it('drops the blocker on a link to any status but not supported, and the page on every status link', () => {
    expect(statusRoute('commander', state, 'covered')).toEqual({
      name: 'rules-support-format',
      params: { format: 'commander' },
      query: { status: 'covered' },
    })
    expect(statusRoute('commander', state, 'not_supported')).toMatchObject({ query: { blocker: 'capability:cap.trample' } })
  })

  it('drops the page when the blocker changes or is removed, and keeps the status on paging', () => {
    expect(blockerRoute('commander', 'reason:unmapped_span')).toMatchObject({ query: { blocker: 'reason:unmapped_span' } })
    expect(withoutBlockerRoute('commander', state)).toMatchObject({ query: {} })
    expect(pageRoute('commander', { status: 'covered', blocker: '', page: 1 }, 2)).toMatchObject({
      query: { status: 'covered', page: '2' },
    })
  })
})
