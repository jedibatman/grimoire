// SQL text the import sends. Every builder is pure, so the tests can pin the exact
// statements that reach each database.
import { referenceTarget } from './table-map.mjs'

/** The app's migration role; `import` and `discard` connect only as this role. */
export const MIGRATION_ROLE = 'grimoire_migrator'
/** The app database name in both Compose projects. */
export const APP_DATABASE = 'grimoire'
/** The `migrate` advisory lock key ("Grimoire" in ASCII), as `PlatformMigrationRunner.MigrationLockKey` defines it. */
export const MIGRATION_LOCK_SQL = "x'4772696D6F697265'::bigint"
/** Refusals raised inside a destination session start with this prefix, then `<reason>:`. */
export const REFUSAL_PREFIX = 'data_import_refused'

/** Quotes one SQL identifier. */
export function quoteIdent(name) {
  if (typeof name !== 'string' || name === '' || name.includes('\0')) {
    throw new Error(`invalid identifier ${JSON.stringify(name)}`)
  }
  return `"${name.replace(/"/g, '""')}"`
}

/** Quotes one SQL string literal. */
export function quoteLiteral(value) {
  if (typeof value !== 'string' || value.includes('\0')) {
    throw new Error('invalid literal')
  }
  return `'${value.replace(/'/g, "''")}'`
}

/** A `public` table, quoted. */
export function publicTable(name) {
  return `public.${quoteIdent(name)}`
}

const USER_SCHEMAS = [
  "c.relkind IN ('r', 'p')",
  'NOT c.relispartition',
  "n.nspname NOT IN ('pg_catalog', 'information_schema')",
  "n.nspname NOT LIKE 'pg\\_toast%'",
  "n.nspname NOT LIKE 'pg\\_temp%'",
].join(' AND ')

/**
 * Lists every user table as `<schema>\t<table>`, one per line. This exact text is the only
 * catalog read the source allowlist accepts.
 */
export const TABLE_LIST_SQL =
  "SELECT n.nspname || E'\\t' || c.relname FROM pg_catalog.pg_class AS c " +
  'JOIN pg_catalog.pg_namespace AS n ON n.oid = c.relnamespace ' +
  `WHERE ${USER_SCHEMAS} ORDER BY n.nspname, c.relname`

/** One table's row count; the only per-table statement the source allowlist accepts. */
export function countSql(schema, table) {
  return `SELECT count(*) FROM ${quoteIdent(schema)}.${quoteIdent(table)}`
}

/** Parses TABLE_LIST_SQL output into `[{ schema, table }]`. */
export function parseTableList(text) {
  return String(text ?? '')
    .split('\n')
    .map((line) => line.replace(/\r$/, ''))
    .filter((line) => line !== '')
    .map((line) => {
      const separator = line.indexOf('\t')
      if (separator <= 0) {
        throw new Error(`unreadable table list line ${JSON.stringify(line)}`)
      }
      return { schema: line.slice(0, separator), table: line.slice(separator + 1) }
    })
}

/** Every user table's columns, as one JSON array (read from a scratch copy, never the source). */
export const SOURCE_COLUMNS_SQL =
  "SELECT coalesce(json_agg(json_build_object('schema', n.nspname, 'table', c.relname, 'columns', " +
  "(SELECT coalesce(json_agg(a.attname ORDER BY a.attnum), '[]'::json) FROM pg_catalog.pg_attribute AS a " +
  'WHERE a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped)) ORDER BY n.nspname, c.relname), ' +
  "'[]'::json) FROM pg_catalog.pg_class AS c JOIN pg_catalog.pg_namespace AS n ON n.oid = c.relnamespace " +
  `WHERE ${USER_SCHEMAS}`

/** The source's OAuth client identifiers and redirect URIs, never secrets, as one JSON array. */
export const CLIENTS_SQL =
  "SELECT coalesce(json_agg(json_build_object('id', s.j->>'id', 'name', s.j->>'name', " +
  "'redirectUris', s.j->'redirect_uris') ORDER BY s.j->>'id'), '[]'::json) " +
  'FROM (SELECT to_jsonb(c) AS j FROM public.oauth_clients AS c) AS s'

/**
 * For a group whose map leaves out rows with a missing parent: the condition that keeps only
 * source rows (alias `t`) whose every referenced parent exists. Null when nothing is left out.
 */
