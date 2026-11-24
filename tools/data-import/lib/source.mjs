// The source-access module: the only code that names the source container. It inspects
// the container; copies its data volume through a read-only mount while it is stopped;
// and, while it is running, reads row counts and a pg_dump inside one read-only snapshot.
// guardRunner enforces the same rules again on every Docker call and statement.
import { PROFILES } from '../../../scripts/stack/stack.mjs'
import { Refusal } from './errors.mjs'
import { RUN_LABEL_KEY, SCRATCH_LABEL, SCRATCH_LABEL_KEY, SCRATCH_PREFIX, SOURCE_ENCODING, SOURCE_READ_ONLY } from './guard.mjs'
import { countSql, parseTableList, TABLE_LIST_SQL } from './sql.mjs'

const DEFAULT_PGDATA = '/var/lib/postgresql/data'

/** `docker inspect --type container <name>`, parsed; refuses when it is not exactly one container. */
export async function inspectSource(runner, name) {
  const result = await runner.exec('docker', ['inspect', '--type', 'container', name])
  if (result.status !== 0) {
    throw new Refusal('source_container', [`docker inspect ${name} failed: ${result.stderr.trim()}`])
  }
  const parsed = JSON.parse(result.stdout)
  if (!Array.isArray(parsed) || parsed.length !== 1) {
    throw new Refusal('source_container', [`docker inspect ${name} did not return exactly one container`])
  }
  return parsed[0]
}

function envValue(env, key) {
  const entry = (env ?? []).find((item) => item.startsWith(`${key}=`))
  return entry ? entry.slice(key.length + 1) : undefined
}

