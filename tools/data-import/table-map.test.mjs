import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { test } from 'node:test'

import {
  checkAppColumns,
  checkCompleteness,
  classifySourceTable,
  descendantGroups,
  groupOrder,
  judgeMissingParents,
  loadTableMap,
  summarizeAdjustments,
  tablesOf,
  validateTableMap,
} from './lib/table-map.mjs'

const map = loadTableMap()
const sourceSchema = JSON.parse(readFileSync(new URL('./testing/source-schema.json', import.meta.url), 'utf8')).tables.map((table) => ({
  schema: 'public',
  ...table,
}))
const zeroCounts = Object.fromEntries(sourceSchema.map((table) => [`public.${table.table}`, 0]))

// One manifest per shape. A group names its shape: the marker (the identity manifest) or a
// shape_versions row, which several groups may share (decks and banlists name `decks`).
const MANIFESTS = {
  identity: '../../src/backend/Grimoire.Server/Features/Accounts/Internal/Persistence/IdentityShape.v1.json',
  catalog: '../../src/backend/Grimoire.Server/Features/Catalog/Internal/Persistence/CatalogShape.v1.json',
  collection: '../../src/backend/Grimoire.Server/Features/Collection/Internal/Persistence/CollectionShape.v1.json',
  decks: '../../src/backend/Grimoire.Server/Features/Decks/Internal/Persistence/DeckShape.v1.json',
  analytics: '../../src/backend/Grimoire.Server/Features/Analytics/Internal/Persistence/AnalyticsShape.v1.json',
  rules: '../../src/backend/Grimoire.Server/Features/Playtesting/Internal/Persistence/RulesShape.v1.json',
}
const shapeOf = (group) => (map.groups[group].shape.from === 'marker' ? 'identity' : map.groups[group].shape.name)
const manifestOf = (shape) => JSON.parse(readFileSync(new URL(MANIFESTS[shape], import.meta.url), 'utf8'))
const groupsOf = (shape) => Object.keys(map.groups).filter((group) => shapeOf(group) === shape)
const ON_DELETE = { c: 'cascade', n: 'set null', a: 'no action', r: 'restrict', d: 'set default' }

test('the checked-in table map is structurally valid', () => {
  assert.deepEqual(validateTableMap(map), [])
})

test('every group names one of the known manifests, and each manifest lists the groups that name it', () => {
  assert.deepEqual(Object.fromEntries(Object.keys(MANIFESTS).map((shape) => [shape, groupsOf(shape)])), {
    identity: ['identity'],
    catalog: ['catalog'],
    collection: ['collection'],
    decks: ['decks', 'banlists'],
    analytics: ['analytics'],
    rules: ['rules'],
  })
  assert.deepEqual(Object.keys(map.groups).filter((group) => !MANIFESTS[shapeOf(group)]), [])
})