export function presentParentsFilter(entry, { omitMissingParents }) {
  if (!omitMissingParents || entry.references.length === 0) {
    return null
  }
  return entry.references
    .map((reference) => {
      const column = `t.${quoteIdent(reference.column)}`
      return (
        `(${column} IS NULL OR EXISTS (SELECT 1 FROM ${publicTable(reference.table)} AS p ` +
        `WHERE p.${quoteIdent(reference.parentColumn)} = ${column}))`
      )
    })
    .join(' AND ')
}

/** `COPY (SELECT <mapped source columns> FROM <source table>) TO STDOUT`, run against the restored copy. */
export function copyOutSql(entry, { omitMissingParents = false } = {}) {
  const columns = entry.columns.map(([source]) => `t.${quoteIdent(source)}`).join(', ')
  const filter = presentParentsFilter(entry, { omitMissingParents })
  return `COPY (SELECT ${columns} FROM ${publicTable(entry.source)} AS t${filter ? ` WHERE ${filter}` : ''}) TO STDOUT`
}

/** The temporary staging table one app table's rows are copied into before they are inserted. */
export function stageTable(appTable) {
  return `pg_temp.${quoteIdent(`import_stage_${appTable}`)}`
}

/** `COPY <staging table> (<mapped app columns>) FROM STDIN;`, the header of one table's copy. */
export function copyInSql(entry) {
  const columns = entry.columns.map(([, app]) => quoteIdent(app)).join(', ')
  return `COPY ${stageTable(entry.app)} (${columns}) FROM STDIN;`
}

/**
 * One text value per row for its key: the key column's text, or the row of key columns as text.
 * With `types` (one app column type per key column), each key column is cast to its app type
 * first, so a side whose columns have other types renders its keys as the app does.
 */
export function keyText(alias, key, types = []) {
  const columns = key.map((column, index) => `${alias}.${quoteIdent(column)}${types[index] ? `::${types[index]}` : ''}`)
  return columns.length === 1 ? `${columns[0]}::text` : `ROW(${columns.join(', ')})::text`
}

function textArray(values) {
  return values.length === 0 ? "'{}'::text[]" : `ARRAY[${values.map(quoteLiteral).join(', ')}]::text[]`
}

/** Prefix of the one output line the import session prints: its adjustment rows as JSON. */
export const ADJUSTMENTS_PREFIX = 'data_import_adjustments:'

/**
 * The staging tables (one per app table, holding only its mapped columns with their types, and
 * dropped at commit) and the table that collects the adjustments, created at the start of the
 * import transaction. Staging only the mapped columns leaves app-only columns to their defaults
 * at the insert, and leaves NOT NULL and the other constraints to the app table.
 */
export function stagingSql(entries) {
  return [
    ...entries.map((entry) => {
      const columns = entry.columns.map(([, app]) => quoteIdent(app)).join(', ')
      return `CREATE TEMP TABLE ${quoteIdent(`import_stage_${entry.app}`)} ON COMMIT DROP AS SELECT ${columns} FROM ${publicTable(entry.app)} WITH NO DATA;`
    }),
    'CREATE TEMP TABLE "import_adjustments" ("table" text NOT NULL, "column" text NOT NULL, "action" text NOT NULL, "key" text NOT NULL) ON COMMIT DROP;',
  ].join('\n')
}

/**
 * Applies each reference's declared delete action to the staged rows, in foreign-key order:
 * a row whose parent is missing from the destination (another group's table) or was dropped
 * from staging (this group's table) is dropped (`cascade`) or has the column set to null
 * (`set null`). Drops run before nulls for each table, and every adjusted row's table,
 * column, action, and key text are collected for the report.
 */
export function adjustmentSql(map, entries) {
  const statements = []
  for (const entry of entries) {
    const declared = entry.references.filter((reference) => reference.deleteAction)
    const ordered = [...declared.filter((r) => r.deleteAction === 'cascade'), ...declared.filter((r) => r.deleteAction === 'set null')]
    for (const reference of ordered) {
      const target = referenceTarget(map, entry, reference)
      const parent = target.sameGroup ? stageTable(target.parent.app) : publicTable(target.parent.app)
      const column = `t.${quoteIdent(target.column)}`
      const missing = `${column} IS NOT NULL AND NOT EXISTS (SELECT 1 FROM ${parent} AS p WHERE p.${quoteIdent(target.parentColumn)} = ${column})`
      const [change, action] =
        reference.deleteAction === 'cascade'
          ? [`DELETE FROM ${stageTable(entry.app)} AS t WHERE ${missing}`, 'dropped']
          : [`UPDATE ${stageTable(entry.app)} AS t SET ${quoteIdent(target.column)} = NULL WHERE ${missing}`, 'nulled']
      statements.push(
        `WITH changed AS (${change} RETURNING ${keyText('t', entry.key)} AS k) ` +
          `INSERT INTO pg_temp."import_adjustments" ("table", "column", "action", "key") ` +
          `SELECT ${quoteLiteral(entry.app)}, ${quoteLiteral(target.column)}, ${quoteLiteral(action)}, changed.k FROM changed;`,
      )
    }
  }
  return statements.join('\n')
}

