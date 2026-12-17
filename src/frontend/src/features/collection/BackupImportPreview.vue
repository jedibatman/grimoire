<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, shallowRef, useTemplateRef, watch } from 'vue'
import { useRouter } from 'vue-router'

import {
  applyCollectionImport,
  previewCollectionImport,
  type ApiProblem,
  type CollectionImportIncompletePreview,
  type CollectionNoAccountIds,
} from '@/api'
import { announce } from '@/shared/announcer'
import { notify } from '@/shared/notices'
import { useUnsavedWork } from '@/shared/unsavedWork'

import BackupReplaceDialog from './BackupReplaceDialog.vue'
import {
  addedAsNewNote,
  anotherAccountDialogConfirm,
  anotherAccountDialogText,
  anotherAccountDialogTitle,
  anotherAccountNote,
  anotherAccountReplaceDialogText,
  backupAppliedMessage,
  backupFileLimitBytes,
  backupIssueCountLine,
  backupIssueLine,
  backupModeOf,
  backupModes,
  backupPreviewSpoken,
  backupTooLargeMessage,
  backupTotalsText,
  changeGroupCells,
  changesPageSize,
  changesPageText,
  changesTruncatedNote,
  iphoneSentence,
  issuesTruncatedNote,
  noAccountChoice,
  refusingIssue,
  replaceDialogConfirm,
  replaceDialogText,
  replaceDialogTitle,
  staleBackupMessage,
  type BackupMode,
} from './importExportPresentation'
import { conflictMessage } from './presentation'
import { useInvalidateCollection } from './queries'

type Envelope = Extract<CollectionImportIncompletePreview, { format: 'grimoire-backup' }>

/** The preview on screen, with the No-Account choice it was built with. */
interface Held {
  envelope: Envelope
  noAccountIds: CollectionNoAccountIds
}

interface DialogCopy {
  title: string
  text: string
  confirmLabel: string
}

const emit = defineEmits<{
  /** The status line's text: reading, saving, or nothing. */
  status: [text: string]
  /** A problem that replaces the page, such as an unavailable collection. */
  unavailable: [problem: ApiProblem]
  /** True while a save is in flight or has committed, so the page holds its format choice. */
  locked: [locked: boolean]
}>()

const readFailure = 'The file could not be read just now. Check your connection, then choose it again.'
const saveFailure = 'The import could not be saved. Check your connection, then try again.'
const changeColumns = ['Action', 'Card', 'Set', 'Number', 'Finish', 'Condition', 'Copies'] as const

const router = useRouter()
const invalidate = useInvalidateCollection()

const mode = ref<BackupMode>('merge')
const noAccountIds = ref<CollectionNoAccountIds>('use')
/**
 * The preview the server answered. The server keeps nothing between requests: Save sends the
 * file again with this preview's mode, choice, and fingerprint, and the server rebuilds the
 * preview and refuses an out-of-date one.
 */
const current = shallowRef<Held | null>(null)
/** The file the preview on screen was built from, which Save and a new mode send again. */
const chosen = shallowRef<File | null>(null)
const uploading = ref(false)
const saving = ref(false)
/** Set once a save commits, so the preview no longer counts as unsaved while the list loads. */
const saved = ref(false)
const locked = computed(() => saving.value || saved.value)
/**
 * The mode and No-Account choice are held while a preview uploads, as while a save runs, so the
 * preview on screen always answers the choices shown.
 */
const choicesHeld = computed(() => locked.value || uploading.value)
const fileError = ref<string | null>(null)
const notice = ref<{ text: string; tone: 'info' | 'error' } | null>(null)
const page = ref(0)
const dialogCopy = shallowRef<DialogCopy>({ title: '', text: '', confirmLabel: '' })
/** Counts uploads, so an answer for a file or choice that was since replaced is dropped. */
let uploads = 0
// An answer that arrives after the view has gone describes nothing on screen.
onBeforeUnmount(() => {
  uploads++
})

