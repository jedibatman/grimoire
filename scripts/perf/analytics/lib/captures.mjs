// Capture evidence from the web container's log, for the analytics performance client
// (../perf.mjs). Pure; unit-tested in ../analytics-perf.test.mjs.
//
// The web host logs one JSON object per line (the JSON console logger). Every snapshot capture
// logs one event in 2010–2015 carrying its source, group count, and its own elapsed time, under
// the request's trace identifier, the W3C activity id `00-<trace>-<span>-<flags>`. The client
// sends a `traceparent` header with a fresh trace per timed request, so a capture is matched to
// its request by trace. When no event of a workload carries any of the client's traces, events
// are matched by time instead, as a diagnostic only: each phase window, widened by half the
// idle gap the client leaves between phases. A capture is logged before its collection response
// is sent, so it falls inside its request's window, but a time match cannot tell this run's
// captures from another user's, so a workload that expects captures passes only on trace
// matches (../lib/workloads.mjs `judge`).
import { randomBytes } from 'node:crypto'

import { summarizeLatencies } from '../../lib/stats.mjs'

/** The capture events (design Decision 17), by event id. */
export const CAPTURE_EVENTS = Object.freeze({
  2010: 'captured',
  2011: 'deduplicated',
  2012: 'failed',
  2013: 'skipped',
  2014: 'retry-enqueued',
  2015: 'retry-enqueue-failed',
})
/** Outcomes that are a completed capture; every other capture event is a failure. */
export const CAPTURE_SUCCESSES = new Set(['captured', 'deduplicated'])

/** A fresh W3C trace context: `{ traceId, header }`, the header being a sampled `traceparent`. */
export function newTrace(random = randomBytes) {
  const traceId = random(16).toString('hex')
  const spanId = random(8).toString('hex')
  return { traceId, header: `00-${traceId}-${spanId}-01` }
}

/** The 32-hex trace of a W3C activity id, or null for any other identifier. */
export function traceOf(activityId) {
  const match = /^[0-9a-f]{2}-([0-9a-f]{32})-[0-9a-f]{16}-[0-9a-f]{2}$/u.exec(String(activityId ?? '').toLowerCase())
  return match === null ? null : match[1]
}

function finiteOrNull(value) {
  const number = Number(value)
  return value === null || value === undefined || value === '' || !Number.isFinite(number) ? null : number
}

/**
 * Capture events from `docker logs` output: one `{ at, eventId, outcome, trace, source,
 * groupCount, elapsedMs }` per JSON log line whose `EventId` is a capture event. Other lines,
 * JSON or not, are skipped.
 */
export function parseCaptureEvents(text) {
  const events = []
  for (const line of String(text).split('\n')) {
    const start = line.indexOf('{')
    if (start === -1) {
      continue
    }
    let entry
    try {
      entry = JSON.parse(line.slice(start))
    } catch {
      continue
    }
    const eventId = Number(entry?.EventId)
    const outcome = CAPTURE_EVENTS[eventId]
    if (outcome === undefined) {
      continue
    }
    const state = entry.State ?? {}
    events.push({
      at: Date.parse(entry.Timestamp),
      eventId,
      outcome,
      trace: traceOf(state.traceId),
      source: typeof state.source === 'string' ? state.source : null,
      groupCount: finiteOrNull(state.groupCount),
      elapsedMs: finiteOrNull(state.elapsedMs),
    })
  }
  return events
}

/**
 * Assigns `events` to `windows` (`[{ key, start, end, traces }]`, wall-clock milliseconds and a
 * Set of the window's request traces). Returns `{ correlation, byWindow, unattributed }`:
 * `correlation` is `trace` when any event carries one of the windows' traces (then only such
 * events count, so other users' captures never do), `time` when none does, and `none` when there
 * are no events. `byWindow` maps each key to its events.
 */
export function attributeCaptures(events, windows, { toleranceMs = 0 } = {}) {
  const byWindow = new Map(windows.map((window) => [window.key, []]))
  const owner = new Map()
  for (const window of windows) {
    for (const trace of window.traces ?? []) {
      owner.set(trace, window.key)
    }
  }
  const traced = events.filter((event) => event.trace !== null && owner.has(event.trace))
  if (traced.length > 0) {
    for (const event of traced) {
      byWindow.get(owner.get(event.trace)).push(event)
    }
    return { correlation: 'trace', byWindow, unattributed: events.length - traced.length }
  }
  let unattributed = 0
  for (const event of events) {
    const window = windows.find((candidate) => event.at >= candidate.start - toleranceMs && event.at <= candidate.end + toleranceMs)
    if (window === undefined) {
      unattributed += 1
    } else {
      byWindow.get(window.key).push(event)
    }
  }
  return { correlation: events.length === 0 ? 'none' : 'time', byWindow, unattributed }
}

/**
 * One window's capture evidence. `expected` is the number of captures its requests must make:
 * one per mutation, none otherwise. `sources` and `groupCounts`, when given, list the only
 * values its captures may carry. `complete` holds when exactly that many completed, none
 * failed, and every capture carried an allowed source and group count. `elapsed` summarizes the
 * completed captures' own elapsed time.
 */
export function summarizeCaptures(events, expected, { sources: allowedSources, groupCounts: allowedGroupCounts } = {}) {
  const outcomes = {}
  for (const event of events) {
    outcomes[event.outcome] = (outcomes[event.outcome] ?? 0) + 1
  }
  const completed = events.filter((event) => CAPTURE_SUCCESSES.has(event.outcome))
  const failures = events.length - completed.length
  const sorted = (values) => [...new Set(values)].sort((left, right) => (left === null ? 1 : right === null ? -1 : left < right ? -1 : left > right ? 1 : 0))
  const sources = sorted(events.map((event) => event.source))
  const groupCounts = sorted(events.map((event) => event.groupCount))
  const unexpectedSources = allowedSources === undefined ? [] : sources.filter((source) => !allowedSources.includes(source))
  const unexpectedGroupCounts = allowedGroupCounts === undefined ? [] : groupCounts.filter((count) => !allowedGroupCounts.includes(count))
  return {
    expected,
    completed: completed.length,
    failures,
    complete: completed.length === expected && failures === 0 && unexpectedSources.length === 0 && unexpectedGroupCounts.length === 0,
    outcomes,
    sources,
    groupCounts,
    unexpectedSources,
    unexpectedGroupCounts,
    elapsed: summarizeLatencies(completed.map((event) => event.elapsedMs).filter((value) => value !== null)),
  }
}
