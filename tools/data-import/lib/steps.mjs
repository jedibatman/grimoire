// The seven steps. Each takes parsed options and `deps`:
//   runner  the guarded runner (guardRunner over the real or a fake runner)
//   ctx     the guard context the steps fill in (source, destinations, removable)
//   store   createStore(root);  map  the table map
//   now, sleep, log, readSecret, signIn, fetch, randomBytes, randomUUID, sha256File
import { join } from 'node:path'

import { parseJsonLines, parseLabels } from '../../../scripts/stack/stack.mjs'
import { SCRATCH_LABEL, SCRATCH_LABEL_KEY, SCRATCH_PREFIX } from './guard.mjs'
import {
  checkImportFacts,
  checkRoleAndMarker,
  checkServices,
  dbContainerId,
  destinationProfile,
  destinationPsqlArgs,
  destinationQuery,
  findContainers,
  readFacts,
} from './destination.mjs'
import { Refusal, refuseIf } from './errors.mjs'
import {
  backupRunning,
  checkSourceContainer,
  compareStoppedSource,
  copyStoppedVolume,
  countAll,
  describeSource,
  inspectSource,
} from './source.mjs'
import {
  copyOutArgs,
  copyServerArgs,
  RESTORE_USER,
  restoreServerArgs,
  scratchName,
  scratchQuery,
  volumeCreateArgs,
  waitReady,
} from './scratch.mjs'
import {
  CLIENTS_SQL,
  COLLECTION_GROUPING,
  collectionCountsSql,
  copyOutSql,
  digestSql,
  discardScript,
  importParts,
  ISSUERS_SQL,
  missingParentsSql,
  parseAdjustments,
  parseDigest,
  parseRefusal,
  presentParentsFilter,
  rehearsalPasswordSql,
  signInStateSql,
  SOURCE_COLUMNS_SQL,
} from './sql.mjs'
import { checkRestoreRun, checkStepOrder, DATA_DIRECTORY, runStamp } from './state.mjs'
import {
  appTypes,
  checkCompleteness,
  descendantGroups,
  groupOrder,
  judgeMissingParents,
  sourceKey,
  summarizeAdjustments,
  tablesOf,
} from './table-map.mjs'

async function docker(deps, args, options) {
  const result = await deps.runner.exec('docker', args, options)
  if (result.status !== 0) {
    throw new Error(`docker ${args.slice(0, 2).join(' ')} failed: ${result.stderr.trim()}`)
  }
  return result
}

/** Problems comparing two `{ '<schema>.<table>': rows }` maps. */
export function compareCounts(expected, actual) {
  const problems = []
  for (const name of new Set([...Object.keys(expected), ...Object.keys(actual)])) {
    if (expected[name] !== actual[name]) {
      problems.push(`${name}: backup counted ${expected[name] ?? 'no table'}, restored copy has ${actual[name] ?? 'no table'}`)
    }
  }
  return problems
}

function requireGroup(map, group) {
  if (Object.hasOwn(map.groups, group)) {
    return
  }
  const pending = map.pending.find((entry) => entry.group === group)
  throw new Refusal('group_not_available', [
    pending
      ? `group ${group} is pending; ${pending.owner} adds it to the table map once its app tables exist`
      : `unknown group ${JSON.stringify(group)}; groups: ${Object.keys(map.groups).join(', ')}`,
  ])
}

/**
 * One table's recorded adjustment, replayed on the restored copy's side of a digest: the
 * dropped keys, and per source column the keys whose value the import set to null.
 */
export function sourceAdjustment(entry, adjustments) {
  const recorded = adjustments.find((table) => table.table === entry.app)
  if (!recorded) {
    return { dropped: [], nulled: {} }
  }
  const sourceName = (app) => entry.columns.find(([, column]) => column === app)[0]
  return {
    dropped: recorded.droppedKeys,
    nulled: Object.fromEntries(Object.entries(recorded.nulledKeys).map(([column, keys]) => [sourceName(column), keys])),
  }
}

function restoredCopy(run) {
  return { container: run.steps.restoreTest.container, database: run.source.database }
}

function restoredQuery(deps, run, sql) {
  const { container, database } = restoredCopy(run)
  return scratchQuery(deps.runner, container, { user: RESTORE_USER, database }, sql)
}