/**
 * Inserts the staged rows into the app tables in foreign-key order, with foreign keys
 * enforced. A unique violation refuses with the constraint and the key PostgreSQL names, and
 * the transaction rolls back. It is reported as `adjustment_collision` only when the adjustment
 * nulled a column in that table (a nulled print colliding with a no-print entry), and as
 * `unique_violation` otherwise.
 */
export function insertStagedSql(entries) {
  return [
    'DO $insert$',
    'DECLARE',
    '  v_constraint text;',
    '  v_table text;',
    '  v_detail text;',
    'BEGIN',
    ...entries.map((entry) => {
      const columns = entry.columns.map(([, app]) => quoteIdent(app)).join(', ')
      return `  INSERT INTO ${publicTable(entry.app)} (${columns}) OVERRIDING SYSTEM VALUE SELECT ${columns} FROM ${stageTable(entry.app)};`
    }),
    'EXCEPTION WHEN unique_violation THEN',
    '  GET STACKED DIAGNOSTICS v_constraint = CONSTRAINT_NAME, v_table = TABLE_NAME, v_detail = PG_EXCEPTION_DETAIL;',
    `  IF EXISTS (SELECT 1 FROM pg_temp."import_adjustments" AS a WHERE a."table" = v_table AND a."action" = 'nulled') THEN`,
    `    RAISE EXCEPTION '${REFUSAL_PREFIX}:adjustment_collision: after the adjustments for missing parents, % violates % (%); nothing was imported', v_table, v_constraint, v_detail;`,
    '  END IF;',
    `  RAISE EXCEPTION '${REFUSAL_PREFIX}:unique_violation: % violates % (%); nothing was imported', v_table, v_constraint, v_detail;`,
    'END',
    '$insert$;',
  ].join('\n')
}

/** Prints the collected adjustment rows as one line: the prefix, then a JSON array. */
export const ADJUSTMENT_REPORT_SQL =
  `SELECT ${quoteLiteral(ADJUSTMENTS_PREFIX)} || coalesce(json_agg(json_build_object('table', a."table", 'column', a."column", ` +
  `'action', a."action", 'key', a."key") ORDER BY a."table", a."action", a."column", a."key"), '[]'::json)::text ` +
  'FROM pg_temp."import_adjustments" AS a;'

/** The adjustment rows from the import session's output, or null when the line is missing or unreadable. */
export function parseAdjustments(stdout) {
  const line = String(stdout ?? '')
    .split('\n')
    .find((candidate) => candidate.startsWith(ADJUSTMENTS_PREFIX))
  if (!line) {
    return null
  }
  try {
    const rows = JSON.parse(line.slice(ADJUSTMENTS_PREFIX.length))
    return Array.isArray(rows) ? rows : null
  } catch {
    return null
  }
}

/**
 * One JSON array of `{ table, column, parent, missing }`: source rows whose referenced
 * parent row is missing from the source, for each reference the map declares.
 */
export function missingParentsSql(entries) {
  const checks = entries.flatMap((entry) =>
    entry.references.map((reference) => {
      const child = `${publicTable(entry.source)} AS c`
      const parent = `${publicTable(reference.table)} AS p`
      const column = quoteIdent(reference.column)
      const count =
        `(SELECT count(*) FROM ${child} WHERE c.${column} IS NOT NULL AND NOT EXISTS ` +
        `(SELECT 1 FROM ${parent} WHERE p.${quoteIdent(reference.parentColumn)} = c.${column}))`
      return (
        `json_build_object('table', ${quoteLiteral(entry.source)}, 'column', ${quoteLiteral(reference.column)}, ` +
        `'parent', ${quoteLiteral(reference.table)}, 'missing', ${count})`
      )
    }),
  )
  return checks.length === 0 ? "SELECT '[]'::json" : `SELECT json_build_array(${checks.join(', ')})`
}

