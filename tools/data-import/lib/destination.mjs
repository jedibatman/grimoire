// The destination: the `db` service of grimoire-app (the real run) or grimoire-validate
// (the rehearsal), found by its Compose labels and reached only through psql as the
// migration role.
import { parseJsonLines, parseLabels, PROFILES } from '../../../scripts/stack/stack.mjs'
import { Refusal } from './errors.mjs'
import { SESSION_OPTIONS } from './guard.mjs'
import { checkAppColumns } from './table-map.mjs'
import { APP_DATABASE, destinationFactsSql, MIGRATION_ROLE } from './sql.mjs'

/** The profile a `--destination` names: `app` / `grimoire-app` or `validate` / `grimoire-validate`; anything else is refused. */
export function destinationProfile(value) {
  const profile = Object.values(PROFILES).find((candidate) => value === candidate.name || value === candidate.project)
  if (!profile) {
    throw new Refusal('destination_not_allowed', [
      `the destination must be ${Object.values(PROFILES)
        .map((candidate) => candidate.project)
        .join(' or ')}, not ${JSON.stringify(value)}`,
    ])
  }
  return profile
}

/** The project's containers by Compose service. */
export async function findContainers(runner, profile) {
  const result = await runner.exec('docker', [
    'ps',
    '--all',
    '--filter',
    `label=com.docker.compose.project=${profile.project}`,
    '--format',
    '{{json .}}',
  ])
  if (result.status !== 0) {
    throw new Error(`docker ps failed: ${result.stderr.trim()}`)
  }
  const byService = {}
  for (const container of parseJsonLines(result.stdout)) {
    const labels = parseLabels(container.Labels)
    if (labels['com.docker.compose.project'] !== profile.project) {
      continue
    }
    const service = labels['com.docker.compose.service']
    ;(byService[service] ??= []).push(container)
  }
  return byService
}

const isRunning = (container) => container.State === 'running'

/**
 * Problems with the project's service states. `stack: 'down'` (import, verify, discard)
 * needs `db` running, `migrate` completed, and `web` and `worker` stopped; `stack: 'up'`
 * (spot-check) needs `web` running too.
 */
export function checkServices(byService, { stack }) {
  const problems = []
  const db = (byService.db ?? []).filter(isRunning)
  if (db.length !== 1) {
    problems.push(`expected one running db container, found ${db.length}`)
  }
  const migrate = byService.migrate ?? []
  if (migrate.length === 0 || !migrate.every((container) => container.State === 'exited' && /^Exited \(0\)/.test(String(container.Status)))) {
    problems.push('migrate has not completed successfully')
  }
  for (const service of ['web', 'worker']) {
    const running = (byService[service] ?? []).filter(isRunning)
    if (stack === 'down' && running.length > 0) {
      problems.push(`${service} is running; stop the stack and start only db and migrate`)
    }
  }
  if (stack === 'up' && (byService.web ?? []).filter(isRunning).length === 0) {
    problems.push('web is not running; start the stack with `pnpm start`')
  }
  return problems
}

/** The running db container's ID (call after checkServices passes). */
export function dbContainerId(byService) {
  return (byService.db ?? []).find(isRunning)?.ID
}

/** psql in the destination db container as the migration role, reading SQL from stdin. */
export function destinationPsqlArgs(containerId) {
  return [
    'exec',
    '-i',
    '-e',
    'PGCLIENTENCODING=UTF8',
    '-e',
    'PGAPPNAME=grimoire-data-import',
    '-e',
    SESSION_OPTIONS,
    containerId,
    'psql',
    '-X',
    '-q',
    '-t',
    '-A',
    '-v',
    'ON_ERROR_STOP=1',
    '-U',
    MIGRATION_ROLE,
    '-d',
    APP_DATABASE,
  ]
}

/** Runs SQL on the destination and answers its trimmed output; throws on failure. */
export async function destinationQuery(runner, containerId, sql) {
  const result = await runner.exec('docker', destinationPsqlArgs(containerId), { input: `${sql};\n` })
  if (result.status !== 0) {
    throw new Error(`destination query failed: ${result.stderr.trim()}`)
  }
  return result.stdout.trim()
}

export async function readFacts(runner, containerId, appTables) {
  return JSON.parse(await destinationQuery(runner, containerId, destinationFactsSql(appTables)))
}

/** Problems with the destination's role and marker. */
export function checkRoleAndMarker(facts) {
  const problems = []
  if (facts.user !== MIGRATION_ROLE || facts.superuser !== false) {
    problems.push(`the session is ${facts.user}${facts.superuser ? ' (a superuser)' : ''}, not the non-superuser ${MIGRATION_ROLE}`)
  }
  const marker = facts.marker
  if (!marker) {
    problems.push('the database has no marker; run migrate first')
  } else if (marker.serverIdentity !== facts.serverIdentity || marker.database !== facts.database) {
    problems.push(
      `marker_mismatch: the marker names ${marker.serverIdentity}:${marker.database}, but this is ${facts.serverIdentity}:${facts.database}`,
    )
  }
  return problems
}

/** Problems with the shape versions of the group and its parents. */
export function checkShapes(map, group, facts) {
  const problems = []
  for (const name of [group, ...map.groups[group].parents]) {
    const shape = map.groups[name].shape
    const actual = shape.from === 'marker' ? facts.marker?.manifestVersion : facts.shapeVersions?.[shape.name]
    if (actual !== shape.version) {
      const where = shape.from === 'marker' ? 'the marker' : `shape_versions.${shape.name}`
      problems.push(`${name} shape: ${where} is ${actual ?? 'absent'}, but this tool was written for ${shape.version}`)
    }
  }
  return problems
}

/** Every import precondition the destination's facts can show. */
export function checkImportFacts(map, group, entries, facts) {
  const problems = [...checkRoleAndMarker(facts), ...checkShapes(map, group, facts)]
  for (const entry of entries) {
    const rows = facts.tables?.[entry.app]?.rows
    if (rows !== 0) {
      problems.push(`group_not_empty: ${entry.app} holds ${rows ?? 'an unknown number of'} row(s)`)
    }
  }
  problems.push(...checkAppColumns(entries, facts.tables ?? {}))
  if (facts.otherSessions > 0) {
    problems.push(`database_busy: ${facts.otherSessions} other session(s) are connected`)
  }
  return problems
}
