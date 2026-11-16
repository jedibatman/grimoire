import {
  classifyProblem,
  networkProblem,
  unreadableSuccessProblem,
  type ApiOutcome,
} from './problem'

export interface RequestOptions {
  signal?: AbortSignal
}

interface TransportResult<T> {
  data?: T
  error?: unknown
  response: Response
}

function isJson(response: Response): boolean {
  const mediaType = response.headers.get('Content-Type')?.split(';')[0]?.trim().toLowerCase() ?? ''
  return mediaType === 'application/json' || mediaType.endsWith('+json')
}

function isAbort(error: unknown, signal: AbortSignal | undefined): boolean {
  return signal?.aborted === true || (error instanceof Error && error.name === 'AbortError')
}

/**
 * Runs one transport call and folds every failure into a data outcome so callers can render it and
 * retry in place. Only cancellation still rejects, which lets the query layer discard the request.
 *
 * `expectBody: false` is for endpoints whose success has no body (`202`, `204`).
 */
export async function settle<T>(
  call: () => Promise<TransportResult<T>>,
  signal: AbortSignal | undefined,
  { expectBody = true }: { expectBody?: boolean } = {},
): Promise<ApiOutcome<T>> {
  let result: TransportResult<T>
  try {
    result = await call()
  } catch (error) {
    if (isAbort(error, signal)) {
      throw error
    }
    // A success body that is not JSON (such as the HTML shell) fails to parse; anything else is transport.
    return { ok: false, problem: error instanceof SyntaxError ? unreadableSuccessProblem(null) : networkProblem }
  }

  const { data, error, response } = result
  if (response.ok) {
    if (!expectBody) {
      return { ok: true, data: undefined as T }
    }
    return data !== undefined && isJson(response)
      ? { ok: true, data }
      : { ok: false, problem: unreadableSuccessProblem(response.status) }
  }
  return { ok: false, problem: classifyProblem(response.status, error, response.headers) }
}
