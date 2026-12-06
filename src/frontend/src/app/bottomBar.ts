import { readonly, ref, type Ref } from 'vue'

/**
 * The height of the phone navigation bar. On a phone the shell fixes the primary links to the
 * bottom of the viewport; the bar's height depends on the reader's font size, on a label breaking
 * onto a second line, and on the safe-area inset (zero unless the page opts into
 * `viewport-fit=cover`, which `index.html` does not), so the shell measures it. The styles read the
 * custom property for the page's bottom padding and scroll padding, and the notice stack reads
 * both to sit above the bar.
 */
const property = '--bottom-bar-block-size'
const blockSize = ref<number | null>(null)

/** The fixed bar's height in whole pixels, or `null` while no bar is fixed. Mirrored to `--bottom-bar-block-size`. */
export const bottomBarBlockSize: Readonly<Ref<number | null>> = readonly(blockSize)

export function setBottomBarBlockSize(pixels: number | null): void {
  blockSize.value = pixels
  if (pixels === null) {
    document.documentElement.style.removeProperty(property)
  } else {
    document.documentElement.style.setProperty(property, `${String(pixels)}px`)
  }
}
