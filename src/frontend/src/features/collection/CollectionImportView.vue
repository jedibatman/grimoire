<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, shallowRef, useTemplateRef } from 'vue'
import { RouterLink, useRouter } from 'vue-router'

import {
  applyCollectionImport,
  previewCollectionImport,
  type ApiProblem,
  type CollectionImportIncompletePreview,
} from '@/api'
import { announce } from '@/shared/announcer'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { notify } from '@/shared/notices'
import { useUnsavedWork } from '@/shared/unsavedWork'

import CollectionProblem from './CollectionProblem.vue'
import {
  conflictMessage,
  copyCount,
  importConditionLabel,
  importedMessage,
  importFinishLabel,
  importIssueDetails,
  importIssueLabel,
  importIssueWhere,
  importPageSize,
  importPageText,
  importSkipNotice,
  staleImportMessage,
} from './presentation'
import { useInvalidateCollection } from './queries'

type Envelope = Extract<CollectionImportIncompletePreview, { format: 'manabox-csv' }>
/** The preview on screen: the envelope's completeness and fingerprint with its ManaBox CSV section. */
type Preview = Pick<Envelope, 'complete' | 'previewFingerprint'> & Envelope['manaBoxCsv']

function flatten(envelope: Envelope): Preview {
  return { complete: envelope.complete, previewFingerprint: envelope.previewFingerprint, ...envelope.manaBoxCsv }
}

const router = useRouter()
const invalidate = useInvalidateCollection()

/**
 * The preview the server answered for the chosen file. The server keeps nothing between
 * requests: Save sends the chosen file again with this preview's fingerprint, and the server
 * rebuilds the preview and refuses an out-of-date one.
 */
const current = shallowRef<Preview | null>(null)
/** The file the preview on screen was built from, which Save sends again. */
const chosen = shallowRef<File | null>(null)
/** The name of the file the preview on screen was built from. */
const fileName = ref('')
const uploading = ref(false)
const saving = ref(false)
/** Set once a save commits, so the preview no longer counts as unsaved while the list loads. */
const saved = ref(false)
/** True while a save is in flight or has committed: the preview can no longer change. */
const locked = computed(() => saving.value || saved.value)
const fileError = ref<string | null>(null)
const notice = ref<{ text: string; tone: 'info' | 'error' } | null>(null)
/** A problem that replaces the view, such as an unavailable collection. */
const pageProblem = shallowRef<ApiProblem | null>(null)
const page = ref(0)
/** Counts uploads, so an answer for a file that was since replaced is dropped. */
let uploads = 0
// An answer that arrives after the view has gone describes nothing on screen.
onBeforeUnmount(() => {
  uploads++
})

/** A file whose header or bytes were refused resolves no row; there is nothing to hold. */
const refused = computed(() => current.value !== null && current.value.rows.length === 0)
const held = computed(() => (current.value !== null && !refused.value ? current.value : null))

useUnsavedWork(() => held.value !== null && !saved.value)

const fileIssues = computed(() => current.value?.issues.filter((issue) => issue.lineNumber === null) ?? [])

/** Each line's issues, for the rows table. */
const issuesByLine = computed(() => {
  const lines = new Map<number, Preview['issues'][number][]>()
  for (const issue of current.value?.issues ?? []) {
    if (issue.lineNumber !== null) {
      lines.set(issue.lineNumber, [...(lines.get(issue.lineNumber) ?? []), issue])
    }
  }
  return lines
})

const pageCount = computed(() => Math.max(1, Math.ceil((held.value?.rows.length ?? 0) / importPageSize)))
const pageRows = computed(() => held.value?.rows.slice(page.value * importPageSize, (page.value + 1) * importPageSize) ?? [])
const pageText = computed(() => (held.value ? importPageText(page.value, held.value.rows.length) : ''))
const canSave = computed(() => held.value !== null && held.value.complete && chosen.value !== null)

const statusText = computed(() => {
  if (pageProblem.value) {
    return 'The import cannot be used right now.'
  }
  if (uploading.value) {
    return 'Reading the file…'
  }
  return saving.value ? 'Saving the import…' : ''
})

const fileInput = useTemplateRef<HTMLInputElement>('file-input')
const resultHeading = useTemplateRef<HTMLElement>('result-heading')
const noticeElement = useTemplateRef<HTMLElement>('notice')
const pageRoot = useTemplateRef<HTMLElement>('page-root')
const pageHeading = useTemplateRef<HTMLElement>('page-heading')

// The unavailable state replaces the control that had focus; focus moves to the page heading.
useFocusRecovery(() => pageProblem.value, pageRoot, pageHeading)

