// Collection differential comparer (design Decision 13): diffs each Phoenix step record against
// the target's and classifies every difference against the Decision 11 rows the public API can
// show, plus Decision 7's array `card` row. Anything that is not provably one of those rows is
// `unsanctioned`. Pure; unit-tested in collection-parity.test.mjs.
//
// Compared per step: the status, the `Location` path shape, and the body, after each side's card
// ids are mapped to first-seen ordinals within the scenario; then both users' collection state
// (the multiset of row shapes with copy counts, ignoring ids and timestamps). Numbers compare by
// value and strings, including decimal strings, exactly (catalog-parity's normalization).
//
// A list's representative id is random on both sides (Decision 4: MIN(id::text) over the group),
// so a list item's id is checked against the same side's state instead: it becomes `#rep` when it
// is the minimum id of the group its fields name, and `#not-rep:<ordinal>` otherwise.
import { diffValues } from '../../catalog-parity/lib/compare.mjs'
import { canonicalJson, normalize } from '../../catalog-parity/lib/normalize.mjs'
import { isHyphenatedUuid, resolveBody, resolvePrints } from './corpus.mjs'

export const UNSANCTIONED = 'unsanctioned'

/** Rows a response can show, each with the target outcome the corpus asserts. */
export const SANCTIONS = {
  'malformed-print-reference':
    'Decision 11: a malformed catalog_print_id (including the 16-byte raw-UUID cast) is 422 catalog_print_id ["is invalid"]; Phoenix answers 400 through the API (its lookup raises a cast error), 16 bytes included.',
  'overlong-text': 'Decision 11: text over 255 characters is 422 "should be at most 255 character(s)"; Phoenix raises 22001 (500).',
  'quantity-bound': 'Decision 11: quantity above 5,000 is 422 "must be less than or equal to 5000"; Phoenix has no bound.',
  'media-type': 'Decision 11: a present non-JSON Content-Type is 415; Phoenix parses JSON and form bodies and ignores others.',
  'missing-content-type':
    'Decision 7 and 11: a body with no Content-Type is read as JSON; Phoenix leaves it unparsed, so the request has no `card` and answers 400.',
  'unstorable-text': 'Decision 11: NUL or unpaired-surrogate text is 422 "is invalid" on that field; Phoenix answers 400 or 500.',
  'array-card': 'Decision 7: an array `card` is 400 Bad Request; Phoenix casts or raises, recorded as sanctioned when it differs.',
}

/** Decision 11 rows the corpus cannot reach through the API, with the reason. */
export const NOT_VISIBLE = {
  'unchanged-print-re-resolution':
    'needs a group on a non-MTG or non-Scryfall print; the committed seed holds only MTG Scryfall prints and the API cannot create one',
  'resize-order':
    'Phoenix compares DateTime structs field by field, which differs from chronological order only across a month boundary; one run never spans one',
  'group-mutation-concurrency': 'needs concurrent requests; covered by the PostgreSQL transaction tests',
  'print-removed-after-validation': 'needs a catalog replacement mid-request; covered by the replacement re-proof tests',
  'owner-deleted-mid-request': 'needs a user deletion mid-request; covered by the transport tests',
}

const TEXT_FIELDS = ['name', 'set_code', 'collector_number', 'notes']
const GROUP_FIELDS = ['game', 'name', 'set_code', 'collector_number', 'catalog_print_id', 'finish', 'condition', 'notes']
const STATE_FIELDS = [...GROUP_FIELDS, 'quantity', 'copies']

// ------------------------------------------------------------------------------ request facts

/** The parsed request body of a corpus step, or undefined when it is not JSON. */
export function requestBody(step, prints) {
  if ('rawBody' in step) {
    try {
      return JSON.parse(resolvePrints(step.rawBody, prints))
    } catch {
      return undefined
    }
  }
  return 'body' in step ? resolveBody(step.body, prints) : undefined
}

