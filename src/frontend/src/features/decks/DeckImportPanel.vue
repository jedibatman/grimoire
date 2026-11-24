<script setup lang="ts">
import { computed, nextTick, ref, shallowRef, useTemplateRef, watch } from 'vue'

import {
  applyDeckImport,
  previewDeckImport,
  previewDeckImportFile,
  type ApiProblem,
  type DeckImportIncompletePreview,
  type DeckImportMode,
} from '@/api'
import { announce } from '@/shared/announcer'
import { useUnsavedWork } from '@/shared/unsavedWork'

import DeckImportPreview from './DeckImportPreview.vue'
import {
  acceptedImportFiles,
  conflictMessage,
  importModes,
  modeChangedMessage,
  mutationSummaryText,
  payloadTooLargeMessage,
  staleImportMessage,
} from './presentation'
import { useDeckWorkspace } from './queries'

type Source = 'paste' | 'file'

const context = useDeckWorkspace()

const mode = ref<DeckImportMode>('merge_add')
const source = ref<Source>('paste')
const text = ref('')
const file = shallowRef<File | null>(null)

/**
 * The client-held preview and the text it was built from. Apply resends both fingerprints and
 * that text; the server rebuilds the preview and refuses a stale one.
 */
const held = shallowRef<{ preview: DeckImportIncompletePreview; text: string | null } | null>(null)
const previewing = ref(false)
const saving = ref(false)
const errors = shallowRef<Readonly<Record<string, readonly string[]>>>({})
/** A notice about what happened to the preview, such as a stale apply or a mode change. */
const notice = ref<{ text: string; tone: 'info' | 'error' } | null>(null)

useUnsavedWork(() => held.value !== null)

/** Drops the held preview; `reason` is shown and announced when the owner should act on it. */
function discard(reason: string | null): void {
  if (held.value === null) {
    return
  }
  held.value = null
  if (reason !== null) {
    notice.value = { text: reason, tone: 'info' }
    void announce(reason)
  }
}

// A preview describes one mode and one list. Changing either afterwards discards it.
watch(mode, () => discard(modeChangedMessage))
watch([text, file, source], () => discard(null))

function onFile(event: Event): void {
  const target = event.target
  file.value = target instanceof HTMLInputElement ? (target.files?.[0] ?? null) : null
  errors.value = {}
}

function fieldError(field: string): string | null {
  const messages = errors.value[field] ?? []
  return messages.length > 0 ? messages.join('; ') : null
}

/** The input a field error belongs to: the paste field or the file control. */
const inputField = computed(() => (source.value === 'paste' ? 'text' : 'file'))

const previewPanel = useTemplateRef<InstanceType<typeof DeckImportPreview>>('preview')

async function focusInput(): Promise<void> {
  await nextTick()
  document.getElementById(source.value === 'paste' ? 'deck-import-text' : 'deck-import-file')?.focus()
}

/** Shows a problem the panel answers in place; anything else replaces or reports on the workspace. */
async function showProblem(problem: ApiProblem, failure: string): Promise<void> {
  switch (problem.kind) {
    case 'payload-too-large':
      errors.value = { [inputField.value]: [payloadTooLargeMessage] }
      await focusInput()
      return
    case 'validation': {
      const keyed = { ...problem.errors }
      // The paste body's member is `text`; a file upload's is `file`.
      errors.value = Object.keys(keyed).length > 0 ? keyed : { [inputField.value]: [failure] }
      await focusInput()
      return
    }
    case 'not-found':
    case 'decks-unavailable':
      context.replace(problem)
      return
    default:
      notice.value = { text: failure, tone: 'error' }
      void announce(failure)
  }
}

