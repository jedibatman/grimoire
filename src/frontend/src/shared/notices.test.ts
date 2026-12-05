import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { announce } from './announcer'
import {
  clearNotices,
  dismissNotice,
  dismissNoticesWithPrefix,
  linkNoticeLifetimeMs,
  maxTimedNotices,
  noticeLifetimeMs,
  notices,
  notify,
} from './notices'

vi.mock('./announcer', () => ({ announce: vi.fn(() => Promise.resolve()) }))

const spoken = vi.mocked(announce)

function texts(): string[] {
  return notices.value.map((notice) => notice.text)
}

beforeEach(() => {
  spoken.mockClear()
})
afterEach(() => {
  clearNotices()
})

describe('notify', () => {
  it('returns an id and adds the notice as the newest', () => {
    const first = notify({ tone: 'success', text: 'Deck created.' })
    const second = notify({ tone: 'failure', text: 'Sign-out did not complete. Try again.' })

    expect(second).not.toBe(first)
    expect(notices.value.map((notice) => notice.id)).toEqual([first, second])
    expect(notices.value[1]).toMatchObject({ tone: 'failure', text: 'Sign-out did not complete. Try again.' })
  })

  it('speaks the text once', () => {
    notify({ tone: 'success', text: 'You are signed out.' })

    expect(spoken).toHaveBeenCalledTimes(1)
    expect(spoken).toHaveBeenCalledWith('You are signed out.')
  })

  it('speaks the text and a sentence naming the action when there is one', () => {
    notify({
      tone: 'success',
      text: 'Card created successfully.',
      action: { kind: 'link', label: 'View Card', to: '/cards/7' },
    })
    notify({ tone: 'success', text: 'Removed Sol Ring from the deck.', action: { kind: 'undo', run: () => Promise.resolve() } })

    expect(spoken.mock.calls).toEqual([
      ['Card created successfully. View Card is available in Notices.'],
      ['Removed Sol Ring from the deck. Undo is available in Notices.'],
    ])
    // The visible text is the message alone.
    expect(texts()).toEqual(['Card created successfully.', 'Removed Sol Ring from the deck.'])
  })

  it('times only a success with no Undo and without stays', () => {
    notify({ tone: 'success', text: 'plain' })
    notify({ tone: 'success', text: 'link', action: { kind: 'link', label: 'View Card', to: '/cards/7' } })
    notify({ tone: 'success', text: 'undo', action: { kind: 'undo', run: () => Promise.resolve() } })
    notify({ tone: 'success', text: 'stays', stays: true })
    notify({ tone: 'failure', text: 'failure' })

    expect(notices.value.map((notice) => [notice.text, notice.timed])).toEqual([
      ['plain', true],
      ['link', true],
      ['undo', false],
      ['stays', false],
      ['failure', false],
    ])
  })

  it('exports the lifetimes and the cap', () => {
    expect(noticeLifetimeMs).toBe(5000)
    expect(linkNoticeLifetimeMs).toBe(10000)
    expect(maxTimedNotices).toBe(3)
  })
})

describe('replacing a showing notice', () => {
  it('replaces the showing notice that has the same key, as the newest', () => {
    const first = notify({ tone: 'success', text: 'Removed Sol Ring from the deck.', key: 'deck-undo' })
    notify({ tone: 'failure', text: 'Another change is still saving. Try again in a moment.' })
    const third = notify({ tone: 'success', text: 'Restored Sol Ring to the deck.', key: 'deck-undo' })

    expect(third).not.toBe(first)
    expect(texts()).toEqual(['Another change is still saving. Try again in a moment.', 'Restored Sol Ring to the deck.'])
    expect(notices.value[1]?.id).toBe(third)
  })

  it('replaces a showing notice with the same tone and text when no key is given, and speaks it again', () => {
    const first = notify({ tone: 'failure', text: 'The deck changed while saving. Try again.' })
    notify({ tone: 'success', text: 'Deck updated.' })
    const again = notify({ tone: 'failure', text: 'The deck changed while saving. Try again.' })

    expect(again).not.toBe(first)
    expect(texts()).toEqual(['Deck updated.', 'The deck changed while saving. Try again.'])
    expect(notices.value[1]?.id).toBe(again)
    expect(spoken.mock.calls.filter(([text]) => text === 'The deck changed while saving. Try again.')).toHaveLength(2)
  })

  it('keeps a notice with the same text and another tone', () => {
    notify({ tone: 'success', text: 'Same words.' })
    notify({ tone: 'failure', text: 'Same words.' })

    expect(notices.value.map((notice) => notice.tone)).toEqual(['success', 'failure'])
  })
})

describe('the cap on timed notices', () => {
  it('removes the oldest timed notice when a fourth is raised', () => {
    notify({ tone: 'success', text: 'one' })
    notify({ tone: 'success', text: 'two' })
    notify({ tone: 'success', text: 'three' })
    notify({ tone: 'success', text: 'four' })

    expect(texts()).toEqual(['two', 'three', 'four'])
  })

  it('never removes a failure, a notice with Undo, or a success that stays', () => {
    for (const number of [1, 2, 3, 4]) {
      notify({ tone: 'failure', text: `failure ${String(number)}` })
    }
    notify({ tone: 'success', text: 'undo', action: { kind: 'undo', run: () => Promise.resolve() } })
    notify({ tone: 'success', text: 'stays', stays: true })
    for (const number of [1, 2, 3, 4, 5, 6]) {
      notify({ tone: 'success', text: `success ${String(number)}` })
    }

    expect(texts()).toEqual([
      'failure 1',
      'failure 2',
      'failure 3',
      'failure 4',
      'undo',
      'stays',
      'success 4',
      'success 5',
      'success 6',
    ])
  })
})

describe('removing notices', () => {
  it('dismissNotice removes the notice it names and speaks nothing', () => {
    const first = notify({ tone: 'failure', text: 'one' })
    notify({ tone: 'failure', text: 'two' })
    spoken.mockClear()

    dismissNotice(first)

    expect(texts()).toEqual(['two'])
    expect(spoken).not.toHaveBeenCalled()
  })

  it('dismissNoticesWithPrefix removes every notice whose key starts with the prefix and speaks nothing', () => {
    notify({ tone: 'success', text: 'undo', key: 'deck-undo' })
    notify({ tone: 'failure', text: 'other key', key: 'deck' })
    notify({ tone: 'failure', text: 'no key' })
    notify({ tone: 'failure', text: 'longer key', key: 'deck-undo-result' })
    spoken.mockClear()

    dismissNoticesWithPrefix('deck-undo')

    expect(texts()).toEqual(['other key', 'no key'])
    expect(spoken).not.toHaveBeenCalled()
  })

  it('clearNotices empties the list and speaks nothing', () => {
    notify({ tone: 'failure', text: 'one' })
    notify({ tone: 'success', text: 'two', stays: true })
    spoken.mockClear()

    clearNotices()

    expect(notices.value).toEqual([])
    expect(spoken).not.toHaveBeenCalled()
  })
})
