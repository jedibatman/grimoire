<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, ref, watch } from 'vue'

import { collectionExportPath, getCollectionExportSummary, type ApiProblem, type CollectionExportFormat } from '@/api'
import { collectionQueryKeys, useOwner } from '@/shared/ownerQueries'

import {
  exportFormats,
  exportLeftOutText,
  exportSummaryFailed,
  exportSummaryLoading,
  exportSummaryText,
} from './importExportPresentation'

const emit = defineEmits<{
  /** A problem that replaces the page, such as an unavailable collection. */
  unavailable: [problem: ApiProblem]
}>()

const owner = useOwner()
const format = ref<CollectionExportFormat>(exportFormats[0].value)

// The summary is a collection read, so a change to the collection refetches it.
const summary = useQuery(() => ({
  queryKey: [...collectionQueryKeys.all(owner.value), 'export-summary', format.value] as const,
  queryFn: ({ signal }: { signal: AbortSignal }) => getCollectionExportSummary(format.value, { signal }),
}))

const outcome = computed(() => summary.data.value)
const counted = computed(() => (outcome.value?.ok ? outcome.value.data : null))
const failed = computed(() => summary.isError.value || (outcome.value !== undefined && !outcome.value.ok))
const download = computed(() => exportFormats.find((option) => option.value === format.value) ?? exportFormats[0])

const summaryText = computed(() => {
  if (counted.value) {
    return exportSummaryText(counted.value)
  }
  return failed.value ? exportSummaryFailed : exportSummaryLoading
})
const leftOutText = computed(() => (counted.value ? exportLeftOutText(counted.value) : null))

// Immediate, so a remount over a cached unavailable answer escalates too.
watch(
  outcome,
  (answer) => {
    if (answer && !answer.ok && answer.problem.kind === 'collection-unavailable') {
      emit('unavailable', answer.problem)
    }
  },
  { immediate: true },
)
</script>

<template>
  <section
    class="export-section"
    aria-labelledby="collection-export-title"
  >
    <h2 id="collection-export-title">
      Export To A File
    </h2>

    <fieldset class="export-formats">
      <legend>Export as</legend>
      <label
        v-for="option in exportFormats"
        :key="option.value"
        class="export-format"
      >
        <input
          v-model="format"
          type="radio"
          name="export-format"
          :value="option.value"
          :aria-labelledby="`export-format-${option.value}-label`"
          :aria-describedby="`export-format-${option.value}-hint`"
        >
        <span>
          <span
            :id="`export-format-${option.value}-label`"
            class="export-format-label"
          >{{ option.label }}</span>
          <span
            :id="`export-format-${option.value}-hint`"
            class="field-hint"
          >{{ option.hint }}</span>
        </span>
      </label>
    </fieldset>

    <div
      class="export-summary"
      role="status"
    >
      <p>{{ summaryText }}</p>
      <p v-if="leftOutText">
        {{ leftOutText }}
      </p>
    </div>

    <p class="export-download">
      <a
        class="button button-secondary"
        :href="collectionExportPath(format)"
        download
      >{{ download.download }}</a>
    </p>
  </section>
</template>

<style scoped>
.export-section {
  margin-top: var(--space-xxl);
}

.export-formats {
  min-width: 0;
  margin: var(--space-xl) 0 0;
  padding: 0;
  border: 0;
}

.export-formats legend {
  margin-bottom: var(--space-sm);
  padding: 0;
  font-weight: var(--weight-label);
}

.export-format {
  display: flex;
  align-items: flex-start;
  gap: var(--space-sm);
  margin-top: var(--space-xs);
}

.export-format input {
  margin-top: var(--space-xxs);
}

.export-format-label {
  display: block;
  font-weight: var(--weight-semibold);
}

.export-summary p {
  margin: var(--space-lg) 0 0;
}

.export-summary p + p {
  margin-top: var(--space-xs);
}

.export-download {
  margin: var(--space-lg) 0 0;
}
</style>
