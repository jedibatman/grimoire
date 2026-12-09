import type { Component, InjectionKey } from 'vue'

/**
 * Extension seam between the collection feature and features that add controls to collection
 * pages. The collection feature injects the key and renders whatever the app layer provides, in
 * order, and nothing when the list is empty or not provided.
 */

/** Props the collection detail page passes to each card-actions component, for the group it shows. */
export interface CollectionCardActionsSlotProps {
  groupId: string
  catalogPrintId: string | null
  oracleCardId: string | null
  name: string
}

/** In the collection detail page's action row, after its own actions. */
export const collectionCardActionsSlotKey: InjectionKey<readonly Component<CollectionCardActionsSlotProps>[]> = Symbol(
  'collection-card-actions-slot',
)
