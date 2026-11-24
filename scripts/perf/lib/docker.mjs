// Container guard, container lookup, and `docker exec … psql` runner for the performance tools.
//
// Every database statement these tools send goes through `docker exec <container> psql` over the
// container's local socket, so no password or connection string is read or passed. The tools find
// their containers by Compose labels in the `grimoire-validate` project, never by name, and accept
// only containers carrying that project label. The protected `grimoire` project, its database
// container, and anything mounting its volume are always refused. `checkContainer`,
// `serviceContainerArgs`, `pickServiceContainer`, and `parseJsonLines` are pure; unit-tested in
// docker.test.mjs.
import { spawnSync } from 'node:child_process'

import { parseLabels, PROTECTED_CONTAINER, PROTECTED_PROJECT, PROTECTED_VOLUME, SERVICES, VALIDATE_PROFILE } from '../../stack/stack.mjs'

export const PROJECT_LABEL = 'com.docker.compose.project'
export const SERVICE_LABEL = 'com.docker.compose.service'
export const ONEOFF_LABEL = 'com.docker.compose.oneoff'
/** The only Compose project the performance tools read from or limit. */
export const PERF_PROJECT = VALIDATE_PROFILE.project
export const DATABASE_NAME = 'grimoire'

/** A requested name that must never reach `docker`. */
export function isDeniedContainerName(name) {
  return String(name ?? '').replace(/^\//u, '') === PROTECTED_CONTAINER
}

/** Problems with a `docker inspect` document, empty when the container may be used. */
export function checkContainer(inspect) {
  const problems = []
  const name = String(inspect?.Name ?? '').replace(/^\//u, '')
  const labels = parseLabels(inspect?.Config?.Labels ?? {})
  const project = labels[PROJECT_LABEL]
  if (isDeniedContainerName(name)) {
    problems.push(`container ${name} is the protected ${PROTECTED_CONTAINER} database and is never used`)
  }
  if (project === PROTECTED_PROJECT) {
    problems.push(`container ${name} belongs to the protected Compose project ${PROTECTED_PROJECT}`)
  }
  for (const mount of inspect?.Mounts ?? []) {
    if (mount?.Name === PROTECTED_VOLUME) {
      problems.push(`container ${name} mounts the protected volume ${PROTECTED_VOLUME}`)
    }
  }
  if (project !== PERF_PROJECT) {
    problems.push(`container ${name} lacks ${PROJECT_LABEL}=${PERF_PROJECT}`)
  }
  if (inspect?.State?.Running !== true) {
    problems.push(`container ${name} is not running`)
  }
  return problems
}

/** `docker ps` arguments listing the running containers of `service` in the performance project. */
export function serviceContainerArgs(service, { project = PERF_PROJECT } = {}) {
  if (!SERVICES.includes(service)) {
    throw new Error(`unknown service ${JSON.stringify(service)}; expected one of ${SERVICES.join(', ')}`)
  }
  return [
    'ps',
    '--no-trunc',
    '--filter',
    `label=${PROJECT_LABEL}=${project}`,
    '--filter',
    `label=${SERVICE_LABEL}=${service}`,
    '--format',
    '{{json .}}',
  ]
}

/** The ID of the single long-lived container among `docker ps` rows; throws otherwise. */
export function pickServiceContainer(rows, service, { project = PERF_PROJECT } = {}) {
  const candidates = rows.filter((row) => String(parseLabels(row?.Labels)[ONEOFF_LABEL] ?? '').toLowerCase() !== 'true')
  if (candidates.length !== 1) {
    throw new Error(`expected one running ${service} container in ${project}, found ${candidates.length}`)
  }
  return candidates[0].ID
}

/** Finds the running container of `service` by its Compose labels, guards it, and returns its ID. */
export function findServiceContainer(service) {
  const result = spawnSync('docker', serviceContainerArgs(service), { encoding: 'utf8' })
  if (result.status !== 0) {
    throw new Error(`docker ps for ${service} failed: ${(result.stderr || result.error?.message || '').trim()}`)
  }
  const id = pickServiceContainer(parseJsonLines(result.stdout), service)
  requireContainer(id)
  return id
}

/** Inspects `name` and throws unless `checkContainer` accepts it. */
export function requireContainer(name) {
  if (isDeniedContainerName(name)) {
    throw new Error(`Refusing ${name}: it is the protected ${PROTECTED_CONTAINER} database.`)
  }
  const result = spawnSync('docker', ['inspect', '--format', '{{json .}}', name], { encoding: 'utf8' })
  if (result.status !== 0) {
    throw new Error(`docker inspect ${name} failed: ${result.stderr.trim()}`)
  }
  const problems = checkContainer(JSON.parse(result.stdout))
  if (problems.length > 0) {
    throw new Error(`Refusing ${name}: ${problems.join('; ')}.`)
  }
}

/** One JSON document per non-empty line, as `psql -At` prints single-line `jsonb::text` results. */
export function parseJsonLines(text) {
  return String(text)
    .split('\n')
    .filter((line) => line.trim() !== '')
    .map((line) => JSON.parse(line))
}

/** SQL string literal. */
export function quoteLiteral(value) {
  return `'${String(value).replaceAll("'", "''")}'`
}

/** SQL identifier. */
export function quoteIdent(value) {
  return `"${String(value).replaceAll('"', '""')}"`
}

/**
 * Runs `script` through `psql` inside `container` as `user` on `database`, quiet and unaligned,
 * stopping at the first error. `readOnly` also sets `default_transaction_read_only` for the
 * session, under whatever transaction the script itself opens. Returns stdout.
 */
export function psql({ container, database, user = 'postgres', script, readOnly = true }) {
  const args = ['exec', '-i']
  if (readOnly) {
    args.push('-e', 'PGOPTIONS=-c default_transaction_read_only=on')
  }
  args.push(container, 'psql', '-X', '-q', '-A', '-t', '-v', 'ON_ERROR_STOP=1', '-U', user, '-d', database)
  const result = spawnSync('docker', args, { input: script, encoding: 'utf8', maxBuffer: 1024 * 1024 * 1024 })
  if (result.status !== 0) {
    throw new Error(`psql in ${container} (${database}) failed: ${(result.stderr || result.error?.message || '').trim()}`)
  }
  return result.stdout
}
