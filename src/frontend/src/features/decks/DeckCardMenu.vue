<script setup lang="ts">
import { nextTick, onBeforeUnmount, ref, useTemplateRef } from 'vue'

export interface CardMenuItem {
  key: string
  label: string
  /** Shown but not selectable, with the reason read out. */
  disabledReason?: string | null
}

const props = defineProps<{
  /** Unique on the page; the button's id is `${id}-button`. */
  id: string
  /** The card the menu acts on, for its accessible name: "Actions for Sol Ring". */
  cardName: string
  items: readonly CardMenuItem[]
}>()

const emit = defineEmits<{ select: [key: string, opener: HTMLElement | null] }>()

const open = ref(false)
const button = useTemplateRef<HTMLButtonElement>('button')
const menu = useTemplateRef<HTMLElement>('menu')

function menuItems(): HTMLElement[] {
  return [...(menu.value?.querySelectorAll<HTMLElement>('[role="menuitem"]') ?? [])]
}

async function show(focus: 'first' | 'last'): Promise<void> {
  open.value = true
  document.addEventListener('pointerdown', onOutside, true)
  await nextTick()
  const items = menuItems()
  ;(focus === 'first' ? items[0] : items[items.length - 1])?.focus()
}

function hide(returnFocus: boolean): void {
  if (!open.value) {
    return
  }
  open.value = false
  document.removeEventListener('pointerdown', onOutside, true)
  if (returnFocus) {
    button.value?.focus({ focusVisible: true })
  }
}

function onOutside(event: PointerEvent): void {
  const target = event.target
  if (target instanceof Node && (menu.value?.contains(target) || button.value?.contains(target))) {
    return
  }
  hide(false)
}

onBeforeUnmount(() => document.removeEventListener('pointerdown', onOutside, true))

function toggle(): void {
  if (open.value) {
    hide(true)
  } else {
    void show('first')
  }
}

function onButtonKeydown(event: KeyboardEvent): void {
  if (event.key === 'ArrowDown') {
    event.preventDefault()
    void show('first')
  } else if (event.key === 'ArrowUp') {
    event.preventDefault()
    void show('last')
  }
}

function onMenuKeydown(event: KeyboardEvent): void {
  const items = menuItems()
  const index = items.findIndex((item) => item === document.activeElement)
  switch (event.key) {
    case 'ArrowDown':
      event.preventDefault()
      items[(index + 1) % items.length]?.focus()
      break
    case 'ArrowUp':
      event.preventDefault()
      items[(index - 1 + items.length) % items.length]?.focus()
      break
    case 'Home':
      event.preventDefault()
      items[0]?.focus()
      break
    case 'End':
      event.preventDefault()
      items[items.length - 1]?.focus()
      break
    case 'Escape':
      event.preventDefault()
      event.stopPropagation()
      hide(true)
      break
    case 'Tab':
      // Focus moves on with the Tab; the menu closes behind it.
      hide(false)
      break
  }
}

function choose(item: CardMenuItem): void {
  if (item.disabledReason) {
    return
  }
  hide(true)
  emit('select', item.key, button.value)
}

defineExpose({ focusButton: () => button.value?.focus({ focusVisible: true }) })
</script>

<template>
  <div class="card-menu">
    <button
      :id="`${props.id}-button`"
      ref="button"
      type="button"
      class="card-menu-button"
      aria-haspopup="menu"
      :aria-expanded="open ? 'true' : 'false'"
      :aria-controls="open ? `${props.id}-menu` : undefined"
      :aria-label="`Actions for ${cardName}`"
      @click="toggle"
      @keydown="onButtonKeydown"
    >
      <span aria-hidden="true">⋯</span>
    </button>
    <ul
      v-if="open"
      :id="`${props.id}-menu`"
      ref="menu"
      class="card-menu-list"
      role="menu"
      :aria-label="`Actions for ${cardName}`"
      @keydown="onMenuKeydown"
    >
      <li
        v-for="item in items"
        :key="item.key"
        role="none"
      >
        <button
          type="button"
          role="menuitem"
          tabindex="-1"
          :aria-disabled="item.disabledReason ? 'true' : undefined"
          :aria-describedby="item.disabledReason ? `${props.id}-${item.key}-reason` : undefined"
          @click="choose(item)"
        >
          {{ item.label }}
        </button>
        <span
          v-if="item.disabledReason"
          :id="`${props.id}-${item.key}-reason`"
          class="visually-hidden"
        >{{ item.disabledReason }}</span>
      </li>
    </ul>
  </div>
</template>

<style scoped>
.card-menu {
  position: relative;
  flex: none;
}

.card-menu-button {
  display: inline-flex;
  min-width: 2.75rem;
  min-height: var(--control-height);
  align-items: center;
  justify-content: center;
  border: 1px solid var(--control-border);
  border-radius: var(--radius-sm);
  color: var(--text-strong);
  background: var(--surface-raised);
  font: inherit;
  font-size: var(--type-lg);
  cursor: pointer;
}

.card-menu-button[aria-expanded="true"] {
  border-color: var(--accent);
}

.card-menu-list {
  position: absolute;
  z-index: var(--layer-popover);
  inset-inline-end: 0;
  top: calc(100% + 0.25rem);
  display: grid;
  min-width: 14rem;
  margin: 0;
  padding: var(--space-xs);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--surface-raised);
  box-shadow: var(--elevation-popover);
  list-style: none;
}

.card-menu-list button {
  width: 100%;
  min-height: 2.5rem;
  padding: var(--space-xs) var(--space-md);
  border: 0;
  border-radius: var(--radius-xs);
  color: var(--text-strong);
  background: transparent;
  font: inherit;
  text-align: start;
  cursor: pointer;
}

.card-menu-list button:hover,
.card-menu-list button:focus-visible {
  background: var(--surface);
}

.card-menu-list button[aria-disabled="true"] {
  color: var(--muted);
  cursor: not-allowed;
}
</style>