/** The facts the backup needs from one `docker inspect` entry. */
export function describeSource(inspect) {
  const env = inspect?.Config?.Env ?? []
  const pgdata = envValue(env, 'PGDATA') ?? DEFAULT_PGDATA
  const mounts = (inspect?.Mounts ?? []).filter(
    (mount) => pgdata === mount.Destination || pgdata.startsWith(`${String(mount.Destination).replace(/\/$/, '')}/`),
  )
  const dataMount = mounts.sort((a, b) => String(b.Destination).length - String(a.Destination).length)[0]
  return {
    name: String(inspect?.Name ?? '').replace(/^\//, ''),
    id: inspect?.Id,
    image: inspect?.Image,
    status: inspect?.State?.Status,
    running: inspect?.State?.Running === true,
    startedAt: inspect?.State?.StartedAt,
    finishedAt: inspect?.State?.FinishedAt,
    project: inspect?.Config?.Labels?.['com.docker.compose.project'],
    scratch: inspect?.Config?.Labels?.[SCRATCH_LABEL_KEY],
    user: envValue(env, 'POSTGRES_USER') ?? 'postgres',
    pgdata,
    mountType: dataMount?.Type,
    volume: dataMount?.Type === 'volume' ? dataMount.Name : undefined,
    mountDestination: dataMount?.Destination,
  }
}

/** Refusals for a container that must never be a source, or that the backup cannot read safely. */
export function checkSourceContainer(source) {
  const problems = []
  const appProjects = Object.values(PROFILES).map((profile) => profile.project)
  if (appProjects.includes(source.project)) {
    problems.push(`${source.name} belongs to the ${source.project} Compose project; the source is never the app's own database`)
  }
  if (source.name.startsWith(SCRATCH_PREFIX) || source.scratch) {
    problems.push(`${source.name} is one of the import's own scratch containers`)
  }
  if (!source.id || !source.image) {
    problems.push(`${source.name} has no container or image ID`)
  }
  if (!['running', 'exited', 'created'].includes(source.status)) {
    problems.push(`${source.name} is ${source.status}; the backup reads only a running or a stopped container`)
  }
  if (!source.running && !source.volume) {
    problems.push(`${source.name} keeps ${source.pgdata} on a ${source.mountType ?? 'missing'} mount, not a named volume`)
  }
  return problems
}

/** Problems when the source changed while its volume was copied: it must still be stopped with the same timestamps. */
export function compareStoppedSource(before, after) {
  const problems = []
  if (after.running || after.status !== before.status) {
    problems.push(`${before.name} is now ${after.status}`)
  }
  if (after.id !== before.id) {
    problems.push(`${before.name} is a different container now`)
  }
  if (after.startedAt !== before.startedAt || after.finishedAt !== before.finishedAt) {
    problems.push(`${before.name} started or stopped while its volume was copied`)
  }
  return problems
}

/** The `docker run` that copies the stopped source's volume, read-only, into a scratch volume, keeping ownership and modes. */
export function volumeCopyArgs(source, { copyVolume, stamp }) {
  return [
    'run',
    '--rm',
    '--name',
    `${copyVolume}-copy`,
    '--label',
    SCRATCH_LABEL,
    '--label',
    `${RUN_LABEL_KEY}=${stamp}`,
    '--network',
    'none',
    '--user',
    '0:0',
    '-v',
    `${source.volume}:/from:ro`,
    '-v',
    `${copyVolume}:/to`,
    '--entrypoint',
    'cp',
    source.image,
    '-a',
    '/from/.',
    '/to/',
  ]
}

/** Copies the stopped source's volume; refuses when the copy fails. */
export async function copyStoppedVolume(runner, source, { copyVolume, stamp }) {
  if (source.running) {
    throw new Refusal('source_running', [`${source.name} is running; the volume copy is only for a stopped source`])
  }
  const result = await runner.exec('docker', volumeCopyArgs(source, { copyVolume, stamp }))
  if (result.status !== 0) {
    throw new Error(`copying ${source.volume} failed: ${result.stderr.trim()}`)
  }
}

/** psql in the running source, reading statements from stdin, with every transaction read-only. */
export function sourceSessionArgs(source, database) {
  return [
    'exec',
    '-i',
    '-e',
    SOURCE_ENCODING,
    '-e',
    SOURCE_READ_ONLY,
    source.name,
    'psql',
    '-X',
    '-q',
    '-t',
    '-A',
    '-v',
    'ON_ERROR_STOP=1',
    '-U',
    source.user,
    '-d',
    database,
  ]
}

/** pg_dump of the exported snapshot in the running source. */
export function sourceDumpArgs(source, database, snapshot) {
  return [
    'exec',
    '-e',
    SOURCE_ENCODING,
    '-e',
    SOURCE_READ_ONLY,
    source.name,
    'pg_dump',
    '--format=custom',
    `--snapshot=${snapshot}`,
    `--username=${source.user}`,
    `--dbname=${database}`,
  ]
}

/** Lists the tables and counts each one's rows through `query(sql)`. */
export async function countAll(query) {
  const tables = parseTableList(await query(TABLE_LIST_SQL))
  const counts = {}
  for (const { schema, table } of tables) {
    const text = String(await query(countSql(schema, table))).trim()
    if (!/^[0-9]+$/.test(text)) {
      throw new Error(`unreadable count for ${schema}.${table}: ${JSON.stringify(text)}`)
    }
    counts[`${schema}.${table}`] = Number(text)
  }
  return { tables, counts }
}

/**
 * The running-source backup: one REPEATABLE READ READ ONLY transaction exports its
 * snapshot and reads the counts, and pg_dump dumps that snapshot while the transaction
 * stays open, so the counts and the dump describe the same instant.
 */
export async function backupRunning(runner, source, { database, dumpFile }) {
  if (!source.running) {
    throw new Refusal('source_stopped', [`${source.name} is stopped; a stopped source is copied, never started`])
  }
  const session = runner.openSession('docker', sourceSessionArgs(source, database))
  try {
    await session.query('BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY')
    const snapshot = String(await session.query('SELECT pg_export_snapshot()')).trim()
    if (!/^[0-9A-F]+-[0-9A-F]+-[0-9]+$/.test(snapshot)) {
      throw new Error(`unreadable snapshot id ${JSON.stringify(snapshot)}`)
    }
    const { tables, counts } = await countAll((sql) => session.query(sql))
    const dump = await runner.exec('docker', sourceDumpArgs(source, database, snapshot), { stdoutFile: dumpFile })
    if (dump.status !== 0) {
      throw new Error(`pg_dump failed: ${dump.stderr.trim()}`)
    }
    await session.query('ROLLBACK')
    return { snapshot, tables, counts }
  } finally {
    await session.close()
  }
}
