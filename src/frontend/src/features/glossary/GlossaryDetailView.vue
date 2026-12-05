<script setup lang="ts">
import { computed, useTemplateRef, watch } from 'vue'
import { RouterLink, useRoute, type RouteLocationRaw } from 'vue-router'

import { useFocusRecovery } from '@/shared/focusRecovery'

import ExampleCards from './ExampleCards.vue'
import GlossaryProblem from './GlossaryProblem.vue'
import MechanicStatusBadge from './MechanicStatusBadge.vue'
import RuleTextList from './RuleTextList.vue'
import {
  coverageText,
  editionText,
  engineStatusExplanations,
  kindLabels,
  parserRecognitionLabels,
  rulesStateCopy,
} from './presentation'
import { parseGlossaryQuery, toGlossaryQuery } from './urlState'
import { useMechanic } from './useGlossary'

const route = useRoute()

const id = computed(() => {
  const raw = route.params['id']
  return typeof raw === 'string' ? raw : ''
})
// The list's search, carried here so Back To The Glossary restores it.
const backTo = computed<RouteLocationRaw>(() => ({ name: 'glossary', query: toGlossaryQuery(parseGlossaryQuery(route.query)) }))

const { data, isError, isFetching, isPending, refetch } = useMechanic(id)

const detail = computed(() => (data.value?.ok ? data.value.data : null))
const mechanic = computed(() => detail.value?.data ?? null)
const problem = computed(() => (data.value && !data.value.ok ? data.value.problem : null))
/** A `404` that carries a rules state other than `available` shows that state, not "not found". */
const rulesState = computed(() => {
  const found = problem.value
  return found?.kind === 'mechanic-not-found' && found.rulesState !== 'available' ? found.rulesState : null
})
const showProblem = computed(() => isError.value || problem.value !== null)
const coverageAvailable = computed(() => detail.value?.meta.coverage.state === 'available')
const edition = computed(() => (detail.value ? editionText(detail.value.meta.rules) : null))

watch(
  mechanic,
  (current) => {
    if (current) {
      document.title = `${current.name} · Glossary · Grimoire`
    }
  },
  { immediate: true },
)

const statusText = computed(() => {
  if (isPending.value) {
    return 'Loading the mechanic. The first read after a catalog import can take a moment while coverage counts are prepared.'
  }
  if (rulesState.value !== null) {
    return `${rulesStateCopy[rulesState.value].heading}.`
  }
  if (showProblem.value) {
    return isFetching.value ? 'Checking the glossary again…' : 'The mechanic could not be shown.'
  }
  return mechanic.value ? `Showing ${mechanic.value.name}.` : ''
})

const page = useTemplateRef<HTMLElement>('page')
const heading = useTemplateRef<HTMLElement>('heading')
// Retry replaces the panel that holds it; send focus to the page heading.
useFocusRecovery(() => [isPending.value, showProblem.value, mechanic.value], page, heading)
</script>

<template>
  <section
    ref="page"
    class="catalog-page glossary-page"
    aria-labelledby="mechanic-title"
  >
    <p class="back-link">
      <RouterLink
        class="text-link"
        :to="backTo"
      >
        Back To The Glossary
      </RouterLink>
    </p>

    <header>
      <h1
        id="mechanic-title"
        ref="heading"
        class="catalog-title"
        tabindex="-1"
      >
        {{ mechanic?.name ?? 'Glossary' }}
      </h1>
    </header>

    <p
      class="catalog-status"
      role="status"
      aria-live="polite"
      data-testid="glossary-status"
    >
      {{ statusText }}
    </p>

    <GlossaryProblem
      v-if="rulesState !== null"
      :rules-state="rulesState"
      :retrying="isFetching"
      @retry="refetch()"
    />
    <GlossaryProblem
      v-else-if="!isPending && showProblem"
      :problem="isError ? null : problem"
      :retrying="isFetching"
      :back-to="backTo"
      @retry="refetch()"
    />

    <template v-else-if="mechanic">
      <dl class="mechanic-facts">
        <div>
          <dt>Kind</dt>
          <dd>{{ kindLabels[mechanic.kind] }}</dd>
        </div>
        <div>
          <dt>Rule</dt>
          <dd class="wrap">
            {{ mechanic.rule_number }}
          </dd>
        </div>
        <div v-if="edition">
          <dt>Edition</dt>
          <dd class="wrap">
            {{ edition }}
          </dd>
        </div>
      </dl>

      <section
        class="detail-section"
        aria-labelledby="engine-support-title"
      >
        <h2 id="engine-support-title">
          Engine Support
        </h2>
        <p>
          <MechanicStatusBadge :status="mechanic.engine_status" />
        </p>
        <p data-testid="engine-status-explanation">
          {{ engineStatusExplanations[mechanic.engine_status] }}
        </p>
        <h3>Card Parser</h3>
        <p>{{ parserRecognitionLabels[mechanic.parser_recognition] }}</p>
        <h3>Capabilities</h3>
        <ul
          v-if="mechanic.capabilities.length > 0"
          class="capabilities"
        >
          <li
            v-for="capability in mechanic.capabilities"
            :key="capability.id"
          >
            <code class="wrap">{{ capability.id }}</code>: {{ capability.present ? 'Present' : 'Missing' }}
          </li>
        </ul>
        <p v-else>
          No engine capability is tied to this mechanic.
        </p>
      </section>

      <section
        class="detail-section"
        aria-labelledby="coverage-title"
      >
        <h2 id="coverage-title">
          Coverage
        </h2>
        <p class="coverage">
          {{ coverageText(mechanic.coverage, coverageAvailable) }}
        </p>
        <p class="hint">
          Commander-legal cards with this keyword, and how many of them the rules engine covers.
        </p>
      </section>

      <section
        class="detail-section"
        aria-labelledby="rules-title"
      >
        <h2 id="rules-title">
          Rules
        </h2>
        <RuleTextList
          v-if="mechanic.rules.length > 0"
          :rules="mechanic.rules"
        />
        <p v-else>
          This mechanic has no rule text in the loaded edition.
        </p>
      </section>

      <section
        class="detail-section"
        aria-labelledby="example-cards-title"
      >
        <h2 id="example-cards-title">
          Example Cards
        </h2>
        <ExampleCards
          :examples="mechanic.examples"
          :catalog-keywords="mechanic.catalog_keywords"
        />
      </section>
    </template>
  </section>
</template>

<style scoped>
.back-link {
  margin: 0 0 var(--space-lg);
}

.back-link .text-link {
  display: inline-flex;
  min-height: var(--control-height);
  align-items: center;
  margin-top: 0;
}

.catalog-title {
  overflow-wrap: anywhere;
}

.mechanic-facts {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 12rem), 1fr));
  gap: var(--space-md) var(--space-xxl);
  margin: var(--space-xxl) 0 0;
}

.mechanic-facts div {
  min-width: 0;
}

.mechanic-facts dt {
  color: var(--muted);
  font-size: var(--type-xs);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}

.mechanic-facts dd {
  margin: var(--space-xxs) 0 0;
}

.wrap {
  overflow-wrap: anywhere;
}

.detail-section {
  margin-top: var(--space-section);
}

.detail-section p {
  max-width: 70ch;
  line-height: var(--leading-body);
  overflow-wrap: anywhere;
}

.capabilities {
  display: grid;
  gap: var(--space-xs);
  margin: 0;
  padding: 0;
  list-style: none;
}

.capabilities li {
  min-width: 0;
  overflow-wrap: anywhere;
}

.coverage {
  font-weight: var(--weight-strong);
}

.hint {
  color: var(--muted);
}
</style>
