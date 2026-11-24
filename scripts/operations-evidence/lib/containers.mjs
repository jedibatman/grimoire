// Docker wrappers for the evidence harness. Every call names a container by its ID after a
// fresh `docker inspect` proves it belongs to the grimoire-validate Compose project, so a kill,
// start, stop, restart, or resource update can never reach the day-to-day grimoire-app project,
// which holds the owner's data, the owner's protected `grimoire` project (grimoire-db-1), or any
// other container. Containers are found by their Compose labels, never by `docker compose`.
import {
  PROFILES,
  PROTECTED_CONTAINER,
  PROTECTED_PROJECT,
  SERVICES,
  VALIDATE_PROFILE,
  parseJsonLines,
  parseLabels,
} from '../../stack/stack.mjs'
import { requireSuccess } from './exec.mjs'

export const PROJECT_LABEL = 'com.docker.compose.project'
export const SERVICE_LABEL = 'com.docker.compose.service'
export const ONEOFF_LABEL = 'com.docker.compose.oneoff'
/** The only Compose project the harness touches. */
export const PROJECT = VALIDATE_PROFILE.project
/** The services of compose.yml. */
export const APP_SERVICES = SERVICES
/** Containers the harness refuses whatever their labels say. */
export const DENIED_CONTAINER_NAMES = [PROTECTED_CONTAINER]
/** The owner's protected project and the day-to-day app project, which holds real data. */
export const DENIED_PROJECTS = [PROTECTED_PROJECT, PROFILES.app.project]
export const CONTAINER_PREFIX = `${PROJECT}-`

