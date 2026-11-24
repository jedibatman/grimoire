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
  tablesOf,
  validateTableMap,
} from './lib/table-map.mjs'

const map = loadTableMap()
const sourceSchema = JSON.parse(readFileSync(new URL('./testing/source-schema.json', import.meta.url), 'utf8')).tables.map((table) => ({
  schema: 'public',
  ...table,
}))
const zeroCounts = Object.fromEntries(sourceSchema.map((table) => [`public.${table.table}`, 0]))

const MANIFESTS = {
  identity: '../../src/backend/Grimoire.Server/Features/Accounts/Internal/Persistence/IdentityShape.v1.json',
  catalog: '../../src/backend/Grimoire.Server/Features/Catalog/Internal/Persistence/CatalogShape.v1.json',
  collection: '../../src/backend/Grimoire.Server/Features/Collection/Internal/Persistence/CollectionShape.v1.json',
}
const manifest = (group) => JSON.parse(readFileSync(new URL(MANIFESTS[group], import.meta.url), 'utf8'))

test('the checked-in table map is structurally valid', () => {
  assert.deepEqual(validateTableMap(map), [])
})

test('the map covers exactly the identity, catalog, and collection groups with the declared tables and parents', () => {
  assert.deepEqual(Object.keys(map.groups), ['identity', 'catalog', 'collection'])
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
  assert.deepEqual(map.groups.collection.parents, ['identity', 'catalog'])
  assert.deepEqual(groupOrder(map), ['identity', 'catalog', 'collection'])
  assert.deepEqual(descendantGroups(map, 'identity'), ['collection'])
  assert.deepEqual(descendantGroups(map, 'collection'), [])
})

test('each group pins the manifest version of the shape it was written for', () => {
  for (const [group, file] of Object.entries(MANIFESTS)) {
    assert.equal(map.groups[group].shape.version, manifest(group).version, file)
  }
  assert.equal(map.groups.identity.shape.from, 'marker')
  assert.deepEqual(map.groups.catalog.shape, { from: 'shape_versions', name: 'catalog', version: 'v1' })
  assert.deepEqual(map.groups.collection.shape, { from: 'shape_versions', name: 'collection', version: 'v1' })
})

test('every app table in each manifest is mapped, with copied plus app-only columns equal to the manifest columns', () => {
  for (const group of Object.keys(MANIFESTS)) {
    const shape = manifest(group)
    const entries = tablesOf(map, group)
    assert.deepEqual(entries.map((entry) => entry.app).sort(), shape.tables.map((table) => table.name).sort(), group)
    const facts = Object.fromEntries(
      entries.map((entry) => [entry.app, { columns: shape.columns.filter((column) => column.table === entry.app).map((column) => ({ name: column.name })) }]),
    )
    assert.deepEqual(checkAppColumns(entries, facts), [], group)
  }
})

test('keys are the manifest primary keys, and references cover every foreign key between mapped tables', () => {
  for (const group of Object.keys(MANIFESTS)) {
    const shape = manifest(group)
    for (const entry of tablesOf(map, group)) {
      const primary = shape.constraints.find((constraint) => constraint.table === entry.app && constraint.type === 'p')
      assert.deepEqual(entry.key, primary.columns, entry.app)
      const mappedApps = new Set(map.tables.map((candidate) => candidate.app))
      const foreign = shape.constraints
        .filter((constraint) => constraint.table === entry.app && constraint.type === 'f' && mappedApps.has(constraint.referencedTable))
        .map((constraint) => `${constraint.columns[0]}->${constraint.referencedTable}.${constraint.referencedColumns[0]}`)
        .sort()
      const declared = entry.references.map((reference) => `${reference.column}->${reference.table}.${reference.parentColumn}`).sort()
      assert.deepEqual(declared, foreign, entry.app)
    }
  }
})

test('foreign keys to tables outside the map point only at app-only columns that stay null', () => {
  const shape = manifest('catalog')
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

test('pending tables name their owning change, and skipped tables and prefixes are classified', () => {
  assert.equal(classifySourceTable(map, 'public', 'decks'), 'pending')
  assert.equal(map.pending.find((entry) => entry.source === 'product_events').owner, 'migrate-analytics')
  for (const source of ['mtg_rulesets', 'mtg_rule_entries', 'mtg_banlist_snapshots', 'mtg_banlist_entries']) {
    assert.equal(map.pending.find((entry) => entry.source === source).owner, 'migrate-commander-playtesting')
  }
  assert.ok(!map.pending.some((entry) => entry.owner === 'port-mtg-rules-kernel'), 'the rules kernel owns no tables')
  assert.equal(map.pending.find((entry) => entry.source === 'deck_commanders').owner, 'migrate-decks-and-import')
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
