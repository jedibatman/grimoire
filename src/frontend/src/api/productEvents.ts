import { transport } from './client'
import type { components } from './generated/schema'

type ProductEventRequest = components['schemas']['AnalyticsProductEventRequest']

export type ProductEventDeviceClass = 'mobile' | 'tablet' | 'desktop' | 'unknown'
export type ProductEventAcquisitionContext = 'single_card' | 'pack' | 'manual'

/** The group a save produced: its id, its print, and the whole group's copy count. */
interface SavedGroup {
  cardId: string
  catalogPrintId: string | null
  quantity: number
}

/** How a save was made: the card form's two buttons, or one press of Add One. */
type SaveMode = 'save' | 'save_and_add_another' | 'add_one'

/** The product events the pages submit, each with the surface, context, and metadata it allows. */
export type ProductEvent =
  | { eventName: 'value_surface_engaged'; surface: 'collection_index'; valueIntent: 'collection_overview' }
  | {
      eventName: 'value_surface_engaged'
      surface: 'collection_index'
      valueIntent: 'highest_value_sort'
      metadata: { sort: 'value_desc' }
    }
  | {
      eventName: 'value_surface_engaged'
      surface: 'card_show'
      valueIntent: 'card_detail'
      metadata: { cardId: string }
    }
  | {
      eventName: 'collection_add_context_selected'
      surface: 'collection_index'
      acquisitionContext: ProductEventAcquisitionContext
    }
  | {
      eventName: 'collection_add_context_selected'
      surface: 'catalog_index'
      acquisitionContext: ProductEventAcquisitionContext
      metadata: { from: 'catalog_index' }
    }
  | { eventName: 'pack_set_selected'; surface: 'catalog_index'; metadata: { setCode: string } }
  | {
      eventName: 'collection_card_created'
      surface: 'card_form' | 'catalog_show' | 'quick_add'
      acquisitionContext?: ProductEventAcquisitionContext | undefined
      metadata: SavedGroup & { saveMode: SaveMode }
    }
  | {
      eventName: 'collection_add_undone'
      surface: 'quick_add' | 'catalog_show'
      acquisitionContext?: ProductEventAcquisitionContext | undefined
    }
  | {
      eventName: 'repeat_maintenance_saved'
      surface: 'card_form'
      acquisitionContext?: ProductEventAcquisitionContext | undefined
      metadata: SavedGroup
    }

/**
 * On in the app. While `false`, submitting makes no request; only tests turn it off, through
 * `setProductEventsEnabled`.
 */
let productEventsEnabled = true

/** For tests only: turns product-event submission on or off. */
export function setProductEventsEnabled(enabled: boolean): void {
  productEventsEnabled = enabled
}

/**
 * Submits one product event, fire and forget. It resolves once the request settles and never
 * rejects: every failure is swallowed, nothing is retried or stored, and the page is never told.
 */
export async function submitProductEvent(event: ProductEvent, deviceClass: ProductEventDeviceClass): Promise<void> {
  if (!productEventsEnabled) {
    return
  }
  // Absent optional members are left out of the body rather than sent as null.
  const body = { ...event, deviceClass } as unknown as ProductEventRequest
  try {
    await transport.POST('/app-api/analytics/events', { body })
  } catch {
    // Nothing to do: a lost event never changes the page.
  }
}
