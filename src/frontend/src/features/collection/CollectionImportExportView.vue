<script setup lang="ts">
import { computed, ref, shallowRef, useTemplateRef } from 'vue'
import { RouterLink } from 'vue-router'

import type { ApiProblem, CollectionImportFormat } from '@/api'
import { useFocusRecovery } from '@/shared/focusRecovery'

import BackupImportPreview from './BackupImportPreview.vue'
import CollectionExportSection from './CollectionExportSection.vue'
import CollectionProblem from './CollectionProblem.vue'
import { importFormats } from './importExportPresentation'
import ManaBoxImportPreview from './ManaBoxImportPreview.vue'

/**
 * Changing the format swaps the import component, which discards its held preview, empties its
 * file control, and starts its choices from their defaults.
 */
const format = ref<CollectionImportFormat>(importFormats[0].value)
const importStatus = ref('')
/** True while a save is in flight or has committed, so the format cannot change under it. */
const importLocked = ref(false)
/** A problem that replaces the page, such as an unavailable collection. */
const pageProblem = shallowRef<ApiProblem | null>(null)

const statusText = computed(() => (pageProblem.value ? 'The collection cannot be used right now.' : importStatus.value))

const pageRoot = useTemplateRef<HTMLElement>('page-root')
const pageHeading = useTemplateRef<HTMLElement>('page-heading')

// The unavailable state replaces the control that had focus; focus moves to the page heading.
useFocusRecovery(() => pageProblem.value, pageRoot, pageHeading)

function onFormat(): void {
  importStatus.value = ''
  importLocked.value = false
}

function unavailable(problem: ApiProblem): void {
  importStatus.value = ''
  importLocked.value = false
  pageProblem.value = problem
}

function checkAgain(): void {
  pageProblem.value = null
}
</script>

<template>
  <section
    ref="page-root"
    class="collection-page"
    aria-labelledby="collection-import-export-title"
  >
    <header class="collection-header">
      <h1
        id="collection-import-export-title"
        ref="page-heading"
        tabindex="-1"
      >
        Import And Export
      </h1>
      <p class="lede">
        Bring cards in from a file, or save your collection to one.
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
      <section
        class="import-section"
        aria-labelledby="collection-import-title"
      >
        <h2 id="collection-import-title">
          Import From A File
        </h2>
        <p class="import-text">
          Nothing changes until you select Save.
        </p>

        <fieldset
          class="import-formats"
          :disabled="importLocked"
        >
          <legend>Import from</legend>
          <label
            v-for="option in importFormats"
            :key="option.value"
            class="import-format"
          >
            <input
              v-model="format"
              type="radio"
              name="import-format"
              :value="option.value"
              :aria-labelledby="`import-format-${option.value}-label`"
              :aria-describedby="`import-format-${option.value}-hint`"
              @change="onFormat"
            >
            <span>
              <span
                :id="`import-format-${option.value}-label`"
                class="import-format-label"
              >{{ option.label }}</span>
              <span
                :id="`import-format-${option.value}-hint`"
                class="field-hint"
              >{{ option.hint }}</span>
            </span>
          </label>
        </fieldset>

        <ManaBoxImportPreview
          v-if="format === 'manabox-csv'"
          @status="importStatus = $event"
          @locked="importLocked = $event"
          @unavailable="unavailable"
        />
        <BackupImportPreview
          v-else
          @status="importStatus = $event"
          @locked="importLocked = $event"
          @unavailable="unavailable"
        />
      </section>

      <CollectionExportSection @unavailable="unavailable" />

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
/* A wide preview table scrolls inside its own region instead of widening the page. */
.collection-page {
  width: 100%;
  min-width: 0;
}

.collection-header h1 {
  overflow-wrap: anywhere;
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

.import-section {
  min-width: 0;
  margin-top: var(--space-xxl);
}

.import-text {
  margin: var(--space-xs) 0 0;
}

.import-formats {
  min-width: 0;
  margin: var(--space-xl) 0 0;
  padding: 0;
  border: 0;
}

.import-formats legend {
  margin-bottom: var(--space-sm);
  padding: 0;
  font-weight: var(--weight-label);
}

.import-format {
  display: flex;
  align-items: flex-start;
  gap: var(--space-sm);
  margin-top: var(--space-xs);
}

.import-format input {
  margin-top: var(--space-xxs);
}

.import-format-label {
  display: block;
  font-weight: var(--weight-semibold);
}

.import-back {
  margin-top: var(--space-xxl);
}
</style>