/**
 * The content digest of one table: `<count> <md5>`, where each row's columns, cast to the
 * app column types, are hashed with md5 and the row hashes are joined in key order (byte
 * order of the key's text, the key columns cast to their app types) and hashed again.
 * `columns` are the names on this side; `types` are the app types in the same order; `key`
 * are this side's key columns, each one of `columns`.
 *
 * `dropped` and `nulled` replay an import's recorded adjustment on this side: rows whose key
 * text is in `dropped` are left out, and `nulled` maps a column (this side's name) to the key
 * texts whose value in that column is digested as null. The import recorded those keys from
 * app-typed staging rows, so this side's keys are cast to the app types before they are
 * matched as text.
 */
export function digestSql({ table, columns, types, key, filter = null, dropped = [], nulled = {} }) {
  if (columns.length !== types.length || columns.length === 0) {
    throw new Error(`digest of ${table} needs one type per column`)
  }
  const keyTypes = key.map((column) => {
    const index = columns.indexOf(column)
    if (index < 0) {
      throw new Error(`digest of ${table} needs its key column ${column} among the columns`)
    }
    return types[index]
  })
  // Keys are matched and ordered as app-typed text, the text the import recorded them as.
  const rowKey = keyText('t', key, keyTypes)
  const row = columns
    .map((column, index) => {
      const value = `t.${quoteIdent(column)}`
      const keys = nulled[column] ?? []
      return keys.length > 0 ? `(CASE WHEN ${rowKey} = ANY(${textArray(keys)}) THEN NULL ELSE ${value} END)::${types[index]}` : `${value}::${types[index]}`
    })
    .join(', ')
  const order = key.map((column, index) => `t.${quoteIdent(column)}::${keyTypes[index]}`).join(', ')
  const where = [filter, dropped.length > 0 ? `NOT (${rowKey} = ANY(${textArray(dropped)}))` : null].filter(Boolean).join(' AND ')
  return (
    "SELECT count(*)::text || ' ' || md5(coalesce(string_agg(r.h, '' ORDER BY r.k COLLATE \"C\"), '')) " +
    `FROM (SELECT md5(ROW(${row})::text) AS h, ROW(${order})::text AS k FROM ${publicTable(table)} AS t` +
    `${where ? ` WHERE ${where}` : ''}) AS r`
  )
}

/** Parses `<count> <md5>` digest output. */
export function parseDigest(text) {
  const match = /^([0-9]+) ([0-9a-f]{32})$/.exec(String(text ?? '').trim())
  if (!match) {
    throw new Error(`unreadable digest ${JSON.stringify(String(text ?? '').trim())}`)
  }
  return { rows: Number(match[1]), digest: match[2] }
}

/** The collection grouping columns: copies group only when all of these are equal. */
export const COLLECTION_GROUPING = ['game', 'name', 'set_code', 'collector_number', 'catalog_print_id', 'finish', 'condition', 'notes']

/** Per-user `[copies, groups]` for one cards table, as one JSON object keyed by user id. */
export function collectionCountsSql({ table, userColumn, grouping }) {
  const user = `t.${quoteIdent(userColumn)}`
  const fields = grouping.map((column) => `t.${quoteIdent(column)}`).join(', ')
  return (
    "SELECT coalesce(json_object_agg(s.u, json_build_array(s.c, s.g)), '{}'::json) FROM " +
    `(SELECT ${user}::text AS u, count(*) AS c, count(DISTINCT ROW(${fields})::text) AS g ` +
    `FROM ${publicTable(table)} AS t GROUP BY ${user}) AS s`
  )
}

/** Stored external-identity issuers with their counts, as one JSON object. */
export const ISSUERS_SQL =
  "SELECT coalesce(json_object_agg(s.issuer, s.n), '{}'::json) FROM " +
  '(SELECT issuer, count(*) AS n FROM public."external_identities" GROUP BY issuer) AS s'

/**
 * Everything `import`, `verify`, and `discard` check on the destination, as one JSON
 * object, read as the connected role.
 */
