<script setup lang="ts">
import { computed, nextTick, useTemplateRef } from 'vue'

import type { DeckImportIncompletePreview } from '@/api'

import { importModeLabel, issueLabel, mutationSummaryText, rowStatusLabel, rowWarningLabel, sectionLabel } from './presentation'

const props = withDefaults(
  defineProps<{
    /** A complete or incomplete preview; nothing in it has been saved. */
    preview: DeckImportIncompletePreview
    idPrefix: string
    headingLevel?: 2 | 3
  }>(),
  { headingLevel: 3 },
)

const errors = computed(() => props.preview.issues.filter((issue) => issue.severity === 'error'))
const warnings = computed(() => props.preview.issues.filter((issue) => issue.severity === 'warning'))
const title = computed(() => (props.preview.complete ? 'Pending Import Ready' : 'Import Needs Attention'))
const headingTag = computed(() => `h${String(props.headingLevel)}`)
const subTag = computed(() => `h${String(props.headingLevel + 1)}`)

const heading = useTemplateRef<HTMLElement>('heading')

/** Moves focus to the preview heading, for an answer that replaced what the owner was on. */
async function focusHeading(): Promise<void> {
  await nextTick()
  heading.value?.focus({ focusVisible: true })
}

defineExpose({ focusHeading })
</script>

<template>
  <section
    class="import-preview"
    :class="{ 'is-incomplete': !preview.complete }"
    :aria-labelledby="`${idPrefix}-title`"
    data-testid="import-preview"
  >
    <component
      :is="headingTag"
      :id="`${idPrefix}-title`"
      ref="heading"
      tabindex="-1"
    >
      {{ title }}
    </component>
    <p class="import-preview-unsaved">
      Nothing has been saved yet.
      <template v-if="preview.complete">
        Save Changes applies this preview to the deck.
      </template>
      <template v-else>
        Fix the deck list and try again.
      </template>
    </p>
    <dl class="import-preview-facts">
      <div>
        <dt>Save mode</dt>
        <dd>{{ importModeLabel(preview.mode) }}</dd>
      </div>
      <div>
        <dt>Changes</dt>
        <dd>{{ mutationSummaryText(preview.mutationSummary) }}</dd>
      </div>
      <div v-if="preview.mutationSummary.touchedSections.length > 0">
        <dt>Sections</dt>
        <dd>{{ preview.mutationSummary.touchedSections.map(sectionLabel).join(', ') }}</dd>
      </div>
    </dl>

    <template v-if="errors.length > 0">
      <component
        :is="subTag"
        :id="`${idPrefix}-errors`"
      >
        Issues
      </component>
      <ul
        class="import-issues"
        :aria-labelledby="`${idPrefix}-errors`"
      >
        <li
          v-for="(issue, index) in errors"
          :key="`error-${index}`"
          class="import-issue is-error"
        >
          <strong>{{ issueLabel(issue) }}:</strong> {{ issue.message }}
          <code v-if="issue.rawLine">{{ issue.rawLine }}</code>
        </li>
      </ul>
    </template>

    <template v-if="warnings.length > 0">
      <component
        :is="subTag"
        :id="`${idPrefix}-warnings`"
      >
        Warnings
      </component>
      <ul
        class="import-issues"
        :aria-labelledby="`${idPrefix}-warnings`"
      >
        <li
          v-for="(issue, index) in warnings"
          :key="`warning-${index}`"
          class="import-issue is-warning"
        >
          <strong>{{ issueLabel(issue) }}:</strong> {{ issue.message }}
          <code v-if="issue.rawLine">{{ issue.rawLine }}</code>
        </li>
      </ul>
    </template>

    <div
      v-if="preview.rows.length > 0"
      class="import-rows-scroll"
      role="region"
      :aria-labelledby="`${idPrefix}-rows-caption`"
      tabindex="0"
    >
      <table class="import-rows">
        <caption :id="`${idPrefix}-rows-caption`">
          Matched rows
        </caption>
        <thead>
          <tr>
            <th scope="col">
              Line
            </th>
            <th scope="col">
              Quantity
            </th>
            <th scope="col">
              Card
            </th>
            <th scope="col">
              Section
            </th>
            <th scope="col">
              Match
            </th>
          </tr>
        </thead>
        <tbody>
          <tr
            v-for="row in preview.rows"
            :key="`${row.lineNumber}-${row.name}`"
          >
            <td>{{ row.lineNumber }}</td>
            <td>{{ row.quantity }}</td>
            <th scope="row">
              {{ row.name }}
              <span
                v-if="row.setCode"
                class="field-hint"
              >({{ row.setCode.toUpperCase() }}{{ row.collectorNumber ? ` ${row.collectorNumber}` : '' }})</span>
            </th>
            <td>{{ sectionLabel(row.section) }}</td>
            <td>
              {{ rowStatusLabel(row.status, row.oracleCard?.name ?? null) }}
              <template v-if="row.candidates.length > 0">
                : {{ row.candidates.map((candidate) => candidate.name).join(', ') }}
              </template>
              <ul
                v-if="row.warnings.length > 0"
                class="row-warnings"
              >
                <li
                  v-for="warning in row.warnings"
                  :key="warning"
                >
                  {{ rowWarningLabel(warning) }}
                </li>
              </ul>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </section>
</template>

<style scoped>
.row-warnings {
  margin: 0.25rem 0 0;
  padding-left: 1rem;
  color: var(--muted);
  font-size: 0.85rem;
}

.import-preview {
  margin-top: 1.25rem;
  padding: 1rem 1.25rem;
  border: 1px solid var(--border);
  border-left: 0.3rem solid var(--success);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.import-preview.is-incomplete {
  border-left-color: var(--danger);
}

.import-preview h2,
.import-preview h3,
.import-preview h4,
.import-preview h5 {
  margin: 0;
  font-family: inherit;
  font-size: 1.1rem;
}

.import-preview h4,
.import-preview h5 {
  margin-top: 1rem;
  font-size: 1rem;
}

.import-preview-unsaved {
  margin: 0.5rem 0 0;
  color: var(--text-strong);
  font-weight: 650;
}

.import-preview-facts {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 12rem), 1fr));
  gap: 0.75rem;
  margin: 1rem 0 0;
}

.import-preview-facts dt {
  color: var(--muted);
  font-size: 0.75rem;
  letter-spacing: 0.08em;
  text-transform: uppercase;
}

.import-preview-facts dd {
  margin: 0.2rem 0 0;
  overflow-wrap: anywhere;
}

.import-issues {
  display: grid;
  gap: 0.4rem;
  margin: 0.5rem 0 0;
  padding-inline-start: 1.25rem;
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

.import-issue code {
  display: block;
  margin-top: 0.2rem;
  color: var(--muted);
  white-space: pre-wrap;
}

.import-rows-scroll {
  max-width: 100%;
  margin-top: 1rem;
  overflow-x: auto;
}

.import-rows {
  width: 100%;
  border-collapse: collapse;
}

.import-rows caption {
  margin-bottom: 0.4rem;
  font-weight: 650;
  text-align: start;
}

.import-rows th,
.import-rows td {
  padding: 0.4rem 0.6rem;
  border-bottom: 1px solid var(--border);
  text-align: start;
  vertical-align: top;
}

.import-rows tbody th {
  font-weight: 600;
}
</style>