test('the map covers the identity, catalog, collection, decks, banlists, analytics, and rules groups with the declared tables and parents', () => {
  assert.deepEqual(Object.keys(map.groups), ['identity', 'catalog', 'collection', 'decks', 'banlists', 'analytics', 'rules'])
  assert.deepEqual(tablesOf(map, 'identity').map((entry) => entry.app), ['users', 'external_identities'])
  assert.deepEqual(tablesOf(map, 'catalog').map((entry) => entry.app), [
    'catalog_imports',
    'catalog_sets',
    'catalog_oracle_cards',
    'catalog_prints',
    'catalog_pricing_refreshes',
    'catalog_refresh_signal_evaluations',
  ])
  assert.deepEqual(tablesOf(map, 'collection').map((entry) => entry.app), ['cards'])
  assert.deepEqual(tablesOf(map, 'decks').map((entry) => entry.app), ['decks', 'deck_entries', 'deck_commanders'])
  assert.deepEqual(tablesOf(map, 'banlists').map((entry) => entry.app), ['mtg_banlist_snapshots', 'mtg_banlist_entries'])
  assert.deepEqual(tablesOf(map, 'analytics').map((entry) => entry.app), ['collection_value_snapshots', 'collection_value_snapshot_positions', 'product_events'])
  assert.deepEqual(tablesOf(map, 'rules').map((entry) => entry.app), ['mtg_rulesets', 'mtg_rule_entries'])
  assert.deepEqual(map.groups.collection.parents, ['identity', 'catalog'])
  assert.deepEqual(map.groups.decks.parents, ['identity', 'catalog'])
  assert.deepEqual(map.groups.banlists.parents, ['catalog'])
  assert.deepEqual(map.groups.analytics.parents, ['identity'])
  assert.equal(map.groups.analytics.missingParents, 'refuse', 'analytics: a parent missing from the source copy refuses')
  assert.equal(map.groups.analytics.owner, 'migrate-analytics')
  assert.deepEqual(map.groups.rules.parents, [], 'the rules tables reference no other group')
  assert.equal(map.groups.rules.missingParents, 'refuse')
  assert.equal(map.groups.rules.owner, 'migrate-commander-playtesting')
  for (const group of ['decks', 'banlists']) {
    assert.equal(map.groups[group].missingParents, 'refuse', `${group}: a parent missing from the source copy refuses`)
    assert.equal(map.groups[group].owner, 'migrate-decks-and-import')
  }
  assert.deepEqual(groupOrder(map), ['identity', 'catalog', 'collection', 'decks', 'banlists', 'analytics', 'rules'])
  assert.deepEqual(descendantGroups(map, 'identity'), ['collection', 'decks', 'analytics'])
  assert.deepEqual(descendantGroups(map, 'catalog'), ['collection', 'decks', 'banlists'])
  assert.deepEqual(descendantGroups(map, 'collection'), [])
  assert.deepEqual(descendantGroups(map, 'decks'), [])
  assert.deepEqual(descendantGroups(map, 'analytics'), [])
  assert.deepEqual(descendantGroups(map, 'rules'), [])
})

test('each group pins the manifest version of the shape it was written for', () => {
  for (const group of Object.keys(map.groups)) {
    assert.equal(map.groups[group].shape.version, manifestOf(shapeOf(group)).version, group)
  }
  assert.equal(map.groups.identity.shape.from, 'marker')
  assert.deepEqual(map.groups.catalog.shape, { from: 'shape_versions', name: 'catalog', version: 'v1' })
  assert.deepEqual(map.groups.collection.shape, { from: 'shape_versions', name: 'collection', version: 'v1' })
  assert.deepEqual(map.groups.decks.shape, { from: 'shape_versions', name: 'decks', version: 'v1' })
  assert.deepEqual(map.groups.banlists.shape, { from: 'shape_versions', name: 'decks', version: 'v1' })
  assert.deepEqual(map.groups.analytics.shape, { from: 'shape_versions', name: 'analytics', version: 'v1' })
  assert.deepEqual(map.groups.rules.shape, { from: 'shape_versions', name: 'rules', version: 'v1' })
})

test('the groups that share a manifest map disjoint tables whose union is the manifest\'s tables', () => {
  for (const shape of Object.keys(MANIFESTS)) {
    const tables = groupsOf(shape).flatMap((group) => tablesOf(map, group).map((entry) => entry.app))
    assert.equal(new Set(tables).size, tables.length, `${shape}: a table is mapped by two groups`)
    assert.deepEqual(tables.sort(), manifestOf(shape).tables.map((table) => table.name).sort(), shape)
  }
})

test('per group, copied plus app-only columns equal the manifest columns of each mapped table', () => {
  for (const group of Object.keys(map.groups)) {
    const manifest = manifestOf(shapeOf(group))
    const entries = tablesOf(map, group)
    const facts = Object.fromEntries(
      entries.map((entry) => [entry.app, { columns: manifest.columns.filter((column) => column.table === entry.app).map((column) => ({ name: column.name })) }]),
    )
    assert.deepEqual(checkAppColumns(entries, facts), [], group)
  }
})

