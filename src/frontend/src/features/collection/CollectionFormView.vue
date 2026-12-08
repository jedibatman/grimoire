<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, ref, shallowRef, useTemplateRef, watch } from 'vue'
import { useRoute, useRouter, type RouteLocationRaw } from 'vue-router'

import {
  createCollectionCard,
  updateCollectionCard,
  type ApiOutcome,
  type ApiProblem,
  type CollectionCardSummary,
  type CollectionCardWrite,
} from '@/api'
import { announce } from '@/shared/announcer'
import { normalizeCollectionQuery, normalizeUuid } from '@/shared/collectionUrlContext'
import { useFocusRecovery } from '@/shared/focusRecovery'
import { notify } from '@/shared/notices'
import { useUnsavedWork } from '@/shared/unsavedWork'

import CollectionCardForm, { type SaveMode } from './CollectionCardForm.vue'
import CollectionProblem from './CollectionProblem.vue'
import {
  editValues,
  manualCreateValues,
  sameValues,
  summaryFromCatalogPrint,
  summaryFromItem,
  toWrite,
  type CardFormValues,
  type PrintSummary,
} from './formState'
import { conflictMessage, entryContextCopy, entryContextTitles, formSubtitle } from './presentation'
import { emitProductEvent, savedGroup } from './productEvents'
import { catalogPrintQuery, collectionItemQuery, useInvalidateCollection, useOwner } from './queries'
import { reidentifyQuery, sameQuery } from './urlState'

const route = useRoute()
const router = useRouter()
const owner = useOwner()
const invalidate = useInvalidateCollection()

const editing = computed(() => route.name === 'collection-edit')
const routeName = computed(() => (editing.value ? 'collection-edit' : 'collection-new'))
const rawId = computed(() => String(route.params['id'] ?? ''))
const id = computed(() => (editing.value ? normalizeUuid(rawId.value) : null))
const params = computed(() => normalizeCollectionQuery(route.query, editing.value ? 'edit' : 'new'))

// Keep the address canonical: unsupported values and unknown parameters are dropped.
watch(
  () => route.query,
  (query) => {
    if (route.name === routeName.value && !sameQuery(query, params.value)) {
      void router.replace({ name: routeName.value, params: route.params, query: params.value })
    }
  },
  { immediate: true },
)

const item = useQuery(() => ({
  ...collectionItemQuery(owner.value, id.value ?? ''),
  enabled: editing.value && owner.value !== '' && id.value !== null,
}))
const card = computed<CollectionCardSummary | null>(() => (item.data.value?.ok ? item.data.value.data.data : null))

/** A print chosen in the catalog for this group, when it differs from the group's own print. */
const chosenPrintId = computed(() => {
  const chosen = params.value.catalog_print_id
  return chosen !== undefined && card.value !== null && chosen !== card.value.catalog_print_id ? chosen : null
})
const chosenPrint = useQuery(() => ({
  ...catalogPrintQuery(chosenPrintId.value ?? ''),
  enabled: chosenPrintId.value !== null,
}))

const notFound: ApiProblem = { kind: 'not-found', status: 404, title: null, traceId: null }
/** A save that answered not found or unavailable replaces the form. */
const saveProblem = shallowRef<ApiProblem | null>(null)

interface FormProblem {
  problem: ApiProblem | null
  retry: (() => void) | null
  /** `print` when the catalog print chosen for this group could not be read. */
  subject?: 'print'
}

const problem = computed<FormProblem | null>(() => {
  if (saveProblem.value) {
    return { problem: saveProblem.value, retry: null }
  }
  if (!editing.value) {
    return null
  }
  if (id.value === null) {
    return { problem: notFound, retry: null }
  }
  if (item.isError.value) {
    return { problem: null, retry: () => void item.refetch() }
  }
  if (item.data.value && !item.data.value.ok) {
    return { problem: item.data.value.problem, retry: () => void item.refetch() }
  }
  if (chosenPrintId.value !== null) {
    if (chosenPrint.isError.value) {
      return { problem: null, retry: () => void chosenPrint.refetch() }
    }
    const outcome = chosenPrint.data.value
    if (outcome && !outcome.ok) {
      // A missing print stays missing, so it is not retried.
      return outcome.problem.kind === 'not-found'
        ? { problem: outcome.problem, retry: null, subject: 'print' }
        : { problem: outcome.problem, retry: () => void chosenPrint.refetch(), subject: 'print' }
    }
  }
  return null
})

