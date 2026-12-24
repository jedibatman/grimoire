<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, nextTick, onBeforeUnmount, ref, shallowRef, useTemplateRef, watch } from 'vue'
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
import CollectionConfirmDialog from './CollectionConfirmDialog.vue'
import CollectionProblem from './CollectionProblem.vue'
import {
  copiesRemoved,
  detailsChanged,
  editValues,
  keepChanges,
  manualCreateValues,
  sameValues,
  summaryFromCatalogPrint,
  summaryFromItem,
  toWrite,
  type CardFormValues,
  type PrintSummary,
} from './formState'
import { listReturn, rememberSavedCard } from './listReturn'
import {
  conflictMessage,
  entryContextCopy,
  entryContextTitles,
  formSubtitle,
  printChangedMessage,
  removeDetail,
  removeLabel,
  removeQuestion,
  savedMessage,
} from './presentation'
import { emitProductEvent, savedGroup } from './productEvents'
import {
  catalogPrintQuery,
  collectionItemQuery,
  useInvalidateCollection,
  useOwner,
  useReadCollectionItem,
} from './queries'
import { reidentifyQuery, sameQuery } from './urlState'

const route = useRoute()
const router = useRouter()
const owner = useOwner()
const invalidate = useInvalidateCollection()
const readItem = useReadCollectionItem()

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
const pageRoot = useTemplateRef<HTMLElement>('page-root')
const removeDialog = useTemplateRef<InstanceType<typeof CollectionConfirmDialog>>('remove-dialog')

/**
 * Counts the pages this form has been. Browser history can lead from one entry's form straight to
 * another's, which reuses this component, so a save compares it to tell whether the owner is still
 * where they pressed Save. Nothing of a save stays behind for the next page.
 */
let page = 0

/** The form starts once per group and print; a refetch on focus never overwrites edits. */
let startedFor: string | null = null
/** The visit it started in: the page, the owner, the entry, and the print chosen in the catalog. */
let startedIn: string | null = null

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
    const visit = [page, owner.value, card.value?.id, params.value.catalog_print_id].join(' ')
    // Another window changed the entry's print, so what the owner typed here still counts. A print
    // they chose themselves, or another entry, starts afresh.
    const printChangedElsewhere = visit === startedIn
    startedIn = visit
    const start =
      editing.value && card.value
        ? editValues(card.value, print.value, chosenPrintId.value !== null)
        : manualCreateValues(params.value.game ?? null)
    values.value = printChangedElsewhere ? keepChanges(values.value, initial.value, start, print.value) : start
    initial.value = start
    // An open dialog asked about the form as it was.
    if (printChangedElsewhere && removeDialog.value?.close()) {
      void showPrintChanged()
    }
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

/** The list this entry was opened from, else the plain list. */
const backTo = computed(() => listReturn(owner.value, id.value ?? ''))