/** The file-level issue that refused the file before any copy was read. */
const refusal = computed(() => (current.value ? refusingIssue(current.value.envelope.grimoireBackup) : null))
const held = computed(() => (current.value !== null && refusal.value === null ? current.value : null))
const section = computed(() => held.value?.envelope.grimoireBackup ?? null)
const account = computed(() => section.value?.document?.account ?? null)

useUnsavedWork(() => held.value !== null && !saved.value)

/** The note above the totals of a complete preview whose copies all come in as new. */
const note = computed(() => {
  const shown = held.value
  if (shown === null || !shown.envelope.complete) {
    return null
  }
  const { grimoireBackup } = shown.envelope
  const heldMode = backupModeOf(shown.envelope.mode)
  const deleted = grimoireBackup.totals.copiesToDelete
  if (account.value === 'other') {
    const text = anotherAccountNote(heldMode, deleted)
    return grimoireBackup.document?.source === 'ios' ? `${text} ${iphoneSentence}` : text
  }
  if (account.value === 'none' && shown.noAccountIds === 'new') {
    return addedAsNewNote(heldMode, deleted)
  }
  return null
})

const issueTotal = computed(() => section.value?.issueCounts.reduce((sum, count) => sum + count.count, 0) ?? 0)
const changes = computed(() => section.value?.changes ?? [])
const pageCount = computed(() => Math.max(1, Math.ceil(changes.value.length / changesPageSize)))
const pageChanges = computed(() => changes.value.slice(page.value * changesPageSize, (page.value + 1) * changesPageSize))
const pageText = computed(() => changesPageText(page.value, changes.value.length))
const canSave = computed(() => held.value !== null && held.value.envelope.complete && chosen.value !== null)
const saveLabel = computed(() =>
  held.value && backupModeOf(held.value.envelope.mode) === 'replace' ? 'Replace Collection' : 'Merge Into Collection',
)

const statusText = computed(() => {
  if (uploading.value) {
    return 'Reading the file…'
  }
  return saving.value ? 'Saving the import…' : ''
})
watch(statusText, (text) => emit('status', text))
watch(locked, (value) => emit('locked', value))

const fileInput = useTemplateRef<HTMLInputElement>('file-input')
const resultHeading = useTemplateRef<HTMLElement>('result-heading')
const noticeElement = useTemplateRef<HTMLElement>('notice')
const saveButton = useTemplateRef<HTMLButtonElement>('save-button')
const dialog = useTemplateRef<InstanceType<typeof BackupReplaceDialog>>('dialog')

async function focusAfterRender(target: () => HTMLElement | null): Promise<void> {
  await nextTick()
  target()?.focus({ focusVisible: true })
}

function clearFileInput(): void {
  if (fileInput.value) {
    fileInput.value.value = ''
  }
}

function show(next: Held, moveFocus: boolean): void {
  current.value = next
  page.value = 0
  const { complete, grimoireBackup } = next.envelope
  const state = refusingIssue(grimoireBackup) ? 'refused' : complete ? 'ready' : 'incomplete'
  void announce(backupPreviewSpoken(state, grimoireBackup.totals))
  if (moveFocus) {
    void focusAfterRender(() => resultHeading.value)
  }
}

async function refuseFile(message: string): Promise<void> {
  fileError.value = message
  void announce(message)
  await focusAfterRender(() => fileInput.value)
}

/** Previews the file in the chosen mode and choice; a new file moves focus to the result. */
async function requestPreview(file: File, moveFocus: boolean): Promise<void> {
  notice.value = null
  fileError.value = null
  const upload = ++uploads
  uploading.value = true
  const requested = mode.value
  const ids = noAccountIds.value
  const outcome = await previewCollectionImport('grimoire-backup', file, file.name, requested, ids)
  if (upload !== uploads) {
    return
  }
  // The choices are held during the upload; should one change anyway, preview what is now chosen.
  if (mode.value !== requested || noAccountIds.value !== ids) {
    await requestPreview(file, moveFocus)
    return
  }
  uploading.value = false
  if (outcome.ok && outcome.data.format === 'grimoire-backup') {
    chosen.value = file
    show({ envelope: outcome.data, noAccountIds: ids }, moveFocus)
    return
  }
  current.value = null
  chosen.value = null
  const problem = outcome.ok ? null : outcome.problem
  switch (problem?.kind) {
    case 'collection-unavailable':
      emit('unavailable', problem)
      return
    case 'payload-too-large':
      await refuseFile(backupTooLargeMessage)
      return
    case 'validation':
      await refuseFile(problem.errors['file']?.join('; ') ?? readFailure)
      return
    default:
      await refuseFile(readFailure)
  }
}