async function focusAfterRender(target: () => HTMLElement | null): Promise<void> {
  await nextTick()
  target()?.focus({ focusVisible: true })
}

function clearFileInput(): void {
  if (fileInput.value) {
    fileInput.value.value = ''
  }
}

function show(preview: Preview): void {
  current.value = preview
  page.value = 0
  if (preview.rows.length === 0) {
    void announce('The file was not imported. Nothing has been saved.')
  } else if (preview.complete) {
    void announce(`Preview ready: ${copyCount(preview.totals.copiesToAdd)} to add. Nothing has been saved.`)
  } else {
    void announce('The import needs attention. Nothing has been saved.')
  }
  void focusAfterRender(() => resultHeading.value)
}

async function onFile(event: Event): Promise<void> {
  const target = event.target
  const file = target instanceof HTMLInputElement ? (target.files?.[0] ?? null) : null
  // Empty the control at once, so choosing the same file again, perhaps edited, previews it again.
  if (target instanceof HTMLInputElement) {
    target.value = ''
  }
  // A new file, or none, discards whatever preview was on screen.
  current.value = null
  chosen.value = null
  notice.value = null
  fileError.value = null
  const upload = ++uploads
  if (file === null) {
    uploading.value = false
    return
  }
  uploading.value = true
  fileName.value = file.name
  const outcome = await previewCollectionImport('manabox-csv', file, file.name, 'add')
  if (upload !== uploads) {
    return
  }
  uploading.value = false
  if (outcome.ok && outcome.data.format === 'manabox-csv') {
    chosen.value = file
    show(flatten(outcome.data))
    return
  }
  const problem = outcome.ok ? null : outcome.problem
  switch (problem?.kind) {
    case 'collection-unavailable':
      pageProblem.value = problem
      return
    case 'payload-too-large':
      fileError.value = 'The file is larger than 2 MiB. Export one binder at a time.'
      break
    case 'validation':
      fileError.value = problem.errors['file']?.join('; ') ?? 'Choose a ManaBox CSV export file.'
      break
    default:
      fileError.value = 'The file could not be read just now. Check your connection, then choose it again.'
  }
  void announce(fileError.value)
  await focusAfterRender(() => fileInput.value)
}

async function save(): Promise<void> {
  const preview = held.value
  const file = chosen.value
  if (preview === null || file === null || !canSave.value || saving.value || saved.value) {
    return
  }
  saving.value = true
  notice.value = null
  const outcome = await applyCollectionImport('manabox-csv', file, file.name, 'add', preview.previewFingerprint)
  saving.value = false

  if (outcome.ok && outcome.data.format === 'manabox-csv') {
    // The preview stays on screen, Save keeping focus, until the list replaces the view.
    saved.value = true
    await invalidate()
    notify({ tone: 'success', text: importedMessage(outcome.data.manaBoxCsv) })
    await router.push({ name: 'collection' })
    return
  }
  const problem = outcome.ok ? null : outcome.problem
  switch (problem?.kind) {
    case 'collection-import-stale':
      current.value = null
      chosen.value = null
      clearFileInput()
      notice.value = { text: staleImportMessage, tone: 'error' }
      void announce(staleImportMessage)
      await focusAfterRender(() => noticeElement.value)
      return
    case 'collection-import-incomplete':
      if (problem.preview.format === 'manabox-csv') {
        show(flatten(problem.preview))
        return
      }
      notice.value = { text: 'The import could not be saved. Check your connection, then try again.', tone: 'error' }
      break
    case 'collection-unavailable':
      pageProblem.value = problem
      return
    case 'collection-conflict':
      notice.value = { text: conflictMessage, tone: 'error' }
      break
    default:
      notice.value = { text: 'The import could not be saved. Check your connection, then try again.', tone: 'error' }
  }
  void announce(notice.value.text)
}

function discard(): void {
  current.value = null
  chosen.value = null
  notice.value = null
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
  void announce(importPageText(next, held.value?.rows.length ?? 0))
}

function checkAgain(): void {
  pageProblem.value = null
}
</script>