/** The destination's services, db container, and facts for the given tables, registering the db container with the guard. */
async function openDestination(deps, value, appTables, { stack }) {
  const profile = destinationProfile(value)
  const byService = await findContainers(deps.runner, profile)
  refuseIf('stack_state', checkServices(byService, { stack }))
  const containerId = dbContainerId(byService)
  deps.ctx.destinations.add(containerId)
  const facts = await readFacts(deps.runner, containerId, appTables)
  return { profile, containerId, facts }
}

function readRecords(deps, markerId) {
  const records = { imported: {}, verified: {}, spotChecked: {} }
  if (!markerId) {
    return records
  }
  for (const group of Object.keys(deps.map.groups)) {
    records.imported[group] = deps.store.readRecord('imported', markerId, group)
    records.verified[group] = deps.store.readRecord('verified', markerId, group)
    records.spotChecked[group] = deps.store.readRecord('spot-checked', markerId, group)
  }
  return records
}

// ---------------------------------------------------------------------------
// 1. backup

export async function backup(options, deps) {
  const stamp = runStamp(deps.now())
  const before = describeSource(await inspectSource(deps.runner, options.sourceContainer))
  refuseIf('source_container', checkSourceContainer(before))
  deps.ctx.source = { name: before.name, id: before.id, volume: before.volume, running: before.running }

  const run = deps.store.createRun(stamp, {
    source: {
      container: before.name,
      id: before.id,
      image: before.image,
      database: options.sourceDatabase,
      startedAt: before.startedAt,
      finishedAt: before.finishedAt,
    },
  })
  const dumpFile = deps.store.runFile(stamp, 'source.dump')
  let counts
  let clients = null
  let mode
  if (before.running) {
    mode = 'running'
    deps.log(`${before.name} is running: dumping one read-only snapshot.`)
    ;({ counts } = await backupRunning(deps.runner, before, { database: options.sourceDatabase, dumpFile }))
  } else {
    mode = 'stopped'
    const name = scratchName('pgcopy', stamp)
    deps.log(`${before.name} is ${before.status}: copying ${before.volume} read-only into ${name}.`)
    await docker(deps, volumeCreateArgs(name, stamp))
    deps.ctx.removable.add(name)
    await copyStoppedVolume(deps.runner, before, { copyVolume: name, stamp })
    const after = describeSource(await inspectSource(deps.runner, options.sourceContainer))
    const changed = compareStoppedSource(before, after)
    if (changed.length > 0) {
      await docker(deps, ['volume', 'rm', name])
      throw new Refusal('source_changed', [...changed, `deleted the copy ${name}`])
    }
    await docker(deps, copyServerArgs(before, { name, stamp }))
    await waitReady(deps.runner, name, { user: before.user, tcp: false, sleep: deps.sleep })
    const query = (sql) => scratchQuery(deps.runner, name, { user: before.user, database: options.sourceDatabase }, sql)
    const counted = await countAll(query)
    counts = counted.counts
    if ('public.oauth_clients' in counts) {
      clients = JSON.parse(await query(CLIENTS_SQL))
    }
    await docker(
      deps,
      ['exec', name, 'pg_dump', '--format=custom', `--username=${before.user}`, `--dbname=${options.sourceDatabase}`],
      { stdoutFile: dumpFile },
    )
    await docker(deps, ['rm', '--force', '--volumes', name])
    await docker(deps, ['volume', 'rm', name])
    deps.log(`Removed the scratch copy ${name}.`)
  }

  const sha256 = await deps.sha256File(dumpFile)
  deps.store.writeRunJson(stamp, 'counts.json', counts)
  if (clients) {
    deps.store.writeRunJson(stamp, 'clients.json', clients)
  }
  deps.store.writeRunJson(stamp, 'source.dump.sha256.json', { file: 'source.dump', sha256 })
  run.steps.backup = { at: deps.now().toISOString(), mode, sha256 }
  deps.store.writeRun(run)
  deps.log(`Backup ${stamp}: source.dump (sha256 ${sha256}), ${Object.keys(counts).length} tables counted.`)
  if (clients) {
    deps.log(`Recorded ${clients.length} OAuth client(s) in clients.json (identifiers and redirect URIs only).`)
  }
  return run
}

// ---------------------------------------------------------------------------
// 2. restore-test

/**
 * Restores a run's dump into a scratch container and compares counts with the backup's. A
 * cleaned run is restored again, from its kept dump, only with `--destination`, and only while
 * that database holds groups from this run alone and a mapped group is not yet imported there.
 */
