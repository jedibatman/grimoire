// The checked-in table map (tables.json): loading, structural checks, and the
// completeness rules that keep any source column or table from being lost silently.
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

export const TABLE_MAP_FILE = fileURLToPath(new URL('../tables.json', import.meta.url))

export function loadTableMap(file = TABLE_MAP_FILE) {
  const map = JSON.parse(readFileSync(file, 'utf8'))
  const problems = validateTableMap(map)
  if (problems.length > 0) {
    throw new Error(`tables.json is invalid:\n  ${problems.join('\n  ')}`)
  }
  return map
}

/** The map's groups in an order where every parent comes before its children. */
export function groupOrder(map) {
  const order = []
  const visit = (name, path = []) => {
    if (order.includes(name)) {
      return
    }
    if (path.includes(name)) {
      throw new Error(`group parents form a cycle: ${[...path, name].join(' -> ')}`)
    }
    for (const parent of map.groups[name]?.parents ?? []) {
      visit(parent, [...path, name])
    }
    order.push(name)
  }
  for (const name of Object.keys(map.groups)) {
    visit(name)
  }
  return order
}

/** The group's table entries, in map (foreign-key) order. */
export function tablesOf(map, group) {
  return map.tables.filter((entry) => entry.group === group)
}

/** Groups that name `group` as a parent, directly or through another group. */
export function descendantGroups(map, group) {
  const found = new Set()
  let added = true
  while (added) {
    added = false
    for (const [name, definition] of Object.entries(map.groups)) {
      if (!found.has(name) && definition.parents.some((parent) => parent === group || found.has(parent))) {
        found.add(name)
        added = true
      }
    }
  }
  return groupOrder(map).filter((name) => found.has(name))
}

/** The delete actions a reference may declare: what the import does to a row whose parent is missing from the destination. */
export const DELETE_ACTIONS = ['cascade', 'set null']

/** The app name of a copied source column. */
export function appColumn(entry, sourceColumn) {
  return entry.columns.find(([source]) => source === sourceColumn)?.[1]
}

/**
 * Where one reference points: the parent's map entry, whether it is in the same group (and
 * so staged by the same import), and the child and parent columns by their app names.
 */
export function referenceTarget(map, entry, reference) {
  const parent = map.tables.find((candidate) => candidate.source === reference.table)
  if (!parent) {
    throw new Error(`${entry.source}.${reference.column} references unmapped table ${reference.table}`)
  }
  return {
    parent,
    sameGroup: parent.group === entry.group,
    column: appColumn(entry, reference.column),
    parentColumn: appColumn(parent, reference.parentColumn),
  }
}

/**
 * The import's adjustment report from the session's rows (`[{ table, column, action, key }]`,
 * where action is `dropped` or `nulled`): per app table, the dropped and nulled counts and
 * primary keys, never other row data. Every table of the group is listed. `dropped` counts
 * rows; `nulled` counts column values, so a row nulled in two columns counts twice.
 */
export function summarizeAdjustments(entries, rows) {
  return entries.map((entry) => {
    const mine = rows.filter((row) => row.table === entry.app)
    const droppedKeys = mine.filter((row) => row.action === 'dropped').map((row) => row.key)
    const nulledKeys = {}
    for (const row of mine.filter((candidate) => candidate.action === 'nulled')) {
      ;(nulledKeys[row.column] ??= []).push(row.key)
    }
    return {
      table: entry.app,
      dropped: droppedKeys.length,
      droppedKeys,
      nulled: Object.values(nulledKeys).reduce((sum, keys) => sum + keys.length, 0),
      nulledKeys,
    }
  })
}