async function onFile(event: Event): Promise<void> {
  const target = event.target
  const file = target instanceof HTMLInputElement ? (target.files?.[0] ?? null) : null
  // Empty the control at once, so choosing the same file again, perhaps edited, previews it again.
  if (target instanceof HTMLInputElement) {
    target.value = ''
  }
  // A new file, or none, discards whatever preview was on screen and the choice made for it.
  current.value = null
  chosen.value = null
  notice.value = null
  fileError.value = null
  noAccountIds.value = 'use'
  if (file === null || file.size > backupFileLimitBytes) {
    uploads++
    uploading.value = false
    if (file !== null) {
      await refuseFile(backupTooLargeMessage)
    }
    return
  }
  await requestPreview(file, true)
}

/** A new mode or No-Account choice previews the held file again at once. */
async function repreview(event: Event): Promise<void> {
  if (chosen.value === null || locked.value) {
    return
  }
  const radio = event.target instanceof HTMLInputElement ? event.target : null
  await requestPreview(chosen.value, false)
  // Holding the choices during the upload takes focus from the radio just chosen; give it back.
  await nextTick()
  if (radio?.isConnected && !radio.matches(':disabled') && (document.activeElement ?? document.body) === document.body) {
    radio.focus({ focusVisible: true })
  }
}

async function save(): Promise<void> {
  const shown = held.value
  if (shown === null || !canSave.value || uploading.value || saving.value || saved.value) {
    return
  }
  const heldMode = backupModeOf(shown.envelope.mode)
  const { copiesToCreate, copiesToDelete } = shown.envelope.grimoireBackup.totals
  const asNew = account.value === 'other' || (account.value === 'none' && shown.noAccountIds === 'new')
  if (heldMode === 'replace' && copiesToDelete > 0) {
    dialogCopy.value = {
      title: replaceDialogTitle,
      text: asNew ? anotherAccountReplaceDialogText(copiesToDelete) : replaceDialogText(copiesToDelete),
      confirmLabel: replaceDialogConfirm(copiesToDelete),
    }
  } else if (account.value === 'other' && copiesToCreate > 0) {
    dialogCopy.value = {
      title: anotherAccountDialogTitle,
      text: anotherAccountDialogText(heldMode, copiesToCreate),
      confirmLabel: anotherAccountDialogConfirm(copiesToCreate),
    }
  } else {
    await apply()
    return
  }
  await nextTick()
  dialog.value?.open(saveButton.value)
}

async function apply(): Promise<void> {
  const shown = held.value
  const file = chosen.value
  if (shown === null || file === null || saving.value || saved.value) {
    return
  }
  const heldMode = backupModeOf(shown.envelope.mode)
  const { previewFingerprint } = shown.envelope
  saving.value = true
  notice.value = null
  const outcome = await applyCollectionImport('grimoire-backup', file, file.name, heldMode, previewFingerprint, shown.noAccountIds)
  saving.value = false
  dialog.value?.close()

  if (outcome.ok && outcome.data.format === 'grimoire-backup') {
    // The preview stays on screen, Save keeping focus, until the list replaces the view.
    saved.value = true
    await invalidate()
    notify({ tone: 'success', text: backupAppliedMessage(heldMode, outcome.data.grimoireBackup) })
    await router.push({ name: 'collection' })
    return
  }
  const problem = outcome.ok ? null : outcome.problem
  switch (problem?.kind) {
    case 'collection-import-stale':
      current.value = null
      chosen.value = null
      clearFileInput()
      notice.value = { text: staleBackupMessage, tone: 'error' }
      void announce(staleBackupMessage)
      await focusAfterRender(() => noticeElement.value)
      return
    case 'collection-import-incomplete':
      if (problem.preview.format === 'grimoire-backup') {
        show({ envelope: problem.preview, noAccountIds: shown.noAccountIds }, true)
        return
      }
      notice.value = { text: saveFailure, tone: 'error' }
      break
    case 'collection-unavailable':
      emit('unavailable', problem)
      return
    case 'collection-conflict':
      notice.value = { text: conflictMessage, tone: 'error' }
      break
    default:
      notice.value = { text: saveFailure, tone: 'error' }
  }
  void announce(notice.value.text)
}