test('the deck, banlist, and analytics tables copy every source column unchanged under its own name', () => {
  const source = new Map(sourceSchema.map((table) => [table.table, table.columns]))
  for (const entry of [...tablesOf(map, 'decks'), ...tablesOf(map, 'banlists'), ...tablesOf(map, 'analytics')]) {
    assert.deepEqual(entry.dropped, [], entry.source)
    assert.deepEqual(entry.appOnly, [], entry.source)
    assert.equal(entry.app, entry.source)
    assert.ok(entry.columns.every(([from, to]) => from === to), entry.source)
    assert.deepEqual(entry.columns.map(([from]) => from).sort(), [...source.get(entry.source)].sort(), entry.source)
  }
})

test('per group, keys are the manifest primary keys, and references cover every foreign key between mapped tables', () => {
  const mappedApps = new Set(map.tables.map((candidate) => candidate.app))
  for (const group of Object.keys(map.groups)) {
    const manifest = manifestOf(shapeOf(group))
    for (const entry of tablesOf(map, group)) {
      const primary = manifest.constraints.find((constraint) => constraint.table === entry.app && constraint.type === 'p')
      assert.deepEqual(entry.key, primary.columns, entry.app)
      const foreign = manifest.constraints
        .filter((constraint) => constraint.table === entry.app && constraint.type === 'f' && mappedApps.has(constraint.referencedTable))
        .map((constraint) => `${constraint.columns[0]}->${constraint.referencedTable}.${constraint.referencedColumns[0]}`)
        .sort()
      const declared = entry.references.map((reference) => `${reference.column}->${reference.table}.${reference.parentColumn}`).sort()
      assert.deepEqual(declared, foreign, entry.app)
    }
  }
})

test('each declared delete action equals the manifest\'s, and every deck, banlist, analytics, and rules reference declares one', () => {
  let declared = 0
  for (const group of Object.keys(map.groups)) {
    const manifest = manifestOf(shapeOf(group))
    for (const entry of tablesOf(map, group)) {
      for (const reference of entry.references) {
        if (['decks', 'banlists', 'analytics', 'rules'].includes(group)) {
          assert.ok(reference.deleteAction, `${entry.app}.${reference.column} declares no delete action`)
        }
        if (reference.deleteAction === undefined) {
          continue
        }
        const constraint = manifest.constraints.find(
          (candidate) => candidate.table === entry.app && candidate.type === 'f' && candidate.columns[0] === reference.column,
        )
        assert.equal(reference.deleteAction, ON_DELETE[constraint.onDelete], `${entry.app}.${reference.column}`)
        declared += 1
      }
    }
  }
  assert.equal(declared, 13)
  const actions = Object.fromEntries(
    [...tablesOf(map, 'decks'), ...tablesOf(map, 'banlists'), ...tablesOf(map, 'analytics')].flatMap((entry) =>
      entry.references.filter((reference) => !tablesOf(map, entry.group).some((parent) => parent.source === reference.table)).map((reference) => [`${entry.app}.${reference.column}`, reference.deleteAction]),
    ),
  )
  assert.deepEqual(actions, {
    'decks.user_id': 'cascade',
    'deck_entries.oracle_card_id': 'cascade',
    'deck_entries.catalog_print_id': 'set null',
    'deck_commanders.oracle_card_id': 'cascade',
    'deck_commanders.catalog_print_id': 'set null',
    'mtg_banlist_entries.oracle_card_id': 'set null',
    'collection_value_snapshots.user_id': 'cascade',
    'product_events.user_id': 'cascade',
  })
  // A position follows its snapshot, so a dropped snapshot drops its positions.
  assert.deepEqual(tablesOf(map, 'analytics')[1].references, [
    { column: 'snapshot_id', table: 'collection_value_snapshots', parentColumn: 'id', deleteAction: 'cascade' },
  ])
})