/** Structural problems with the map itself. */
export function validateTableMap(map) {
  const problems = []
  const groups = map?.groups ?? {}
  if (!Array.isArray(map?.tables) || !Array.isArray(map?.pending) || !Array.isArray(map?.skipped)) {
    return ['tables.json needs tables, pending, and skipped arrays']
  }
  for (const [name, definition] of Object.entries(groups)) {
    for (const parent of definition.parents ?? []) {
      if (!Object.hasOwn(groups, parent)) {
        problems.push(`group ${name} names unknown parent ${parent}`)
      }
    }
    if (!['refuse', 'omit'].includes(definition.missingParents)) {
      problems.push(`group ${name} must say whether rows with a missing parent refuse or are omitted`)
    }
    const shape = definition.shape ?? {}
    if (!(shape.from === 'marker' || (shape.from === 'shape_versions' && typeof shape.name === 'string')) || typeof shape.version !== 'string') {
      problems.push(`group ${name} has no valid shape version`)
    }
  }
  try {
    groupOrder(map)
  } catch (error) {
    problems.push(error.message)
  }

  const sources = new Map()
  const apps = new Set()
  for (const entry of map.tables) {
    const label = `${entry.group}/${entry.source}`
    if (!Object.hasOwn(groups, entry.group)) {
      problems.push(`${label}: unknown group`)
    }
    if (sources.has(entry.source)) {
      problems.push(`${label}: source table is mapped twice`)
    }
    sources.set(entry.source, entry)
    if (apps.has(entry.app)) {
      problems.push(`${label}: app table ${entry.app} is mapped twice`)
    }
    apps.add(entry.app)
    const copiedSource = entry.columns.map(([source]) => source)
    const copiedApp = entry.columns.map(([, app]) => app)
    for (const [list, what] of [
      [copiedSource, 'source column'],
      [copiedApp, 'app column'],
    ]) {
      const seen = new Set()
      for (const column of list) {
        if (seen.has(column)) {
          problems.push(`${label}: ${what} ${column} is copied twice`)
        }
        seen.add(column)
      }
    }
    for (const column of entry.dropped) {
      if (copiedSource.includes(column)) {
        problems.push(`${label}: ${column} is both copied and dropped`)
      }
    }
    for (const column of entry.appOnly) {
      if (copiedApp.includes(column)) {
        problems.push(`${label}: app column ${column} is both copied and left at its default`)
      }
    }
    if (!Array.isArray(entry.key) || entry.key.length === 0 || entry.key.some((column) => !copiedApp.includes(column))) {
      problems.push(`${label}: the key must be copied app columns`)
    }
    for (const reference of entry.references) {
      if (!copiedSource.includes(reference.column)) {
        problems.push(`${label}: reference column ${reference.column} is not copied`)
      }
      if (reference.deleteAction !== undefined && !DELETE_ACTIONS.includes(reference.deleteAction)) {
        problems.push(`${label}: reference ${reference.column} has delete action ${JSON.stringify(reference.deleteAction)}, not ${DELETE_ACTIONS.join(' or ')}`)
      }
      if (reference.deleteAction === 'set null' && entry.key.includes(appColumn(entry, reference.column))) {
        problems.push(`${label}: reference ${reference.column} is part of the key and cannot be set null`)
      }
    }
  }

  // A group that declares any delete action can drop rows, so each of its same-group references
  // must say what happens to a dropped row's children; without one their foreign key fails the copy.
  const adjustingGroups = new Set(
    map.tables.filter((entry) => entry.references.some((reference) => reference.deleteAction !== undefined)).map((entry) => entry.group),
  )

  // References point at a table of the same group listed earlier, or of a parent group.
  map.tables.forEach((entry, index) => {
    const allowedGroups = new Set([entry.group, ...ancestorGroups(map, entry.group)])
    for (const reference of entry.references) {
      const parent = sources.get(reference.table)
      if (!parent || !allowedGroups.has(parent.group)) {
        problems.push(`${entry.group}/${entry.source}: references ${reference.table}, which is not in this group or a parent group`)
      } else if (parent.group === entry.group && map.tables.indexOf(parent) > index) {
        problems.push(`${entry.group}/${entry.source}: must come after ${reference.table} in foreign-key order`)
      }
      if (parent?.group === entry.group && adjustingGroups.has(entry.group) && reference.deleteAction === undefined) {
        problems.push(
          `${entry.group}/${entry.source}: same-group reference ${reference.column} needs a deleteAction, because group ${entry.group} declares delete actions`,
        )
      }
    }
  })

  for (const pending of map.pending) {
    if (sources.has(pending.source)) {
      problems.push(`${pending.source} is both mapped and pending`)
    }
    if (Object.hasOwn(groups, pending.group)) {
      problems.push(`pending table ${pending.source} names group ${pending.group}, which the map already defines`)
    }
    if (typeof pending.owner !== 'string' || pending.owner === '') {
      problems.push(`pending table ${pending.source} names no owning change`)
    }
  }
  for (const skipped of map.skipped) {
    if (typeof skipped.reason !== 'string' || skipped.reason === '' || (!skipped.source && !skipped.prefix)) {
      problems.push(`skipped entry ${JSON.stringify(skipped)} needs a source or prefix and a reason`)
    }
    for (const entry of map.tables) {
      if (skipped.source === entry.source || (skipped.prefix && entry.source.startsWith(skipped.prefix))) {
        problems.push(`${entry.source} is both mapped and skipped`)
      }
    }
  }
  return problems
}