export function destinationFactsSql(appTables) {
  const tables = appTables.map((table) => {
    const regclass = `${quoteLiteral(publicTable(table))}::regclass`
    return (
      `${quoteLiteral(table)}, json_build_object('rows', (SELECT count(*) FROM ${publicTable(table)}), ` +
      "'columns', (SELECT json_agg(json_build_object('name', a.attname, 'type', " +
      'pg_catalog.format_type(a.atttypid, a.atttypmod)) ORDER BY a.attnum) FROM pg_catalog.pg_attribute AS a ' +
      `WHERE a.attrelid = ${regclass} AND a.attnum > 0 AND NOT a.attisdropped))`
    )
  })
  return [
    'SELECT json_build_object(',
    "'user', current_user::text,",
    "'superuser', (SELECT r.rolsuper FROM pg_catalog.pg_roles AS r WHERE r.rolname = current_user),",
    "'serverIdentity', (SELECT s.system_identifier::text FROM pg_catalog.pg_control_system() AS s),",
    "'database', current_database()::text,",
    "'marker', (SELECT json_build_object('markerId', m.marker_id::text, 'serverIdentity', m.server_identity, " +
      "'database', m.database_name, 'manifestVersion', m.manifest_version) FROM grimoire_platform.database_marker AS m),",
    "'shapeVersions', (SELECT coalesce(json_object_agg(v.shape, v.manifest_version), '{}'::json) " +
      'FROM grimoire_platform.shape_versions AS v),',
    "'otherSessions', (SELECT count(*) FROM pg_catalog.pg_stat_activity AS a WHERE a.datname = current_database() " +
      "AND a.pid <> pg_catalog.pg_backend_pid() AND a.usesysid IS NOT NULL AND (a.backend_type IS NULL OR a.backend_type = 'client backend')),",
    `'tables', json_build_object(${tables.join(', ')})`,
    ')',
  ].join('\n')
}

function refusal(reason, message) {
  return `RAISE EXCEPTION '${REFUSAL_PREFIX}:${reason}: ${message.replace(/'/g, "''")}'`
}

/**
 * The opening of every destination write session: one transaction that refuses unless the
 * role is the non-superuser migration role, the migration lock is free, no other session is
 * connected, and the marker is the one the preflight read; then it locks the tables against
 * writes for the rest of the transaction.
 */
export function guardPrelude({ markerId, appTables }) {
  if (!/^[0-9a-f-]{36}$/.test(String(markerId))) {
    throw new Error(`invalid marker id ${JSON.stringify(markerId)}`)
  }
  return [
    '\\set ON_ERROR_STOP on',
    'BEGIN;',
    'DO $guard$',
    'BEGIN',
    `  IF current_user <> ${quoteLiteral(MIGRATION_ROLE)} OR (SELECT r.rolsuper FROM pg_catalog.pg_roles AS r WHERE r.rolname = current_user) THEN`,
    `    ${refusal('migration_role', 'the session is not the non-superuser migration role')};`,
    '  END IF;',
    `  IF NOT pg_catalog.pg_try_advisory_xact_lock(${MIGRATION_LOCK_SQL}) THEN`,
    `    ${refusal('database_busy', 'the migration lock is held')};`,
    '  END IF;',
    '  IF (SELECT count(*) FROM pg_catalog.pg_stat_activity AS a WHERE a.datname = current_database()',
    "      AND a.pid <> pg_catalog.pg_backend_pid() AND a.usesysid IS NOT NULL AND (a.backend_type IS NULL OR a.backend_type = 'client backend')) > 0 THEN",
    `    ${refusal('database_busy', 'another session is connected to the database')};`,
    '  END IF;',
    '  IF NOT EXISTS (SELECT 1 FROM grimoire_platform.database_marker AS m, pg_catalog.pg_control_system() AS s',
    `      WHERE m.marker_id = ${quoteLiteral(markerId)}::uuid AND m.server_identity = s.system_identifier::text`,
    '      AND m.database_name = current_database()) THEN',
    `    ${refusal('marker_mismatch', 'the database marker does not match this database')};`,
    '  END IF;',
    'END',
    '$guard$;',
    `LOCK TABLE ${appTables.map(publicTable).join(', ')} IN EXCLUSIVE MODE;`,
  ].join('\n')
}

/** Refuses inside the session when any of the tables holds a row. */
export function emptyCheckSql(appTables) {
  const conditions = appTables.map((table) => `EXISTS (SELECT 1 FROM ${publicTable(table)})`).join(' OR ')
  return [
    'DO $empty$',
    'BEGIN',
    `  IF ${conditions} THEN`,
    `    ${refusal('group_not_empty', 'a table in the group already holds rows')};`,
    '  END IF;',
    'END',
    '$empty$;',
  ].join('\n')
}

