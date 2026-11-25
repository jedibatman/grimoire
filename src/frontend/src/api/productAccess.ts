// The operator console's product-access calls: look up an account by email, and set its product
// tier and internal-administrator status. Both are session routes under the administrator policy,
// on the typed transport, with the shapes generated from the application OpenAPI document.
import { settleAdmin, type AdminOutcome } from './admin'
import { transport } from './client'
import type { components } from './generated/schema'
import type { RequestOptions } from './outcome'

type Schemas = components['schemas']

/** An account's product access: its tier, the capabilities the tier grants, and administrator status. */
export type ProductAccessSubject = Schemas['AnalyticsProductAccessSubject']

/** The updated subject, and whether the update removed the caller's own administrator status. */
export type ProductAccessUpdateResult = Schemas['AnalyticsProductAccessUpdateResponse']

/** The tiers the console offers. */
export type ProductTier = 'free' | 'premium'

/** What an update sets; both members are required. */
export interface ProductAccessUpdate {
  productTier: ProductTier
  isAdministrator: boolean
}

/** The validation `errors` keys the product-access routes answer with. */
export type ProductAccessField = 'email' | 'productTier' | 'isAdministrator'

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function isSubject(value: unknown): value is ProductAccessSubject {
  return (
    isRecord(value) &&
    typeof value['userId'] === 'string' &&
    typeof value['email'] === 'string' &&
    typeof value['productTier'] === 'string' &&
    Array.isArray(value['capabilities']) &&
    value['capabilities'].every((capability) => typeof capability === 'string') &&
    typeof value['isAdministrator'] === 'boolean'
  )
}

function isUpdateResult(value: unknown): value is ProductAccessUpdateResult {
  return isSubject(value) && typeof (value as Record<string, unknown>)['actorAdministratorRemoved'] === 'boolean'
}

/**
 * Looks up an account by email, sent in the body and never in the URL. The server trims and
 * lowercases it; a blank, malformed, or over-long email is `validation` under `email`, and an
 * email with no account is `not-found`.
 */
export function lookupProductAccess(email: string, options: RequestOptions = {}): Promise<AdminOutcome<ProductAccessSubject>> {
  return settleAdmin(
    () => transport.POST('/app-api/admin/product-access/lookup', { body: { email }, ...options }),
    options.signal,
    isSubject,
  )
}

/**
 * Sets an account's product tier and internal-administrator status. An unknown tier is
 * `validation` under `productTier`, removing the final administrator is `validation` under
 * `isAdministrator`, and an unknown account is `not-found`.
 */
export function updateProductAccess(
  userId: string,
  update: ProductAccessUpdate,
  options: RequestOptions = {},
): Promise<AdminOutcome<ProductAccessUpdateResult>> {
  return settleAdmin(
    () =>
      transport.PATCH('/app-api/admin/product-access/users/{userId}', {
        params: { path: { userId } },
        body: { productTier: update.productTier, isAdministrator: update.isAdministrator },
        ...options,
      }),
    options.signal,
    isUpdateResult,
  )
}
