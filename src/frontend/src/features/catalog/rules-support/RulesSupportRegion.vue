<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, onBeforeUnmount, onMounted, ref, useTemplateRef } from 'vue'

import { useFocusRecovery } from '@/shared/focusRecovery'

import { assessmentSentence, outcomeLabels, reasonId, rulesText, tierLabels, unavailableCopy } from './presentation'
import { rulesSupportCardQuery } from './queries'

const props = defineProps<{ cardId: string }>()

// Shares the detail view's read, which starts beside the card; mounting adds no request.
const query = useQuery(() => ({ ...rulesSupportCardQuery(props.cardId), refetchOnMount: false }))

const support = computed(() => (query.data.value?.ok ? query.data.value.data : null))
const loading = computed(() => query.data.value === undefined && !query.isError.value)
const problem = computed(() => (query.data.value && !query.data.value.ok ? query.data.value.problem : null))
const failed = computed(() => query.isError.value || problem.value !== null)
const unavailable = computed(() =>
  problem.value?.kind === 'rules-support-unavailable' ? unavailableCopy(problem.value.reason) : null,
)
/** Only a current card shows its outcome and reasons; stale and not-assessed cards get a fixed explanation. */
const problemHeading = computed(() => unavailable.value?.heading ?? 'Engine Coverage Not Loaded')
const current = computed(() => support.value?.assessment === 'current')
const multiFace = computed(() => (support.value?.faces.length ?? 0) > 1)

const region = useTemplateRef<HTMLElement>('region')
// A successful retry replaces the button that held focus; keep focus in the region.
useFocusRecovery(() => [loading.value, failed.value, support.value], region, region)

// Screen readers announce changes to a live region, not the text it is created with. The read often
// settles before the region mounts, so the status element mounts empty and is filled a task later.
const announcing = ref(false)
let announceTimer: number | undefined
onMounted(() => {
  announceTimer = window.setTimeout(() => {
    announcing.value = true
  }, 0)
})
onBeforeUnmount(() => window.clearTimeout(announceTimer))

function retry(): void {
  void query.refetch()
}
</script>