export async function restoreTest(options, deps) {
  const run = deps.store.readRun(options.run)
  if (!run) {
    throw new Refusal('step_order', ['no backup run exists; run `backup` first'])
  }
  // Checked before any destination session opens, so a rehearsal aimed at grimoire-app never reads it.
  if (options.rehearsal) {
    const profile = destinationProfile(options.destination ?? '')
    if (profile.name !== 'validate') {
      throw new Refusal('rehearsal_destination', ['--rehearsal is accepted only with --destination validate (grimoire-validate)'])
    }
    if (!options.rehearsalUser) {
      throw new Refusal('rehearsal_user', ['--rehearsal needs --rehearsal-user <email>, the account whose password the rehearsal replaces'])
    }
  }
  // Every check that needs only the run's own files runs before any destination session opens.
  const stepOrder = {
    run,
    destination: options.destination,
    rehearsal: options.rehearsal,
    rehearsalUser: options.rehearsalUser,
  }
  refuseIf('step_order', checkRestoreRun(stepOrder))
  const dumpFile = deps.store.runFile(run.stamp, 'source.dump')
  const sha256 = await deps.sha256File(dumpFile)
  if (sha256 !== run.steps.backup.sha256) {
    throw new Refusal('dump_changed', [`source.dump hashes to ${sha256}, not the recorded ${run.steps.backup.sha256}`])
  }
  let destination = null
  if (run.cleaned && options.destination) {
    destination = await openDestination(deps, options.destination, [], { stack: 'any' })
    const records = readRecords(deps, destination.facts.marker?.markerId)
    refuseIf('step_order', [...checkStepOrder('restore-test', { ...stepOrder, records, map: deps.map }), ...checkRoleAndMarker(destination.facts)])
  }

  const name = scratchName('source', run.stamp)
  const database = run.source.database
  await docker(deps, volumeCreateArgs(name, run.stamp))
  deps.ctx.removable.add(name)
  await docker(deps, restoreServerArgs({ name, stamp: run.stamp, password: deps.randomBytes(24).toString('hex') }))
  await waitReady(deps.runner, name, { user: RESTORE_USER, tcp: true, sleep: deps.sleep })
  await docker(deps, ['cp', dumpFile, `${name}:/tmp/source.dump`])
  if (database !== RESTORE_USER) {
    // The image creates the `postgres` database itself.
    await docker(deps, ['exec', name, 'createdb', '-U', RESTORE_USER, database])
  }
  await docker(deps, [
    'exec',
    name,
    'pg_restore',
    '--exit-on-error',
    '--no-owner',
    '--no-privileges',
    '-U',
    RESTORE_USER,
    '-d',
    database,
    '/tmp/source.dump',
  ])

  const query = (sql) => scratchQuery(deps.runner, name, { user: RESTORE_USER, database }, sql)
  const { counts } = await countAll(query)
  const backupCounts = deps.store.readRunJson(run.stamp, 'counts.json')
  refuseIf('restore_count_mismatch', compareCounts(backupCounts, counts))
  const sourceTables = JSON.parse(await query(SOURCE_COLUMNS_SQL))
  refuseIf('table_map_incomplete', checkCompleteness(deps.map, sourceTables, counts))
  if (!deps.store.readRunJson(run.stamp, 'clients.json') && 'public.oauth_clients' in counts) {
    const clients = JSON.parse(await query(CLIENTS_SQL))
    deps.store.writeRunJson(run.stamp, 'clients.json', clients)
    deps.log(`Recorded ${clients.length} OAuth client(s) in clients.json (identifiers and redirect URIs only).`)
  }
  deps.store.writeRunJson(run.stamp, 'restored-counts.json', counts)

  if (options.rehearsal) {
    // Restoring a cleaned rehearsal run again sets the same test password on the new copy.
    const kept = run.cleaned ? deps.store.readRunJson(run.stamp, 'rehearsal-account.json') : null
    const password = kept?.password ?? deps.randomBytes(18).toString('base64url')
    const output = await scratchQuery(
      deps.runner,
      name,
      { user: RESTORE_USER, database, write: true },
      rehearsalPasswordSql({ email: options.rehearsalUser, password }).replace(/;\n$/, ''),
    )
    if (output.split('\n').filter((line) => line.trim() === '1').length !== 1) {
      throw new Refusal('rehearsal_user', [`no single account has the email ${options.rehearsalUser} in the restored copy`])
    }
    deps.store.writeRunJson(run.stamp, 'rehearsal-account.json', { email: options.rehearsalUser, password }, { mode: 0o600 })
    run.rehearsal = { email: options.rehearsalUser, destination: 'validate' }
    deps.log(`Rehearsal: replaced ${options.rehearsalUser}'s password in the restored copy; the test password is in rehearsal-account.json.`)
  }
  const restore = { at: deps.now().toISOString(), container: name }
  if (run.cleaned) {
    // The earlier restore and its cleanup stay as history; import, verify, and cleanup use the new copy.
    run.restores = [...(run.restores ?? []), { ...run.steps.restoreTest, cleaned: run.cleaned }]
    restore.destination = destination.profile.project
    restore.markerId = destination.facts.marker.markerId
    delete run.cleaned
  }
  run.steps.restoreTest = restore
  deps.store.writeRun(run)
  deps.log(
    `Restore test ${run.stamp}: ${Object.keys(counts).length} tables restored into ${name}; counts match the backup.` +
      (restore.destination ? ` Restored again from the kept dump for the groups not yet imported into ${restore.destination}.` : ''),
  )
  return run
}

