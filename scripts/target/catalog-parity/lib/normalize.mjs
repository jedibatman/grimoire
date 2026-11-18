// Decision 10 normalization: objects compare after key-order normalization, numbers by value,
// and strings exactly. Nothing else is rewritten, so a real difference is never hidden here.
// Pure; unit-tested in parity.test.mjs.

/** A deep copy with object keys sorted (UTF-16 code-unit order). Arrays keep their order. */
export function normalize(value) {
  if (Array.isArray(value)) {
    return value.map(normalize)
  }
  if (value !== null && typeof value === 'object') {
    const sorted = {}
    for (const key of Object.keys(value).sort(compareKeys)) {
      sorted[key] = normalize(value[key])
    }
    return sorted
  }
  if (typeof value === 'number' && Object.is(value, -0)) {
    return 0
  }
  return value
}

/** Canonical JSON text of a normalized value, for hashing or equality. */
export function canonicalJson(value) {
  return JSON.stringify(normalize(value))
}

/** Deep equality under the normalization rules. */
export function equalNormalized(left, right) {
  return canonicalJson(left) === canonicalJson(right)
}

function compareKeys(left, right) {
  return left < right ? -1 : left > right ? 1 : 0
}

/**
 * A recorded response: `{ status, body }` for a served answer, or `{ status, error }` when the
 * Phoenix reference raised. Bodies are normalized; errors are kept as recorded.
 */
export function normalizeResult(result) {
  if (result === undefined || result === null) {
    return { status: null, missing: true }
  }
  const normalized = { status: result.status }
  if ('body' in result) {
    normalized.body = normalize(result.body)
  }
  if ('error' in result) {
    normalized.error = result.error
  }
  return normalized
}
