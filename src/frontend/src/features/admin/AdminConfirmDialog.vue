<script setup lang="ts">
import { ref, useTemplateRef } from 'vue'

import type { ConfirmRequest } from './outcomes'

const dialog = useTemplateRef<HTMLDialogElement>('dialog')
const title = useTemplateRef<HTMLElement>('title')
const request = ref<ConfirmRequest>({ heading: '', message: '', confirmLabel: '' })

let answer: ((confirmed: boolean) => void) | null = null
let opener: HTMLElement | null = null

/**
 * Asks before a retry or cancel, as the Phoenix console does, and resolves with the answer.
 * Nothing is sent until the administrator confirms. The dialog opens modally with focus on its
 * heading; Escape and Go Back decline. Focus returns to the control that asked.
 */
function ask(next: ConfirmRequest, from: HTMLElement | null): Promise<boolean> {
  finish(false)
  request.value = next
  opener = from
  const element = dialog.value
  if (element && !element.open) {
    if (typeof element.showModal === 'function') {
      element.showModal()
    } else {
      element.setAttribute('open', '')
    }
  }
  title.value?.focus()
  return new Promise((resolve) => {
    answer = resolve
  })
}

function close(): void {
  const element = dialog.value
  if (element?.open) {
    if (typeof element.close === 'function') {
      element.close()
    } else {
      element.removeAttribute('open')
    }
  }
}

function finish(confirmed: boolean): void {
  const resolve = answer
  answer = null
  if (resolve === null) {
    return
  }
  close()
  const target = opener
  opener = null
  if (target?.isConnected) {
    // After a pointer click the browser's own restore leaves the opener focused without
    // `:focus-visible`; refocusing shows the indicator.
    if (document.activeElement === target && !target.matches(':focus-visible')) {
      target.blur()
    }
    target.focus({ focusVisible: true })
  }
  resolve(confirmed)
}

defineExpose({ ask })
</script>

<template>
  <dialog
    ref="dialog"
    class="confirm-dialog"
    aria-labelledby="admin-confirm-title"
    aria-describedby="admin-confirm-message"
    @close="finish(false)"
  >
    <h2
      id="admin-confirm-title"
      ref="title"
      tabindex="-1"
    >
      {{ request.heading }}
    </h2>
    <p id="admin-confirm-message">
      {{ request.message }}
    </p>
    <div class="confirm-actions">
      <button
        type="button"
        class="button"
        @click="finish(true)"
      >
        {{ request.confirmLabel }}
      </button>
      <button
        type="button"
        class="button button-secondary"
        @click="finish(false)"
      >
        Go Back
      </button>
    </div>
  </dialog>
</template>

<style scoped>
.confirm-dialog {
  width: min(32rem, calc(100vw - 2rem));
  padding: clamp(1.25rem, 4vw, 2rem);
  border: 1px solid var(--border);
  border-radius: var(--radius);
  color: var(--text);
  background: var(--surface-raised);
  box-shadow: 0 1.25rem 3.5rem var(--shadow);
}

.confirm-dialog::backdrop {
  background: var(--backdrop);
}

.confirm-dialog p {
  color: var(--text-strong);
  line-height: 1.55;
  overflow-wrap: anywhere;
}

.confirm-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 0.75rem;
}
</style>
