<script setup lang="ts">
import { useTemplateRef } from 'vue'

/**
 * The backup import's confirmation before a save: the replace dialog, which names the copies a
 * replace deletes, and the another-account dialog, which names the copies a backup from another
 * account adds as new. The caller passes the one it needs.
 */
const props = defineProps<{
  title: string
  text: string
  confirmLabel: string
  busy: boolean
}>()

const emit = defineEmits<{ confirm: [] }>()

const dialog = useTemplateRef<HTMLDialogElement>('dialog')
const heading = useTemplateRef<HTMLElement>('heading')
let opener: HTMLElement | null = null
/** Set by `close()`, so the close it causes is not taken for the browser's own. */
let closingOnPurpose = false

function show(element: HTMLDialogElement): void {
  if (typeof element.showModal === 'function') {
    element.showModal()
  } else {
    element.setAttribute('open', '')
  }
  heading.value?.focus()
}

/** Opens modally with focus on the title; Cancel and Escape return focus to `from`. */
function open(from: HTMLElement | null): void {
  opener = from
  closingOnPurpose = false
  const element = dialog.value
  if (!element || element.open) {
    return
  }
  show(element)
}

function close(): void {
  const element = dialog.value
  if (element?.open) {
    closingOnPurpose = true
    if (typeof element.close === 'function') {
      element.close()
    } else {
      element.removeAttribute('open')
    }
  }
  restoreFocus()
}

/**
 * A close the page did not ask for. Chromium closes a modal dialog on a second Escape without a
 * cancel event, so while the confirmed save runs the dialog opens again and keeps focus.
 */
function onClose(): void {
  const element = dialog.value
  if (props.busy && !closingOnPurpose && element && !element.open) {
    show(element)
    return
  }
  closingOnPurpose = false
  restoreFocus()
}

/** Cancel and Escape: close, unless the confirmed save is still running. */
function dismiss(): void {
  if (!props.busy) {
    close()
  }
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

defineExpose({ open, close })
</script>

<template>
  <dialog
    ref="dialog"
    class="backup-dialog"
    aria-labelledby="backup-dialog-title"
    aria-describedby="backup-dialog-text"
    @cancel.prevent="dismiss"
    @close="onClose"
  >
    <h2
      id="backup-dialog-title"
      ref="heading"
      tabindex="-1"
    >
      {{ title }}
    </h2>
    <p id="backup-dialog-text">
      {{ text }}
    </p>
    <div class="form-actions">
      <button
        type="button"
        class="button"
        :aria-disabled="busy ? 'true' : undefined"
        @click="busy ? undefined : emit('confirm')"
      >
        {{ confirmLabel }}
      </button>
      <button
        type="button"
        class="button button-secondary"
        :aria-disabled="busy ? 'true' : undefined"
        @click="dismiss"
      >
        Cancel
      </button>
    </div>
  </dialog>
</template>

<style scoped>
.backup-dialog {
  width: min(32rem, calc(100vw - 2rem));
  padding: var(--pad-overlay);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  color: var(--text);
  background: var(--surface-raised);
  box-shadow: var(--elevation-overlay);
}

.backup-dialog::backdrop {
  background: var(--backdrop);
}

.backup-dialog h2 {
  overflow-wrap: anywhere;
}
</style>
