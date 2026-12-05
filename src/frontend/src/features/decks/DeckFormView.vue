<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, nextTick, ref, shallowRef, useTemplateRef, watch } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'

import { createDeck, updateDeck, type ApiProblem, type DeckImportIncompletePreview } from '@/api'
import { announce } from '@/shared/announcer'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { useUnsavedWork } from '@/shared/unsavedWork'

import DeckImportPreview from './DeckImportPreview.vue'
import DeckProblem from './DeckProblem.vue'
import {
  conflictMessage,
  deckFormats,
  defaultDeckFormat,
  formatLabel,
  normalizeDeckId,
  payloadTooLargeMessage,
  staleImportMessage,
} from './presentation'
import { deckWorkspaceQuery, useOwner, useStoreWorkspace } from './queries'

interface FormValues {
  name: string
  format: string
  notes: string
  importText: string
}

const route = useRoute()
const router = useRouter()
const owner = useOwner()
const cache = useStoreWorkspace()

const editing = computed(() => route.name === 'deck-edit')
const id = computed(() => (editing.value ? normalizeDeckId(route.params['id']) : null))

const workspace = useQuery(() => ({
  ...deckWorkspaceQuery(owner.value, id.value ?? ''),
  enabled: editing.value && owner.value !== '' && id.value !== null,
}))
const deck = computed(() => (workspace.data.value?.ok ? workspace.data.value.data.deck : null))

const notFound: ApiProblem = { kind: 'not-found', status: 404, title: null, traceId: null }
/** A save that answered not found or unavailable replaces the form. */
const saveProblem = shallowRef<ApiProblem | null>(null)

const problem = computed<{ problem: ApiProblem | null } | null>(() => {
  if (saveProblem.value) {
    return { problem: saveProblem.value }
  }
  if (!editing.value) {
    return null
  }
  if (id.value === null) {
    return { problem: notFound }
  }
  if (workspace.isError.value) {
    return { problem: null }
  }
  const outcome = workspace.data.value
  return outcome && !outcome.ok ? { problem: outcome.problem } : null
})

const ready = computed(() => problem.value === null && (!editing.value || deck.value !== null))

const empty: FormValues = { name: '', format: defaultDeckFormat, notes: '', importText: '' }
const values = ref<FormValues>({ ...empty })
const initial = shallowRef<FormValues>({ ...empty })
/** The form starts once per deck; a refetch on focus never overwrites edits. */
let startedFor: string | null = null

watch(
  [ready, deck],
  () => {
    if (!ready.value) {
      return
    }
    const key = editing.value ? (deck.value?.id ?? '') : 'new'
    if (key === startedFor) {
      return
    }
    startedFor = key
    const start: FormValues =
      editing.value && deck.value
        ? { name: deck.value.name, format: deck.value.format, notes: deck.value.notes ?? '', importText: '' }
        : { ...empty }
    values.value = { ...start }
    initial.value = start
  },
  { immediate: true },
)

const saved = ref(false)
const dirty = () =>
  ready.value &&
  !saved.value &&
  (Object.keys(values.value) as (keyof FormValues)[]).some((key) => values.value[key] !== initial.value[key])
useUnsavedWork(dirty)

const errors = shallowRef<Readonly<Record<string, readonly string[]>>>({})
const summaryMessage = ref<string | null>(null)
const saving = ref(false)
/** The incomplete create-time preview; the deck was not created. */
const incompletePreview = shallowRef<DeckImportIncompletePreview | null>(null)

const fieldLabels: Readonly<Record<string, string>> = {
  name: 'Name',
  format: 'Format',
  notes: 'Notes',
  importText: 'Deck list',
}
const visibleFields = computed(() => (editing.value ? ['name', 'format', 'notes'] : ['name', 'format', 'notes', 'importText']))

const errorList = computed(() =>
  Object.entries(errors.value).flatMap(([field, messages]) =>
    messages.map((message) => ({ field, label: fieldLabels[field] ?? field, message })),
  ),
)
const showSummary = computed(() => errorList.value.length > 0 || summaryMessage.value !== null)

function fieldError(field: string): string | null {
  const messages = errors.value[field] ?? []
  return messages.length > 0 ? messages.join('; ') : null
}

function describedBy(field: string, hint?: string): string | undefined {
  const ids = [hint, fieldError(field) ? `deck-${field}-error` : undefined].filter((part): part is string => part !== undefined)
  return ids.length > 0 ? ids.join(' ') : undefined
}

function set(key: keyof FormValues, event: Event): void {
  const target = event.target
  if (target instanceof HTMLInputElement || target instanceof HTMLSelectElement || target instanceof HTMLTextAreaElement) {
    values.value = { ...values.value, [key]: target.value }
  }
  if (key === 'importText' && incompletePreview.value !== null) {
    // The preview described the text as it was; it no longer does.
    incompletePreview.value = null
  }
}