function discard(): void {
  uploads++
  uploading.value = false
  current.value = null
  chosen.value = null
  notice.value = null
  noAccountIds.value = 'use'
  clearFileInput()
  void announce('Preview discarded. Nothing was saved.')
  void focusAfterRender(() => fileInput.value)
}

function turnPage(step: -1 | 1): void {
  const next = page.value + step
  if (next < 0 || next >= pageCount.value) {
    return
  }
  page.value = next
  void announce(changesPageText(next, changes.value.length))
}
</script>

<template>
  <div class="backup-import">
    <fieldset
      class="import-modes"
      :disabled="choicesHeld"
    >
      <legend>How to restore</legend>
      <label
        v-for="option in backupModes"
        :key="option.value"
        class="import-mode"
      >
        <input
          v-model="mode"
          type="radio"
          name="backup-mode"
          :value="option.value"
          :aria-labelledby="`backup-mode-${option.value}-label`"
          :aria-describedby="`backup-mode-${option.value}-hint`"
          @change="repreview"
        >
        <span>
          <span
            :id="`backup-mode-${option.value}-label`"
            class="import-mode-label"
          >{{ option.label }}</span>:
          <span :id="`backup-mode-${option.value}-hint`">{{ option.hint }}</span>
        </span>
      </label>
    </fieldset>

    <fieldset
      v-if="account === 'none'"
      class="import-modes"
      :disabled="choicesHeld"
    >
      <legend>{{ noAccountChoice.legend }}</legend>
      <label
        v-for="option in noAccountChoice.options"
        :key="option.value"
        class="import-mode"
      >
        <input
          v-model="noAccountIds"
          type="radio"
          name="backup-no-account"
          :value="option.value"
          :aria-labelledby="`backup-no-account-${option.value}-label`"
          :aria-describedby="`backup-no-account-${option.value}-hint`"
          @change="repreview"
        >
        <span>
          <span
            :id="`backup-no-account-${option.value}-label`"
            class="import-mode-label"
          >{{ option.label }}</span>:
          <span :id="`backup-no-account-${option.value}-hint`">{{ option.hint }}</span>
        </span>
      </label>
    </fieldset>

    <div class="field import-file">
      <label for="collection-backup-file">Grimoire backup file</label>
      <input
        id="collection-backup-file"
        ref="file-input"
        type="file"
        accept=".grimoirebackup,.json,application/json,application/vnd.grimoire.collection-backup+json"
        :disabled="locked"
        :aria-invalid="fileError ? 'true' : undefined"
        :aria-describedby="fileError ? 'collection-backup-file-hint collection-backup-file-error' : 'collection-backup-file-hint'"
        @change="onFile"
      >
      <p
        id="collection-backup-file-hint"
        class="field-hint"
      >
        One .grimoirebackup or .json file of at most 64 MiB. Choosing a file previews it.
      </p>
      <p
        v-if="fileError"
        id="collection-backup-file-error"
        class="field-error"
      >
        {{ fileError }}
      </p>
    </div>

    <p
      v-if="notice"
      ref="notice"
      tabindex="-1"
      class="notice"
      :class="{ 'notice-error': notice.tone === 'error' }"
      data-testid="backup-notice"
    >
      {{ notice.text }}
    </p>

    <section
      v-if="refusal"
      class="import-result is-refused"
      aria-labelledby="collection-backup-refused-title"
      data-testid="backup-refused"
    >
      <h3
        id="collection-backup-refused-title"
        ref="result-heading"
        tabindex="-1"
      >
        This File Can't Be Restored
      </h3>
      <p class="import-unsaved">
        {{ refusal.message }}
      </p>
    </section>

    <section
      v-else-if="held && section"
      class="import-result"
      :class="{ 'is-incomplete': !held.envelope.complete }"
      aria-labelledby="collection-backup-preview-title"
      data-testid="backup-preview"
    >
      <h3
        id="collection-backup-preview-title"
        ref="result-heading"
        tabindex="-1"
      >
        Preview
      </h3>
      <p
        v-if="note"
        class="backup-note"
      >
        {{ note }}
      </p>
      <ul class="backup-totals">
        <li
          v-for="line in backupTotalsText(section.totals)"
          :key="line"
        >
          {{ line }}
        </li>
      </ul>

      <template v-if="section.issues.length > 0 || section.issueCounts.length > 0">
        <h4 id="collection-backup-issues-title">
          Issues
        </h4>
        <ul class="backup-issue-counts">
          <li
            v-for="count in section.issueCounts"
            :key="`${count.severity}-${count.code}`"
            :class="count.severity === 'error' ? 'is-error' : 'is-warning'"
          >
            {{ backupIssueCountLine(count) }}
          </li>
        </ul>
        <p
          v-if="section.issuesTruncated"
          class="backup-truncated"
        >
          {{ issuesTruncatedNote(issueTotal) }}
        </p>
        <div
          class="import-issues-scroll"
          role="region"
          aria-labelledby="collection-backup-issues-title"
          tabindex="0"
        >
          <ul
            class="import-issues backup-issue-lines"
            aria-labelledby="collection-backup-issues-title"
          >
            <li
              v-for="(issue, index) in section.issues"
              :key="`${issue.index ?? 'file'}-${issue.code}-${index}`"
              class="import-issue"
              :class="issue.severity === 'error' ? 'is-error' : 'is-warning'"
            >
              {{ backupIssueLine(issue) }} <code>{{ issue.code }}</code>
            </li>
          </ul>
        </div>
      </template>

      <template v-if="changes.length > 0">
        <h4 id="collection-backup-changes-title">
          Changes
        </h4>
        <p
          v-if="section.changesTruncated"
          class="backup-truncated"
        >
          {{ changesTruncatedNote }}
        </p>
        <div
          class="import-rows-scroll"
          role="region"
          aria-labelledby="collection-backup-changes-caption"
          tabindex="0"
        >
          <table class="import-rows">
            <caption id="collection-backup-changes-caption">
              Changes
            </caption>
            <thead>
              <tr>
                <th
                  v-for="column in changeColumns"
                  :key="column"
                  scope="col"
                >
                  {{ column }}
                </th>
              </tr>
            </thead>
            <tbody>
              <tr
                v-for="(change, index) in pageChanges"
                :key="page * changesPageSize + index"
              >
                <template
                  v-for="(cell, column) in changeGroupCells(change)"
                  :key="column"
                >
                  <th
                    v-if="column === 1"
                    scope="row"
                  >
                    {{ cell }}
                  </th>
                  <td v-else>
                    {{ cell }}
                  </td>
                </template>
              </tr>
            </tbody>
          </table>
        </div>

        <p class="import-page-text">
          {{ pageText }}
        </p>
        <div
          v-if="pageCount > 1"
          class="import-pages"
          role="group"
          aria-label="Change pages"
        >
          <button
            type="button"
            class="button button-secondary"
            :aria-disabled="page === 0 ? 'true' : undefined"
            @click="turnPage(-1)"
          >
            Previous Changes
          </button>
          <button
            type="button"
            class="button button-secondary"
            :aria-disabled="page >= pageCount - 1 ? 'true' : undefined"
            @click="turnPage(1)"
          >
            Next Changes
          </button>
        </div>
      </template>

      <div class="form-actions">
        <button
          v-if="canSave"
          ref="save-button"
          type="button"
          class="button"
          :aria-disabled="saving || uploading ? 'true' : undefined"
          @click="save"
        >
          {{ saveLabel }}
          <span
            v-if="saving"
            class="visually-hidden"
          >(saving)</span>
        </button>
        <button
          type="button"
          class="button button-secondary"
          :aria-disabled="locked ? 'true' : undefined"
          @click="locked ? undefined : discard()"
        >
          Discard Preview
        </button>
      </div>
    </section>

    <BackupReplaceDialog
      ref="dialog"
      :title="dialogCopy.title"
      :text="dialogCopy.text"
      :confirm-label="dialogCopy.confirmLabel"
      :busy="saving"
      @confirm="apply"
    />
  </div>
