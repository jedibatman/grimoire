// Run directories, step state, and the per-destination import, verification, and
// spot-check records, all under the ignored .tmp/data-import directory. The step-order
// rules are pure functions of that state.
import { chmodSync, existsSync, mkdirSync, readdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'

export const DATA_DIRECTORY = join('.tmp', 'data-import')
const STAMP = /^[0-9]{8}T[0-9]{6}Z$/

/** The UTC stamp of a run: `20261124T101500Z`. */
export function runStamp(date) {
  return date.toISOString().replace(/[-:]/g, '').replace(/\.\d{3}Z$/, 'Z')
}

export function createStore(root) {
  const base = join(root, DATA_DIRECTORY)
  const readJson = (path) => (existsSync(path) ? JSON.parse(readFileSync(path, 'utf8')) : null)
  const writeJson = (path, value, { mode = 0o644, exclusive = false } = {}) => {
    mkdirSync(join(path, '..'), { recursive: true })
    writeFileSync(path, `${JSON.stringify(value, null, 2)}\n`, { flag: exclusive ? 'wx' : 'w', mode })
    chmodSync(path, mode)
  }
  const record = (kind, markerId, group) => join(base, kind, markerId, `${group}.json`)

  return {
    base,
    runDirectory: (stamp) => join(base, stamp),
    runFile: (stamp, name) => join(base, stamp, name),

    /** Creates a new run directory and its state; refuses to reuse a stamp. */
    createRun(stamp, initial) {
      if (!STAMP.test(stamp)) {
        throw new Error(`invalid run stamp ${stamp}`)
      }
      mkdirSync(base, { recursive: true })
      mkdirSync(join(base, stamp), { mode: 0o700 })
      const state = { stamp, steps: {}, ...initial }
      writeJson(join(base, stamp, 'state.json'), state, { exclusive: true })
      return state
    },

    /** The named run, or the newest one when `stamp` is undefined; null when none exists. */
    readRun(stamp) {
      const chosen = stamp ?? this.listRuns().at(-1)
      if (!chosen) {
        return null
      }
      if (!STAMP.test(chosen)) {
        throw new Error(`invalid run stamp ${chosen}`)
      }
      return readJson(join(base, chosen, 'state.json'))
    },

    writeRun(state) {
      writeJson(join(base, state.stamp, 'state.json'), state)
    },

    listRuns() {
      return existsSync(base) ? readdirSync(base).filter((name) => STAMP.test(name)).sort() : []
    },

    writeRunJson(stamp, name, value, options) {
      writeJson(join(base, stamp, name), value, options)
    },

    readRunJson(stamp, name) {
      return readJson(join(base, stamp, name))
    },

    /** `imported`, `verified`, or `spot-checked` record for one group on one destination marker. */
    readRecord(kind, markerId, group) {
      return readJson(record(kind, markerId, group))
    },

    /** Writes a record; `imported` and `verified` records are write-once unless discarded. */
    writeRecord(kind, markerId, group, value, { exclusive = true } = {}) {
      writeJson(record(kind, markerId, group), value, { exclusive })
    },

    /** Removes a record outright (an in-flight import that rolled back left nothing to discard). */
    removeRecord(kind, markerId, group) {
      rmSync(record(kind, markerId, group), { force: true })
    },

    /** Moves a group's import and verification records aside after a discard, keeping them as history. */
    archiveRecords(markerId, group, stamp) {
      for (const kind of ['imported', 'verified']) {
        const path = record(kind, markerId, group)
        if (existsSync(path)) {
          const target = join(base, 'discarded', markerId, `${group}-${kind}-${stamp}.json`)
          mkdirSync(join(target, '..'), { recursive: true })
          renameSync(path, target)
        }
      }
    },
  }
}

/**
 * The step-order rules. Returns the problems that stop `step` from running now.
 * `run` is the run state; `records` holds this destination's `imported`, `verified`, and
 * `spotChecked` records by group.
 */
export function checkStepOrder(step, { run, group, records = {}, map }) {
  const problems = []
  const imported = records.imported ?? {}
  const verified = records.verified ?? {}
  switch (step) {
    case 'restore-test':
      if (!run?.steps?.backup) {
        problems.push('run `backup` first')
      } else if (run.steps.restoreTest) {
        problems.push(`run ${run.stamp} has already been restore-tested`)
      }
      if (run?.cleaned) {
        problems.push(`run ${run.stamp} was cleaned up; take a new backup`)
      }
      break
    case 'import':
      if (!run?.steps?.restoreTest) {
        problems.push('run `restore-test` first')
      }
      if (run?.cleaned) {
        problems.push(`run ${run?.stamp} was cleaned up, so its restored copy is gone; take a new backup`)
      }
      if (imported[group]?.state === 'in-flight') {
        problems.push(`an import of group ${group} into this database (run ${imported[group].run}) never recorded its result; \`discard\` it first`)
      } else if (imported[group]) {
        problems.push(`group ${group} was already imported into this database (run ${imported[group].run}); \`discard\` it first`)
      }
      for (const parent of map.groups[group].parents) {
        if (!verified[parent]?.passed) {
          problems.push(`parent group ${parent} has no passing verification for this database`)
        }
      }
      break
    case 'verify':
      if (!imported[group]) {
        problems.push(`group ${group} has not been imported into this database`)
      } else if (imported[group].state === 'in-flight') {
        problems.push(
          `the import of group ${group} (run ${imported[group].run}) never recorded its result, so its rows cannot be trusted; run \`discard --group ${group}\` and import it again`,
        )
      } else if (verified[group]) {
        problems.push(`group ${group} was already verified (${verified[group].passed ? 'passed' : 'failed'}); verify runs once per import`)
      }
      if (run?.cleaned) {
        problems.push(`run ${run.stamp} was cleaned up, so its restored copy is gone`)
      }
      break
    case 'spot-check':
      if (!verified[group]?.passed) {
        problems.push(`group ${group} has no passing verification for this database`)
      }
      break
    case 'discard':
      if (!imported[group]) {
        problems.push(`group ${group} has not been imported into this database`)
      } else if (verified[group]?.passed) {
        problems.push(`group ${group} passed verification; discard is only for a group whose verification failed or never ran`)
      }
      break
    default:
      problems.push(`unknown step ${step}`)
  }
  return problems
}