// ---------------------------------------------------------------------------
// 3. import

/**
 * The backup run a group imports from. Every group in one database comes from one run, so a
 * group defaults to the run its already-imported groups (its parents among them) used, and
 * refuses another; with nothing imported yet it defaults to the newest run.
 */
function chooseRun(deps, records, options) {
  const inUse = new Map()
  for (const [group, record] of Object.entries(records.imported)) {
    if (record) {
      inUse.set(record.run, [...(inUse.get(record.run) ?? []), group])
    }
  }
  if (inUse.size > 1) {
    const listed = [...inUse].map(([stamp, groups]) => `${stamp} (${groups.join(', ')})`).join(', ')
    throw new Refusal('import_preconditions', [`this database holds groups from more than one run: ${listed}; discard down to one run first`])
  }
  const [stampInUse] = [...inUse.keys()]
  if (options.run && stampInUse && options.run !== stampInUse) {
    throw new Refusal('import_preconditions', [
      `this database already holds ${inUse.get(stampInUse).join(', ')} from run ${stampInUse}; import every group from that run, not ${options.run}`,
    ])
  }
  return deps.store.readRun(options.run ?? stampInUse)
}

export async function importGroup(options, deps) {
  const { map } = deps
  requireGroup(map, options.group)
  const entries = tablesOf(map, options.group)
  const appTables = entries.map((entry) => entry.app)
  const destination = await openDestination(deps, options.destination, appTables, { stack: 'down' })
  const { facts, containerId, profile } = destination
  const records = readRecords(deps, facts.marker?.markerId)
  const run = chooseRun(deps, records, options)
  if (!run) {
    throw new Refusal('step_order', ['no backup run exists; run `backup` first'])
  }
  const problems = [
    ...checkStepOrder('import', { run, group: options.group, records, map }),
    ...checkImportFacts(map, options.group, entries, facts),
  ]
  if (run.rehearsal && profile.name !== 'validate') {
    problems.push(`run ${run.stamp} is a rehearsal (its restored copy has a test password) and imports only into grimoire-validate`)
  }
  refuseIf('import_preconditions', problems)

  // The restored copy still matches the map, and no row's parent is missing.
  const { counts } = await countAll((sql) => restoredQuery(deps, run, sql))
  const sourceTables = JSON.parse(await restoredQuery(deps, run, SOURCE_COLUMNS_SQL))
  refuseIf('table_map_incomplete', checkCompleteness(map, sourceTables, counts))
  const missing = JSON.parse(await restoredQuery(deps, run, missingParentsSql(entries)))
  const judged = judgeMissingParents(map, options.group, missing)
  for (const row of judged.report) {
    deps.log(`Missing parent: ${row.missing} ${row.table} row(s) reference a missing ${row.parent} through ${row.column}.`)
  }
  refuseIf('missing_parents', judged.problems)

  const omitMissingParents = map.groups[options.group].missingParents === 'omit'
  const { container, database } = restoredCopy(run)
  const markerId = facts.marker.markerId
  const parts = importParts({ markerId, entries, map }).map((part) =>
    typeof part === 'string'
      ? part
      : { command: 'docker', args: copyOutArgs(container, database, copyOutSql(part.entry, { omitMissingParents })) },
  )

  // Recorded before anything is sent, so a commit whose result the tool never sees still
  // leaves a record that `discard` accepts and `verify` refuses.
  const record = {
    group: options.group,
    state: 'in-flight',
    importId: deps.randomUUID(),
    run: run.stamp,
    destination: profile.project,
    markerId,
    serverIdentity: facts.serverIdentity,
    database: facts.database,
    startedAt: deps.now().toISOString(),
    missingParents: judged.report,
  }
  deps.store.writeRecord('imported', markerId, options.group, record)

  deps.log(`Importing ${options.group} into ${profile.project} in one transaction: ${appTables.join(', ')}.`)
  let result
  try {
    result = await deps.runner.stream('docker', destinationPsqlArgs(containerId), parts)
  } catch (error) {
    throw new Error(
      `the import session did not report a result (${error.message}); the in-flight record stays, so run \`discard --group ${options.group}\` before importing it again`,
    )
  }
  let rows = null
  let otherSessions = null
  let rereadError = null
  try {
    const after = await readFacts(deps.runner, containerId, appTables)
    rows = Object.fromEntries(appTables.map((table) => [table, after.tables[table].rows]))
    otherSessions = after.otherSessions
  } catch (error) {
    rereadError = error
  }

  if (result.status !== 0) {
    const empty = rows !== null && Object.values(rows).every((count) => count === 0)
    let state
    if (empty && otherSessions === 0) {
      // Rolled back, and no other session could still commit into the group: nothing to
      // discard, so the in-flight record goes too.
      deps.store.removeRecord('imported', markerId, options.group)
      state = 'rolled back; every table in the group is empty'
    } else if (empty) {
      state = `every table in the group is empty, but ${otherSessions} other session(s) are connected, so the in-flight record stays; run \`discard --group ${options.group}\` (it clears an empty group) before importing it again`
    } else if (rows === null) {
      state = `could not re-read the group's tables (${rereadError.message}); the in-flight record stays, so run \`discard --group ${options.group}\` before importing it again`
    } else {
      state = `ROWS REMAIN: ${JSON.stringify(rows)}; the in-flight record stays, so run \`discard --group ${options.group}\` before importing it again`
    }
    const refusal = parseRefusal(result.stderr)
    if (refusal) {
      throw new Refusal(refusal.reason, [refusal.message, state])
    }
    throw new Error(`the import failed: ${state}:\n${result.stderr.trim()}`)
  }

  // Committed: finalize the record even when the counts could not be read back. The
  // adjustment report is null when the session's report line was not read; verify then refuses.
  const adjustmentRows = parseAdjustments(result.stdout)
  const adjustments = adjustmentRows ? summarizeAdjustments(entries, adjustmentRows) : null
  const final = { ...record, state: 'imported', importedAt: deps.now().toISOString(), rows, adjustments }
  if (rereadError) {
    final.rowsUnread = rereadError.message
  }
  deps.store.writeRecord('imported', markerId, options.group, final, { exclusive: false })
  if (!adjustments) {
    throw new Error(
      `the import of ${options.group} committed, but its adjustment report could not be read, so verify will refuse it; run \`discard --group ${options.group}\` and import it again`,
    )
  }
  const adjusted = adjustments.filter((table) => table.dropped > 0 || table.nulled > 0)
  if (adjusted.length > 0) {
    deps.log(
      `Adjusted for parents missing from the destination: ${adjusted
        .map((table) => `${table.table} dropped ${table.dropped}, nulled ${table.nulled}${table.nulled > 0 ? ` (${Object.keys(table.nulledKeys).join(', ')})` : ''}`)
        .join('; ')}. The keys are in the import record.`,
    )
  }
  if (rereadError) {
    throw new Error(
      `the import of ${options.group} committed and is recorded, but its row counts could not be read back (${rereadError.message}); keep web and worker stopped and run verify next`,
    )
  }
  deps.log(`Imported ${options.group}: ${JSON.stringify(rows)}. Keep web and worker stopped and run verify next.`)
  return final
}