</template>

<style scoped>
/* A wide changes table scrolls inside its own region instead of widening the page. */
.backup-import {
  min-width: 0;
}

.import-modes {
  min-width: 0;
  margin: var(--space-xl) 0 0;
  padding: 0;
  border: 0;
}

.import-modes legend {
  margin-bottom: var(--space-sm);
  padding: 0;
  font-weight: var(--weight-label);
}

.import-mode {
  display: flex;
  align-items: flex-start;
  gap: var(--space-sm);
  margin-top: var(--space-xs);
}

.import-mode input {
  margin-top: var(--space-xxs);
}

.import-mode-label {
  font-weight: var(--weight-semibold);
}

.import-file {
  max-width: var(--width-form);
  margin-top: var(--space-xl);
}

.import-result {
  min-width: 0;
  margin-top: var(--space-xl);
  padding: var(--space-lg) var(--space-xl);
  border: 1px solid var(--border);
  border-left: var(--stripe-width) solid var(--success);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.import-result.is-incomplete,
.import-result.is-refused {
  border-left-color: var(--danger);
}

.import-result h3,
.import-result h4 {
  margin: 0;
  font-family: inherit;
  font-size: var(--type-md);
}

.import-result h4 {
  margin-top: var(--space-lg);
  font-size: var(--type-base);
}

.import-unsaved,
.backup-note {
  margin: var(--space-sm) 0 0;
  color: var(--text-strong);
  font-weight: var(--weight-label);
}

.backup-totals {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-xs) var(--space-lg);
  margin: var(--space-lg) 0 0;
  padding: 0;
  list-style: none;
  font-weight: var(--weight-label);
}