const summary = useTemplateRef<HTMLElement>('summary')
const previewPanel = useTemplateRef<InstanceType<typeof DeckImportPreview>>('preview')

function focusField(field: string): void {
  document.getElementById(`deck-${field}`)?.focus({ focusVisible: true })
}

async function save(): Promise<void> {
  if (saving.value) {
    return
  }
  saving.value = true
  errors.value = {}
  summaryMessage.value = null
  incompletePreview.value = null
  const blankNotes = values.value.notes.trim() === ''
  const body = { name: values.value.name, format: values.value.format }
  // An edit's null notes mean "unchanged", so blank notes go as '' and the server clears them.
  const outcome =
    editing.value && id.value
      ? await updateDeck(id.value, { ...body, notes: blankNotes ? '' : values.value.notes })
      : await createDeck({
          ...body,
          notes: blankNotes ? null : values.value.notes,
          importText: values.value.importText.trim() === '' ? null : values.value.importText,
        })
  saving.value = false

  if (outcome.ok) {
    saved.value = true
    cache.store(outcome.data)
    await cache.invalidateList()
    void announce(editing.value ? 'Deck updated.' : 'Deck created.')
    await router.push({ name: 'deck', params: { id: outcome.data.deck.id } })
    return
  }
  const failure = outcome.problem
  switch (failure.kind) {
    case 'validation':
      errors.value = failure.errors
      if (Object.keys(failure.errors).length === 0) {
        summaryMessage.value = 'The deck could not be saved. Check the form and try again.'
      }
      break
    case 'deck-import-incomplete':
      // Rendered in place: the values stay, and no deck was created.
      incompletePreview.value = failure.preview
      void announce('The deck was not created. The deck list needs attention.')
      // The preview mounts on the next render; its heading takes focus after that.
      await nextTick()
      await previewPanel.value?.focusHeading()
      return
    case 'deck-import-stale':
      summaryMessage.value = staleImportMessage
      break
    case 'deck-conflict':
      summaryMessage.value = conflictMessage
      break
    case 'payload-too-large':
      errors.value = editing.value ? { notes: [payloadTooLargeMessage] } : { importText: [payloadTooLargeMessage] }
      break
    case 'not-found':
    case 'decks-unavailable':
      saveProblem.value = failure
      return
    default:
      summaryMessage.value = 'The deck could not be saved. Check your connection, then try again.'
  }
  await nextTick()
  summary.value?.focus({ focusVisible: true })
}

const title = computed(() => {
  if (problem.value?.problem?.kind === 'not-found') {
    return 'Deck Not Found'
  }
  return editing.value ? 'Edit Deck' : 'New Deck'
})
const statusText = computed(() => {
  if (problem.value) {
    return 'The deck could not be shown.'
  }
  return ready.value ? '' : 'Loading deck…'
})
const cancelTo = computed(() =>
  editing.value && id.value ? { name: 'deck', params: { id: id.value } } : { name: 'decks' },
)

function retry(): void {
  saveProblem.value = null
  void workspace.refetch()
}

const pageRoot = useTemplateRef<HTMLElement>('page-root')
const heading = useTemplateRef<HTMLElement>('heading')
useFocusRecovery(() => [problem.value, ready.value], pageRoot, heading)
</script>

