// The tool's own scratch containers: the copy of a stopped source's volume, and the
// restored copy of the dump that `import` and `verify` read from.
import { RUN_LABEL_KEY, SCRATCH_LABEL, SCRATCH_PREFIX, SESSION_OPTIONS, SOURCE_ENCODING, SOURCE_READ_ONLY } from './guard.mjs'

/** The restored copy's image: the stack's own PostgreSQL (compose.yml's db image). */
export const RESTORE_IMAGE = 'postgres:16.14-alpine'
/** The superuser of the restored copy. */
export const RESTORE_USER = 'postgres'

export function scratchName(kind, stamp) {
  return `${SCRATCH_PREFIX}${kind}-${stamp}`
}

export function scratchLabels(stamp) {
  return ['--label', SCRATCH_LABEL, '--label', `${RUN_LABEL_KEY}=${stamp}`]
}

export function volumeCreateArgs(name, stamp) {
  return ['volume', 'create', ...scratchLabels(stamp), name]
}

/** A scratch PostgreSQL server for the stopped source's copied volume, from the source's own image. */
export function copyServerArgs(source, { name, stamp }) {
  return [
    'run',
    '--detach',
    '--name',
    name,
    ...scratchLabels(stamp),
    '--network',
    'none',
    '-e',
    `PGDATA=${source.pgdata}`,
    '-v',
    `${name}:${source.mountDestination}`,
    source.image,
  ]
}

/** The scratch PostgreSQL 16 server the dump is restored into. */
export function restoreServerArgs({ name, stamp, password }) {
  return [
    'run',
    '--detach',
    '--name',
    name,
    ...scratchLabels(stamp),
    '--network',
    'none',
    '-e',
    `POSTGRES_PASSWORD=${password}`,
    '-v',
    `${name}:/var/lib/postgresql/data`,
    RESTORE_IMAGE,
  ]
}

/** psql in a scratch container, reading SQL from stdin; read-only unless `write`. */
export function scratchPsqlArgs(container, { user, database, write = false }) {
  return [
    'exec',
    '-i',
    '-e',
    SOURCE_ENCODING,
    '-e',
    write ? SESSION_OPTIONS : SOURCE_READ_ONLY,
    container,
    'psql',
    '-X',
    '-q',
    '-t',
    '-A',
    '-v',
    'ON_ERROR_STOP=1',
    '-U',
    user,
    '-d',
    database,
  ]
}

/** `COPY … TO STDOUT` from the restored copy, as a stream producer. */
export function copyOutArgs(container, database, sql) {
  return [
    'exec',
    '-e',
    SOURCE_ENCODING,
    '-e',
    SOURCE_READ_ONLY,
    container,
    'psql',
    '-X',
    '-q',
    '-v',
    'ON_ERROR_STOP=1',
    '-U',
    RESTORE_USER,
    '-d',
    database,
    '-c',
    sql,
  ]
}

/** Runs SQL in a scratch container and answers its trimmed output; throws on failure. */
export async function scratchQuery(runner, container, options, sql) {
  const result = await runner.exec('docker', scratchPsqlArgs(container, options), { input: `${sql};\n` })
  if (result.status !== 0) {
    throw new Error(`query in ${container} failed: ${result.stderr.trim()}`)
  }
  return result.stdout.trim()
}

/** Waits until a scratch server accepts connections (over TCP when `tcp`, so first-boot init has finished). */
export async function waitReady(runner, container, { user, tcp, sleep, attempts = 90 }) {
  const args = ['exec', container, 'pg_isready', ...(tcp ? ['-h', '127.0.0.1'] : []), '-U', user]
  for (let attempt = 1; attempt <= attempts; attempt += 1) {
    const result = await runner.exec('docker', args)
    if (result.status === 0) {
      return
    }
    await sleep(1000)
  }
  throw new Error(`${container} did not become ready`)
}
