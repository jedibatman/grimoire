<script setup lang="ts">
import { useTemplateRef } from 'vue'

const props = defineProps<{
  /** Keeps ids unique when several dialogs share a page. */
  idPrefix: string
  /** "Delete Atraxa?" */
  question: string
  detail: string
  confirmLabel: string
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
 * Closes and returns focus to the control that opened the dialog. After a confirmed removal that
 * control is still on screen until the deck refreshes, so the owner's focus recovery then moves
 * focus on to the fallback it recorded.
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

/** Keeps focus on Confirm after a failure, so a retry is one key away. */
function focusConfirm(): void {
  confirmButton.value?.focus({ focusVisible: true })
}

function onKeydown(event: KeyboardEvent): void {
  // A dialog without native modal support does not close on Escape by itself.
  if (event.key === 'Escape' && typeof dialog.value?.showModal !== 'function') {
    event.preventDefault()
    close()
  }
}

/** False once Cancel or Escape closed the dialog, so a late failure must be announced instead. */
function isOpen(): boolean {
  return dialog.value?.open ?? false
}

defineExpose({ open, close, focusConfirm, isOpen })

const ids = {
  title: `${props.idPrefix}-title`,
  detail: `${props.idPrefix}-detail`,
  message: `${props.idPrefix}-message`,
}
</script>

<template>
  <dialog
    ref="dialog"
    class="deck-dialog"
    :aria-labelledby="ids.title"
    :aria-describedby="message ? `${ids.detail} ${ids.message}` : ids.detail"
    @close="restoreFocus"
    @keydown="onKeydown"
  >
    <h2
      :id="ids.title"
      ref="title"
      tabindex="-1"
    >
      {{ question }}
    </h2>
    <p
      :id="ids.detail"
      class="field-hint"
    >
      {{ detail }}
    </p>
    <p
      v-if="message"
      :id="ids.message"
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
        {{ confirmLabel }}
        <span
          v-if="busy"
          class="visually-hidden"
        >(working)</span>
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
.deck-dialog {
  width: min(32rem, calc(100vw - 2rem));
  padding: clamp(1.25rem, 4vw, 2rem);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  color: var(--text);
  background: var(--surface-raised);
  box-shadow: 0 1.25rem 3.5rem var(--shadow);
}

.deck-dialog::backdrop {
  background: var(--backdrop);
}

.deck-dialog h2 {
  overflow-wrap: anywhere;
}
</style>
