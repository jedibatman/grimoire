import { transport } from './client'
import type { components } from './generated/schema'
import { settle, type RequestOptions } from './outcome'
import { unreadableSuccessProblem, type ApiOutcome } from './problem'

type Schemas = components['schemas']

/** What an approval link would let sign in: only the provider's display label. */
export interface ExternalApprovalPreview {
  providerLabel: string
}

/**
 * Reads, without consuming, the provider label of an external-identity approval link. The token
 * travels only in the JSON body. An unknown, expired, used, or mismatched link is one uniform
 * `invalid-link` problem.
 */
export async function previewExternalApproval(
  request: { token: string },
  options: RequestOptions = {},
): Promise<ApiOutcome<ExternalApprovalPreview>> {
  const body: Schemas['AccountExternalApprovalToken'] = { token: request.token }
  const outcome = await settle(
    () => transport.POST('/app-api/account/external-approvals/preview', { body, ...options }),
    options.signal,
  )
  if (!outcome.ok) {
    return outcome
  }
  const { label } = outcome.data
  return typeof label === 'string' && label.trim() !== ''
    ? { ok: true, data: { providerLabel: label } }
    : { ok: false, problem: unreadableSuccessProblem(200) }
}

/**
 * Approves an external identity with the token from the mailed link. On success the external
 * identity is linked, the browser holds a new session for the email owner, and `next` says where
 * to go. An identity owned elsewhere, or a provider the owner already linked, is
 * `external-identity-unavailable`, and consumes nothing.
 */
export async function consumeExternalApproval(
  request: { token: string },
  options: RequestOptions = {},
): Promise<ApiOutcome<Schemas['AccountSignIn']>> {
  const body: Schemas['AccountExternalApprovalToken'] = { token: request.token }
  return settle(
    () => transport.POST('/app-api/account/external-approvals/consume', { body, ...options }),
    options.signal,
  )
}

/**
 * Unlinks one of the signed-in account's external identities (`204`). Needs a recent sign-in.
 * An identity already gone, or not this account's, is `not-found`.
 */
export async function unlinkExternalIdentity(
  request: { id: string },
  options: RequestOptions = {},
): Promise<ApiOutcome<void>> {
  return settle(
    () =>
      transport.DELETE('/app-api/account/external-identities/{id}', {
        params: { path: { id: request.id } },
        ...options,
      }),
    options.signal,
    { expectBody: false },
  )
}