<template>
  <section
    ref="page-root"
    class="collection-page"
    aria-labelledby="collection-import-title"
  >
    <header class="collection-header">
      <h1
        id="collection-import-title"
        ref="page-heading"
        tabindex="-1"
      >
        Import Cards
      </h1>
      <p class="lede">
        Add MTG copies from a ManaBox CSV export. Nothing is saved until you select Save.
      </p>
    </header>

    <p
      class="collection-status"
      role="status"
      aria-live="polite"
    >
      {{ statusText }}
    </p>

    <CollectionProblem
      v-if="pageProblem"
      :problem="pageProblem"
      @retry="checkAgain"
    />

    <template v-else>
      <div class="field import-file">
        <label for="collection-import-file">ManaBox CSV export</label>
        <input
          id="collection-import-file"
          ref="file-input"
          type="file"
          accept=".csv"
          :disabled="locked"
          :aria-invalid="fileError ? 'true' : undefined"
          :aria-describedby="fileError ? 'collection-import-file-hint collection-import-file-error' : 'collection-import-file-hint'"
          @change="onFile"
        >
        <p
          id="collection-import-file-hint"
          class="field-hint"
        >
          One .csv file of at most 2 MiB, exported from ManaBox. Choosing a file previews it.
        </p>
        <p
          v-if="fileError"
          id="collection-import-file-error"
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
        data-testid="import-notice"
      >
        {{ notice.text }}
      </p>

      <section
        v-if="refused && current"
        class="import-result is-refused"
        aria-labelledby="collection-import-refused-title"
        data-testid="import-refused"
      >
        <h2
          id="collection-import-refused-title"
          ref="result-heading"
          tabindex="-1"
        >
          File Not Imported
        </h2>
        <p class="import-file-name">
          From {{ fileName }}
        </p>
        <p class="import-unsaved">
          Nothing has been saved. Resolve what is listed, then choose the file again.
        </p>
        <ul
          class="import-issues"
          aria-labelledby="collection-import-refused-title"
        >
          <li
            v-for="(issue, index) in fileIssues"
            :key="`${issue.code}-${index}`"
            class="import-issue is-error"
          >
            <strong>{{ importIssueLabel(issue) }}:</strong> {{ issue.message }}
            <span
              v-for="detail in importIssueDetails(issue)"
              :key="detail"
              class="import-issue-detail"
            >{{ detail }}</span>
          </li>
        </ul>
      </section>

      <section
        v-else-if="held"
        class="import-result"
        :class="{ 'is-incomplete': !held.complete }"
        aria-labelledby="collection-import-preview-title"
        data-testid="import-preview"
      >
        <h2
          id="collection-import-preview-title"
          ref="result-heading"
          tabindex="-1"
        >
          {{ held.complete ? 'Import Preview Ready' : 'Import Needs Attention' }}
        </h2>
        <p class="import-file-name">
          From {{ fileName }}
        </p>
        <p class="import-unsaved">
          Nothing has been saved yet.
          <template v-if="held.complete">
            Save adds these copies to your collection. Saving the same file again adds its copies again.
          </template>
          <template v-else>
            Fix the file and choose it again.
          </template>
          <template v-if="held.complete && held.totals.skippedRows > 0">
            {{ importSkipNotice(held.totals.skippedRows) }}
          </template>
        </p>

        <dl class="import-totals">
          <div>
            <dt>Rows read</dt>
            <dd>{{ held.totals.rowsRead }}</dd>
          </div>
          <div>
            <dt>Rows to import</dt>
            <dd>{{ held.totals.importableRows }}</dd>
          </div>
          <div>
            <dt>Rows skipped</dt>
            <dd>{{ held.totals.skippedRows }}</dd>
          </div>
          <div>
            <dt>Copies to add</dt>
            <dd>{{ held.totals.copiesToAdd }}</dd>
          </div>
          <div>
            <dt>Groups</dt>
            <dd>{{ held.totals.importGroups }}</dd>
          </div>
        </dl>

        <template v-if="held.issues.length > 0">
          <h3 id="collection-import-issues-title">
            Issues
          </h3>
          <div
            class="import-issues-scroll"
            role="region"
            aria-labelledby="collection-import-issues-title"
            tabindex="0"
          >
            <ul
              class="import-issues"
              aria-labelledby="collection-import-issues-title"
            >
              <li
                v-for="(issue, index) in held.issues"
                :key="`${issue.lineNumber ?? 'file'}-${issue.code}-${index}`"
                class="import-issue"
                :class="issue.severity === 'error' ? 'is-error' : 'is-warning'"
              >
                <strong>{{ importIssueWhere(issue) }}, {{ importIssueLabel(issue) }}:</strong> {{ issue.message }}
                <span
                  v-for="detail in importIssueDetails(issue)"
                  :key="detail"
                  class="import-issue-detail"
                >{{ detail }}</span>
              </li>
            </ul>
          </div>
        </template>

        <div
          class="import-rows-scroll"
          role="region"
          aria-labelledby="collection-import-rows-caption"
          tabindex="0"
        >
          <table class="import-rows">
            <caption id="collection-import-rows-caption">
              Rows. {{ pageText }}
            </caption>
            <thead>
              <tr>
                <th scope="col">
                  Line
                </th>
                <th scope="col">
                  Card
                </th>
                <th scope="col">
                  Set
                </th>
                <th scope="col">
                  Number
                </th>
                <th scope="col">
                  Finish
                </th>
                <th scope="col">
                  Condition
                </th>
                <th scope="col">
                  Copies
                </th>
                <th scope="col">
                  Status
                </th>
              </tr>
            </thead>
            <tbody>
              <tr
                v-for="row in pageRows"
                :key="row.lineNumber"
                :class="{ 'is-skipped': row.status === 'skipped' }"
              >
                <td>{{ row.lineNumber }}</td>
                <th scope="row">
                  {{ row.print?.name ?? row.sourceName }}
                </th>
                <td>{{ (row.print?.setCode ?? row.sourceSetCode).toUpperCase() || '—' }}</td>
                <td>{{ row.print?.collectorNumber ?? (row.sourceCollectorNumber || '—') }}</td>
                <td>{{ importFinishLabel(row.finish) }}</td>
                <td>{{ importConditionLabel(row.condition) }}</td>
                <td>{{ row.copies ?? '—' }}</td>
                <td>
                  {{ row.status === 'importable' ? 'Import' : 'Skipped' }}
                  <ul
                    v-if="issuesByLine.get(row.lineNumber)"
                    class="row-issues"
                  >
                    <li
                      v-for="issue in issuesByLine.get(row.lineNumber)"
                      :key="issue.code"
                    >
                      {{ importIssueLabel(issue) }}
                    </li>
                  </ul>
                </td>
              </tr>
            </tbody>
          </table>
        </div>

        <nav
          v-if="pageCount > 1"
          class="import-pages"
          aria-label="Preview pages"
        >
          <button
            type="button"
            class="button button-secondary"
            :aria-disabled="page === 0 ? 'true' : undefined"
            @click="turnPage(-1)"
          >
            Previous Rows
          </button>
          <button
            type="button"
            class="button button-secondary"
            :aria-disabled="page >= pageCount - 1 ? 'true' : undefined"
            @click="turnPage(1)"
          >
            Next Rows
          </button>
        </nav>

        <div class="form-actions">
          <button
            v-if="canSave"
            type="button"
            class="button"
            :aria-disabled="saving ? 'true' : undefined"
            @click="save"
          >
            Save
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

      <p class="import-back">
        <RouterLink
          class="text-link"
          :to="{ name: 'collection' }"
        >
          Back To Collection
        </RouterLink>
      </p>
    </template>
  </section>
