import { nextTick, watch, type Ref, type WatchSource } from 'vue'

/**
 * Keeps keyboard focus inside a view when the control that had it is replaced by new content.
 *
 * Retry, Start Over, and Return To Catalog all swap out the panel that holds the activated
 * control. Without help, focus falls back to the document body and a keyboard or screen-reader
 * user loses their place. Whenever `source` changes, this records whether focus was inside
 * `container`; after the update renders, if that element is gone, focus moves to `target`.
 * `target` may be a getter for content that only exists after the update, such as a restored
 * view's heading.
 *
 * An element that is still there but was moved (a keyed list reordering after a refresh) loses
 * focus in the browser without leaving the page; it gets focus back, unless focus has already gone
 * somewhere else, and keeps its focus indicator as it was.
 */
export function useFocusRecovery(
  source: WatchSource<unknown>,
  container: Readonly<Ref<HTMLElement | null>>,
  target: Readonly<Ref<HTMLElement | null>> | (() => HTMLElement | null),
): void {
  watch(
    source,
    async () => {
      const active = document.activeElement
      if (!(active instanceof HTMLElement) || !container.value?.contains(active)) {
        return
      }
      const visible = active.matches(':focus-visible')
      await nextTick()
      if (!active.isConnected) {
        ;(typeof target === 'function' ? target() : target.value)?.focus()
      } else if (document.activeElement === null || document.activeElement === document.body) {
        active.focus({ preventScroll: true, focusVisible: visible })
      }
    },
    { flush: 'pre' },
  )
}