// ---------------------------------------------------------------------------
// 4. verify

export async function verify(options, deps) {
  const { map } = deps
  requireGroup(map, options.group)
  const entries = tablesOf(map, options.group)
  const { facts, containerId, profile } = await openDestination(deps, options.destination, entries.map((entry) => entry.app), {
    stack: 'down',
  })
  const markerId = facts.marker?.markerId
  const records = readRecords(deps, markerId)
  const imported = records.imported[options.group]
  const run = imported ? deps.store.readRun(imported.run) : null
  const problems = [...checkRoleAndMarker(facts), ...checkStepOrder('verify', { run, group: options.group, records, map })]
  if (imported && !run) {
    problems.push(`run ${imported.run}, which imported ${options.group}, has no state under ${DATA_DIRECTORY}`)
  }
  if (imported?.state === 'imported' && imported.adjustments === null) {
    problems.push(`the import of ${options.group} recorded no adjustment report, so its rows cannot be compared; run \`discard --group ${options.group}\` and import it again`)
  }
  refuseIf('verify_preconditions', problems)

  const omitMissingParents = map.groups[options.group].missingParents === 'omit'
  const tables = []
  for (const entry of entries) {
    const types = appTypes(entry, facts.tables)
    const adjustment = sourceAdjustment(entry, imported.adjustments ?? [])
    const source = parseDigest(
      await restoredQuery(
        deps,
        run,
        digestSql({
          table: entry.source,
          columns: entry.columns.map(([column]) => column),
          types,
          key: sourceKey(entry),
          filter: presentParentsFilter(entry, { omitMissingParents }),
          ...adjustment,
        }),
      ),
    )
    const destination = parseDigest(
      await destinationQuery(
        deps.runner,
        containerId,
        digestSql({ table: entry.app, columns: entry.columns.map(([, column]) => column), types, key: entry.key }),
      ),
    )
    const recorded = (imported.adjustments ?? []).find((table) => table.table === entry.app)
    tables.push({
      table: entry.app,
      sourceRows: source.rows,
      destinationRows: destination.rows,
      sourceDigest: source.digest,
      destinationDigest: destination.digest,
      ...(recorded && (recorded.dropped > 0 || recorded.nulled > 0) ? { adjusted: { dropped: recorded.dropped, nulled: recorded.nulled } } : {}),
      match: source.rows === destination.rows && source.digest === destination.digest,
    })
  }

  const checks = {}
  const failures = tables.filter((table) => !table.match).map((table) => `${table.table}: count or digest differs`)
  if (options.group === 'identity') {
    const issuers = JSON.parse(await destinationQuery(deps.runner, containerId, ISSUERS_SQL))
    const expected = options.upstreamIssuer ?? null
    const others = Object.fromEntries(Object.entries(issuers).filter(([issuer]) => issuer !== expected))
    checks.issuer = { expected, others }
    // Reported, not failed: re-importing copies the same issuers. An identity whose issuer no
    // configured provider's Authority equals never links on external sign-in.
    for (const [issuer, count] of Object.entries(others)) {
      const against = expected ? `not the upstream issuer ${expected}` : 'and no --upstream-issuer was given'
      deps.log(
        `WARNING: ${count} external identit${count === 1 ? 'y has' : 'ies have'} issuer ${issuer}, ${against}. ` +
          'External sign-in will not link them until a provider whose Authority equals that issuer is configured.',
      )
    }
  }
  if (options.group === 'collection') {
    const entry = entries.find((candidate) => candidate.app === 'cards')
    const sourceName = (app) => entry.columns.find(([, column]) => column === app)[0]
    const source = JSON.parse(
      await restoredQuery(
        deps,
        run,
        collectionCountsSql({ table: entry.source, userColumn: sourceName('user_id'), grouping: COLLECTION_GROUPING.map(sourceName) }),
      ),
    )
    const destination = JSON.parse(
      await destinationQuery(
        deps.runner,
        containerId,
        collectionCountsSql({ table: entry.app, userColumn: 'user_id', grouping: COLLECTION_GROUPING }),
      ),
    )
    const users = [...new Set([...Object.keys(source), ...Object.keys(destination)])].sort()
    const differing = users.filter((user) => JSON.stringify(source[user]) !== JSON.stringify(destination[user]))
    checks.collection = { users: users.length, differing: differing.length }
    failures.push(...differing.map((user) => `user ${user}: copies and groups differ`))
  }

  const report = {
    group: options.group,
    importId: imported.importId,
    run: run.stamp,
    destination: profile.project,
    markerId,
    serverIdentity: facts.serverIdentity,
    database: facts.database,
    verifiedAt: deps.now().toISOString(),
    passed: failures.length === 0,
    tables,
    checks,
  }
  deps.store.writeRecord('verified', markerId, options.group, report)
  if (!report.passed) {
    deps.log(`Verification of ${options.group} FAILED:\n  ${failures.join('\n  ')}\nRun \`discard --group ${options.group}\` before importing it again.`)
  } else {
    deps.log(`Verified ${options.group}: ${tables.map((table) => `${table.table} ${table.destinationRows}`).join(', ')}; counts and digests match.`)
  }
  return report
}