function afterEdit(saved: CollectionCardSummary): RouteLocationRaw {
  return returnTo.value === 'show' ? { name: 'collection-card', params: { id: saved.id } } : backTo.value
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
    : backTo.value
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

/** The request a save sends now. */
const write = computed(() => toWrite(values.value, print.value))
/** How many copies that request removes, by the entry's count as last read, not as the form opened. */
const removed = computed(() =>
  editing.value && card.value ? copiesRemoved(write.value.quantity, card.value.copy_count) : 0,
)
/** The confirmation's text. It follows the item query, so it stays true while the dialog is open. */
const removal = computed(() =>
  card.value && removed.value > 0
    ? {
        question: removeQuestion(card.value.name, card.value.copy_count, removed.value),
        detail: removeDetail(card.value.copy_count - removed.value, removed.value, detailsChanged(write.value, card.value)),
        confirmLabel: removeLabel(removed.value),
      }
    : { question: '', detail: '', confirmLabel: '' },
)

// A refetch can leave nothing to remove while the dialog is open; the owner then saves again.
watch(removed, (count) => {
  if (count === 0) {
    removeDialog.value?.close()
  }
})

// A new page: see `page`.
watch(
  () => route.path,
  () => {
    page += 1
    saving.value = false
    saved.value = false
    errors.value = {}
    summaryMessage.value = null
    saveProblem.value = null
  },
  { flush: 'sync' },
)
onBeforeUnmount(() => {
  page += 1
})

/** The control that has focus. Safari leaves focus on the page body when a button is clicked. */
function focusedControl(): HTMLElement | null {
  const active = document.activeElement
  const control = active === document.body ? pageRoot.value?.querySelector('button[type="submit"]') : active
  return control instanceof HTMLElement ? control : null
}

/**
 * Every save from the form starts here. An edit reads the entry again and decides from that
 * answer: one that removes copies asks first, any other is sent.
 */
async function save(mode: SaveMode): Promise<void> {
  if (saving.value) {
    return
  }
  if (!editing.value || id.value === null) {
    await send(mode)
    return
  }
  const from = page
  const sender = owner.value
  const formPrint = print.value?.id
  const entryPrint = card.value?.catalog_print_id
  const chosen = params.value.catalog_print_id
  saving.value = true
  errors.value = {}
  summaryMessage.value = null
  const read = await readItem(sender, id.value)
  // An answer with another print starts the form again on this tick.
  await nextTick()
  if (page !== from) {
    return
  }
  saving.value = false
  // Another user signed in, or the owner chose another print: this save is no longer wanted.
  if (read === null || owner.value !== sender || params.value.catalog_print_id !== chosen) {
    return
  }
  if (!read.ok) {
    await showSaveProblem(read.problem)
    return
  }
  // The form now shows another print, or is loading one: the owner has not seen what would be sent.
  if (!ready.value || print.value?.id !== formPrint) {
    if (card.value?.catalog_print_id !== entryPrint) {
      await showPrintChanged()
    }
    return
  }
  if (removed.value > 0) {
    // The control that has focus now: the owner may have moved on while the entry was read.
    removeDialog.value?.open(focusedControl())
    return
  }
  await send(mode)
}

/** The owner chose the button that names the copies removed. */
function confirmRemoval(): void {
  if (saving.value || removed.value === 0) {
    return
  }
  // Closed first, so a failed save shows in the form's own summary.
  removeDialog.value?.close()
  void send('save')
}

async function send(mode: SaveMode): Promise<void> {
  saving.value = true
  errors.value = {}
  summaryMessage.value = null
  // Read before the request: the refetch after a save changes the count, and the owner may leave the page.
  const body = write.value
  const removedCopies = removed.value
  const edited = editing.value
  const from = page
  const sender = owner.value
  const outcome = edited && id.value ? await updateCollectionCard(id.value, body) : await createGroup(body)
  // Another user signed in before the answer: it names the first one's card, so it goes nowhere.
  if (owner.value !== sender) {
    return
  }
  if (page === from) {
    // A saved form stays busy until the page changes, so a second press cannot save again.
    saving.value = outcome.ok
    saved.value = outcome.ok
  }

  if (outcome.ok) {
    if (edited) {
      rememberSavedCard(sender, outcome.data)
    }
    const acquisitionContext = params.value.acquisition_context
    emitProductEvent(
      edited
        ? { eventName: 'repeat_maintenance_saved', surface: 'card_form', acquisitionContext, metadata: savedGroup(outcome.data) }
        : {
            eventName: 'collection_card_created',
            surface: 'card_form',
            acquisitionContext,
            metadata: { ...savedGroup(outcome.data), saveMode: mode },
          },
    )
    try {
      await invalidate()
      if (owner.value !== sender) {
        return
      }
      notify(
        edited
          ? { tone: 'success', text: savedMessage(outcome.data, body.quantity ?? outcome.data.copy_count, removedCopies) }
          : {
              tone: 'success',
              text: 'Card created successfully.',
              action: { kind: 'link', label: 'View Card', to: { name: 'collection-card', params: { id: outcome.data.id } } },
            },
      )
      if (!edited) {
        await router.push({ name: 'collection' })
      } else if (page === from) {
        // An owner who cancelled or went elsewhere before the answer stays there.
        await router.push(afterEdit(outcome.data))
      }
    } finally {
      if (page === from) {
        saving.value = false
      }
    }
    return
  }
  if (page === from) {
    await showSaveProblem(outcome.problem)
  }
}

/** Shows why nothing was saved: in the form's summary, or in place of a form that cannot be saved. */
async function showSaveProblem(failure: ApiProblem): Promise<void> {
  switch (failure.kind) {
    case 'validation':
      errors.value = failure.errors
      if (Object.keys(failure.errors).length === 0) {
        summaryMessage.value = 'The card could not be saved. Check the form and try again.'
      }
      break
    case 'collection-conflict':
      summaryMessage.value = conflictMessage
      break
    case 'not-found':
    case 'collection-unavailable':
      saveProblem.value = failure
      return
    default:
      summaryMessage.value = 'The card could not be saved. Check your connection, then try again.'
  }
  await form.value?.focusSummary()
}

/** Says that nothing was saved because the entry's print changed, once the form shows the new one. */
async function showPrintChanged(): Promise<void> {
  summaryMessage.value = printChangedMessage
  if (form.value) {
    await form.value.focusSummary()
  } else {
    // The form is loading the print the address names.
    watch(form, (shown) => void shown?.focusSummary(), { once: true })
  }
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
      <!-- Until the form shows, whether the card has a print is not known. -->
      <p
        v-if="ready"
        class="lede"
      >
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
      :back-to="backTo"
      @retry="problem.retry?.()"
    />

    <template v-else-if="ready">
      <div
        v-if="context"
        class="entry-context"
      >
        <p class="eyebrow">
          Adding Cards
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
        :copies="card?.copy_count ?? 0"
        :errors="errors"
        :summary-message="summaryMessage"
        :saving="saving"
        :change-print-to="changePrintTo"
        :cancel-to="cancelTo"
        @submit="save"
      />

      <CollectionConfirmDialog
        v-if="editing"
        ref="remove-dialog"
        :question="removal.question"
        :detail="removal.detail"
        :confirm-label="removal.confirmLabel"
        cancel-label="Keep Editing"
        :message="null"
        :busy="saving"
        @confirm="confirmRemoval"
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
