import {
  createCollectionCard,
  undoCollectionAdd,
  type CollectionCondition,
  type CollectionFinish,
  type ProductEventAcquisitionContext,
} from '@/api'
import type { QuickAddFinish } from '@/shared/collectionUrlContext'

import { catalogCreateValues, finishChoices, toWrite, type PrintSummary } from './formState'
import { emitProductEvent, savedGroup } from './productEvents'
import { useInvalidateCollection } from './queries'

/** Where an Add One was pressed: a catalog detail page or Quick Add. */
export type AddSurface = 'catalog_show' | 'quick_add'

/** How to add the copy. */
export interface AddOneSettings {
  /** `foil`, or `null` for the print's default finish. */
  finish: QuickAddFinish | null
  condition: CollectionCondition
  /** The page's acquisition context, sent with the events; Quick Add has none. */
  acquisitionContext?: ProductEventAcquisitionContext | undefined
}

/** One saved Add One: what was added, the copies it inserted, and what an Undo needs. */
export interface AddedEntry {
  print: PrintSummary
  finish: CollectionFinish
  condition: CollectionCondition
  addedCopyIds: readonly string[]
  /** The owner's copies of the print after the add. */
  printCopyCount: number | null
  surface: AddSurface
  acquisitionContext?: ProductEventAcquisitionContext | undefined
}

export type AddOneOutcome =
  | { kind: 'added'; entry: AddedEntry }
  | { kind: 'foil-refused' }
  | { kind: 'conflict' }
  | { kind: 'unavailable' }
  | { kind: 'failed' }

export type UndoOutcome = { kind: 'removed' } | { kind: 'changed' } | { kind: 'missing' } | { kind: 'failed' }

/** The acquisition context member of an event: left out when there is none. */
function context(acquisitionContext: ProductEventAcquisitionContext | undefined) {
  return acquisitionContext === undefined ? {} : { acquisitionContext }
}

/**
 * Add One and its exact Undo. Both save, send their product event, and refresh the owner's
 * collection reads; neither raises a notice, announces, or holds text: each caller words the
 * outcome on its own channel. A composable, because refreshing needs the page's query client.
 */
export function useAddOne() {
  const invalidate = useInvalidateCollection()

  /** Adds one copy of `print` with `settings`, without a dialog. Foil is refused before any request when the print has none. */
  async function addOneCopy(print: PrintSummary, settings: AddOneSettings, surface: AddSurface): Promise<AddOneOutcome> {
    if (settings.finish === 'foil' && !finishChoices(print).includes('foil')) {
      return { kind: 'foil-refused' }
    }
    const values = catalogCreateValues(print)
    const finish = settings.finish ?? (values.finish as CollectionFinish)
    const outcome = await createCollectionCard(toWrite({ ...values, finish, condition: settings.condition }, print))
    if (!outcome.ok) {
      switch (outcome.problem.kind) {
        case 'collection-conflict':
          return { kind: 'conflict' }
        case 'collection-unavailable':
          return { kind: 'unavailable' }
        default:
          return { kind: 'failed' }
      }
    }
    emitProductEvent({
      eventName: 'collection_card_created',
      surface,
      ...context(settings.acquisitionContext),
      metadata: { ...savedGroup(outcome.data.data), saveMode: 'add_one' },
    })
    await invalidate()
    return {
      kind: 'added',
      entry: {
        print,
        finish,
        condition: settings.condition,
        addedCopyIds: outcome.data.added_copy_ids,
        printCopyCount: outcome.data.print_copy_count,
        surface,
        ...context(settings.acquisitionContext),
      },
    }
  }

  /** Removes the copies `entry` added that have not changed since; keeps the rest. */
  async function undoAdd(entry: AddedEntry): Promise<UndoOutcome> {
    const outcome = await undoCollectionAdd(entry.addedCopyIds)
    if (!outcome.ok) {
      return { kind: 'failed' }
    }
    const { removed_copies: removed, changed_copies: changed } = outcome.data
    if (removed > 0) {
      emitProductEvent({ eventName: 'collection_add_undone', surface: entry.surface, ...context(entry.acquisitionContext) })
    }
    await invalidate()
    return { kind: removed > 0 ? 'removed' : changed > 0 ? 'changed' : 'missing' }
  }

  return { addOneCopy, undoAdd }
}