// ---------------------------------------------------------------------------
// 5. spot-check

export async function spotCheck(options, deps) {
  const { map } = deps
  requireGroup(map, options.group)
  const entries = tablesOf(map, options.group)
  const { facts, containerId, profile } = await openDestination(deps, options.destination, entries.map((entry) => entry.app), {
    stack: 'up',
  })
  const markerId = facts.marker?.markerId
  const records = readRecords(deps, markerId)
  refuseIf('step_order', [...checkRoleAndMarker(facts), ...checkStepOrder('spot-check', { group: options.group, records, map })])

  let result
  if (options.group === 'catalog') {
    const response = await deps.fetch(`${profile.baseUrl}/health/ready`)
    const body = await response.json()
    result = { readinessStatus: response.status, catalogState: body?.catalog?.state, passed: body?.catalog?.state === 'available' }
    deps.log(`Readiness reports catalog ${result.catalogState}.`)
  } else if (options.group === 'identity') {
    const run = deps.store.readRun(records.verified.identity.run)
    // A rehearsal signs in only as its own account, with the test password restore-test wrote.
    const rehearsalAccount = run?.rehearsal ? deps.store.readRunJson(run.stamp, 'rehearsal-account.json') : null
    if (run?.rehearsal && !rehearsalAccount?.password) {
      throw new Refusal('spot_check_account', [`${join(DATA_DIRECTORY, run.stamp, 'rehearsal-account.json')} is missing; run restore-test --rehearsal again`])
    }
    if (rehearsalAccount && options.email && options.email !== rehearsalAccount.email) {
      throw new Refusal('spot_check_account', [`a rehearsal signs in only as its rehearsal account ${rehearsalAccount.email}; leave out --email`])
    }
    const email = rehearsalAccount?.email ?? options.email
    if (!email) {
      throw new Refusal('spot_check_account', ['spot-check --group identity needs --email <the account to sign in with>'])
    }
    const read = async () => JSON.parse(await destinationQuery(deps.runner, containerId, signInStateSql(email)))
    const before = await read()
    if (!before.found) {
      throw new Refusal('spot_check_account', [`no account has the email ${email}`])
    }
    if (before.hasPassword === false) {
      // An account without a password signs in only by emailed link, which the owner follows in
      // the browser; the check is that the app recorded that sign-in.
      await deps.readSecret(
        `${email} has no password. Sign in at ${profile.issuer}/users/log-in, open the newest link in ${profile.issuer}/dev/mailbox, then press Enter:`,
      )
      const after = await read()
      const signedIn = Boolean(after.lastLoginAt) && after.lastLoginAt !== before.lastLoginAt
      result = { email, method: 'emailed-link', signedIn, passed: signedIn }
      deps.log(`Emailed-link sign-in ${signedIn ? 'recorded' : 'NOT recorded'}.`)
    } else {
      if (!before.bcrypt) {
        throw new Refusal('spot_check_account', [`${email} no longer has its copied bcrypt hash; choose an account that has not signed in since the import`])
      }
      // The browser has no password form, so the tool signs in through the app's password-session
      // endpoint: with the test password in a rehearsal, and with the owner's password otherwise.
      const password = rehearsalAccount?.password ?? (await deps.readSecret(`Password for ${email} (not shown):`))
      deps.log(`Signing in at ${profile.issuer} as ${email}.`)
      const signInStatus = await deps.signIn(profile.issuer, email, password)
      const after = await read()
      const rehashed = !after.bcrypt && after.hashDigest !== before.hashDigest
      const signedIn = Boolean(after.lastLoginAt) && after.lastLoginAt !== before.lastLoginAt
      result = { email, method: 'password', signInStatus, rehashed, signedIn, passed: signInStatus === 200 && rehashed && signedIn }
      deps.log(
        `Sign-in answered ${signInStatus} and was ${signedIn ? 'recorded' : 'NOT recorded'}; copied bcrypt hash ${rehashed ? 'verified and rehashed' : 'NOT rehashed'}.`,
      )
    }
  } else {
    deps.log(`No spot check is defined for ${options.group}; verify's counts and digests cover it.`)
    return null
  }
  const record = { group: options.group, markerId, destination: profile.project, checkedAt: deps.now().toISOString(), ...result }
  deps.store.writeRecord('spot-checked', markerId, options.group, record, { exclusive: false })
  return record
}

