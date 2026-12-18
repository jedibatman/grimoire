import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { nextTick, watch } from 'vue'

import { announce, announcement } from './announcer'
import { collectionExportRunningKey, collectionExportRunningText, watchCollectionExportRunning } from './collectionExportNotice'
import { notices, notify } from './notices'

// The adapter's export-running listeners, which these tests call as a change's answer would.
const { listeners } = vi.hoisted(() => ({ listeners: new Set<() => void>() }))
vi.mock('@/api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@/api')>()),
  onCollectionExportRunning: (listener: () => void) => {
    listeners.add(listener)
    return () => {
      listeners.delete(listener)
    }
  },
}))

function signal(): void {
  for (const listener of [...listeners]) {
    listener()
  }
}

// Every text the live region is given, as notices.test.ts reads it.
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

let stop: () => void = () => {}

beforeEach(async () => {
  await announce('')
  spoken.length = 0
  vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout', 'requestAnimationFrame', 'cancelAnimationFrame', 'Date'] })
  stop = watchCollectionExportRunning()
})
afterEach(() => {
  stop()
  vi.useRealTimers()
})

describe('the export-in-progress notice', () => {
  it('names its key and text', () => {
    expect(collectionExportRunningKey).toBe('collection-export-running')
    expect(collectionExportRunningText).toBe(
      "This change was saved, but it won't be in the export of your collection that is running now. Export again after that export finishes to include it.",
    )
  })

  it('raises nothing in the signal task, after a zero timeout alone, or inside the next frame, then one warning', async () => {
    signal()
    expect(notices.value).toEqual([])

    vi.advanceTimersByTime(0)
    expect(notices.value).toEqual([])

    // A callback of the same frame, registered after the signal, runs before the raise.
    let shownInFrame: number | null = null
    requestAnimationFrame(() => {
      shownInFrame = notices.value.length
    })
    vi.advanceTimersToNextFrame()
    expect(shownInFrame).toBe(0)
    // The raise runs once that frame's task has ended, in the zero timeout it scheduled.
    vi.runOnlyPendingTimers()
    expect(notices.value).toMatchObject([
      { tone: 'warning', key: collectionExportRunningKey, text: collectionExportRunningText, timed: false },
    ])
    await settle()
    expect(spoken).toEqual([collectionExportRunningText])
  })

  it('comes after a notice the change raises in the signal task, in the list and in the live region', async () => {
    signal()
    notify({ tone: 'success', text: 'Deleted 1 copy of Lightning Bolt.' })
    await settle()

    vi.advanceTimersToNextFrame()
    vi.runOnlyPendingTimers()
    await settle()
    expect(notices.value.map((notice) => notice.text)).toEqual(['Deleted 1 copy of Lightning Bolt.', collectionExportRunningText])
    expect(spoken).toEqual(['Deleted 1 copy of Lightning Bolt.', collectionExportRunningText])
  })

  it('raises one notice for several signals', () => {
    signal()
    signal()
    signal()
    vi.advanceTimersToNextFrame()
    vi.runOnlyPendingTimers()
    signal()
    vi.advanceTimersToNextFrame()
    vi.runOnlyPendingTimers()

    // The later signal's notice replaces the first under its key.
    expect(notices.value).toHaveLength(1)
  })

  it('is still showing after 30 seconds', () => {
    signal()
    vi.advanceTimersToNextFrame()
    vi.runOnlyPendingTimers()
    expect(notices.value).toHaveLength(1)
    vi.advanceTimersByTime(30_000)

    expect(notices.value.map((notice) => notice.text)).toEqual([collectionExportRunningText])
  })

  it('unsubscribes, and cancels a raise not yet made, when its function is called', () => {
    signal()
    stop()
    expect(listeners.size).toBe(0)
    vi.advanceTimersToNextFrame()
    vi.advanceTimersByTime(1000)
    expect(notices.value).toEqual([])

    // Between the frame and the zero timeout.
    stop = watchCollectionExportRunning()
    signal()
    let cancelled = false
    requestAnimationFrame(() => {
      stop()
      cancelled = true
    })
    vi.advanceTimersToNextFrame()
    vi.advanceTimersByTime(1000)
    expect(cancelled).toBe(true)
    expect(notices.value).toEqual([])
  })
})
