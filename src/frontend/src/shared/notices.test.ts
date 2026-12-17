import { beforeEach, describe, expect, it } from 'vitest'
import { nextTick, watch } from 'vue'

import { announce, announcement } from './announcer'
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

// Every text the live region is given, read from the region itself. The announcer empties the
// region and sets the text a tick later, so a message repeated across ticks shows here twice.
// Two announce() calls made in the same tick with the same text set the region once and cannot
// be told apart here: "once" below means the region's text was set once.
const spoken: string[] = []
watch(
  announcement,
  (text) => {
    if (text !== '') {
      spoken.push(text)
    }
  },
  { flush: 'sync' },
)

async function settle(): Promise<void> {
  await nextTick()
  await nextTick()
}

function texts(): string[] {
  return notices.value.map((notice) => notice.text)
}

// No reset of the notice list here: src/testSetup.ts clears it after every test in every file.
beforeEach(async () => {
  await announce('')
  spoken.length = 0
})

// These two cases run in order. The first leaves a notice showing; the second fails if the shared
// setup file did not clear it.
describe('the shared test setup', () => {
  it('leaves a notice showing at the end of a test', () => {
    notify({ tone: 'failure', text: 'Left showing by the test before.' })

    expect(texts()).toEqual(['Left showing by the test before.'])
  })

  it('starts the next test with no notice', () => {
    expect(notices.value).toEqual([])
  })
})

describe('notify', () => {
  it('returns an id and adds the notice as the newest', () => {
    const first = notify({ tone: 'success', text: 'Deck created.' })
    const second = notify({ tone: 'failure', text: 'Sign-out did not complete. Try again.' })

    expect(second).not.toBe(first)
    expect(notices.value.map((notice) => notice.id)).toEqual([first, second])
    expect(notices.value[1]).toMatchObject({ tone: 'failure', text: 'Sign-out did not complete. Try again.' })
  })

  it('speaks the text once', async () => {
    notify({ tone: 'success', text: 'You are signed out.' })
    await settle()

    expect(spoken).toEqual(['You are signed out.'])
    expect(announcement.value).toBe('You are signed out.')
  })

  it('speaks the text and a sentence naming the action when there is one', async () => {
    notify({
      tone: 'success',
      text: 'Card created successfully.',
      action: { kind: 'link', label: 'View Card', to: '/cards/7' },
    })
    await settle()
    notify({ tone: 'success', text: 'Removed Sol Ring from the deck.', action: { kind: 'undo', run: () => Promise.resolve() } })
    await settle()

    expect(spoken).toEqual([
      'Card created successfully. View Card is available in Notices.',
      'Removed Sol Ring from the deck. Undo is available in Notices.',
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

  it('replaces a showing notice with the same tone and text when no key is given, and speaks it again', async () => {
    const first = notify({ tone: 'failure', text: 'The deck changed while saving. Try again.' })
    await settle()
    notify({ tone: 'success', text: 'Deck updated.' })
    await settle()
    const again = notify({ tone: 'failure', text: 'The deck changed while saving. Try again.' })
    await settle()

    expect(again).not.toBe(first)
    expect(texts()).toEqual(['Deck updated.', 'The deck changed while saving. Try again.'])
    expect(notices.value[1]?.id).toBe(again)
    expect(spoken).toEqual([
      'The deck changed while saving. Try again.',
      'Deck updated.',
      'The deck changed while saving. Try again.',
    ])
  })

  it('replaces a showing notice with the same tone and text even when that one has a key', () => {
    notify({ tone: 'success', text: 'Restored Sol Ring to the deck.', key: 'deck-undo' })
    const again = notify({ tone: 'success', text: 'Restored Sol Ring to the deck.' })

    expect(notices.value.map((notice) => notice.id)).toEqual([again])
    expect(notices.value[0]?.key).toBeUndefined()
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
  it('dismissNotice removes the notice it names and speaks nothing', async () => {
    const first = notify({ tone: 'failure', text: 'one' })
    notify({ tone: 'failure', text: 'two' })
    await settle()
    spoken.length = 0

    dismissNotice(first)

    expect(texts()).toEqual(['two'])
    await settle()
    expect(spoken).toEqual([])
  })

  it('dismissNoticesWithPrefix removes every notice whose key starts with the prefix and speaks nothing', async () => {
    notify({ tone: 'success', text: 'undo', key: 'deck-undo' })
    notify({ tone: 'failure', text: 'other key', key: 'deck' })
    notify({ tone: 'failure', text: 'no key' })
    notify({ tone: 'failure', text: 'longer key', key: 'deck-undo-result' })
    await settle()
    spoken.length = 0

    dismissNoticesWithPrefix('deck-undo')

    expect(texts()).toEqual(['other key', 'no key'])
    await settle()
    expect(spoken).toEqual([])
  })

  it('clearNotices empties the list and speaks nothing', async () => {
    notify({ tone: 'failure', text: 'one' })
    notify({ tone: 'success', text: 'two', stays: true })
    await settle()
    spoken.length = 0

    clearNotices()

    expect(notices.value).toEqual([])
    await settle()
    expect(spoken).toEqual([])
  })
})

describe('the warning tone', () => {
  it('is never timed, with or without a link or stays', () => {
    notify({ tone: 'warning', text: 'plain' })
    notify({ tone: 'warning', text: 'link', action: { kind: 'link', label: 'View Card', to: '/cards/7' } })
    notify({ tone: 'warning', text: 'stays', stays: true })
    notify({ tone: 'warning', text: 'not stays', stays: false })

    expect(notices.value.map((notice) => [notice.text, notice.timed])).toEqual([
      ['plain', false],
      ['link', false],
      ['stays', false],
      ['not stays', false],
    ])
  })

  it('is never counted among the three timed notices', () => {
    notify({ tone: 'warning', text: 'warning' })
    for (const number of [1, 2, 3, 4]) {
      notify({ tone: 'success', text: `success ${String(number)}` })
    }

    expect(texts()).toEqual(['warning', 'success 2', 'success 3', 'success 4'])
  })

  it('replaces a warning showing under its key, as the newest', () => {
    notify({ tone: 'warning', text: 'first', key: 'collection-export-running' })
    notify({ tone: 'success', text: 'Deleted 1 copy of Bolt.' })
    const again = notify({ tone: 'warning', text: 'first', key: 'collection-export-running' })

    expect(texts()).toEqual(['Deleted 1 copy of Bolt.', 'first'])
    expect(notices.value[1]?.id).toBe(again)
  })

  it('replaces a warning with the same text and no key, and keeps a success or failure with the same text', () => {
    notify({ tone: 'success', text: 'Same words.' })
    notify({ tone: 'failure', text: 'Same words.' })
    notify({ tone: 'warning', text: 'Same words.' })
    const again = notify({ tone: 'warning', text: 'Same words.' })

    expect(notices.value.map((notice) => notice.tone)).toEqual(['success', 'failure', 'warning'])
    expect(notices.value[2]?.id).toBe(again)
  })

  it('is spoken like the other tones', async () => {
    notify({ tone: 'warning', text: 'This change was saved.' })
    await settle()

    expect(spoken).toEqual(['This change was saved.'])
  })
})