</template>

<style scoped>
/* A wide rows table scrolls inside its own region instead of widening the page. */
.collection-page {
  width: 100%;
  min-width: 0;
}

.collection-status {
  margin: var(--space-lg) 0 0;
  color: var(--muted);
}

.collection-status:empty {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip-path: inset(50%);
}

.import-file {
  max-width: var(--width-form);
  margin-top: var(--space-xxl);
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

.import-result h2,
.import-result h3 {
  margin: 0;
  font-family: inherit;
  font-size: var(--type-md);
}

.import-result h3 {
  margin-top: var(--space-lg);
  font-size: var(--type-base);
}

.import-unsaved {
  margin: var(--space-sm) 0 0;
  color: var(--text-strong);
  font-weight: var(--weight-label);
}

.import-totals {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 9rem), 1fr));
  gap: var(--space-md);
  margin: var(--space-lg) 0 0;
}

.import-totals dt {
  color: var(--muted);
  font-size: var(--type-xs);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.import-totals dd {
  margin: var(--space-xxs) 0 0;
  font-size: var(--type-lg);
  font-weight: var(--weight-label);
}

.collection-header h1 {
  overflow-wrap: anywhere;
}

.import-file-name {
  margin: var(--space-xxs) 0 0;
  color: var(--muted);
  overflow-wrap: anywhere;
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

.import-issue.is-error strong {
  color: var(--danger-text);
}

.import-issue.is-warning strong {
  color: var(--warning-text);
}

.import-issue-detail {
  display: block;
  margin-top: var(--space-xxs);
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

.import-rows tr.is-skipped {
  color: var(--muted);
}

.row-issues {
  margin: var(--space-xxs) 0 0;
  padding-left: var(--space-lg);
  font-size: var(--type-sm);
}

.import-pages {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-md);
  margin-top: var(--space-lg);
}

.import-back {
  margin-top: var(--space-xxl);
}
</style>