function cardOf(step, prints) {
  const body = requestBody(step, prints)
  return body !== null && typeof body === 'object' && !Array.isArray(body) ? body.card : undefined
}

function isObject(value) {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
}

/** The step's Content-Type header as sent, or null. */
export function requestContentType(step) {
  if ('contentType' in step) {
    return step.contentType
  }
  return 'body' in step || 'rawBody' in step ? 'application/json' : null
}

/** A present catalog_print_id that is not blank, null, or a hyphenated UUID after trimming. */
export function isMalformedPrintReference(card) {
  if (!isObject(card) || !('catalog_print_id' in card) || card.catalog_print_id === null) {
    return false
  }
  const value = card.catalog_print_id
  if (typeof value !== 'string') {
    return true
  }
  const trimmed = value.trim()
  return trimmed !== '' && !isHyphenatedUuid(trimmed)
}

/** Text fields whose trimmed value is longer than 255 code points. */
export function overlongFields(card) {
  if (!isObject(card)) {
    return []
  }
  return TEXT_FIELDS.filter((field) => typeof card[field] === 'string' && [...card[field].trim()].length > 255)
}

/** The quantity as an integer when it casts as one (JSON integer or signed base-10 string). */
export function castQuantity(value) {
  if (typeof value === 'number') {
    return Number.isInteger(value) ? value : null
  }
  if (typeof value === 'string' && /^[+-]?[0-9]+$/u.test(value)) {
    return Number(value)
  }
  return null
}

/** A quantity that casts to an integer above the 5,000 bound. */
export function exceedsQuantityBound(card) {
  if (!isObject(card)) {
    return false
  }
  const quantity = castQuantity(card.quantity)
  return quantity !== null && quantity > 5000
}

/** A present Content-Type that is not `application/json` or `application/*+json`. */
export function isNonJsonMediaType(contentType) {
  if (contentType === null || contentType === undefined || contentType === '') {
    return false
  }
  const mediaType = String(contentType).split(';')[0].trim().toLowerCase()
  return !(mediaType === 'application/json' || /^application\/[^/]+\+json$/u.test(mediaType))
}

/** A step that sends a body with no Content-Type header. */
export function isMissingMediaType(step) {
  const contentType = requestContentType(step)
  return ('body' in step || 'rawBody' in step) && (contentType === null || contentType === undefined || contentType === '')
}

/**
 * Whether the target read a body sent without a Content-Type as JSON: the write succeeded and
 * the response carries every manual-entry field the request sent. Only for a body without
 * `catalog_print_id` (the print would override the identity fields) and with at least one such
 * field, so an ignored body cannot pass.
 */
export function readAsJson(step, card, target) {
  const expected = step.method === 'POST' ? 201 : 200
  const data = target?.body?.data
  if (target?.status !== expected || !isObject(card) || !isObject(data) || 'catalog_print_id' in card) {
    return false
  }
  const checks = []
  for (const field of TEXT_FIELDS) {
    if (typeof card[field] === 'string' && card[field].trim() !== '') {
      const sent = card[field].trim()
      checks.push(field === 'set_code' ? String(data[field]).toLowerCase() === sent.toLowerCase() : data[field] === sent)
    }
  }
  for (const field of ['game', 'finish', 'condition']) {
    if (typeof card[field] === 'string' && card[field] !== '') {
      checks.push(data[field] === card[field])
    }
  }
  if (castQuantity(card.quantity) !== null) {
    checks.push(data.quantity === castQuantity(card.quantity))
  }
  return checks.length > 0 && checks.every(Boolean)
}

/** Card string fields holding NUL or an unpaired surrogate. */
export function unstorableFields(card) {
  if (!isObject(card)) {
    return []
  }
  return Object.entries(card)
    .filter(([, value]) => typeof value === 'string' && (value.includes('\u0000') || !value.isWellFormed()))
    .map(([field]) => field)
}

function errorsOf(result) {
  return isObject(result?.body?.errors) ? result.body.errors : {}
}