/** Docker inspect `Name` carries a leading slash. */
export function containerName(inspect) {
  return String(inspect?.Name ?? '').replace(/^\//, '')
}

/**
 * Problems that make `inspect` (one element of `docker inspect` output) unusable for the
 * harness: it must be a long-lived (not one-off) container of service `service` in the
 * grimoire-validate project, named with the project prefix, and never a denied name or project.
 */
export function checkAppContainer(inspect, { service } = {}) {
  const problems = []
  if (!inspect || typeof inspect !== 'object') {
    return ['container inspect is empty']
  }
  const labels = parseLabels(inspect.Config?.Labels)
  const name = containerName(inspect)
  if (DENIED_CONTAINER_NAMES.includes(name)) {
    problems.push(`container ${name} is denied`)
  }
  if (DENIED_PROJECTS.includes(labels[PROJECT_LABEL])) {
    problems.push(`container ${name} belongs to denied project ${labels[PROJECT_LABEL]}`)
  }
  if (labels[PROJECT_LABEL] !== PROJECT) {
    problems.push(`container ${name} is in project ${JSON.stringify(labels[PROJECT_LABEL])}, expected ${PROJECT}`)
  }
  if (!name.startsWith(CONTAINER_PREFIX)) {
    problems.push(`container ${name} lacks the ${CONTAINER_PREFIX} prefix`)
  }
  if (!APP_SERVICES.includes(labels[SERVICE_LABEL])) {
    problems.push(`container ${name} is service ${JSON.stringify(labels[SERVICE_LABEL])}, not a stack service`)
  }
  if (service && labels[SERVICE_LABEL] !== service) {
    problems.push(`container ${name} is service ${JSON.stringify(labels[SERVICE_LABEL])}, expected ${service}`)
  }
  if (String(labels[ONEOFF_LABEL] ?? '').toLowerCase() === 'true') {
    problems.push(`container ${name} is a one-off run container`)
  }
  return problems
}

/** `docker ps` arguments listing a service's grimoire-validate containers, stopped ones included. */
export function serviceListArgs(service) {
  if (!APP_SERVICES.includes(service)) {
    throw new Error(`unknown stack service ${JSON.stringify(service)}`)
  }
  return [
    'ps',
    '--all',
    '--no-trunc',
    '--filter',
    `label=${PROJECT_LABEL}=${PROJECT}`,
    '--filter',
    `label=${SERVICE_LABEL}=${service}`,
    '--format',
    '{{json .}}',
  ]
}

/** Arguments of `docker update` for a CPU and memory limit, with swap equal to memory (no swap). */
export function updateArgs(id, { cpus, memoryBytes }) {
  if (!(Number.isFinite(cpus) && cpus > 0) || !(Number.isSafeInteger(memoryBytes) && memoryBytes > 0)) {
    throw new Error('docker update needs positive cpus and an integer memory limit in bytes')
  }
  return ['update', '--cpus', String(cpus), '--memory', String(memoryBytes), '--memory-swap', String(memoryBytes), id]
}

const SIZE_UNITS = { B: 1, KB: 1e3, MB: 1e6, GB: 1e9, TB: 1e12, KIB: 1024, MIB: 1024 ** 2, GIB: 1024 ** 3, TIB: 1024 ** 4 }

/** Parses a Docker size such as `1.5GiB`, `512MiB`, or `12.3kB` into bytes; null when unreadable. */
export function parseSize(text) {
  const match = /^\s*([0-9]+(?:\.[0-9]+)?)\s*([a-zA-Z]+)?\s*$/.exec(String(text ?? ''))
  if (!match) return null
  const unit = (match[2] ?? 'B').toUpperCase()
  const factor = SIZE_UNITS[unit]
  return factor ? Math.round(Number(match[1]) * factor) : null
}

/** One `docker stats --no-stream --format '{{json .}}'` line, reduced to numbers. */
export function parseStatsLine(line, at) {
  const sample = JSON.parse(line)
  const [used, limit] = String(sample.MemUsage ?? '').split('/')
  return {
    at,
    cpuPercent: Number.parseFloat(String(sample.CPUPerc ?? '').replace('%', '')),
    memoryBytes: parseSize(used),
    memoryLimitBytes: parseSize(limit),
    memoryPercent: Number.parseFloat(String(sample.MemPerc ?? '').replace('%', '')),
    pids: Number.parseInt(sample.PIDs, 10),
  }
}

/** cgroup v2 `memory.events` text into `{ low, high, max, oom, oom_kill, ... }`. */
export function parseMemoryEvents(text) {
  const events = {}
  for (const line of String(text ?? '').split('\n')) {
    const [key, value] = line.trim().split(/\s+/)
    if (key && value !== undefined && /^[0-9]+$/.test(value)) {
      events[key] = Number(value)
    }
  }
  return events
}

export function createContainers({ exec }) {
  async function inspectId(reference, { service } = {}) {
    const result = requireSuccess(await exec('docker', ['inspect', reference]), `docker inspect ${reference}`)
    const parsed = JSON.parse(result.stdout)
    if (!Array.isArray(parsed) || parsed.length !== 1) {
      throw new Error(`docker inspect ${reference} returned ${Array.isArray(parsed) ? parsed.length : 'no'} containers`)
    }
    const problems = checkAppContainer(parsed[0], { service })
    if (problems.length > 0) {
      throw new Error(`refusing container ${reference}: ${problems.join('; ')}`)
    }
    return parsed[0]
  }

  /** The single long-lived container of `service`, inspected and guarded. */
  async function inspect(service) {
    const listed = requireSuccess(await exec('docker', serviceListArgs(service)), `docker ps ${service}`)
    const candidates = parseJsonLines(listed.stdout).filter(
      (row) => String(parseLabels(row.Labels)[ONEOFF_LABEL] ?? '').toLowerCase() !== 'true',
    )
    if (candidates.length !== 1) {
      throw new Error(`expected one ${service} container in ${PROJECT}, found ${candidates.length}`)
    }
    return inspectId(candidates[0].ID, { service })
  }

  async function guardedDocker(service, build, description) {
    const target = await inspect(service)
    const result = await exec('docker', build(target.Id))
    requireSuccess(result, `${description} ${containerName(target)}`)
    return { container: containerName(target), id: target.Id, durationMs: result.durationMs }
  }

  return {
    inspect,
    /** SIGKILL, as `docker kill` sends by default; named explicitly. */
    kill: (service) => guardedDocker(service, (id) => ['kill', '--signal', 'KILL', id], 'docker kill'),
    start: (service) => guardedDocker(service, (id) => ['start', id], 'docker start'),
    stop: (service, { timeSeconds = 30 } = {}) =>
      guardedDocker(service, (id) => ['stop', '--time', String(timeSeconds), id], 'docker stop'),
    restart: (service, { timeSeconds = 30 } = {}) =>
      guardedDocker(service, (id) => ['restart', '--time', String(timeSeconds), id], 'docker restart'),
    update: (service, limits) => guardedDocker(service, (id) => updateArgs(id, limits), 'docker update'),
    async stats(service) {
      const target = await inspect(service)
      const result = requireSuccess(
        await exec('docker', ['stats', '--no-stream', '--no-trunc', '--format', '{{json .}}', target.Id]),
        'docker stats',
      )
      return parseStatsLine(result.stdout.trim().split('\n')[0], new Date().toISOString())
    },
    async logs(service, { since } = {}) {
      const target = await inspect(service)
      const result = requireSuccess(
        await exec('docker', ['logs', ...(since ? ['--since', since] : []), target.Id]),
        'docker logs',
      )
      return `${result.stdout}\n${result.stderr}`
    },
    /** Reads one file inside a running grimoire-validate container (`cat`, no shell). */
    async readFile(service, path) {
      if (!/^\/sys\/fs\/cgroup\/[a-z.]+$/.test(path)) {
        throw new Error(`refusing to read ${path}; only cgroup files are read`)
      }
      const target = await inspect(service)
      const result = await exec('docker', ['exec', target.Id, 'cat', path])
      return result.status === 0 ? result.stdout : null
    },
  }
}

/** The fields the evidence records about a container's state and limits. */
export function containerFacts(inspect) {
  const networks = Object.values(inspect?.NetworkSettings?.Networks ?? {})
  return {
    container: containerName(inspect),
    status: inspect?.State?.Status ?? null,
    running: inspect?.State?.Running ?? null,
    exitCode: inspect?.State?.ExitCode ?? null,
    oomKilled: inspect?.State?.OOMKilled ?? null,
    startedAt: inspect?.State?.StartedAt ?? null,
    finishedAt: inspect?.State?.FinishedAt ?? null,
    restartCount: inspect?.RestartCount ?? null,
    nanoCpus: inspect?.HostConfig?.NanoCpus ?? null,
    memoryBytes: inspect?.HostConfig?.Memory ?? null,
    memorySwapBytes: inspect?.HostConfig?.MemorySwap ?? null,
    ipAddresses: networks.map((network) => network?.IPAddress).filter(Boolean),
  }
}
