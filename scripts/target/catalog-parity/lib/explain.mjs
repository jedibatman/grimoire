// Target plan capture through auto_explain (migrate-catalog-ingestion-operations design
// Decision 13): the role settings, the `docker logs --timestamps` parser, the per-workload time
// windows, and the scan and sort findings. Pure; unit-tested in explain.test.mjs.
import { createHash } from 'node:crypto'

import { quoteIdent, quoteLiteral } from './docker.mjs'

export const WEB_ROLE = 'grimoire_web'
/** The settings the capture adds to the web role in the target database, in order. */
export const AUTO_EXPLAIN_SETTINGS = [
  ['session_preload_libraries', 'auto_explain'],
  ['auto_explain.log_min_duration', '0'],
  ['auto_explain.log_analyze', 'on'],
  ['auto_explain.log_buffers', 'on'],
  ['auto_explain.log_format', 'json'],
]
export const CATALOG_RELATION_PREFIX = 'catalog_'

const SORT_NODES = new Set(['Sort', 'Incremental Sort'])
const DOCKER_TIMESTAMP = /^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?Z) ?(.*)$/u
const PLAN_HEADER = /\bLOG:\s+duration: ([0-9.]+) ms\s+plan:\s*(.*)$/u
const BACKEND_PID = /\[(\d+)\]/u

/** `LOAD`, then one `ALTER ROLE … IN DATABASE … SET` per setting. */
export function enableSql(database, role = WEB_ROLE) {
  return [
    "LOAD 'auto_explain';",
    ...AUTO_EXPLAIN_SETTINGS.map(([name, value]) => `ALTER ROLE ${quoteIdent(role)} IN DATABASE ${quoteIdent(database)} SET ${name} = ${quoteLiteral(value)};`),
    '',
  ].join('\n')
}

/** One `ALTER ROLE … IN DATABASE … RESET` per setting, in reverse order. */
export function resetSql(database, role = WEB_ROLE) {
  return [
    "LOAD 'auto_explain';",
    ...[...AUTO_EXPLAIN_SETTINGS].reverse().map(([name]) => `ALTER ROLE ${quoteIdent(role)} IN DATABASE ${quoteIdent(database)} RESET ${name};`),
    '',
  ].join('\n')
}

/** One-line `jsonb` snapshot of every `pg_db_role_setting` row, in a stable order. */
export function roleSettingsSnapshotSql() {
  return (
    "SELECT coalesce(jsonb_agg(jsonb_build_array(coalesce(d.datname, ''), coalesce(r.rolname, ''), s.setconfig) " +
    "ORDER BY coalesce(d.datname, ''), coalesce(r.rolname, '')), '[]'::jsonb)::text " +
    'FROM pg_db_role_setting s LEFT JOIN pg_database d ON d.oid = s.setdatabase LEFT JOIN pg_roles r ON r.oid = s.setrole;'
  )
}

/** Capture settings already present for `role` in `database`; a non-empty list refuses the capture. */
export function leftoverSettings(snapshot, database, role = WEB_ROLE) {
  const names = new Set(AUTO_EXPLAIN_SETTINGS.map(([name]) => name))
  return snapshot
    .filter(([datname, rolname]) => datname === database && rolname === role)
    .flatMap(([, , config]) => config ?? [])
    .filter((entry) => names.has(entry.slice(0, entry.indexOf('='))))
}

/** True when two snapshots are identical. */
export function sameSnapshot(before, after) {
  return JSON.stringify(before) === JSON.stringify(after)
}

/**
 * auto_explain plans from `docker logs --timestamps` output. A log entry starts at a line whose
 * text (after Docker's timestamp) does not begin with whitespace; PostgreSQL's stderr log
 * continues a multi-line message on tab-indented lines. Each plan carries the Docker timestamp
 * of its header line, the duration, the backend pid when the prefix shows one, and the JSON.
 */
export function parseAutoExplainLog(text) {
  const entries = []
  let current = null
  const finish = () => {
    if (current?.isPlan) {
      const body = [current.inline, ...current.lines].join('\n').trim()
      try {
        const document = JSON.parse(body)
        entries.push({ at: current.at, durationMs: current.durationMs, pid: current.pid, queryText: document['Query Text'] ?? null, plan: document.Plan ?? null })
      } catch {
        entries.push({ at: current.at, durationMs: current.durationMs, pid: current.pid, queryText: null, plan: null, unparsed: body.slice(0, 200) })
      }
    }
    current = null
  }
  for (const raw of String(text).split('\n')) {
    const stamped = DOCKER_TIMESTAMP.exec(raw)
    const at = stamped ? stamped[1] : null
    const line = stamped ? stamped[2] : raw
    if (line === '' && current === null) {
      continue
    }
    if (current !== null && /^\s/u.test(line)) {
      current.lines.push(line.replace(/^\t/u, ''))
      continue
    }
    finish()
    const header = PLAN_HEADER.exec(line)
    current = header
      ? { isPlan: true, at, durationMs: Number(header[1]), pid: BACKEND_PID.exec(line.slice(0, header.index))?.[1] ?? null, inline: header[2], lines: [] }
      : { isPlan: false, lines: [] }
  }
  finish()
  return entries
}