.backup-issue-counts {
  margin: var(--space-sm) 0 0;
  padding-inline-start: var(--space-xl);
}

.backup-truncated {
  margin: var(--space-sm) 0 0;
  color: var(--muted);
}

.import-issues-scroll {
  max-height: 20rem;
  margin-top: var(--space-sm);
  overflow-y: auto;
}

.import-issues {
  display: grid;
  gap: var(--space-xs);
  margin: var(--space-sm) 0 0;
  padding-inline-start: var(--space-xl);
}

.import-issue {
  overflow-wrap: anywhere;
}

.import-issue.is-error,
.backup-issue-counts .is-error {
  color: var(--danger-text);
}

.import-issue.is-warning,
.backup-issue-counts .is-warning {
  color: var(--warning-text);
}

.import-issue code {
  color: var(--muted);
}

.import-rows-scroll {
  max-width: 100%;
  margin-top: var(--space-lg);
  overflow-x: auto;
}

.import-rows {
  width: 100%;
  border-collapse: collapse;
}

.import-rows caption {
  margin-bottom: var(--space-xs);
  font-weight: var(--weight-label);
  text-align: start;
}

.import-rows th,
.import-rows td {
  padding: var(--space-xs) var(--space-sm);
  border-bottom: 1px solid var(--border);
  text-align: start;
  vertical-align: top;
}

.import-rows tbody th {
  font-weight: var(--weight-semibold);
}

.import-pages {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-md);
  margin-top: var(--space-lg);
}

.import-page-text {
  margin: var(--space-xs) 0 0;
  color: var(--muted);
}
</style>