/** Advances every identity or serial sequence of one table past its largest copied value. */
export function sequenceAdvanceSql(appTable) {
  const qualified = quoteLiteral(publicTable(appTable))
  return [
    'DO $sequences$',
    'DECLARE',
    '  r record;',
    '  top bigint;',
    'BEGIN',
    `  FOR r IN SELECT a.attname, pg_catalog.pg_get_serial_sequence(${qualified}, a.attname) AS seq`,
    `      FROM pg_catalog.pg_attribute AS a WHERE a.attrelid = ${qualified}::regclass AND a.attnum > 0 AND NOT a.attisdropped LOOP`,
    '    CONTINUE WHEN r.seq IS NULL;',
    `    EXECUTE format('SELECT max(%I)::bigint FROM public.%I', r.attname, ${quoteLiteral(appTable)}) INTO top;`,
    '    IF top IS NOT NULL THEN',
    '      PERFORM pg_catalog.setval(r.seq, top, true);',
    '    END IF;',
    '  END LOOP;',
    'END',
    '$sequences$;',
  ].join('\n')
}

/**
 * The import session as ordered parts: text the tool writes, and `{ entry }` markers where
 * the caller pipes that table's `COPY ... TO STDOUT` from the restored copy into its staging
 * table. After the copies it applies the declared delete actions to the staged rows, inserts
 * them into the app tables, advances sequences, and prints the adjustment rows. COMMIT is the
 * last part, so nothing commits unless every step finished.
 */
export function importParts({ markerId, entries, map }) {
  const appTables = entries.map((entry) => entry.app)
  const parts = [`${guardPrelude({ markerId, appTables })}\n${emptyCheckSql(appTables)}\n${stagingSql(entries)}\n`]
  for (const entry of entries) {
    parts.push(`${copyInSql(entry)}\n`)
    parts.push({ entry })
    parts.push('\\.\n')
  }
  const adjustments = adjustmentSql(map, entries)
  parts.push(
    [
      ...(adjustments ? [adjustments] : []),
      insertStagedSql(entries),
      ...entries.map((entry) => sequenceAdvanceSql(entry.app)),
      ADJUSTMENT_REPORT_SQL,
      'COMMIT;',
      '',
    ].join('\n'),
  )
  return parts
}

/** The discard session: the guard, then DELETE in reverse foreign-key order, an emptiness check, and COMMIT. */
export function discardScript({ markerId, appTables }) {
  const reversed = [...appTables].reverse()
  const remaining = reversed.map((table) => `EXISTS (SELECT 1 FROM ${publicTable(table)})`).join(' OR ')
  return [
    guardPrelude({ markerId, appTables }),
    ...reversed.map((table) => `DELETE FROM ${publicTable(table)};`),
    'DO $emptied$',
    'BEGIN',
    `  IF ${remaining} THEN`,
    "    RAISE EXCEPTION 'rows remain after the discard';",
    '  END IF;',
    'END',
    '$emptied$;',
    'COMMIT;',
    '',
  ].join('\n')
}

/**
 * The refusal reason in a psql error, or null. Session refusals read
 * `ERROR:  data_import_refused:<reason>: <message>`.
 */
export function parseRefusal(stderr) {
  const match = new RegExp(`${REFUSAL_PREFIX}:([a-z_]+): ([^\\n]*)`).exec(String(stderr ?? ''))
  return match ? { reason: match[1], message: match[2].trim() } : null
}

/** The rehearsal account's password replacement in the restored copy, hashed there with bcrypt cost 12. */
export function rehearsalPasswordSql({ email, password }) {
  return [
    'CREATE EXTENSION IF NOT EXISTS pgcrypto;',
    `UPDATE public."users" SET hashed_password = crypt(${quoteLiteral(password)}, gen_salt('bf', 12)) ` +
      `WHERE email = ${quoteLiteral(email)} RETURNING 1;`,
    '',
  ].join('\n')
}

/** The sign-in fingerprint of one account: whether it has a password, bcrypt or not, a digest of the stored hash, and the last sign-in. */
export function signInStateSql(email) {
  return (
    "SELECT json_build_object('found', count(*) = 1, " +
    "'hasPassword', bool_and(u.hashed_password IS NOT NULL), 'bcrypt', bool_and(u.hashed_password LIKE '$2%'), 'hashDigest', max(md5(u.hashed_password)), " +
    "'lastLoginAt', max(u.last_login_at)::text) " +
    `FROM public."users" AS u WHERE u.email = ${quoteLiteral(email)}`
  )
}