const print = computed<PrintSummary | null>(() => {
  if (chosenPrintId.value !== null) {
    const outcome = chosenPrint.data.value
    return outcome?.ok ? summaryFromCatalogPrint(outcome.data) : null
  }
  const loaded = item.data.value
  return loaded?.ok && loaded.data.print ? summaryFromItem(loaded.data.data, loaded.data.print) : null
})

/** An MTG group with no print and no chosen print goes back to the catalog to choose one. */
const needsReidentification = computed(
  () => card.value !== null && card.value.game === 'mtg' && card.value.catalog_print_id === null && params.value.catalog_print_id === undefined,
)

watch(
  needsReidentification,
  async (needed) => {
    if (!needed || card.value === null) {
      return
    }
    // A history replace, so Back from the catalog does not land here and redirect again.
    await router.replace({
      name: 'catalog',
      query: reidentifyQuery(card.value, params.value.return_to, params.value.acquisition_context),
    })
    void announce('Select the matching print before editing that MTG entry.')
  },
  { immediate: true },
)

const ready = computed(() => {
  if (problem.value !== null || needsReidentification.value) {
    return false
  }
  if (!editing.value) {
    return true
  }
  return card.value !== null && (chosenPrintId.value === null || print.value !== null)
})

const values = ref<CardFormValues>(manualCreateValues(params.value.game ?? null))
const initial = shallowRef<CardFormValues>(values.value)
/** The form starts once per group and print; a refetch on focus never overwrites edits. */
let startedFor: string | null = null

watch(
  [ready, card, print],
  () => {
    if (!ready.value) {
      return
    }
    const key = editing.value ? `${card.value?.id ?? ''}:${print.value?.id ?? ''}` : 'new'
    if (key === startedFor) {
      return
    }
    startedFor = key
    const start =
      editing.value && card.value
        ? editValues(card.value, print.value, chosenPrintId.value !== null)
        : manualCreateValues(params.value.game ?? null)
    values.value = start
    initial.value = start
  },
  { immediate: true },
)

const saved = ref(false)
useUnsavedWork(() => ready.value && !saved.value && !sameValues(values.value, initial.value))

const errors = shallowRef<Readonly<Record<string, readonly string[]>>>({})
const summaryMessage = ref<string | null>(null)
const saving = ref(false)
const form = useTemplateRef<InstanceType<typeof CollectionCardForm>>('form')

const returnTo = computed(() => params.value.return_to ?? 'index')

function afterEdit(saved: CollectionCardSummary): RouteLocationRaw {
  return returnTo.value === 'show' ? { name: 'collection-card', params: { id: saved.id } } : { name: 'collection' }
}

/**
 * The pack context cancels to the catalog list first, on both forms.
 * Its `q` and `sets` never reach here, because these routes drop them from the address.
 */
const cancelTo = computed<RouteLocationRaw>(() => {
  if (params.value.acquisition_context === 'pack') {
    return { name: 'catalog', query: { acquisition_context: 'pack' } }
  }
  return editing.value && returnTo.value === 'show' && id.value
    ? { name: 'collection-card', params: { id: id.value } }
    : { name: 'collection' }
})

const changePrintTo = computed<RouteLocationRaw | null>(() =>
  editing.value && card.value && print.value
    ? { name: 'catalog', query: reidentifyQuery(card.value, returnTo.value, params.value.acquisition_context) }
    : null,
)

/** Creates the copies and answers the resulting group, as an update answers it. */
async function createGroup(body: CollectionCardWrite): Promise<ApiOutcome<CollectionCardSummary>> {
  const created = await createCollectionCard(body)
  return created.ok ? { ok: true, data: created.data.data } : created
}