test('validateTableMap refuses an unknown delete action and a set-null key column', () => {
  const broken = structuredClone(map)
  const entries = broken.tables.find((entry) => entry.source === 'deck_entries')
  entries.references.find((reference) => reference.column === 'oracle_card_id').deleteAction = 'restrict'
  entries.references.push({ column: 'id', table: 'decks', parentColumn: 'id', deleteAction: 'set null' })
  const problems = validateTableMap(broken)
  assert.ok(problems.includes('decks/deck_entries: reference oracle_card_id has delete action "restrict", not cascade or set null'), problems.join('\n'))
  assert.ok(problems.includes('decks/deck_entries: reference id is part of the key and cannot be set null'))
})

test('validateTableMap refuses a same-group reference without a delete action in a group that declares delete actions', () => {
  const broken = structuredClone(map)
  delete broken.tables.find((entry) => entry.source === 'deck_commanders').references.find((reference) => reference.column === 'deck_id').deleteAction
  assert.deepEqual(validateTableMap(broken), [
    'decks/deck_commanders: same-group reference deck_id needs a deleteAction, because group decks declares delete actions',
  ])
  // A group that declares no delete action drops nothing, so its same-group references need none.
  assert.ok(tablesOf(map, 'catalog').some((entry) => entry.references.some((reference) => reference.table === 'catalog_imports' && reference.deleteAction === undefined)))
})

test('the adjustment report counts nulled column values, so a row nulled in two columns counts twice', () => {
  const rows = [
    { table: 'deck_entries', column: 'catalog_print_id', action: 'nulled', key: 'e2' },
    { table: 'deck_entries', column: 'oracle_card_id', action: 'nulled', key: 'e2' },
  ]
  const [, entries] = summarizeAdjustments(tablesOf(map, 'decks'), rows)
  assert.equal(entries.nulled, 2)
  assert.deepEqual(entries.nulledKeys, { catalog_print_id: ['e2'], oracle_card_id: ['e2'] })
})

test('the adjustment report lists every table of the group with its dropped and nulled counts and keys', () => {
  const rows = [
    { table: 'decks', column: 'user_id', action: 'dropped', key: 'd2' },
    { table: 'deck_entries', column: 'deck_id', action: 'dropped', key: 'e4' },
    { table: 'deck_entries', column: 'oracle_card_id', action: 'dropped', key: 'e3' },
    { table: 'deck_entries', column: 'catalog_print_id', action: 'nulled', key: 'e2' },
  ]
  assert.deepEqual(summarizeAdjustments(tablesOf(map, 'decks'), rows), [
    { table: 'decks', dropped: 1, droppedKeys: ['d2'], nulled: 0, nulledKeys: {} },
    { table: 'deck_entries', dropped: 2, droppedKeys: ['e4', 'e3'], nulled: 1, nulledKeys: { catalog_print_id: ['e2'] } },
    { table: 'deck_commanders', dropped: 0, droppedKeys: [], nulled: 0, nulledKeys: {} },
  ])
})

test('the analytics report lists a user\'s cascaded snapshots, positions, and events by key', () => {
  const rows = [
    { table: 'collection_value_snapshots', column: 'user_id', action: 'dropped', key: 's2' },
    { table: 'collection_value_snapshot_positions', column: 'snapshot_id', action: 'dropped', key: 'p3' },
    { table: 'collection_value_snapshot_positions', column: 'snapshot_id', action: 'dropped', key: 'p4' },
    { table: 'product_events', column: 'user_id', action: 'dropped', key: 'v2' },
  ]
  assert.deepEqual(summarizeAdjustments(tablesOf(map, 'analytics'), rows), [
    { table: 'collection_value_snapshots', dropped: 1, droppedKeys: ['s2'], nulled: 0, nulledKeys: {} },
    { table: 'collection_value_snapshot_positions', dropped: 2, droppedKeys: ['p3', 'p4'], nulled: 0, nulledKeys: {} },
    { table: 'product_events', dropped: 1, droppedKeys: ['v2'], nulled: 0, nulledKeys: {} },
  ])
})

