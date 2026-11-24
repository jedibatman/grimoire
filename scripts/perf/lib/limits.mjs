// The container limit policy shared by the perf clients: read each container's CPU, memory, and
// PID limits with `docker inspect`, and judge them against 2 CPUs and 2 GiB without extra swap.
// Unit-tested in limits.test.mjs with an injected inspect; only the clients call Docker.
import { spawnSync } from 'node:child_process'

export const TWO_CPUS = 2_000_000_000
export const TWO_GIB = 2 * 1024 * 1024 * 1024

/** `docker inspect <id> --format '{{json .HostConfig}}'`, as `{ status, stdout, stderr }`. */
function inspectHostConfig(id) {
  return spawnSync('docker', ['inspect', id, '--format', '{{json .HostConfig}}'], { encoding: 'utf8' })
}

/**
 * The limits of each `[name, containerId]` entry: `{ name, nanoCpus, cpus, memoryBytes,
 * memorySwapBytes, pidsLimit }`, or `{ name, error }` when the inspect fails.
 */
export function containerLimits(entries, { inspect = inspectHostConfig } = {}) {
  return entries.map(([name, id]) => {
    const result = inspect(id)
    if (result.status !== 0) {
      return { name, error: result.stderr.trim() }
    }
    const host = JSON.parse(result.stdout)
    return { name, nanoCpus: host.NanoCpus, cpus: host.NanoCpus / 1e9, memoryBytes: host.Memory, memorySwapBytes: host.MemorySwap, pidsLimit: host.PidsLimit }
  })
}

/** Container limit problems: each container must have 2 CPUs and 2 GiB without extra swap. */
export function limitProblems(containers) {
  const problems = []
  for (const container of containers) {
    if (container.error) {
      problems.push(`${container.name}: ${container.error}`)
      continue
    }
    if (container.nanoCpus !== TWO_CPUS) {
      problems.push(`${container.name} has NanoCpus ${String(container.nanoCpus)}, expected ${String(TWO_CPUS)}`)
    }
    if (container.memoryBytes !== TWO_GIB) {
      problems.push(`${container.name} has Memory ${String(container.memoryBytes)}, expected ${String(TWO_GIB)}`)
    }
    if (container.memorySwapBytes !== TWO_GIB) {
      problems.push(`${container.name} has MemorySwap ${String(container.memorySwapBytes)}, expected ${String(TWO_GIB)}`)
    }
  }
  return problems
}
