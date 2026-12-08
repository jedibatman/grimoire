<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, nextTick, ref, shallowRef, useTemplateRef, watch } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'

import { createCollectionCard, type ApiProblem } from '@/api'
import { normalize } from '@/shared/collectionUrlContext'
import { notify } from '@/shared/notices'
import { useUnsavedWork } from '@/shared/unsavedWork'

import CollectionCardForm, { type SaveMode } from './CollectionCardForm.vue'
import CollectionProblem from './CollectionProblem.vue'
import { catalogCreateValues, sameValues, summaryFromCatalogPrint, toWrite, type CardFormValues } from './formState'
import { conflictMessage } from './presentation'
import { emitProductEvent, savedGroup } from './productEvents'
import { catalogPrintQuery, useInvalidateCollection } from './queries'
import { packListQuery, reidentifiedEditQuery, withoutKeys } from './urlState'

/**
 * The print action on catalog detail pages (the print-action slot). Without a group to
 * re-identify, it opens the add-print dialog by adding `add_print` and `catalog_print_id` to the
 * address, so a reload keeps the dialog open; Escape and Cancel remove both. With
 * `return_to_card_id`, it returns to that group's edit form locked to this print.
 */
const props = withDefaults(
  defineProps<{
    printId: string
    pagePrintIds: readonly string[]
    /** The catalog's opened sets; save and add another needs one. */
    openedSets?: readonly string[]
  }>(),
  { openedSets: () => [] },
)

const route = useRoute()
const router = useRouter()
const invalidate = useInvalidateCollection()

const addPrintKeys = ['add_print', 'catalog_print_id'] as const
const context = computed(() => normalize(route.query, { pagePrintIds: props.pagePrintIds }))
const pack = computed(() => context.value.acquisition_context === 'pack')
const label = computed(() => (pack.value ? 'Add this pack card' : 'Add this print'))
const returnCardId = computed(() => context.value.return_to_card_id ?? null)

/** The print the dialog is open for: both keys valid, a print on this page, and no group to re-identify. */
const dialogPrintId = computed(() =>
  returnCardId.value === null && context.value.add_print !== undefined ? (context.value.catalog_print_id ?? null) : null,
)

// Add-print keys that cannot open the dialog leave the address.
watch(
  () => [route.query, dialogPrintId.value] as const,
  ([query, open]) => {
    if (open === null && addPrintKeys.some((key) => key in query)) {
      void router.replace({ query: withoutKeys(query, addPrintKeys) })
    }
  },
  { immediate: true },
)

const action = useTemplateRef<HTMLButtonElement>('action')
const dialog = useTemplateRef<HTMLDialogElement>('dialog')
const title = useTemplateRef<HTMLElement>('title')

function openDialog(): void {
  void router.replace({ query: { ...route.query, add_print: 'true', catalog_print_id: props.printId } })
}

function requestClose(): void {
  void router.replace({ query: withoutKeys(route.query, addPrintKeys) })
}

function returnFocus(): void {
  const target = action.value
  if (!target?.isConnected) {
    return
  }
  if (document.activeElement === target && !target.matches(':focus-visible')) {
    target.blur()
  }
  target.focus({ focusVisible: true })
}

// The address is the source of truth: the dialog follows it, including on a reload.
watch(
  dialogPrintId,
  async (open) => {
    await nextTick()
    const element = dialog.value
    if (!element) {
      return
    }
    if (open !== null && !element.open) {
      if (typeof element.showModal === 'function') {
        element.showModal()
      } else {
        element.setAttribute('open', '')
      }
      title.value?.focus()
    } else if (open === null && element.open) {
      if (typeof element.close === 'function') {
        element.close()
      } else {
        element.removeAttribute('open')
      }
      returnFocus()
    }
  },
  { immediate: true, flush: 'post' },
)

/** The dialog closed by itself (not through the address): bring the address along. */
function onClosed(): void {
  if (dialogPrintId.value !== null) {
    requestClose()
  }
}

const printRead = useQuery(() => ({
  ...catalogPrintQuery(dialogPrintId.value ?? ''),
  enabled: dialogPrintId.value !== null,
}))
const print = computed(() =>
  printRead.data.value?.ok && printRead.data.value.data.id === dialogPrintId.value
    ? summaryFromCatalogPrint(printRead.data.value.data)
    : null,
)
const printProblem = computed<{ problem: ApiProblem | null } | null>(() => {
  if (printRead.isError.value) {
    return { problem: null }
  }
  const outcome = printRead.data.value
  return outcome && !outcome.ok ? { problem: outcome.problem } : null
})

const values = ref<CardFormValues | null>(null)
const initial = shallowRef<CardFormValues | null>(null)
const errors = shallowRef<Readonly<Record<string, readonly string[]>>>({})
const summaryMessage = ref<string | null>(null)
const saving = ref(false)
const saveProblem = shallowRef<ApiProblem | null>(null)

// Each opening starts fresh: one copy, the print's default finish, near mint, no notes.
watch(
  print,
  (next) => {
    if (next === null) {
      values.value = null
      initial.value = null
      return
    }
    if (initial.value !== null && values.value !== null) {
      return
    }
    const start = catalogCreateValues(next)
    values.value = start
    initial.value = start
    errors.value = {}
    summaryMessage.value = null
    saveProblem.value = null
  },
  { immediate: true },
)
watch(dialogPrintId, () => {
  values.value = null
  initial.value = null
  if (print.value !== null) {
    const start = catalogCreateValues(print.value)
    values.value = start
    initial.value = start
  }
  errors.value = {}
  summaryMessage.value = null
  saveProblem.value = null
})