<template>
  <section
    id="rules-support"
    ref="region"
    class="rules-support"
    aria-labelledby="rules-support-title"
    tabindex="-1"
    :aria-busy="loading || query.isFetching.value ? 'true' : 'false'"
  >
    <h2 id="rules-support-title">
      Engine Coverage
    </h2>

    <!-- A live region from the start, so loading, a failure, and a failed retry are all announced. -->
    <div
      class="region-status"
      role="status"
    >
      <p
        v-if="announcing && loading"
        class="muted"
      >
        Loading engine coverage…
      </p>
      <p
        v-else-if="announcing && failed"
        class="problem-heading"
      >
        {{ query.isFetching.value ? 'Checking engine coverage again…' : problemHeading }}
      </p>
    </div>

    <div
      v-if="!loading && failed"
      class="region-problem"
    >
      <p>{{ unavailable ? unavailable.body : 'Engine coverage for this card could not be loaded. The rest of the page is unaffected.' }}</p>
      <button
        v-if="!unavailable || unavailable.retry"
        type="button"
        class="button"
        :aria-busy="query.isFetching.value"
        @click="retry"
      >
        {{ query.isFetching.value ? 'Checking…' : 'Retry' }}
      </button>
    </div>

    <template v-if="!loading && !failed && support">
      <p class="assessment">
        {{ assessmentSentence(support) }}
      </p>
      <dl class="support-facts">
        <div>
          <dt>Tier</dt>
          <dd :data-tier="support.tier">
            {{ tierLabels[support.tier] }}
          </dd>
        </div>
        <div v-if="current && support.outcome">
          <dt>Parser outcome</dt>
          <dd>{{ outcomeLabels[support.outcome] }}</dd>
        </div>
        <div v-if="current && support.catalog_blocker">
          <dt>Catalog blocker</dt>
          <dd>{{ support.catalog_blocker.label }}</dd>
        </div>
        <div>
          <dt>Parser version</dt>
          <dd>{{ support.provenance.parser_version }}</dd>
        </div>
      </dl>

      <template v-if="current">
        <div
          v-if="support.tier_reasons.length > 0"
          class="support-group"
        >
          <h3 id="rules-support-tier-reasons-title">
            Tier Reasons
          </h3>
          <ul class="reason-list">
            <li
              v-for="reason in support.tier_reasons"
              :key="reason.code"
            >
              {{ reason.label }}<span
                v-if="reason.detail"
                class="detail"
              >: {{ reason.detail }}</span>
            </li>
          </ul>
        </div>

        <div
          v-if="support.blockers.length > 0"
          class="support-group"
        >
          <h3 id="rules-support-blockers-title">
            Blockers
          </h3>
          <ul class="reason-list">
            <li
              v-for="blocker in support.blockers"
              :key="blocker.key"
            >
              {{ blocker.label }}<span
                v-if="rulesText(blocker.rules)"
                class="detail"
              > ({{ rulesText(blocker.rules) }})</span>
            </li>
          </ul>
        </div>

        <div
          v-for="face in support.faces"
          :key="face.index"
          class="support-group"
        >
          <h3 :id="`rules-support-title-face-${face.index}`">
            {{ multiFace ? (face.name ?? `Face ${face.index + 1}`) : 'Reasons' }}
          </h3>
          <ol
            v-if="face.reasons.length > 0"
            class="reason-list"
          >
            <li
              v-for="(reason, position) in face.reasons"
              :id="reasonId(face.index, position)"
              :key="position"
            >
              <span class="reason-label">{{ reason.label }}</span>
              <span
                v-if="reason.capability_label ?? reason.capability"
                class="detail"
              >: {{ reason.capability_label ?? reason.capability }}</span>
              <span
                v-else-if="reason.detail"
                class="detail"
              >: {{ reason.detail }}</span>
              <q
                v-if="reason.excerpt"
                class="excerpt"
              >{{ reason.excerpt }}</q>
            </li>
          </ol>
          <p
            v-else
            class="muted"
          >
            No reasons recorded{{ multiFace ? ' for this face' : '' }}.
          </p>
        </div>
      </template>
    </template>
  </section>
</template>

<style scoped>
.rules-support {
  min-width: 0;
  margin-top: var(--space-xxl);
  padding: var(--pad-panel);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
  overflow-wrap: anywhere;
}

.rules-support:focus-visible {
  outline-offset: var(--focus-offset);
}

.support-group {
  margin-top: var(--space-xl);
}

.rules-support h3 {
  margin: 0 0 var(--space-sm);
}

.muted {
  color: var(--muted);
}

.assessment {
  max-width: 70ch;
  line-height: var(--leading-body);
}

.support-facts {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 12rem), 1fr));
  gap: var(--space-md) var(--space-xxl);
  margin: var(--space-lg) 0 0;
}

.support-facts dt {
  color: var(--muted);
  font-size: var(--type-xs);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.support-facts dd {
  margin: var(--space-xxs) 0 0;
  font-weight: var(--weight-label);
}

.reason-list {
  display: grid;
  gap: var(--space-sm);
  margin: 0;
  padding-inline-start: var(--space-xl);
  line-height: var(--leading-snug);
}

.reason-label {
  font-weight: var(--weight-label);
}

.detail {
  color: var(--muted);
}

.excerpt {
  display: block;
  margin-top: var(--space-xxs);
  padding-inline-start: var(--space-md);
  border-inline-start: 2px solid var(--border);
  font-style: italic;
}

.region-status p {
  margin-bottom: 0;
}

.region-problem p {
  max-width: var(--measure);
  color: var(--muted);
  line-height: var(--leading-body);
}

.region-status .problem-heading {
  color: var(--text-strong);
  font-weight: var(--weight-strong);
}
</style>