/** Every node of a plan tree, depth first, with the relations scanned beneath each. */
export function planNodes(plan) {
  const nodes = []
  const walk = (node) => {
    const below = []
    for (const child of node.Plans ?? []) {
      below.push(...walk(child))
    }
    const relations = node['Relation Name'] ? [node['Relation Name'], ...below] : below
    nodes.push({ node, relations: [...new Set(relations)] })
    return relations
  }
  if (plan) {
    walk(plan)
  }
  return nodes
}

/** Index names a plan uses. */
export function indexesUsed(plan) {
  return [...new Set(planNodes(plan).map(({ node }) => node['Index Name']).filter(Boolean))].sort()
}

function isCatalogRelation(name) {
  return typeof name === 'string' && name.startsWith(CATALOG_RELATION_PREFIX)
}

/** Whitespace-normalized query text and a short hash of it. */
export function queryFingerprint(queryText) {
  const normalized = String(queryText ?? '').replace(/\s+/gu, ' ').trim()
  return { text: normalized.slice(0, 240), hash: createHash('sha256').update(normalized).digest('hex').slice(0, 12) }
}

/**
 * Sequential scans on a catalog relation and sorts above one. A finding's signature names the
 * node kind, relation or relations, sort key or filter, and the query, so repeats aggregate.
 */
export function planFindings(entry) {
  const query = queryFingerprint(entry.queryText)
  const findings = []
  for (const { node, relations } of planNodes(entry.plan)) {
    const type = node['Node Type']
    if (type === 'Seq Scan' && isCatalogRelation(node['Relation Name'])) {
      findings.push({
        kind: 'seq-scan',
        nodeType: node['Parallel Aware'] ? 'Parallel Seq Scan' : 'Seq Scan',
        relations: [node['Relation Name']],
        filter: node.Filter ?? null,
        actualRows: node['Actual Rows'] ?? null,
        actualLoops: node['Actual Loops'] ?? null,
        rowsRemovedByFilter: node['Rows Removed by Filter'] ?? null,
        query,
      })
    } else if (SORT_NODES.has(type) && relations.some(isCatalogRelation)) {
      findings.push({
        kind: 'sort',
        nodeType: type,
        relations: relations.filter(isCatalogRelation).sort(),
        sortKey: node['Sort Key'] ?? null,
        sortMethod: node['Sort Method'] ?? null,
        sortSpaceType: node['Sort Space Type'] ?? null,
        actualRows: node['Actual Rows'] ?? null,
        actualLoops: node['Actual Loops'] ?? null,
        query,
      })
    }
  }
  return findings.map((finding) => ({ ...finding, signature: findingSignature(finding) }))
}

export function findingSignature(finding) {
  const detail = finding.kind === 'sort' ? JSON.stringify(finding.sortKey) : String(finding.filter)
  return `${finding.nodeType} on ${finding.relations.join('+')} [${detail}] q:${finding.query.hash}`
}

/** `[start, end)` windows padded by `padMs`; returns the id whose window contains `at`, else null. */
export function assignWindow(at, windows, padMs = 0) {
  const time = Date.parse(at)
  if (Number.isNaN(time)) {
    return null
  }
  const match = windows.find((window) => time >= Date.parse(window.start) - padMs && time < Date.parse(window.end) + padMs)
  return match ? match.id : null
}

/**
 * Per-workload report from parsed plans. Plans outside every window are dropped; plans in the
 * `idle` window mark matching signatures as background (health checks, the worker), so a reader
 * can tell them from the workload's own statements.
 */
export function summarizeCapture(entries, windows, { padMs = 0, idleId = 'idle' } = {}) {
  const byWindow = new Map(windows.map((window) => [window.id, []]))
  for (const entry of entries) {
    const id = assignWindow(entry.at, windows, padMs)
    if (id !== null) {
      byWindow.get(id).push(entry)
    }
  }
  const background = new Set((byWindow.get(idleId) ?? []).flatMap((entry) => planFindings(entry).map((finding) => finding.signature)))
  const summaries = []
  for (const window of windows) {
    if (window.id === idleId) {
      continue
    }
    const plans = byWindow.get(window.id)
    const aggregated = new Map()
    const indexes = new Set()
    for (const entry of plans) {
      for (const name of indexesUsed(entry.plan)) {
        indexes.add(name)
      }
      for (const finding of planFindings(entry)) {
        const existing = aggregated.get(finding.signature)
        if (existing) {
          existing.occurrences += 1
          existing.maxDurationMs = Math.max(existing.maxDurationMs, entry.durationMs)
        } else {
          aggregated.set(finding.signature, { ...finding, occurrences: 1, maxDurationMs: entry.durationMs, background: background.has(finding.signature) })
        }
      }
    }
    const findings = [...aggregated.values()].sort((left, right) => left.signature.localeCompare(right.signature))
    summaries.push({
      id: window.id,
      window: { start: window.start, end: window.end },
      requests: window.requests ?? null,
      statuses: window.statuses ?? null,
      plansCaptured: plans.length,
      unparsedPlans: plans.filter((entry) => entry.plan === null).length,
      indexesUsed: [...indexes].sort(),
      findings,
      workloadFindings: findings.filter((finding) => !finding.background).length,
    })
  }
  return { idlePlans: byWindow.get(idleId)?.length ?? 0, backgroundSignatures: [...background].sort(), workloads: summaries }
}
