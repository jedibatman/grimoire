import { nextTick, readonly, ref } from 'vue'

const message = ref('')

/**
 * The text of the app-wide polite live region in the shell. Views that stay mounted announce in
 * their own `role="status"` region; this one carries announcements that must outlive the view,
 * such as a principal switch that remounts or leaves the current account view.
 */
export const announcement = readonly(message)

/** Announces `text`, re-announcing it when it repeats. */
export async function announce(text: string): Promise<void> {
  message.value = ''
  await nextTick()
  message.value = text
}