// ---------------------------------------------------------------------------
// 6. discard

export async function discard(options, deps) {
  const { map } = deps
  requireGroup(map, options.group)
  const children = descendantGroups(map, options.group)
  const groups = groupOrder(map).filter((name) => name === options.group || children.includes(name))
  const appTables = groups.flatMap((name) => tablesOf(map, name).map((entry) => entry.app))
  const { facts, containerId, profile } = await openDestination(deps, options.destination, appTables, { stack: 'down' })
  const markerId = facts.marker?.markerId
  const records = readRecords(deps, markerId)
  const problems = [...checkRoleAndMarker(facts), ...checkStepOrder('discard', { group: options.group, records, map })]
  const importedChildren = children.filter((child) => records.imported[child])
  for (const child of importedChildren) {
    if (records.verified[child]?.passed) {
      problems.push(`child group ${child} passed verification; it cannot be discarded`)
    }
  }
  // A descendant group this tool never imported must be empty: its rows came from somewhere
  // else, and deleting its parents would take them with it.
  for (const child of children.filter((name) => !records.imported[name])) {
    for (const entry of tablesOf(map, child)) {
      const rows = facts.tables?.[entry.app]?.rows
      if (rows !== 0) {
        problems.push(`${entry.app} (group ${child}, not imported by this tool) holds ${rows ?? 'an unknown number of'} row(s); discard deletes only imported rows`)
      }
    }
  }
  if (facts.otherSessions > 0) {
    problems.push(`database_busy: ${facts.otherSessions} other session(s) are connected`)
  }
  refuseIf('discard_preconditions', problems)

  const discarded = [options.group, ...importedChildren]
  deps.log(`Discarding ${discarded.join(', ')} from ${profile.project} (children first): ${[...appTables].reverse().join(', ')}.`)
  const result = await deps.runner.exec('docker', destinationPsqlArgs(containerId), { input: discardScript({ markerId, appTables }) })
  if (result.status !== 0) {
    const refusal = parseRefusal(result.stderr)
    if (refusal) {
      throw new Refusal(refusal.reason, [refusal.message, 'nothing was deleted'])
    }
    throw new Error(`the discard failed and rolled back:\n${result.stderr.trim()}`)
  }
  const stamp = runStamp(deps.now())
  for (const group of discarded) {
    deps.store.archiveRecords(markerId, group, stamp)
  }
  deps.log(`Discarded ${discarded.join(', ')}; import can run again.`)
  return discarded
}

