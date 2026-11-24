import { cleanup, render } from '@testing-library/vue'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { defineComponent, h, nextTick, onUpdated, ref, useTemplateRef } from 'vue'

import { useFocusRecovery } from './focusRecovery'

/**
 * A keyed list inside a container with a fallback heading. Like a browser, jsdom drops focus from
 * a node a keyed patch moves. `duringPatch` runs in the update, after the DOM changed.
 */
function harness(duringPatch?: () => void) {
  const items = ref(['a', 'b', 'c'])
  const component = defineComponent({
    setup() {
      const container = useTemplateRef<HTMLElement>('container')
      const heading = useTemplateRef<HTMLElement>('heading')
      useFocusRecovery(items, container, heading)
      onUpdated(() => duringPatch?.())
      return () =>
        h('div', { ref: 'container' }, [
          h('h2', { ref: 'heading', tabindex: -1 }, 'Items'),
          ...items.value.map((item) => h('button', { key: item, id: `item-${item}` }, item)),
        ])
    },
  })
  render(component)
  return { items }
}

async function settle(): Promise<void> {
  await nextTick()
  await nextTick()
}

describe('useFocusRecovery', () => {
  afterEach(() => {
    vi.restoreAllMocks()
    cleanup()
    document.body.innerHTML = ''
  })

  it('moves focus to the fallback when the focused element leaves', async () => {
    const { items } = harness()
    document.getElementById('item-b')?.focus()
    items.value = ['a', 'c']
    await settle()
    expect(document.activeElement?.tagName).toBe('H2')
  })

  // For [a, b, c] to [c, b, a] the keyed patch keeps one row in place and moves b, which loses focus.
  it('returns focus to an element a reorder moved without removing it', async () => {
    const { items } = harness()
    const b = document.getElementById('item-b')
    b?.focus()
    items.value = ['c', 'b', 'a']
    await settle()
    expect(document.activeElement).toBe(b)
  })

  it.each([true, false])('keeps the focus indicator as it was before the move (%s)', async (visible) => {
    const { items } = harness()
    const b = document.getElementById('item-b') as HTMLElement
    b.focus()
    vi.spyOn(b, 'matches').mockImplementation((selector) => visible && selector === ':focus-visible')
    const focus = vi.spyOn(b, 'focus')
    items.value = ['c', 'b', 'a']
    await settle()
    expect(focus).toHaveBeenCalledWith({ preventScroll: true, focusVisible: visible })
  })

  it('leaves focus alone when the update moved it somewhere else', async () => {
    const outside = document.createElement('button')
    document.body.append(outside)
    const { items } = harness(() => outside.focus())
    document.getElementById('item-b')?.focus()
    items.value = ['c', 'b', 'a']
    await settle()
    expect(document.activeElement).toBe(outside)
  })
})