async function save(mode: SaveMode): Promise<void> {
  if (saving.value) {
    return
  }
  saving.value = true
  errors.value = {}
  summaryMessage.value = null
  const body = toWrite(values.value, print.value)
  const outcome = editing.value && id.value ? await updateCollectionCard(id.value, body) : await createGroup(body)
  saving.value = false

  if (outcome.ok) {
    saved.value = true
    const acquisitionContext = params.value.acquisition_context
    emitProductEvent(
      editing.value
        ? { eventName: 'repeat_maintenance_saved', surface: 'card_form', acquisitionContext, metadata: savedGroup(outcome.data) }
        : {
            eventName: 'collection_card_created',
            surface: 'card_form',
            acquisitionContext,
            metadata: { ...savedGroup(outcome.data), saveMode: mode },
          },
    )
    await invalidate()
    notify(
      editing.value
        ? { tone: 'success', text: 'Card updated successfully.' }
        : {
            tone: 'success',
            text: 'Card created successfully.',
            action: { kind: 'link', label: 'View Card', to: { name: 'collection-card', params: { id: outcome.data.id } } },
          },
    )
    await router.push(editing.value ? afterEdit(outcome.data) : { name: 'collection' })
    return
  }
  switch (outcome.problem.kind) {
    case 'validation':
      errors.value = outcome.problem.errors
      if (Object.keys(outcome.problem.errors).length === 0) {
        summaryMessage.value = 'The card could not be saved. Check the form and try again.'
      }
      break
    case 'collection-conflict':
      summaryMessage.value = conflictMessage
      break
    case 'not-found':
    case 'collection-unavailable':
      saveProblem.value = outcome.problem
      return
    default:
      summaryMessage.value = 'The card could not be saved. Check your connection, then try again.'
  }
  await form.value?.focusSummary()
}

const title = computed(() => (editing.value ? 'Edit Card' : 'New Card'))
const context = computed(() => params.value.acquisition_context ?? null)
const subtitle = computed(() =>
  formSubtitle({ context: context.value, hasPrint: print.value !== null, editing: editing.value }),
)
const notFoundHeading = computed(() => (problem.value?.subject === 'print' ? 'Print Not Found' : 'Card Not Found'))
const statusText = computed(() => {
  if (problem.value) {
    return problem.value.subject === 'print' ? 'The print could not be shown.' : 'The card could not be shown.'
  }
  return ready.value ? '' : 'Loading card…'
})

const pageRoot = useTemplateRef<HTMLElement>('page-root')
const heading = useTemplateRef<HTMLElement>('heading')
useFocusRecovery(() => [problem.value, ready.value], pageRoot, heading)
</script>

<template>
  <section
    ref="page-root"
    class="collection-page"
    aria-labelledby="collection-form-title"
  >
    <header class="collection-header">
      <h1
        id="collection-form-title"
        ref="heading"
        tabindex="-1"
      >
        {{ problem?.problem?.kind === 'not-found' ? notFoundHeading : title }}
      </h1>
      <p class="lede">
        {{ subtitle }}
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
      v-if="problem"
      :problem="problem.problem"
      :retryable="problem.retry !== null"
      :retrying="item.isFetching.value || chosenPrint.isFetching.value"
      :subject="problem.subject ?? 'card'"
      @retry="problem.retry?.()"
    />

    <template v-else-if="ready">
      <div
        v-if="context"
        class="entry-context"
      >
        <p class="eyebrow">
          Collection entry context
        </p>
        <h2>{{ entryContextTitles[context] }}</h2>
        <p>{{ entryContextCopy[context] }}</p>
      </div>

      <CollectionCardForm
        ref="form"
        v-model:values="values"
        id-prefix="card"
        :mode="editing ? 'edit' : 'manual-create'"
        :print="print"
        :keep-unknown="editing && card?.finish === 'unknown'"
        :errors="errors"
        :summary-message="summaryMessage"
        :saving="saving"
        :change-print-to="changePrintTo"
        :cancel-to="cancelTo"
        @submit="save"
      />
    </template>
  </section>
</template>

<style scoped>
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

.entry-context {
  max-width: var(--width-form);
  margin-top: var(--space-xxl);
  padding: var(--space-lg) var(--space-xl);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--surface);
}

.entry-context h2 {
  margin: var(--space-xxs) 0 0;
  font-size: var(--type-md);
}

.entry-context p:last-child {
  margin-bottom: 0;
  color: var(--muted);
}
</style>
