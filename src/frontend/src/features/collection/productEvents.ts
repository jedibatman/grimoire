import { submitProductEvent, type CollectionCardSummary, type ProductEvent } from '@/api'
import { currentDeviceClass } from '@/shared/deviceClass'

/** Submits a product event with the current device class, without waiting or failing the page. */
export function emitProductEvent(event: ProductEvent): void {
  void submitProductEvent(event, currentDeviceClass())
}

/** What a save event reports about the saved group: its id, its print, and its copy count. */
export function savedGroup(card: CollectionCardSummary) {
  return { cardId: card.id, catalogPrintId: card.catalog_print_id, quantity: card.copy_count }
}
