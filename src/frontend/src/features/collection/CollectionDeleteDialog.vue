<script setup lang="ts">
import { useTemplateRef } from 'vue'

defineProps<{
  /** "Delete all 3 copies of Wastes?" */
  question: string
  /** A retry or failure message; the dialog stays open while it shows. */
  message: string | null
  busy: boolean
}>()

const emit = defineEmits<{ confirm: [] }>()

const dialog = useTemplateRef<HTMLDialogElement>('dialog')
const title = useTemplateRef<HTMLElement>('title')
const confirmButton = useTemplateRef<HTMLButtonElement>('confirm')
let opener: HTMLElement | null = null

/** Opens modally with focus on the question; Cancel and Escape return focus to `from`. */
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

/**
 * Closes and returns focus to the Delete control that opened the dialog. After a confirmed delete
 * that control is still in the list until the list refetches, so the list's focus recovery then
 * moves focus on to the fallback it recorded.
 */
function close(): void {
  const element = dialog.value
  if (element?.open) {
    if (typeof element.close === 'function') {
      element.close()
    } else {
      element.removeAttribute('open')
    }
  }
  restoreFocus()
}

function restoreFocus(): void {
  const target = opener
  opener = null
  if (target === null || !target.isConnected) {
    return
  }
  // After a pointer click the browser's own restore leaves the opener focused without
  // `:focus-visible`; refocusing shows the indicator.
  if (document.activeElement === target && !target.matches(':focus-visible')) {
    target.blur()
  }
  target.focus({ focusVisible: true })
}

/** Keeps focus on Confirm after a conflict or failure, so a retry is one key away. */
function focusConfirm(): void {
  confirmButton.value?.focus({ focusVisible: true })
}

defineExpose({ open, close, focusConfirm })
</script>

<template>
  <dialog
    ref="dialog"
    class="collection-dialog"
    aria-labelledby="collection-delete-title"
    :aria-describedby="message ? 'collection-delete-message' : undefined"
    @close="restoreFocus"
  >
    <h2
      id="collection-delete-title"
      ref="title"
      tabindex="-1"
    >
      {{ question }}
    </h2>
    <p class="field-hint">
      Every copy in this group is removed. This cannot be undone.
    </p>
    <p
      v-if="message"
      id="collection-delete-message"
      class="notice notice-error"
      role="alert"
    >
      {{ message }}
    </p>
    <div class="form-actions">
      <button
        ref="confirm"
        type="button"
        class="button"
        :aria-disabled="busy ? 'true' : undefined"
        @click="busy ? undefined : emit('confirm')"
      >
        Confirm Delete
      </button>
      <button
        type="button"
        class="button button-secondary"
        @click="close"
      >
        Cancel
      </button>
    </div>
  </dialog>
</template>

<style scoped>
.collection-dialog {
  width: min(32rem, calc(100vw - 2rem));
  padding: clamp(1.25rem, 4vw, 2rem);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  color: var(--text);
  background: var(--surface-raised);
  box-shadow: 0 1.25rem 3.5rem var(--shadow);
}

.collection-dialog::backdrop {
  background: var(--backdrop);
}

.collection-dialog h2 {
  overflow-wrap: anywhere;
}
</style>
