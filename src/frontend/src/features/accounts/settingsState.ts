import { onUserStateDropped } from '@/shared/session'

/** The one query key for the settings read; cleared with every other query on a user change. */
export const settingsQueryKey = ['account', 'settings'] as const

let notice: string | null = null

// A waiting message belongs to the user it was left for; a user change, sign-in, or sign-out
// drops it with the rest of that user's state.
onUserStateDropped(() => {
  notice = null
})

/**
 * Leaves a message for the settings page to show when it next opens, such as a confirmed email
 * change. It lives only in memory, never in the URL or router state, is shown once, and never
 * reaches another user.
 */
export function leaveSettingsNotice(text: string): void {
  notice = text
}

/** Takes the waiting settings message, if any, and clears it. */
export function takeSettingsNotice(): string | null {
  const current = notice
  notice = null
  return current
}