test('a position\'s catalog print has no foreign key, so it is copied without a reference or adjustment', () => {
  const positions = map.tables.find((entry) => entry.source === 'collection_value_snapshot_positions')
  assert.ok(positions.columns.some(([source, app]) => source === 'catalog_print_id' && app === 'catalog_print_id'))
  assert.ok(!positions.references.some((reference) => reference.column === 'catalog_print_id'))
  assert.ok(!manifestOf('analytics').constraints.some((constraint) => constraint.type === 'f' && constraint.columns.includes('catalog_print_id')))
})

test('foreign keys to tables outside the map point only at app-only columns that stay null', () => {
  const shape = manifestOf('catalog')
  const outside = shape.constraints.filter((constraint) => constraint.type === 'f' && constraint.referencedTable === 'jobs')
  assert.ok(outside.length > 0)
  for (const constraint of outside) {
    const entry = map.tables.find((candidate) => candidate.app === constraint.table)
    assert.ok(entry.appOnly.includes(constraint.columns[0]), `${constraint.table}.${constraint.columns[0]}`)
  }
})

test('the source snapshot_job_id holds a job-queue identifier: it is dropped and never copied by name', () => {
  const entry = map.tables.find((candidate) => candidate.source === 'catalog_refresh_signal_evaluations')
  assert.ok(entry.dropped.includes('snapshot_job_id'))
  assert.ok(entry.appOnly.includes('snapshot_job_id'))
  for (const candidate of map.tables) {
    for (const [source, app] of candidate.columns) {
      assert.notEqual(source, 'snapshot_job_id', candidate.source)
      assert.notEqual(app, 'snapshot_job_id', candidate.app)
      assert.notEqual(app, 'job_id', candidate.app)
    }
  }
})

test('users drops only analytics_access and copies hashed_password unchanged', () => {
  const users = map.tables.find((candidate) => candidate.source === 'users')
  assert.deepEqual(users.dropped, ['analytics_access'])
  assert.ok(users.columns.some(([source, app]) => source === 'hashed_password' && app === 'hashed_password'))
})

test('the map is complete against the source schema replayed from its migrations', () => {
  const counts = { ...zeroCounts, 'public.users': 3, 'public.decks': 2, 'public.oauth_tokens': 5, 'public.users_tokens': 1 }
  assert.deepEqual(checkCompleteness(map, sourceSchema, counts), [])
})

test('a source column that is neither copied nor dropped is refused by name', () => {
  const schema = sourceSchema.map((table) => (table.table === 'cards' ? { ...table, columns: [...table.columns, 'grade'] } : table))
  assert.deepEqual(checkCompleteness(map, schema, zeroCounts), ['source column cards.grade is neither copied nor dropped'])
})

test('an analytics source column the map does not list is refused by name, as is an analytics column the source lacks', () => {
  const extra = sourceSchema.map((table) => (table.table === 'product_events' ? { ...table, columns: [...table.columns, 'session_id'] } : table))
  assert.deepEqual(checkCompleteness(map, extra, zeroCounts), ['source column product_events.session_id is neither copied nor dropped'])
  const lacking = sourceSchema.map((table) =>
    table.table === 'collection_value_snapshot_positions' ? { ...table, columns: table.columns.filter((column) => column !== 'position_key') } : table,
  )
  assert.deepEqual(checkCompleteness(map, lacking, zeroCounts), ['source table collection_value_snapshot_positions has no column position_key'])
})

test('a mapped column the source lacks, and a missing mapped table, are refused', () => {
  const schema = sourceSchema
    .filter((table) => table.table !== 'catalog_sets')
    .map((table) => (table.table === 'users' ? { ...table, columns: table.columns.filter((column) => column !== 'product_tier') } : table))
  assert.deepEqual(checkCompleteness(map, schema, zeroCounts), ['source table users has no column product_tier', 'source table catalog_sets is missing'])
})