useUnsavedWork(
  () => dialogPrintId.value !== null && values.value !== null && initial.value !== null && !sameValues(values.value, initial.value),
)

const saveAndAddAnother = computed(() => pack.value && props.openedSets.length > 0 && print.value !== null)
const form = useTemplateRef<InstanceType<typeof CollectionCardForm>>('form')

async function save(mode: SaveMode): Promise<void> {
  const current = values.value
  if (saving.value || current === null || print.value === null) {
    return
  }
  saving.value = true
  errors.value = {}
  summaryMessage.value = null
  const outcome = await createCollectionCard(toWrite(current, print.value))
  saving.value = false

  if (outcome.ok) {
    // Saved: nothing is unsaved any more.
    initial.value = current
    const addAnother = mode === 'save_and_add_another' && saveAndAddAnother.value
    emitProductEvent({
      eventName: 'collection_card_created',
      surface: 'catalog_show',
      acquisitionContext: context.value.acquisition_context,
      metadata: { ...savedGroup(outcome.data.data), saveMode: addAnother ? 'save_and_add_another' : 'save' },
    })
    await invalidate()
    // Raised while the dialog is still open for a moment: the stack holds its timer until it closes.
    notify({
      tone: 'success',
      text: 'Card created successfully.',
      action: {
        kind: 'link',
        label: 'View In Collection',
        to: { name: 'collection-card', params: { id: outcome.data.data.id } },
      },
    })
    if (addAnother) {
      await router.push({ name: 'catalog', query: packListQuery(route.query) })
    } else {
      requestClose()
    }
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
    case 'collection-unavailable':
      saveProblem.value = outcome.problem
      return
    default:
      summaryMessage.value = 'The card could not be saved. Check your connection, then try again.'
  }
  await form.value?.focusSummary()
}
</script>

<template>
  <div class="print-action">
    <RouterLink
      v-if="returnCardId"
      class="button"
      :to="{ name: 'collection-edit', params: { id: returnCardId }, query: reidentifiedEditQuery(printId, context) }"
    >
      {{ label }}
    </RouterLink>
    <button
      v-else
      ref="action"
      type="button"
      class="button"
      aria-haspopup="dialog"
      @click="openDialog"
    >
      {{ label }}
    </button>
    <p
      v-if="pack"
      class="field-hint"
    >
      Save and add another returns to the filtered pack search with the opened set preserved and the
      typed card query cleared.
    </p>

    <dialog
      ref="dialog"
      class="add-print-dialog"
      aria-labelledby="add-print-title"
      @cancel.prevent="requestClose"
      @close="onClosed"
    >
      <div class="add-print-header">
        <div>
          <p class="eyebrow">
            {{ label }}
          </p>
          <h2
            id="add-print-title"
            ref="title"
            tabindex="-1"
          >
            {{ print?.name ?? 'Add To Collection' }}
          </h2>
          <p
            v-if="print"
            class="field-hint"
          >
            {{ print.setName }} • {{ print.setCode }} • #{{ print.collectorNumber }}
          </p>
        </div>
        <button
          type="button"
          class="button button-secondary"
          @click="requestClose"
        >
          Close
        </button>
      </div>

      <template v-if="dialogPrintId">
        <CollectionProblem
          v-if="saveProblem || printProblem"
          :problem="saveProblem ?? printProblem?.problem ?? null"
          :retryable="saveProblem === null"
          :retrying="printRead.isFetching.value"
          :level="3"
          :subject="saveProblem ? 'card' : 'print'"
          :back-link="false"
          @retry="printRead.refetch()"
        />
        <p
          v-else-if="!print || !values"
          class="field-hint"
          role="status"
        >
          Loading print…
        </p>
        <CollectionCardForm
          v-else
          ref="form"
          v-model:values="values"
          id-prefix="add-print"
          mode="catalog-create"
          :print="print"
          :errors="errors"
          :summary-message="summaryMessage"
          :saving="saving"
          :save-and-add-another="saveAndAddAnother"
          :heading-level="3"
          @submit="save"
          @cancel="requestClose"
        />
      </template>
    </dialog>
  </div>
</template>

<style scoped>
.print-action {
  display: grid;
  gap: var(--space-sm);
  margin-top: var(--space-lg);
}

.print-action > .button {
  justify-self: start;
  display: inline-flex;
  align-items: center;
  text-decoration: none;
}

.print-action > .field-hint {
  margin: 0;
  font-size: var(--type-sm);
}

.add-print-dialog {
  width: min(44rem, calc(100vw - 2rem));
  max-height: calc(100vh - 2rem);
  padding: var(--pad-overlay);
  overflow: auto;
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  color: var(--text);
  background: var(--surface-raised);
  box-shadow: var(--elevation-overlay);
}

.add-print-dialog::backdrop {
  background: var(--backdrop);
}

.add-print-header {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--space-lg);
}

.add-print-header h2 {
  margin: var(--space-xxs) 0;
  overflow-wrap: anywhere;
}

.add-print-header .field-hint {
  margin: 0;
}
</style>
