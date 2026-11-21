<script setup lang="ts">
import { RouterLink } from 'vue-router'

import type { AdminCatalogJobSummary } from '@/api'

import AdminStateBadge from './AdminStateBadge.vue'
import {
  canCancel,
  canRetry,
  formatInstant,
  importStatusCopy,
  pricingJobActivityAt,
  pricingJobPrintCopy,
  pricingRefreshStatusCopy,
  type JobAction,
} from './presentation'

defineProps<{
  /** The list's accessible name. */
  label: string
  jobs: readonly AdminCatalogJobSummary[]
  /** Pricing rows show the refresh audit and print counts; card-data rows the queue and import. */
  variant: 'card-data' | 'pricing'
  busy: boolean
}>()

const emit = defineEmits<{ action: [action: JobAction, job: AdminCatalogJobSummary, opener: HTMLElement | null] }>()

function request(action: JobAction, job: AdminCatalogJobSummary, event: MouseEvent): void {
  emit('action', action, job, event.currentTarget instanceof HTMLElement ? event.currentTarget : null)
}
</script>

<template>
  <ul
    class="job-list"
    :aria-label="label"
  >
    <li
      v-for="job in jobs"
      :key="job.id"
      class="job-row"
      :data-job-id="job.id"
    >
      <div class="job-heading">
        <p class="job-title">
          {{ job.operationLabel }}
        </p>
        <p class="job-id">
          Job #{{ job.id }}
        </p>
        <AdminStateBadge
          :state="job.state"
          :label="job.stateLabel"
        />
      </div>
      <dl
        v-if="variant === 'card-data'"
        class="job-facts"
      >
        <div>
          <dt>Queue</dt>
          <dd>{{ job.queue }}</dd>
        </div>
        <div>
          <dt>Attempts</dt>
          <dd>{{ job.attempt }}/{{ job.maxAttempts }}</dd>
        </div>
        <div>
          <dt>Import</dt>
          <dd>{{ importStatusCopy(job.importStatus) }}</dd>
        </div>
      </dl>
      <dl
        v-else
        class="job-facts"
      >
        <div>
          <dt>Refresh</dt>
          <dd>{{ pricingRefreshStatusCopy(job.pricingRefreshStatus) }}</dd>
        </div>
        <div>
          <dt>Prints</dt>
          <dd>{{ pricingJobPrintCopy(job) }}</dd>
        </div>
        <div>
          <dt>Activity</dt>
          <dd>{{ formatInstant(pricingJobActivityAt(job)) }}</dd>
        </div>
      </dl>
      <div class="job-actions">
        <RouterLink
          class="button button-secondary"
          :to="{ name: 'admin-job', params: { id: String(job.id) } }"
        >
          Inspect Job <span class="visually-hidden">#{{ job.id }}</span>
        </RouterLink>
        <button
          v-if="canRetry(job)"
          type="button"
          class="button button-secondary"
          :aria-disabled="busy ? 'true' : undefined"
          @click="request('retry', job, $event)"
        >
          Retry Job <span class="visually-hidden">#{{ job.id }}</span>
        </button>
        <button
          v-if="canCancel(job)"
          type="button"
          class="button button-secondary"
          :aria-disabled="busy ? 'true' : undefined"
          @click="request('cancel', job, $event)"
        >
          Cancel Job <span class="visually-hidden">#{{ job.id }}</span>
        </button>
      </div>
    </li>
  </ul>
</template>

<style scoped>
.job-list {
  display: grid;
  gap: 0.75rem;
  margin: 1rem 0 0;
  padding: 0;
  list-style: none;
}

.job-row {
  display: grid;
  gap: 0.75rem;
  min-width: 0;
  padding: 1rem;
  border: 1px solid var(--border);
  border-radius: 0.45rem;
  background: var(--surface-sunken);
}

.job-heading {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.35rem 0.75rem;
}

.job-heading p {
  margin: 0;
}

.job-title {
  color: var(--text-strong);
  font-weight: 700;
}

.job-id {
  color: var(--muted);
}

.job-facts {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(10rem, 1fr));
  gap: 0.5rem 1rem;
  margin: 0;
}

.job-facts dt {
  color: var(--muted);
  font-size: 0.75rem;
  letter-spacing: 0.08em;
  text-transform: uppercase;
}

.job-facts dd {
  margin: 0.2rem 0 0;
  color: var(--text-strong);
  overflow-wrap: anywhere;
}

.job-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
}
</style>
