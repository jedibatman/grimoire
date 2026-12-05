<script setup lang="ts">
import { useTemplateRef } from 'vue'

defineProps<{
  faceName: string
  printLine: string | null
  imageUri: string | null
  faces: readonly { index: number; name: string }[]
  selectedFace: number
}>()

const emit = defineEmits<{ selectFace: [index: number] }>()

const dialog = useTemplateRef<HTMLDialogElement>('dialog')
const title = useTemplateRef<HTMLElement>('title')
let opener: HTMLElement | null = null

/**
 * Opens the dialog modally with focus on its heading. Starting on the heading, rather than on
 * the dialog's first control, means Tab still reaches Close Enlarged Image when it is the only
 * control, instead of leaving the page for the browser's own controls.
 */
function open(from: HTMLElement | null): void {
  opener = from
  const element = dialog.value
  if (!element || element.open) {
    return
  }
  if (typeof element.showModal === 'function') {
    element.showModal()
  } else {
    element.setAttribute('open', '')
  }
  title.value?.focus()
}

function close(): void {
  const element = dialog.value
  if (element?.open) {
    if (typeof element.close === 'function') {
      element.close()
    } else {
      element.removeAttribute('open')
    }
    // Settle focus now rather than on the queued close event; the event's call then does nothing.
    onClosed()
  }
}

/**
 * Escape or the close button: focus returns to the image button that opened the dialog.
 * The returned focus always shows its indicator, even after a pointer click on the close button:
 * the browser's own dialog focus restore runs first and, after a click, leaves the opener
 * focused without `:focus-visible`, where a second `focus()` would change nothing.
 */
function onClosed(): void {
  const target = opener
  opener = null
  if (target === null) {
    return
  }
  if (document.activeElement === target && !target.matches(':focus-visible')) {
    target.blur()
  }
  target.focus({ focusVisible: true })
}

defineExpose({ open, close })
</script>

<template>
  <dialog
    ref="dialog"
    class="image-dialog"
    aria-labelledby="catalog-image-title"
    @close="onClosed"
  >
    <div class="image-dialog-header">
      <div>
        <p class="eyebrow">
          Print
        </p>
        <h2
          id="catalog-image-title"
          ref="title"
          tabindex="-1"
        >
          {{ faceName }}
        </h2>
        <p
          v-if="printLine"
          class="image-dialog-print"
        >
          {{ printLine }}
        </p>
      </div>
      <button
        type="button"
        class="button button-secondary"
        @click="close"
      >
        Close Enlarged Image
      </button>
    </div>
    <div
      v-if="faces.length > 1"
      class="face-selector"
      role="group"
      aria-label="Card face"
    >
      <button
        v-for="face in faces"
        :key="face.index"
        type="button"
        class="face-button"
        :aria-pressed="face.index === selectedFace ? 'true' : 'false'"
        @click="emit('selectFace', face.index)"
      >
        {{ face.name }}
      </button>
    </div>
    <img
      v-if="imageUri"
      class="image-dialog-image"
      :src="imageUri"
      :alt="`${faceName} enlarged print image`"
      referrerpolicy="no-referrer"
    >
    <p v-else>
      No image available
    </p>
  </dialog>
</template>

<style scoped>
.image-dialog {
  width: min(100% - 2rem, 34rem);
  max-height: calc(100% - 2rem);
  padding: var(--pad-panel);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  color: var(--text);
  background: var(--surface);
  box-shadow: var(--elevation-overlay);
}

.image-dialog::backdrop {
  background: var(--backdrop);
}

.image-dialog-header {
  display: flex;
  flex-wrap: wrap;
  align-items: start;
  justify-content: space-between;
  gap: var(--space-md);
}

.image-dialog-header .eyebrow {
  margin-bottom: var(--space-xs);
}

.image-dialog-print {
  margin: var(--space-xs) 0 0;
  color: var(--muted);
  overflow-wrap: anywhere;
}

.image-dialog-image {
  display: block;
  width: 100%;
  height: auto;
  margin-top: var(--space-lg);
  border-radius: var(--radius-card);
}
</style>
