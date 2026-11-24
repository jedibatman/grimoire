// The one process runner the evidence harness uses. Every Docker, psql, and pnpm call goes
// through an `exec(command, args, options)` function with this shape, so the unit tests can
// replace it with a scripted fake and never start a real process.
import { spawn } from 'node:child_process'

import { findComposeEnvironment, repositoryRoot } from '../../stack/stack.mjs'

const DEFAULT_MAX_BUFFER = 256 * 1024 * 1024

/** The parent environment without COMPOSE_* variables, which could retarget a Compose project. */
export function childEnvironment(env = process.env) {
  const copy = { ...env }
  for (const key of findComposeEnvironment(copy)) {
    delete copy[key]
  }
  return copy
}

/**
 * Runs `command args` from the repository root and resolves with
 * `{ status, signal, stdout, stderr, durationMs, timedOut }`. It rejects only when the
 * process cannot be spawned; a non-zero exit is the caller's to judge.
 */
export function createExec({ cwd = repositoryRoot, env = childEnvironment(), maxBuffer = DEFAULT_MAX_BUFFER } = {}) {
  return function exec(command, args, { input, timeoutMs = 0 } = {}) {
    return new Promise((resolvePromise, rejectPromise) => {
      const started = Date.now()
      const child = spawn(command, args, { cwd, env, stdio: ['pipe', 'pipe', 'pipe'] })
      const stdout = []
      const stderr = []
      let size = 0
      let timedOut = false
      let timer = null
      const collect = (chunks) => (chunk) => {
        size += chunk.length
        if (size > maxBuffer) {
          child.kill('SIGKILL')
          return
        }
        chunks.push(chunk)
      }
      child.stdout.on('data', collect(stdout))
      child.stderr.on('data', collect(stderr))
      child.on('error', (error) => {
        if (timer) clearTimeout(timer)
        rejectPromise(error)
      })
      child.on('close', (status, signal) => {
        if (timer) clearTimeout(timer)
        resolvePromise({
          status,
          signal,
          stdout: Buffer.concat(stdout).toString('utf8'),
          stderr: Buffer.concat(stderr).toString('utf8'),
          durationMs: Date.now() - started,
          timedOut,
        })
      })
      if (timeoutMs > 0) {
        timer = setTimeout(() => {
          timedOut = true
          child.kill('SIGKILL')
        }, timeoutMs)
      }
      child.stdin.on('error', () => {})
      child.stdin.end(input ?? '')
    })
  }
}

/** Throws with the command's stderr when `result` is not a zero exit. */
export function requireSuccess(result, description) {
  if (result.status !== 0) {
    const detail = String(result.stderr ?? '').trim().split('\n').slice(-5).join('\n')
    throw new Error(`${description} exited with ${result.status ?? result.signal}${detail ? `: ${detail}` : ''}`)
  }
  return result
}

export const sleep = (ms) => new Promise((resolvePromise) => setTimeout(resolvePromise, ms))