function ancestorGroups(map, group) {
  const found = new Set()
  const visit = (name) => {
    for (const parent of map.groups[name]?.parents ?? []) {
      if (!found.has(parent)) {
        found.add(parent)
        visit(parent)
      }
    }
  }
  visit(group)
  return [...found]
}

/** How the map treats one source table: `mapped`, `pending`, `skipped`, or null. */
export function classifySourceTable(map, schema, table) {
  if (schema !== 'public') {
    return null
  }
  if (map.tables.some((entry) => entry.source === table)) {
    return 'mapped'
  }
  if (map.pending.some((entry) => entry.source === table)) {
    return 'pending'
  }
  if (map.skipped.some((entry) => entry.source === table || (entry.prefix && table.startsWith(entry.prefix)))) {
    return 'skipped'
  }
  return null
}

/**
 * The completeness refusals against the restored copy. `sourceTables` is
 * `[{ schema, table, columns: [...] }]` and `counts` maps `<schema>.<table>` to its rows.
 * Refuses a mapped table that is missing, a source column that is neither copied nor
 * dropped, a mapped column the source lacks, and any table with rows that the map neither
 * maps, lists as pending, nor skips.
 */
export function checkCompleteness(map, sourceTables, counts) {
  const problems = []
  const byName = new Map(sourceTables.filter((table) => table.schema === 'public').map((table) => [table.table, table]))
  for (const entry of map.tables) {
    const table = byName.get(entry.source)
    if (!table) {
      problems.push(`source table ${entry.source} is missing`)
      continue
    }
    const known = new Set([...entry.columns.map(([source]) => source), ...entry.dropped])
    for (const column of table.columns) {
      if (!known.has(column)) {
        problems.push(`source column ${entry.source}.${column} is neither copied nor dropped`)
      }
    }
    for (const column of known) {
      if (!table.columns.includes(column)) {
        problems.push(`source table ${entry.source} has no column ${column}`)
      }
    }
  }
  for (const table of sourceTables) {
    const rows = counts[`${table.schema}.${table.table}`]
    if (classifySourceTable(map, table.schema, table.table) === null && rows !== 0) {
      problems.push(
        `source table ${table.schema}.${table.table} holds ${rows ?? 'an unknown number of'} row(s) and is neither mapped, pending, nor skipped`,
      )
    }
  }
  return problems
}

/** Refuses when an app table's columns are not exactly the copied columns plus the declared app-only ones. */
export function checkAppColumns(entries, tableFacts) {
  const problems = []
  for (const entry of entries) {
    const actual = (tableFacts[entry.app]?.columns ?? []).map((column) => column.name)
    const expected = [...entry.columns.map(([, app]) => app), ...entry.appOnly]
    const missing = expected.filter((column) => !actual.includes(column))
    const extra = actual.filter((column) => !expected.includes(column))
    if (missing.length > 0) {
      problems.push(`app table ${entry.app} lacks ${missing.join(', ')}`)
    }
    if (extra.length > 0) {
      problems.push(`app table ${entry.app} has unmapped column(s) ${extra.join(', ')}`)
    }
  }
  return problems
}

/**
 * The missing-parent report. `results` is `[{ table, column, parent, missing }]`. Returns
 * `{ report, problems }`: every row with a missing parent is reported; it is a problem
 * when the group refuses such rows.
 */
export function judgeMissingParents(map, group, results) {
  const report = results.filter((result) => Number(result.missing) > 0)
  const problems =
    map.groups[group].missingParents === 'refuse'
      ? report.map((result) => `${result.missing} ${result.table} row(s) reference a missing ${result.parent} row through ${result.column}`)
      : []
  return { report, problems }
}

/** The app column types, in copied-column order, from the destination's facts. */
export function appTypes(entry, tableFacts) {
  const columns = tableFacts[entry.app]?.columns ?? []
  return entry.columns.map(([, app]) => {
    const column = columns.find((candidate) => candidate.name === app)
    if (!column) {
      throw new Error(`app table ${entry.app} has no column ${app}`)
    }
    return column.type
  })
}

/** The source column names of the app key columns. */
export function sourceKey(entry) {
  return entry.key.map((app) => entry.columns.find(([, column]) => column === app)[0])
}