test('a source table with rows that is neither mapped, pending, nor skipped is refused; an empty one is not', () => {
  const schema = [...sourceSchema, { schema: 'public', table: 'items', columns: ['id'] }, { schema: 'audit', table: 'log', columns: ['id'] }]
  assert.deepEqual(checkCompleteness(map, schema, { ...zeroCounts, 'public.items': 0, 'audit.log': 0 }), [])
  assert.deepEqual(checkCompleteness(map, schema, { ...zeroCounts, 'public.items': 4, 'audit.log': 1 }), [
    'source table public.items holds 4 row(s) and is neither mapped, pending, nor skipped',
    'source table audit.log holds 1 row(s) and is neither mapped, pending, nor skipped',
  ])
})

test('no table is pending any more, and skipped tables and prefixes are classified', () => {
  assert.deepEqual(map.pending, [], 'every group is in the map: the rules group was the last')
  for (const source of [
    'decks',
    'deck_entries',
    'deck_commanders',
    'mtg_banlist_snapshots',
    'mtg_banlist_entries',
    'collection_value_snapshots',
    'collection_value_snapshot_positions',
    'product_events',
    'mtg_rulesets',
    'mtg_rule_entries',
  ]) {
    assert.equal(classifySourceTable(map, 'public', source), 'mapped', source)
  }
  assert.equal(classifySourceTable(map, 'public', 'users_tokens'), 'skipped')
  assert.equal(classifySourceTable(map, 'public', 'oauth_clients_scopes'), 'skipped')
  assert.equal(classifySourceTable(map, 'public', 'schema_migrations'), 'skipped')
  assert.equal(classifySourceTable(map, 'public', 'cards'), 'mapped')
  assert.equal(classifySourceTable(map, 'other', 'cards'), null)
})

test('validateTableMap catches structural mistakes', () => {
  const broken = structuredClone(map)
  broken.tables.find((entry) => entry.source === 'users').dropped.push('email')
  broken.tables.find((entry) => entry.source === 'catalog_prints').references.push({ column: 'oracle_card_id', table: 'cards', parentColumn: 'id' })
  broken.groups.identity.parents = ['collection']
  broken.pending.push({ source: 'cards', group: 'decks', owner: 'x' })
  broken.skipped.push({ prefix: 'catalog_', reason: 'no' })
  const problems = validateTableMap(broken)
  assert.ok(problems.includes('identity/users: email is both copied and dropped'))
  assert.ok(problems.some((problem) => problem.includes('catalog_prints: references cards')))
  assert.ok(problems.some((problem) => problem.includes('cycle')))
  assert.ok(problems.includes('cards is both mapped and pending'))
  assert.ok(problems.includes('catalog_imports is both mapped and skipped'))
})

test('tables must come after their parents within a group', () => {
  const reordered = structuredClone(map)
  const prints = reordered.tables.findIndex((entry) => entry.source === 'catalog_prints')
  const [entry] = reordered.tables.splice(prints, 1)
  reordered.tables.splice(0, 0, entry)
  assert.ok(validateTableMap(reordered).includes('catalog/catalog_prints: must come after catalog_oracle_cards in foreign-key order'))
})

test('missing parents refuse the import for this change\'s groups, and are reported either way', () => {
  const results = [
    { table: 'cards', column: 'user_id', parent: 'users', missing: 2 },
    { table: 'cards', column: 'catalog_print_id', parent: 'catalog_prints', missing: 0 },
  ]
  const judged = judgeMissingParents(map, 'collection', results)
  assert.deepEqual(judged.report, [results[0]])
  assert.deepEqual(judged.problems, ['2 cards row(s) reference a missing users row through user_id'])
  const omitting = structuredClone(map)
  omitting.groups.collection.missingParents = 'omit'
  assert.deepEqual(judgeMissingParents(omitting, 'collection', results).problems, [])
})
