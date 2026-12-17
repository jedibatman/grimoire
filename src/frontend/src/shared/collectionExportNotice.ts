import { onCollectionExportRunning } from '@/api'

import { notify } from './notices'

/** The key of the export-in-progress notice, so a later change replaces it instead of stacking. */
export const collectionExportRunningKey = 'collection-export-running'

export const collectionExportRunningText =
  "This change was saved, but it won't be in the export of your collection that is running now. Export again after that export finishes to include it."

/**
 * Shows the export-in-progress warning for each collection change saved while an export of the
 * owner's collection runs. The warning waits for the next animation frame and then for the end of
 * that frame's task, so a notice the change raises in the same task as its answer is rendered and
 * spoken first; signals while a raise is pending raise once. Returns the function that unsubscribes
 * and cancels a pending raise.
 */
export function watchCollectionExportRunning(): () => void {
  let frame: number | null = null
  let timer: ReturnType<typeof setTimeout> | null = null

  const raise = (): void => {
    frame = null
    timer = setTimeout(() => {
      timer = null
      notify({ tone: 'warning', key: collectionExportRunningKey, text: collectionExportRunningText })
    }, 0)
  }

  const unsubscribe = onCollectionExportRunning(() => {
    if (frame === null && timer === null) {
      frame = requestAnimationFrame(raise)
    }
  })

  return () => {
    unsubscribe()
    if (frame !== null) {
      cancelAnimationFrame(frame)
      frame = null
    }
    if (timer !== null) {
      clearTimeout(timer)
      timer = null
    }
  }
}
