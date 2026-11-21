// Container guard and `docker exec … psql` runner for the Slice 6 evidence tools.
//
// Every database statement these tools send goes through `docker exec <container> psql` over the
// container's local socket, so no password or connection string is read or passed. A container
// is accepted only when it carries the target Compose project label or the parity lane label; the
// Phoenix reference container and anything mounting the Phoenix volume are always refused.
// `checkContainer` and `parseJsonLines` are pure; unit-tested in digest.test.mjs.
import { spawnSync } from 'node:child_process'

import { parseLabels, PHOENIX_VOLUME, PROJECT } from '../../stack.mjs'

export const PARITY_LANE_LABEL = ['grimoire.lane', 'catalog-parity']
export const PHOENIX_CONTAINER = 'grimoire-db-1'
export const PHOENIX_PROJECT = 'grimoire'
export const TARGET_DB_CONTAINER = `${PROJECT}-target-db-1`
export const TARGET_WEB_CONTAINER = `${PROJECT}-target-web-1`
export const TARGET_DATABASE = 'grimoire_target'

/** A requested name that must never reach `docker`. */
export function isDeniedContainerName(name) {
  return String(name ?? '').replace(/^\//u, '') === PHOENIX_CONTAINER
}

/**
 * Problems with a `docker inspect` document, empty when the container may be used.
 * `allowParity` also accepts the parity lane label; otherwise only the target project is accepted.
 */
export function checkContainer(inspect, { allowParity = true } = {}) {
  const problems = []
  const name = String(inspect?.Name ?? '').replace(/^\//u, '')
  const labels = parseLabels(inspect?.Config?.Labels ?? {})
  const project = labels['com.docker.compose.project']
  if (isDeniedContainerName(name)) {
    problems.push(`container ${name} is the Phoenix reference database and is never used`)
  }
  if (project === PHOENIX_PROJECT) {
    problems.push(`container ${name} belongs to the Phoenix Compose project ${PHOENIX_PROJECT}`)
  }
  for (const mount of inspect?.Mounts ?? []) {
    if (mount?.Name === PHOENIX_VOLUME) {
      problems.push(`container ${name} mounts the Phoenix volume ${PHOENIX_VOLUME}`)
    }
  }
  const targetLabelled = project === PROJECT
  const parityLabelled = labels[PARITY_LANE_LABEL[0]] === PARITY_LANE_LABEL[1]
  if (!targetLabelled && !(allowParity && parityLabelled)) {
    problems.push(
      allowParity
        ? `container ${name} has neither com.docker.compose.project=${PROJECT} nor ${PARITY_LANE_LABEL.join('=')}`
        : `container ${name} lacks com.docker.compose.project=${PROJECT}`,
    )
  }
  if (inspect?.State?.Running !== true) {
    problems.push(`container ${name} is not running`)
  }
  return problems
}

/** Inspects `name` and throws unless `checkContainer` accepts it. */
export function requireContainer(name, options) {
  if (isDeniedContainerName(name)) {
    throw new Error(`Refusing ${name}: it is the Phoenix reference database.`)
  }
  const result = spawnSync('docker', ['inspect', '--format', '{{json .}}', name], { encoding: 'utf8' })
  if (result.status !== 0) {
    throw new Error(`docker inspect ${name} failed: ${result.stderr.trim()}`)
  }
  const problems = checkContainer(JSON.parse(result.stdout), options)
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