function hasMessage(result, field, message) {
  const messages = errorsOf(result)[field]
  return Array.isArray(messages) && messages.includes(message)
}

/**
 * Rows whose request condition holds for this step, each with whether the target's outcome is
 * the one the row promises. Pure over the step, the prints, and the target result.
 */
export function applicableSanctions(step, prints, target) {
  const rows = []
  const card = cardOf(step, prints)
  const body = requestBody(step, prints)
  if (isNonJsonMediaType(requestContentType(step))) {
    rows.push({ row: 'media-type', targetOk: target?.status === 415 && typeof target?.body?.errors?.detail === 'string' })
  }
  if (isMissingMediaType(step)) {
    rows.push({ row: 'missing-content-type', targetOk: readAsJson(step, card, target) })
  }
  if (isMalformedPrintReference(card)) {
    rows.push({
      row: 'malformed-print-reference',
      targetOk: target?.status === 422 && canonicalJson(errorsOf(target).catalog_print_id) === canonicalJson(['is invalid']),
    })
  }
  const overlong = overlongFields(card)
  if (overlong.length > 0) {
    rows.push({
      row: 'overlong-text',
      targetOk: target?.status === 422 && overlong.every((field) => hasMessage(target, field, 'should be at most 255 character(s)')),
    })
  }
  if (exceedsQuantityBound(card)) {
    rows.push({ row: 'quantity-bound', targetOk: target?.status === 422 && hasMessage(target, 'quantity', 'must be less than or equal to 5000') })
  }
  const unstorable = unstorableFields(card)
  if (unstorable.length > 0) {
    rows.push({ row: 'unstorable-text', targetOk: target?.status === 422 && unstorable.every((field) => hasMessage(target, field, 'is invalid')) })
  }
  if (isObject(body) && Array.isArray(body.card)) {
    rows.push({
      row: 'array-card',
      targetOk: target?.status === 400 && typeof target?.body?.errors?.detail === 'string',
    })
  }
  return rows
}

// ------------------------------------------------------------------------------ normalization

/** Per-scenario id → ordinal map for one side. */
export class Ordinals {
  constructor() {
    this.map = new Map()
  }

  of(id) {
    if (!this.map.has(id)) {
      this.map.set(id, `#${String(this.map.size + 1)}`)
    }
    return this.map.get(id)
  }
}

/** A state group without its ids, for the multiset comparison. */
export function stateShape(group) {
  return Object.fromEntries(STATE_FIELDS.map((field) => [field, group[field] ?? null]))
}

/** One user's state as a sorted list of canonical row shapes. */
export function normalizeState(groups) {
  return (groups ?? []).map((group) => canonicalJson(stateShape(group))).sort()
}

function sameGroup(summary, group) {
  return GROUP_FIELDS.every((field) => {
    const left = summary[field] ?? null
    const right = group[field] ?? null
    return field === 'catalog_print_id' && typeof left === 'string' && typeof right === 'string' ? left.toLowerCase() === right.toLowerCase() : left === right
  })
}