async function preview(): Promise<void> {
  if (previewing.value || saving.value) {
    return
  }
  errors.value = {}
  notice.value = null
  if (source.value === 'paste' && text.value.trim() === '') {
    errors.value = { text: ['Paste a deck list to preview.'] }
    await focusInput()
    return
  }
  const chosen = file.value
  if (source.value === 'file' && chosen === null) {
    errors.value = { file: ['Choose a .txt, .dec, .deck, or .list deck-list file.'] }
    await focusInput()
    return
  }
  previewing.value = true
  const outcome =
    source.value === 'paste' || chosen === null
      ? await previewDeckImport(context.deckId.value, mode.value, text.value)
      : await previewDeckImportFile(context.deckId.value, mode.value, chosen, chosen.name)
  previewing.value = false

  if (!outcome.ok) {
    await showProblem(outcome.problem, 'The preview could not be built. Try again.')
    return
  }
  // A file preview applies the text the server decoded from it.
  held.value = { preview: outcome.data, text: source.value === 'paste' ? text.value : outcome.data.sourceText }
  void announce(
    outcome.data.complete
      ? `Preview ready: ${mutationSummaryText(outcome.data.mutationSummary)}. Nothing has been saved.`
      : 'The import needs attention. Nothing has been saved.',
  )
  // The preview mounts on the next render; its heading takes focus after that.
  await nextTick()
  await previewPanel.value?.focusHeading()
}

async function save(): Promise<void> {
  const current = held.value
  if (current === null || !current.preview.complete || current.text === null || saving.value) {
    return
  }
  saving.value = true
  notice.value = null
  const outcome = await applyDeckImport(context.deckId.value, {
    mode: current.preview.mode,
    text: current.text,
    deckFingerprint: current.preview.deckFingerprint,
    previewFingerprint: current.preview.previewFingerprint,
  })
  saving.value = false

  if (outcome.ok) {
    held.value = null
    text.value = ''
    file.value = null
    context.store(outcome.data.workspace)
    const message = `Import saved: ${mutationSummaryText(outcome.data.mutationSummary)}.`
    notice.value = { text: message, tone: 'info' }
    void announce(message)
    return
  }
  const problem = outcome.problem
  switch (problem.kind) {
    case 'deck-import-stale':
      // Keep the construction on screen, refreshed, and ask for the list again.
      held.value = null
      notice.value = { text: staleImportMessage, tone: 'error' }
      void announce(staleImportMessage)
      await context.refetch()
      return
    case 'deck-import-incomplete':
      held.value = { preview: problem.preview, text: current.text }
      void announce('The import needs attention. Nothing has been saved.')
      // The preview mounts on the next render; its heading takes focus after that.
      await nextTick()
      await previewPanel.value?.focusHeading()
      return
    case 'deck-conflict':
      notice.value = { text: conflictMessage, tone: 'error' }
      void announce(conflictMessage)
      await context.refetch()
      return
    default:
      await showProblem(problem, 'The import could not be saved. Try again.')
  }
}

function discardPreview(): void {
  held.value = null
  notice.value = null
  void announce('Preview discarded. Nothing was saved.')
  void focusInput()
}
</script>

