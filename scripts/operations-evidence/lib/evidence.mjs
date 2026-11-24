// JSON evidence under .tmp/operations-evidence/<run>/ (ignored by Git). Each scenario writes
// <scenario>.json with its assertions and observations; steps.jsonl, commands.jsonl, and
// stats.jsonl append as the run goes; summary.json closes the run. Nothing here records an
// absolute host path: commands are stored as the arguments the harness passed.
import { appendFileSync, mkdirSync, writeFileSync } from 'node:fs'
import { join, relative } from 'node:path'

import { repositoryRoot } from '../../stack/stack.mjs'

export const EVIDENCE_DIRECTORY = join('.tmp', 'operations-evidence')
const NAME = /^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$/
const TAIL_CHARS = 16_000

export function checkName(name, what = 'name') {
  if (typeof name !== 'string' || !NAME.test(name) || name.includes('..')) {
    throw new Error(`${what} must match ${NAME}: ${JSON.stringify(name)}`)
  }
  return name
}

/** A default run id such as `20261121T101500Z-fault-injection`. */
export function defaultRunId(script, date = new Date()) {
  const stamp = date.toISOString().replace(/\.\d+Z$/, 'Z').replace(/[-:]/g, '')
  return checkName(`${stamp}-${script}`, 'run id')
}

/** The trailing part of long command output. */
export function tail(text, limit = TAIL_CHARS) {
  const value = String(text ?? '')
  return value.length > limit ? `…${value.slice(-limit)}` : value
}

/** One assertion: `pass` is strict equality with `expected` unless a boolean `pass` is given. */
export function assertion(name, actual, expected, { pass } = {}) {
  const ok = pass ?? isDeepStrictEqual(actual, expected)
  return { name, pass: Boolean(ok), expected, actual }
}

function isDeepStrictEqual(a, b) {
  return JSON.stringify(a) === JSON.stringify(b)
}

export function createEvidence({ run, root = repositoryRoot, clock = () => new Date(), log = console.log } = {}) {
  checkName(run, 'run id')
  const directory = join(root, EVIDENCE_DIRECTORY, run)
  mkdirSync(directory, { recursive: true })
  const scenarios = []
  const display = relative(root, directory)

  const path = (name) => join(directory, checkName(name, 'evidence file'))
  const write = (name, data) => writeFileSync(path(name), `${JSON.stringify(data, null, 2)}\n`)
  const append = (name, record) => appendFileSync(path(name), `${JSON.stringify(record)}\n`)

  function scenario(id, description) {
    checkName(id, 'scenario id')
    const record = {
      scenario: id,
      description,
      startedAt: clock().toISOString(),
      finishedAt: null,
      passed: null,
      assertions: [],
      observations: {},
      error: null,
    }
    scenarios.push(record)
    log(`\n== ${id}: ${description}`)
    return {
      record,
      /** Adds assertions (from the pure check functions) and prints each. */
      check(...assertions) {
        for (const item of assertions.flat()) {
          record.assertions.push(item)
          log(`${item.pass ? 'PASS' : 'FAIL'} ${id} ${item.name}${item.pass ? '' : ` - expected ${JSON.stringify(item.expected)}, got ${JSON.stringify(item.actual)}`}`)
        }
      },
      observe(key, value) {
        record.observations[key] = value
      },
      step(message) {
        log(`-- ${id} ${message}`)
        append('steps.jsonl', { at: clock().toISOString(), scenario: id, message })
      },
      fail(error) {
        record.error = {
          message: error instanceof Error ? error.message : String(error),
          last: error?.last,
        }
        log(`FAIL ${id} ${record.error.message}`)
      },
      finish() {
        record.finishedAt = clock().toISOString()
        record.passed = record.error === null && record.assertions.length > 0 && record.assertions.every((item) => item.pass)
        write(`${id}.json`, record)
        log(`== ${id} ${record.passed ? 'PASSED' : 'FAILED'}`)
        return record.passed
      },
    }
  }

  return {
    run,
    directory,
    display,
    write,
    append,
    scenario,
    /** Records a command and its outcome; output is kept as a bounded tail. */
    command(scenarioId, command, args, result) {
      append('commands.jsonl', {
        at: clock().toISOString(),
        scenario: scenarioId,
        command: [command, ...args].join(' '),
        status: result.status,
        signal: result.signal ?? null,
        durationMs: result.durationMs,
        stdout: tail(result.stdout),
        stderr: tail(result.stderr),
      })
    },
    finish(extra = {}) {
      const summary = {
        run,
        finishedAt: clock().toISOString(),
        passed: scenarios.length > 0 && scenarios.every((item) => item.passed),
        scenarios: scenarios.map(({ scenario: id, passed, error }) => ({ scenario: id, passed, error: error?.message ?? null })),
        ...extra,
      }
      write('summary.json', summary)
      log(`\nEvidence: ${display}`)
      return summary
    },
  }
}
