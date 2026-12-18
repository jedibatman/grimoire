import { readonly, ref, type DeepReadonly, type Ref } from 'vue'
import type { RouteLocationRaw } from 'vue-router'

import { announce } from '@/shared/announcer'

export type NoticeTone = 'success' | 'warning' | 'failure'

export type NoticeAction =
  | { kind: 'link'; label: string; to: RouteLocationRaw }
  | { kind: 'undo'; run: () => Promise<void> }

export interface NoticeOptions {
  tone: NoticeTone
  text: string
  action?: NoticeAction
  /** Replaces a showing notice with the same key. */
  key?: string
  /** A success that stays until dismissed. A warning, a failure, and a notice with Undo always stay. */
  stays?: boolean
}

export interface ActionNotice extends NoticeOptions {
  id: number
  /** Whether the stack removes it by itself. */
  timed: boolean
}

/** How long a timed notice shows. */
export const noticeLifetimeMs = 5000
/** How long a timed notice that carries a link shows. */
export const linkNoticeLifetimeMs = 10000
/** The most timed notices that show at once. A notice that stays is never counted out. */
export const maxTimedNotices = 3

const undoLabel = 'Undo'

const list = ref<ActionNotice[]>([])
let lastId = 0

/**
 * The notices the shell's stack shows, oldest first. Module state, like the announcer's text, so
 * a notice raised before a redirect or a remount is still showing after it. Held in memory only.
 */
export const notices: DeepReadonly<Ref<ActionNotice[]>> = readonly(list)

/** Shows the notice and speaks it once; returns its id. */
export function notify(options: NoticeOptions): number {
  const { tone, text, action, key } = options
  const notice: ActionNotice = {
    ...options,
    id: ++lastId,
    timed: tone === 'success' && action?.kind !== 'undo' && options.stays !== true,
  }
  // A notice with the same key, or a keyless repeat of a showing message, replaces the one showing.
  const kept = list.value.filter((showing) =>
    key === undefined ? showing.tone !== tone || showing.text !== text : showing.key !== key,
  )
  kept.push(notice)
  // The cap counts timed notices only: one that stays leaves when dismissed, replaced, or withdrawn.
  let surplus = kept.filter((showing) => showing.timed).length - maxTimedNotices
  list.value = kept.filter((showing) => !showing.timed || surplus-- <= 0)

  const label = action === undefined ? null : action.kind === 'undo' ? undoLabel : action.label
  void announce(label === null ? text : `${text} ${label} is available in Notices.`)
  return notice.id
}

export function dismissNotice(id: number): void {
  list.value = list.value.filter((notice) => notice.id !== id)
}

/** Withdraws every notice whose key starts with `keyPrefix`. */
export function dismissNoticesWithPrefix(keyPrefix: string): void {
  list.value = list.value.filter((notice) => notice.key?.startsWith(keyPrefix) !== true)
}

/** Empties the list and speaks nothing: no notice outlives the user it was for. */
export function clearNotices(): void {
  list.value = []
}