// ---------------------------------------------------------------------------
// 7. cleanup

export async function cleanup(options, deps) {
  const containers = parseJsonLines(
    (await docker(deps, ['ps', '--all', '--filter', `label=${SCRATCH_LABEL}`, '--format', '{{json .}}'])).stdout,
  )
  const volumes = parseJsonLines(
    (await docker(deps, ['volume', 'ls', '--filter', `label=${SCRATCH_LABEL}`, '--format', '{{json .}}'])).stdout,
  )
  const isScratch = (name, labels) => String(name).startsWith(SCRATCH_PREFIX) && parseLabels(labels)[SCRATCH_LABEL_KEY] === 'disposable'
  const containerIds = containers.filter((container) => isScratch(container.Names, container.Labels)).map((container) => container.ID)
  const volumeNames = volumes.filter((volume) => isScratch(volume.Name, volume.Labels)).map((volume) => volume.Name)
  for (const id of containerIds) {
    deps.ctx.removable.add(id)
  }
  for (const name of volumeNames) {
    deps.ctx.removable.add(name)
  }
  if (containerIds.length > 0) {
    await docker(deps, ['rm', '--force', '--volumes', ...containerIds])
  }
  if (volumeNames.length > 0) {
    await docker(deps, ['volume', 'rm', ...volumeNames])
  }
  const at = deps.now().toISOString()
  for (const stamp of deps.store.listRuns()) {
    const run = deps.store.readRun(stamp)
    if (run && !run.cleaned) {
      run.cleaned = at
      deps.store.writeRun(run)
    }
  }
  deps.log(
    `Removed ${containerIds.length} scratch container(s) and ${volumeNames.length} scratch volume(s). ` +
      'Each run keeps its reports and source.dump under .tmp/data-import/.',
  )
  return { containers: containerIds, volumes: volumeNames }
}
