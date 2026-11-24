// Command-line parsing. Every option takes a value except the flags listed in FLAGS.

export const COMMANDS = {
  backup: { required: ['source-container', 'source-database'], optional: [] },
  'restore-test': { required: [], optional: ['run', 'rehearsal', 'rehearsal-user', 'destination'] },
  import: { required: ['group', 'destination'], optional: ['run'] },
  verify: { required: ['group', 'destination'], optional: ['upstream-issuer'] },
  'spot-check': { required: ['group', 'destination'], optional: ['email'] },
  discard: { required: ['group', 'destination'], optional: [] },
  cleanup: { required: [], optional: [] },
}

const FLAGS = new Set(['rehearsal'])

export const usage = `usage: node tools/data-import/import.mjs <command> [options]

  backup        --source-container <name> --source-database <name>
  restore-test  [--run <stamp>] [--rehearsal --rehearsal-user <email> --destination validate]
                [--destination <app|validate>]   (required to restore a cleaned run again)
  import        --group <group> --destination <app|validate> [--run <stamp>]
  verify        --group <group> --destination <app|validate> [--upstream-issuer <url>]
  spot-check    --group <group> --destination <app|validate> [--email <email>]
  discard       --group <group> --destination <app|validate>
  cleanup

Exit codes: 0 done, 1 failed (including a failed verification), 2 refused or bad arguments.
See tools/data-import/README.md.`

const camel = (name) => name.replace(/-([a-z])/g, (_, letter) => letter.toUpperCase())

/** `{ command, options }`, or `{ error }` for anything the command does not accept. */
export function parseArguments(argv) {
  const [command, ...rest] = argv
  const spec = COMMANDS[command]
  if (!spec) {
    return { error: command ? `unknown command ${JSON.stringify(command)}` : 'no command given' }
  }
  const allowed = new Set([...spec.required, ...spec.optional])
  const options = {}
  for (let index = 0; index < rest.length; index += 1) {
    const arg = rest[index]
    const match = /^--([a-z-]+)(?:=(.*))?$/.exec(arg)
    if (!match || !allowed.has(match[1])) {
      return { error: `${command} does not accept ${JSON.stringify(arg)}` }
    }
    const [, name, inline] = match
    const key = camel(name)
    if (Object.hasOwn(options, key)) {
      return { error: `--${name} is given twice` }
    }
    if (FLAGS.has(name)) {
      if (inline !== undefined) {
        return { error: `--${name} takes no value` }
      }
      options[key] = true
      continue
    }
    const value = inline ?? rest[index + 1]
    if (inline === undefined) {
      index += 1
    }
    if (value === undefined || value === '' || (inline === undefined && value.startsWith('--'))) {
      return { error: `--${name} needs a value` }
    }
    options[key] = value
  }
  const missing = spec.required.filter((name) => options[camel(name)] === undefined)
  if (missing.length > 0) {
    return { error: `${command} needs ${missing.map((name) => `--${name}`).join(', ')}` }
  }
  if (command === 'restore-test' && !options.rehearsal && options.rehearsalUser) {
    return { error: '--rehearsal-user goes only with --rehearsal' }
  }
  return { command, options }
}