/** `/api/v1/cards/<id>` with the id mapped to its ordinal; anything else as is. */
export function normalizeLocation(location, ordinals) {
  if (typeof location !== 'string') {
    return location ?? null
  }
  const match = /^(.*\/api\/v1\/cards\/)([^/?#]+)$/u.exec(location)
  return match ? `${match[1]}${ordinals.of(match[2])}` : location
}

/**
 * The response body with card ids mapped: an object `data` maps its id to an ordinal; a list
 * maps each item's id to `#rep` when it is the minimum id of its group in `groups` (the side's
 * state for the requesting user after the step), and to `#not-rep:<ordinal>` otherwise.
 */
export function normalizeBody(body, ordinals, groups) {
  if (!isObject(body)) {
    return body ?? null
  }
  const copy = structuredClone(body)
  if (isObject(copy.data) && typeof copy.data.id === 'string') {
    copy.data.id = ordinals.of(copy.data.id)
  } else if (Array.isArray(copy.data)) {
    for (const item of copy.data) {
      if (isObject(item) && typeof item.id === 'string') {
        const group = (groups ?? []).find((candidate) => sameGroup(item, candidate))
        item.id = group && group.min_id === item.id ? '#rep' : `#not-rep:${ordinals.of(item.id)}`
      }
    }
  }
  return normalize(copy)
}

// ------------------------------------------------------------------------------ comparison

function stateDifferences(phoenixState, targetState) {
  const out = []
  for (const user of ['a', 'b']) {
    const phoenix = normalizeState(phoenixState?.[user])
    const target = normalizeState(targetState?.[user])
    if (phoenix.join('\n') === target.join('\n')) {
      continue
    }
    const onlyPhoenix = phoenix.filter((row) => !target.includes(row))
    const onlyTarget = target.filter((row) => !phoenix.includes(row))
    out.push({ path: `state.${user}`, kind: 'state', phoenix: onlyPhoenix.map((row) => JSON.parse(row)), target: onlyTarget.map((row) => JSON.parse(row)) })
  }
  return out
}

function isRequestDifferent(differences) {
  return differences.some((difference) => difference.kind !== 'state')
}

/**
 * Compares one step. `context` carries the per-scenario ordinals for each side and any sanction
 * whose state divergence later steps inherit. Returns `{ result, differences, sanction?, note? }`.
 */
export function compareStep(step, phoenix, target, { prints, context }) {
  const outcome = compareOneStep(step, phoenix, target, { prints, context })
  context.previousTargetState = target?.state
  return outcome
}

function compareOneStep(step, phoenix, target, { prints, context }) {
  if (!phoenix || !target) {
    return { result: UNSANCTIONED, differences: [{ path: '', kind: 'missing', phoenix: Boolean(phoenix), target: Boolean(target) }] }
  }
  const differences = []
  const isRequest = step.action === undefined
  if (isRequest) {
    if (phoenix.status === null || target.status === null || phoenix.harness_error || target.harness_error) {
      differences.push({ path: 'status', kind: 'harness', phoenix: phoenix.harness_error ?? phoenix.raised ?? phoenix.status, target: target.harness_error ?? target.status })
    }
    if (phoenix.status !== target.status) {
      differences.push({ path: 'status', kind: 'value', phoenix: phoenix.status, target: target.status })
    }
    const user = step.user ?? 'a'
    const phoenixLocation = normalizeLocation(phoenix.location, context.phoenix)
    const targetLocation = normalizeLocation(target.location, context.target)
    if (phoenixLocation !== targetLocation) {
      differences.push({ path: 'location', kind: 'value', phoenix: phoenixLocation, target: targetLocation })
    }
    const phoenixBody = normalizeBody(phoenix.body, context.phoenix, phoenix.state?.[user])
    const targetBody = normalizeBody(target.body, context.target, target.state?.[user])
    differences.push(...diffValues(phoenixBody, targetBody, 'body'))
  } else if (step.action === 'sql' && phoenix.inserted !== target.inserted) {
    differences.push({ path: 'inserted', kind: 'value', phoenix: phoenix.inserted, target: target.inserted })
  }
  const stateDiffs = stateDifferences(phoenix.state, target.state)
  differences.push(...stateDiffs)

  const rows = isRequest ? applicableSanctions(step, prints, target) : []
  const declared = step.sanction ?? null
  // The declared row is proven only when every row the request qualifies for has the target
  // outcome it promises.
  const declaredRow = rows.find((row) => row.row === declared)
  const proven = declaredRow && rows.every((row) => row.targetOk) ? declaredRow : undefined
  const note = declared && !rows.some((row) => row.row === declared) ? `declared ${declared} but its request condition does not hold` : undefined

  if (differences.length === 0) {
    if (declared && !proven) {
      return { result: UNSANCTIONED, differences: [{ path: '', kind: 'sanction-outcome', phoenix: null, target: target.status }], note: `declared ${declared} but the target outcome is not the row's` }
    }
    return { result: 'identical', differences: [], ...(declared ? { note: `declared ${declared}; Phoenix answered the same` } : {}) }
  }

  // A harness failure or a missing record is never a sanctioned row, and a row is sanctioned only
  // where the corpus declares it.
  // A refused request must also leave the target's state as the previous step left it.
  const harnessFailure = differences.some((difference) => difference.kind === 'harness' || difference.kind === 'missing')
  const refusedButChanged =
    target.status >= 400 && context.previousTargetState !== undefined && stateDifferences(context.previousTargetState, target.state).length > 0
  if (proven && !harnessFailure && !refusedButChanged) {
    if (stateDiffs.length > 0) {
      context.carried = { row: proven.row, state: canonicalJson(stateDiffs) }
    }
    return { result: 'sanctioned', sanction: proven.row, differences: differences.map((difference) => ({ ...difference, sanction: proven.row })) }
  }

  // A sanctioned step that changed one side's state leaves the rest of its scenario diverged by
  // exactly that much; any other state difference is not inherited.
  if (context.carried && !isRequestDifferent(differences) && canonicalJson(stateDiffs) === context.carried.state) {
    return {
      result: 'sanctioned',
      sanction: context.carried.row,
      differences: differences.map((difference) => ({ ...difference, sanction: context.carried.row, carried: true })),
    }
  }

  return {
    result: UNSANCTIONED,
    differences: differences.map((difference) => ({ ...difference, sanction: UNSANCTIONED })),
    ...(note || (declared && !proven) ? { note: note ?? `declared ${declared} but the target outcome is not the row's` } : {}),
  }
}

/** Index step records by `scenario/step`. */
export function indexRecords(records) {
  const out = new Map()
  for (const record of records) {
    if (record.kind === 'step') {
      out.set(`${record.scenario}/${record.step}`, record)
    }
  }
  return out
}

/** Compares a whole run. Returns `{ outcomes, summary }`. */
export function compareRun(corpus, phoenixRecords, targetRecords) {
  const phoenix = indexRecords(phoenixRecords)
  const target = indexRecords(targetRecords)
  const outcomes = []
  for (const scenario of corpus.scenarios) {
    const context = { phoenix: new Ordinals(), target: new Ordinals(), carried: null }
    for (const step of scenario.steps) {
      const key = `${scenario.id}/${step.id}`
      const outcome = compareStep(step, phoenix.get(key), target.get(key), { prints: corpus.prints, context })
      outcomes.push({ scenario: scenario.id, step: step.id, declared: step.sanction ?? null, ...outcome })
    }
  }
  return { outcomes, summary: summarize(outcomes) }
}

function preview(value) {
  const text = JSON.stringify(value)
  return text === undefined ? undefined : text.length > 400 ? `${text.slice(0, 400)}…` : JSON.parse(text)
}

export function summarize(outcomes) {
  const summary = { steps: outcomes.length, identical: 0, sanctioned: 0, unsanctioned: 0, bySanction: {}, unsanctionedSteps: [] }
  for (const outcome of outcomes) {
    if (outcome.result === 'identical') {
      summary.identical += 1
    } else if (outcome.result === 'sanctioned') {
      summary.sanctioned += 1
      const bucket = (summary.bySanction[outcome.sanction] ??= { description: SANCTIONS[outcome.sanction], steps: [] })
      bucket.steps.push(`${outcome.scenario}/${outcome.step}${outcome.differences.some((difference) => difference.carried) ? ' (state carried)' : ''}`)
    } else {
      summary.unsanctioned += 1
      summary.unsanctionedSteps.push({
        step: `${outcome.scenario}/${outcome.step}`,
        note: outcome.note,
        differences: outcome.differences.slice(0, 6).map((difference) => ({
          path: difference.path,
          kind: difference.kind,
          phoenix: preview(difference.phoenix),
          target: preview(difference.target),
        })),
      })
    }
  }
  return summary
}