<template>
  <section
    ref="page-root"
    class="deck-form-page"
    aria-labelledby="deck-form-title"
  >
    <header>
      <h1
        id="deck-form-title"
        ref="heading"
        tabindex="-1"
      >
        {{ title }}
      </h1>
      <p
        v-if="!problem"
        class="lede"
      >
        {{ editing ? 'Change the deck’s name, format, or notes.' : 'Name the deck, choose a format, and optionally paste a deck list.' }}
      </p>
    </header>

    <p
      class="deck-status"
      role="status"
      aria-live="polite"
    >
      {{ statusText }}
    </p>

    <DeckProblem
      v-if="problem"
      :problem="problem.problem"
      :retrying="workspace.isFetching.value"
      @retry="retry"
    />

    <form
      v-else-if="ready"
      class="deck-form"
      novalidate
      @submit.prevent="save"
    >
      <div
        v-if="showSummary"
        id="deck-form-summary"
        ref="summary"
        class="error-summary"
        role="group"
        tabindex="-1"
        aria-labelledby="deck-form-summary-title"
      >
        <h2 id="deck-form-summary-title">
          Deck Not Saved
        </h2>
        <p v-if="summaryMessage">
          {{ summaryMessage }}
        </p>
        <ul v-if="errorList.length > 0">
          <li
            v-for="error in errorList"
            :key="`${error.field}:${error.message}`"
          >
            <a
              v-if="visibleFields.includes(error.field)"
              :href="`#deck-${error.field}`"
              @click.prevent="focusField(error.field)"
            >{{ error.label }}: {{ error.message }}</a>
            <span v-else>{{ error.label }}: {{ error.message }}</span>
          </li>
        </ul>
      </div>

      <div class="field">
        <label for="deck-name">Name</label>
        <input
          id="deck-name"
          name="name"
          type="text"
          autocomplete="off"
          :value="values.name"
          :aria-invalid="fieldError('name') ? 'true' : undefined"
          :aria-describedby="describedBy('name')"
          @input="set('name', $event)"
        >
        <p
          v-if="fieldError('name')"
          id="deck-name-error"
          class="field-error"
        >
          {{ fieldError('name') }}
        </p>
      </div>

      <div class="field">
        <label for="deck-format">Format</label>
        <select
          id="deck-format"
          name="format"
          :value="values.format"
          :aria-invalid="fieldError('format') ? 'true' : undefined"
          :aria-describedby="describedBy('format')"
          @change="set('format', $event)"
        >
          <option
            v-for="format in deckFormats"
            :key="format"
            :value="format"
          >
            {{ formatLabel(format) }}
          </option>
        </select>
        <p
          v-if="fieldError('format')"
          id="deck-format-error"
          class="field-error"
        >
          {{ fieldError('format') }}
        </p>
      </div>

      <div class="field">
        <label for="deck-notes">Notes</label>
        <textarea
          id="deck-notes"
          name="notes"
          rows="3"
          :value="values.notes"
          :aria-invalid="fieldError('notes') ? 'true' : undefined"
          :aria-describedby="describedBy('notes', 'deck-notes-hint')"
          @input="set('notes', $event)"
        />
        <p
          id="deck-notes-hint"
          class="field-hint"
        >
          Optional, up to 1,000 characters.
        </p>
        <p
          v-if="fieldError('notes')"
          id="deck-notes-error"
          class="field-error"
        >
          {{ fieldError('notes') }}
        </p>
      </div>

      <div
        v-if="!editing"
        class="field"
      >
        <label for="deck-importText">Deck list (optional)</label>
        <textarea
          id="deck-importText"
          name="importText"
          rows="8"
          spellcheck="false"
          :value="values.importText"
          :aria-invalid="fieldError('importText') || incompletePreview ? 'true' : undefined"
          :aria-describedby="describedBy('importText', 'deck-importText-hint')"
          @input="set('importText', $event)"
        />
        <p
          id="deck-importText-hint"
          class="field-hint"
        >
          One card per line, such as “1 Sol Ring”. The list replaces the new deck’s contents; the
          deck is created only when every line matches the catalog.
        </p>
        <p
          v-if="fieldError('importText')"
          id="deck-importText-error"
          class="field-error"
        >
          {{ fieldError('importText') }}
        </p>
      </div>

      <DeckImportPreview
        v-if="incompletePreview"
        ref="preview"
        id-prefix="deck-create-preview"
        :heading-level="2"
        :preview="incompletePreview"
      />

      <div class="form-actions">
        <button
          type="submit"
          class="button"
          :aria-disabled="saving ? 'true' : undefined"
        >
          {{ editing ? 'Save Deck' : 'Create Deck' }}
        </button>
        <RouterLink
          class="button button-secondary"
          :to="cancelTo"
        >
          Cancel
        </RouterLink>
      </div>
    </form>
  </section>
</template>

<style scoped>
/* A grid item of the main landmark: without this, a wide table's minimum width widens the page. */
.deck-form-page {
  width: 100%;
  min-width: 0;
}

.deck-status {
  margin: 1rem 0 0;
  color: var(--muted);
}

.deck-status:empty {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip-path: inset(50%);
}

.deck-form {
  max-width: 46rem;
}

.deck-form input[type="text"],
.deck-form textarea {
  max-width: 100%;
  min-height: 2.75rem;
  padding: 0.6rem 0.8rem;
  border: 1px solid var(--control-border);
  border-radius: 0.45rem;
  color: var(--text-strong);
  background: var(--surface-sunken);
  font: inherit;
}

.deck-form textarea {
  resize: vertical;
}

.deck-form textarea[name="importText"] {
  font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
}

.deck-form [aria-invalid="true"] {
  border-color: var(--danger);
}

.error-summary {
  margin-top: 1.5rem;
  padding: 1rem 1.25rem;
  border: 1px solid var(--border);
  border-left: 0.3rem solid var(--danger);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.error-summary h2 {
  font-family: inherit;
  font-size: 1.1rem;
}

.form-actions .button {
  display: inline-flex;
  align-items: center;
  text-decoration: none;
}
</style>
