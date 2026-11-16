import { onBeforeUnmount } from 'vue'

const checks = new Set<() => boolean>()

/**
 * Registers a view's unsaved-work check for as long as the view is mounted. Session handling
 * reads it before it redirects or remounts the view for a session or user change, so the user is
 * told that nothing was saved when edits are about to be dropped.
 */
export function useUnsavedWork(isDirty: () => boolean): void {
  checks.add(isDirty)
  onBeforeUnmount(() => {
    checks.delete(isDirty)
  })
}

/** True when a mounted view holds edits that were not saved. */
export function hasUnsavedWork(): boolean {
  return [...checks].some((isDirty) => isDirty())
}