<template>
  <section
    class="deck-import"
    aria-labelledby="deck-import-title"
  >
    <h2 id="deck-import-title">
      Import A Deck List
    </h2>
    <p class="field-hint">
      Paste a list or upload a .txt, .dec, .deck, or .list file, preview it, then save. Nothing
      changes until you select Save Changes.
    </p>

    <form
      class="deck-import-form"
      novalidate
      @submit.prevent="preview"
    >
      <fieldset class="import-modes">
        <legend>Save mode</legend>
        <label
          v-for="option in importModes"
          :key="option.value"
          class="import-mode"
        >
          <input
            v-model="mode"
            type="radio"
            name="deck-import-mode"
            :value="option.value"
            :aria-describedby="`deck-import-mode-${option.value}-hint`"
          >
          <span>
            <span class="import-mode-label">{{ option.label }}</span>
            <span
              :id="`deck-import-mode-${option.value}-hint`"
              class="field-hint"
            >{{ option.hint }}</span>
          </span>
        </label>
        <p
          v-if="fieldError('mode')"
          class="field-error"
        >
          {{ fieldError('mode') }}
        </p>
      </fieldset>

      <fieldset class="import-sources">
        <legend>Source</legend>
        <label>
          <input
            v-model="source"
            type="radio"
            name="deck-import-source"
            value="paste"
          >
          Paste text
        </label>
        <label>
          <input
            v-model="source"
            type="radio"
            name="deck-import-source"
            value="file"
          >
          Upload a file
        </label>
      </fieldset>

      <div
        v-if="source === 'paste'"
        class="field"
      >
        <label for="deck-import-text">Deck list</label>
        <textarea
          id="deck-import-text"
          v-model="text"
          rows="8"
          spellcheck="false"
          :aria-invalid="fieldError('text') ? 'true' : undefined"
          :aria-describedby="fieldError('text') ? 'deck-import-text-error' : undefined"
        />
        <p
          v-if="fieldError('text')"
          id="deck-import-text-error"
          class="field-error"
        >
          {{ fieldError('text') }}
        </p>
      </div>

      <div
        v-else
        class="field"
      >
        <label for="deck-import-file">Deck-list file</label>
        <input
          id="deck-import-file"
          type="file"
          :accept="acceptedImportFiles"
          :aria-invalid="fieldError('file') ? 'true' : undefined"
          :aria-describedby="fieldError('file') ? 'deck-import-file-error' : undefined"
          @change="onFile"
        >
        <p
          v-if="fieldError('file')"
          id="deck-import-file-error"
          class="field-error"
        >
          {{ fieldError('file') }}
        </p>
      </div>

      <div class="form-actions">
        <button
          type="submit"
          class="button button-secondary"
          :aria-disabled="previewing ? 'true' : undefined"
        >
          Preview Import
        </button>
      </div>
    </form>

    <p
      v-if="notice"
      class="notice"
      :class="{ 'notice-error': notice.tone === 'error' }"
      data-testid="import-notice"
    >
      {{ notice.text }}
    </p>

    <template v-if="held">
      <DeckImportPreview
        ref="preview"
        id-prefix="deck-import-preview"
        :preview="held.preview"
      />
      <div class="form-actions">
        <button
          v-if="held.preview.complete && held.text !== null"
          type="button"
          class="button"
          :aria-disabled="saving ? 'true' : undefined"
          @click="save"
        >
          Save Changes
        </button>
        <button
          type="button"
          class="button button-secondary"
          @click="discardPreview"
        >
          Discard Preview
        </button>
      </div>
    </template>
  </section>
</template>

<style scoped>
.deck-import {
  margin-top: 2rem;
}

.import-modes,
.import-sources {
  min-width: 0;
  margin: 1.25rem 0 0;
  padding: 0;
  border: 0;
}

.import-modes legend,
.import-sources legend {
  margin-bottom: 0.5rem;
  padding: 0;
  font-weight: 650;
}

.import-mode {
  display: flex;
  align-items: flex-start;
  gap: 0.5rem;
  margin-top: 0.4rem;
}

.import-mode input {
  margin-top: 0.3rem;
}

.import-mode-label {
  display: block;
  font-weight: 600;
}

.import-sources {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem 1.25rem;
}

.import-sources legend {
  width: 100%;
}

.import-sources label {
  display: inline-flex;
  min-height: 2.5rem;
  align-items: center;
  gap: 0.4rem;
}

.deck-import textarea {
  max-width: 100%;
  min-height: 2.75rem;
  padding: 0.6rem 0.8rem;
  border: 1px solid var(--control-border);
  border-radius: 0.45rem;
  color: var(--text-strong);
  background: var(--surface-sunken);
  font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
  resize: vertical;
}

.deck-import [aria-invalid="true"] {
  border-color: var(--danger);
}
</style>
