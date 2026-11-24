// Reads the application's JSON console log lines (AddGrimoireJsonConsole): one object per line with
// Timestamp, EventId, LogLevel, Category, Message, and State holding the message fields.

/** Parses `docker logs` text into events, keeping only `eventIds` when given. Non-JSON lines are skipped. */
export function parseLogEvents(text, { eventIds } = {}) {
  const wanted = eventIds ? new Set(eventIds) : null
  const events = []
  for (const line of String(text ?? '').split('\n')) {
    const trimmed = line.trim()
    if (!trimmed.startsWith('{')) continue
    let entry
    try {
      entry = JSON.parse(trimmed)
    } catch {
      continue
    }
    const eventId = Number(entry.EventId)
    if (!Number.isInteger(eventId) || (wanted && !wanted.has(eventId))) continue
    const { Message: _message, '{OriginalFormat}': _format, ...state } = entry.State ?? {}
    events.push({ timestamp: entry.Timestamp ?? null, eventId, level: entry.LogLevel ?? null, state })
  }
  return events
}

const numberOrNull = (value) => {
  const number = Number(value)
  return value === undefined || value === null || value === '' || !Number.isFinite(number) ? null : number
}

/** `{ eventId, timestamp, elapsedMs, ...selected fields }` for each event with that id. */
export function elapsedEvents(events, eventId, fields = []) {
  return events
    .filter((event) => event.eventId === eventId)
    .map((event) => ({
      eventId,
      timestamp: event.timestamp,
      elapsedMs: numberOrNull(event.state.elapsedMs),
      ...Object.fromEntries(fields.map((field) => [field, event.state[field] ?? null])),
    }))
}

/** Events whose `jobId` field is `jobId`. */
export function eventsForJob(events, jobId) {
  return events.filter((event) => String(event.state.jobId ?? '') === String(jobId))
}
