// Every glossary read goes through this module, on the typed transport, with the shapes generated
// from the application OpenAPI document. Both routes need a signed-in session; the server
// authorizes every call.
import { transport } from './client'
import type { components, paths } from './generated/schema'
import { settle, type RequestOptions } from './outcome'
import { unreadableSuccessProblem, type ApiOutcome } from './problem'

type Schemas = components['schemas']

export type GlossaryListResponse = Schemas['GlossaryListResponse']
export type GlossaryDetailResponse = Schemas['GlossaryDetailResponse']
export type GlossaryMechanicSummary = Schemas['GlossaryMechanicSummary']
export type GlossaryMechanicDetail = Schemas['GlossaryMechanicDetail']
export type GlossaryRule = Schemas['GlossaryRule']
export type GlossaryExamples = Schemas['GlossaryExamples']
export type GlossaryExampleCard = Schemas['GlossaryExampleCard']
export type GlossaryCapabilityPresence = Schemas['GlossaryCapabilityPresence']
export type GlossaryCoverage = Schemas['GlossaryCoverage']
export type GlossaryRulesMeta = Schemas['GlossaryRulesMeta']
export type GlossaryKind = Schemas['GlossaryKindToken']
export type GlossaryEngineStatus = Schemas['GlossaryEngineStatusToken']
export type GlossaryParserRecognition = Schemas['GlossaryParserRecognitionToken']
export type GlossaryMatch = NonNullable<Schemas['GlossaryMatchToken']>
export type GlossaryCatalogState = Schemas['GlossaryCatalogStateToken']

type ListQuery = NonNullable<paths['/app-api/rules/mtg/mechanics']['get']['parameters']['query']>

// Keyed by the generated unions so a new contract token fails typecheck until it is listed here.
const kinds: Readonly<Record<GlossaryKind, true>> = { keyword_ability: true, keyword_action: true }
const engineStatuses: Readonly<Record<GlossaryEngineStatus, true>> = {
  implemented: true,
  partial: true,
  no_capability_needed: true,
  not_implemented: true,
}

export function isGlossaryKind(value: string | null | undefined): value is GlossaryKind {
  return typeof value === 'string' && Object.hasOwn(kinds, value)
}

export function isGlossaryEngineStatus(value: string | null | undefined): value is GlossaryEngineStatus {
  return typeof value === 'string' && Object.hasOwn(engineStatuses, value)
}

/** The longest search text the server accepts, in Unicode code points after trimming. */
export const maxGlossarySearchCodePoints = 100

/**
 * A glossary list request. `status` is the engine status filter, sent as the API's
 * `engine_status`; an unknown `kind` or `status`, and blank search text, are not sent.
 */
export interface GlossaryListRequest {
  q?: string
  kind?: string
  status?: string
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

/** A JSON body of the `{ data, meta }` shape with rules metadata, else an unreadable success. */
async function shaped<T>(pending: Promise<ApiOutcome<T>>, isData: (data: unknown) => boolean): Promise<ApiOutcome<T>> {
  const outcome = await pending
  if (!outcome.ok) {
    return outcome
  }
  const body: unknown = outcome.data
  return isRecord(body) && isData(body['data']) && isRecord(body['meta']) && isRecord(body['meta']['rules'])
    ? outcome
    : { ok: false, problem: unreadableSuccessProblem(200) }
}

/** Lists the mechanics of the latest rules edition, filtered by search text, kind, and engine status. */
export function listMechanics(
  request: GlossaryListRequest = {},
  options: RequestOptions = {},
): Promise<ApiOutcome<GlossaryListResponse>> {
  const query: ListQuery = {}
  const q = request.q?.trim()
  if (q) {
    query.q = q
  }
  if (isGlossaryKind(request.kind)) {
    query.kind = request.kind
  }
  if (isGlossaryEngineStatus(request.status)) {
    query.engine_status = request.status
  }
  return shaped(
    settle(() => transport.GET('/app-api/rules/mtg/mechanics', { params: { query }, ...options }), options.signal),
    Array.isArray,
  )
}

/** Reads one mechanic: its rules, engine support, coverage, and example cards. */
export function getMechanic(id: string, options: RequestOptions = {}): Promise<ApiOutcome<GlossaryDetailResponse>> {
  return shaped(
    settle(
      () => transport.GET('/app-api/rules/mtg/mechanics/{id}', { params: { path: { id } }, ...options }),
      options.signal,
    ),
    (data) => isRecord(data) && Array.isArray(data['rules']) && isRecord(data['examples']),
  )
}
