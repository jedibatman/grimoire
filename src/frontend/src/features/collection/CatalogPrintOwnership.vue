<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query'
import { computed, ref } from 'vue'
import { useRoute } from 'vue-router'

import { listCatalogCardPrints, type CatalogPrint } from '@/api'
import { normalize } from '@/shared/collectionUrlContext'
import { notices, notify, type NoticeOptions } from '@/shared/notices'
import { formatCount } from '@/shared/numbers'
import { useOwner } from '@/shared/ownerQueries'

import { useAddOne, type AddedEntry } from './addOne'
import { summaryFromCatalogPrint } from './formState'
import OwnedCount from './OwnedCount.vue'
import { printCopies, useOwnedCounts } from './ownedCounts'

/**
 * The print-extras slot: the owner's copies of one catalog print and Add One, which saves one
 * Near Mint copy in the print's default finish and offers an exact Undo in a notice. It shows
 * nothing while the count or the print is unknown.
 */
const props = defineProps<{
  printId: string
  oracleCardId: string
  name: string
}>()

/** One key for every Add One notice: a second Add One replaces the first one's Undo. */
const noticeKey = 'collection-add-one'

const route = useRoute()
const owner = useOwner()
const counts = useOwnedCounts(() => props.oracleCardId)
const { addOneCopy, undoAdd } = useAddOne()

// The slot's props carry only identifiers and the name; the print's set, number, and finishes
// come from the card's print list, read once per card.
const printsRead = useQuery(() => ({
  queryKey: ['collection', 'catalog-prints', props.oracleCardId] as const,
  queryFn: ({ signal }: { signal: AbortSignal }) => listCatalogCardPrints(props.oracleCardId, { signal }),
  staleTime: 5 * 60_000,
  enabled: owner.value !== '',
}))

const print = computed(() => {
  const outcome = printsRead.data.value
  if (!outcome?.ok) {
    return null
  }
  const grouped = outcome.data
  const all: CatalogPrint[] = [
    ...grouped.print_families.flatMap((family) => [family.base_print, ...family.variations]),
    ...grouped.special_prints,
  ]
  const found = all.find((candidate) => candidate.id === props.printId)
  return found === undefined ? null : summaryFromCatalogPrint(found)
})

const copies = computed(() => (counts.value === null ? null : printCopies(counts.value, props.printId)))
const adding = ref(false)

/** "{SET} #{number}", as every Add One string names the print. */
function printLabel(entry: { setCode: string; collectorNumber: string }): string {
  return `${entry.setCode.toUpperCase()} #${entry.collectorNumber}`
}

const label = computed(() => (print.value === null ? '' : printLabel(print.value)))

async function add(): Promise<void> {
  const shown = print.value
  if (adding.value || shown === null) {
    return
  }
  adding.value = true
  const subject = `${props.name} (${printLabel(shown)})`
  const outcome = await addOneCopy(
    shown,
    { finish: null, condition: 'near_mint', acquisitionContext: normalize(route.query).acquisition_context },
    'catalog_show',
  )
  adding.value = false
  switch (outcome.kind) {
    case 'added': {
      // The Undo reads its own notice's id, which `notify()` answers before Undo can be pressed.
      const noticeId: number = notify({
        tone: 'success',
        key: noticeKey,
        text: `Added 1 ${subject}. You now own ${formatCount(outcome.entry.printCopyCount ?? 1)}.`,
        action: { kind: 'undo', run: () => undo(outcome.entry, subject, noticeId) },
      })
      return
    }
    case 'conflict':
      notify({ tone: 'failure', text: `${subject} was not added because the collection changed at the same time. Try again.` })
      return
    case 'unavailable':
      notify({ tone: 'failure', text: `${subject} was not added because the collection is unavailable.` })
      return
    default:
      notify({ tone: 'failure', text: `${subject} was not added. Try again, or use Add this print for the full form.` })
  }
}

/**
 * Undoes `entry` and reports the answer in place of its notice, `noticeId`. When a newer Add One's
 * notice replaced it while the Undo was in flight, the answer shows beside that one, with no key,
 * so the newer Undo stays.
 */
async function undo(entry: AddedEntry, subject: string, noticeId: number): Promise<void> {
  const outcome = await undoAdd(entry)
  const report = (tone: NoticeOptions['tone'], text: string) =>
    notify(notices.value.some((notice) => notice.id === noticeId) ? { tone, text, key: noticeKey } : { tone, text })
  switch (outcome.kind) {
    case 'removed':
      report('success', `Removed the copy of ${subject}.`)
      return
    case 'changed':
      report('failure', `The copy of ${subject} was changed after it was added, so it was kept.`)
      return
    case 'missing':
      report('success', `The copy of ${subject} is no longer in your collection.`)
      return
    default:
      report('failure', `The copy of ${subject} could not be removed. Remove it from the collection page.`)
  }
}
</script>

<template>
  <div
    v-if="copies !== null && print !== null"
    class="print-ownership"
  >
    <OwnedCount
      :copies="copies"
      :name="name"
    />
    <button
      type="button"
      class="button button-secondary"
      :aria-label="`Add One ${label}`"
      :aria-disabled="adding ? 'true' : undefined"
      @click="add"
    >
      Add One
    </button>
  </div>
</template>

<style scoped>
.print-ownership {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-sm);
  margin-top: var(--space-xs);
}
</style>
