import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { chmodSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { delimiter, dirname, join } from 'node:path'
import { describe, test } from 'node:test'
import { fileURLToPath } from 'node:url'

import {
  EXPECTED_CONNECTIONS,
  FORBIDDEN_CONNECTIONS,
  PASSWORD_VARIABLES,
  PHOENIX_VOLUME,
  PROJECT,
  TARGET_VOLUME,
  VALIDATE_STRIPPED_VARIABLES,
  checkComposeConfig,
  checkDockerEndpoint,
  checkPasswordEnvironment,
  checkTargetConnectionString,
  checkVolumeInspect,
  checkVolumeUsers,
  findComposeEnvironment,
  isDeniedVolumeName,
  parseArguments,
  parseJsonLines,
  parseLabels,
  repositoryRoot,
  usage,
  volumeIdentity,
} from './stack.mjs'

const fixtures = join(dirname(fileURLToPath(import.meta.url)), 'fixtures')
const readFixture = (name) => readFileSync(join(fixtures, name), 'utf8')
const composeConfig = () => JSON.parse(readFixture('compose-config.json'))
const volumeInspect = () => JSON.parse(readFixture('volume-inspect.json'))
const volumeUsers = () => parseJsonLines(readFixture('volume-users.jsonl'))

describe('volume denylist', () => {
  test('denies the Phoenix volume and every grimoire_ volume', () => {
    assert.equal(isDeniedVolumeName(PHOENIX_VOLUME), true)
    assert.equal(isDeniedVolumeName('grimoire_deps'), true)
    assert.equal(isDeniedVolumeName('grimoire_anything'), true)
    assert.equal(isDeniedVolumeName(undefined), true)
  })

  test('allows only the target volume name shape', () => {
    assert.equal(isDeniedVolumeName(TARGET_VOLUME), false)
  })
})

describe('COMPOSE_* environment guard', () => {
  test('finds every COMPOSE_ variable regardless of case', () => {
    assert.deepEqual(
      findComposeEnvironment({ COMPOSE_PROJECT_NAME: 'grimoire', compose_file: 'x', PATH: '/bin', DOCKER_HOST: 'y' }),
      ['COMPOSE_PROJECT_NAME', 'compose_file'],
    )
  })

  test('passes a clean environment', () => {
    assert.deepEqual(findComposeEnvironment({ PATH: '/bin', GRIMOIRE_TARGET_DB_PORT: '55433' }), [])
  })
})

describe('compose config guard', () => {
  test('accepts the committed target topology', () => {
    assert.deepEqual(checkComposeConfig(composeConfig()), [])
  })

  test('refuses a different project name', () => {
    const config = { ...composeConfig(), name: 'grimoire' }
    assert.match(checkComposeConfig(config).join('\n'), /project name is "grimoire"/)
  })

  test('refuses a volume that resolves to the Phoenix volume', () => {
    const config = composeConfig()
    config.volumes['target-pgdata'].name = PHOENIX_VOLUME
    const problems = checkComposeConfig(config).join('\n')
    assert.match(problems, /expected grimoire-target-pgdata/)
    assert.match(problems, /denied name/)
  })

  test('refuses an external volume', () => {
    const config = composeConfig()
    config.volumes['target-pgdata'].external = true
    assert.match(checkComposeConfig(config).join('\n'), /is external/)
  })

  test('refuses extra volumes and foreign volume mounts', () => {
    const config = composeConfig()
    config.volumes['postgres-data'] = { name: PHOENIX_VOLUME }
    config.services['target-web'].volumes = [{ type: 'volume', source: 'postgres-data', target: '/data' }]
    const problems = checkComposeConfig(config).join('\n')
    assert.match(problems, /expected only target-pgdata/)
    assert.match(problems, /target-web mounts volume "postgres-data"/)
  })

  test('refuses a bind mount that reaches into the Phoenix volume', () => {
    const config = composeConfig()
    config.services['target-db'].volumes.push({
      type: 'bind',
      source: `/var/lib/docker/volumes/${PHOENIX_VOLUME}/_data`,
      target: '/mnt',
    })
    assert.match(checkComposeConfig(config).join('\n'), /references grimoire_postgres-data/)
  })

  test('refuses missing input', () => {
    assert.notDeepEqual(checkComposeConfig(undefined), [])
  })
})

describe('connection string guard', () => {
  const setEnv = (config, service, variable, value) => {
    config.services[service].environment[variable] = value
    return config
  }

  test('the committed topology resolves every connection to target-db', () => {
    for (const [service, variables] of Object.entries(EXPECTED_CONNECTIONS)) {
      for (const [variable, username] of Object.entries(variables)) {
        const text = composeConfig().services[service].environment[variable]
        assert.deepEqual(checkTargetConnectionString(text, username), [], `${service} ${variable}`)
      }
    }
  })

  test('refuses a password that smuggles another host and database', () => {
    const smuggled =
      'Host=target-db;Port=5432;Database=grimoire_target;Username=grimoire_web;Password=x;Host=host.docker.internal;Database=grimoire_dev'
    const problems = checkComposeConfig(
      setEnv(composeConfig(), 'target-web', 'ConnectionStrings__Platform', smuggled),
    ).join('\n')
    assert.match(problems, /target-web ConnectionStrings__Platform: repeats key "host"/)
    assert.match(problems, /repeats key "database"/)
  })

  test('refuses Npgsql aliases that would override a checked key', () => {
    const aliased =
      'Host=target-db;Port=5432;Database=grimoire_target;Username=grimoire_migrator;Password=x;Server=elsewhere;DB=grimoire_dev'
    const problems = checkComposeConfig(
      setEnv(composeConfig(), 'target-migrate', 'ConnectionStrings__PlatformMigrations', aliased),
    ).join('\n')
    assert.match(problems, /unexpected key "server"/)
    assert.match(problems, /unexpected key "db"/)
  })

  test('refuses the wrong host, database, port, or username', () => {
    assert.deepEqual(
      checkTargetConnectionString(
        'Host=db;Port=5432;Database=grimoire_dev;Username=postgres;Password=x',
        'grimoire_web',
      ),
      ['host is not target-db', 'database is not grimoire_target', 'username is not grimoire_web'],
    )
    assert.deepEqual(
      checkTargetConnectionString(
        'Host=target-db;Port=5433;Database=grimoire_target;Username=grimoire_web;Password=x',
        'grimoire_web',
      ),
      ['port is not 5432'],
    )
  })

  test('the committed topology gives target-web no migration connection', () => {
    const web = composeConfig().services['target-web'].environment
    for (const variable of FORBIDDEN_CONNECTIONS['target-web']) {
      assert.equal(Object.hasOwn(web, variable), false, variable)
    }
  })

  test('refuses target-web carrying the migrator credential, even empty', () => {
    const migrations = composeConfig().services['target-migrate'].environment.ConnectionStrings__PlatformMigrations
    for (const value of [migrations, '']) {
      const problems = checkComposeConfig(
        setEnv(composeConfig(), 'target-web', 'ConnectionStrings__PlatformMigrations', value),
      ).join('\n')
      assert.match(problems, /target-web ConnectionStrings__PlatformMigrations: must not be set/)
      assert.doesNotMatch(problems, /grimoire_migrator_local_only/)
    }
  })

  test('refuses target-migrate without its migration connection', () => {
    const config = composeConfig()
    delete config.services['target-migrate'].environment.ConnectionStrings__PlatformMigrations
    assert.match(
      checkComposeConfig(config).join('\n'),
      /target-migrate ConnectionStrings__PlatformMigrations: is missing/,
    )
  })

  test('refuses migrate using the web connection for migrations', () => {
    const config = composeConfig()
    const web = config.services['target-migrate'].environment.ConnectionStrings__Platform
    const problems = checkComposeConfig(
      setEnv(config, 'target-migrate', 'ConnectionStrings__PlatformMigrations', web),
    ).join('\n')
    assert.match(problems, /PlatformMigrations: username is not grimoire_migrator/)
  })

  test('refuses quoting, missing values, and bare segments', () => {
    assert.match(
      checkTargetConnectionString(
        'Host=target-db;Port=5432;Database=grimoire_target;Username=grimoire_web;Password="a;Host=x"',
        'grimoire_web',
      ).join('\n'),
      /quoting/,
    )
    assert.deepEqual(checkTargetConnectionString(undefined, 'grimoire_web'), ['is missing'])
    assert.match(
      checkTargetConnectionString('Host=target-db;garbage', 'grimoire_web').join('\n'),
      /without key=value/,
    )
    const missing = composeConfig()
    delete missing.services['target-web'].environment.ConnectionStrings__Platform
    assert.match(checkComposeConfig(missing).join('\n'), /target-web ConnectionStrings__Platform: is missing/)
  })

  test('never echoes connection values in problems', () => {
    const problems = checkTargetConnectionString(
      'Host=target-db;Port=5432;Database=grimoire_target;Username=grimoire_web;Password=s3cret;Password=s3cret2',
      'grimoire_web',
    ).join('\n')
    assert.doesNotMatch(problems, /s3cret/)
  })
})

describe('password environment guard', () => {
  test('accepts unset, empty, and plain values', () => {
    assert.deepEqual(
      checkPasswordEnvironment({ GRIMOIRE_TARGET_WEB_PASSWORD: 'Plain_value-123', GRIMOIRE_TARGET_DB_ADMIN_PASSWORD: '' }),
      [],
    )
  })

  for (const value of ['x;Host=elsewhere', 'a=b', 'quote"d', "quote'd", 'with space', 'tab\there', 'line\nbreak']) {
    test(`refuses ${JSON.stringify(value)} without echoing it`, () => {
      const problems = checkPasswordEnvironment({ GRIMOIRE_TARGET_MIGRATOR_PASSWORD: value })
      assert.deepEqual(problems, [
        "GRIMOIRE_TARGET_MIGRATOR_PASSWORD must not contain ';', '=', quotes, braces, or whitespace",
      ])
    })
  }

  test('checks every interpolated password variable', () => {
    const env = Object.fromEntries(PASSWORD_VARIABLES.map((name) => [name, 'bad;value']))
    assert.equal(checkPasswordEnvironment(env).length, PASSWORD_VARIABLES.length)
  })
})

describe('docker endpoint guard', () => {
  test('accepts the local default contexts', () => {
    assert.deepEqual(checkDockerEndpoint({}, 'desktop-linux'), [])
    assert.deepEqual(checkDockerEndpoint({ DOCKER_CONTEXT: 'default' }, 'default'), [])
  })

  test('refuses DOCKER_HOST, a foreign DOCKER_CONTEXT, or a foreign active context', () => {
    assert.match(checkDockerEndpoint({ DOCKER_HOST: 'tcp://10.0.0.5:2376' }, 'desktop-linux')[0], /DOCKER_HOST/)
    assert.match(
      checkDockerEndpoint({ DOCKER_CONTEXT: 'remote-prod' }, 'remote-prod').join('\n'),
      /DOCKER_CONTEXT is "remote-prod"[\s\S]*active Docker context is "remote-prod"/,
    )
    assert.equal(checkDockerEndpoint({}, 'colima').length, 1)
  })
})

describe('validate environment', () => {
  test('strips the legacy connection and the external e2e target', () => {
    assert.deepEqual(VALIDATE_STRIPPED_VARIABLES, ['GRIMOIRE_TARGET_LEGACY_CATALOG_CONNECTION', 'GRIMOIRE_E2E_BASE_URL'])
  })
})

describe('volume label guard', () => {
  test('accepts the Compose-created target volume', () => {
    assert.deepEqual(checkVolumeInspect(volumeInspect()), [])
  })

  test('refuses a volume created by another project', () => {
    const inspect = volumeInspect()
    inspect[0].Labels['com.docker.compose.project'] = 'grimoire'
    assert.match(checkVolumeInspect(inspect).join('\n'), /project label is "grimoire"/)
  })

  test('refuses a same-named volume created outside Compose', () => {
    const inspect = volumeInspect()
    inspect[0].Labels = {}
    const problems = checkVolumeInspect(inspect)
    assert.equal(problems.length, 3)
  })

  test('refuses the Phoenix volume even with forged labels', () => {
    const inspect = volumeInspect()
    inspect[0].Name = PHOENIX_VOLUME
    assert.match(checkVolumeInspect(inspect).join('\n'), /denylist/)
  })

  test('refuses anything but exactly one volume', () => {
    assert.notDeepEqual(checkVolumeInspect([]), [])
    assert.notDeepEqual(checkVolumeInspect([...volumeInspect(), ...volumeInspect()]), [])
  })
})

describe('volume user guard', () => {
  test('allows target containers before down but refuses foreign ones', () => {
    assert.deepEqual(checkVolumeUsers(volumeUsers(), { allowTarget: true }), [
      'volume is used by container someone-else',
    ])
  })

  test('refuses every remaining container after down', () => {
    assert.equal(checkVolumeUsers(volumeUsers(), { allowTarget: false }).length, 2)
  })

  test('passes when nothing uses the volume', () => {
    assert.deepEqual(checkVolumeUsers([], { allowTarget: false }), [])
  })
})

describe('parsing helpers', () => {
  test('parses docker label strings and objects', () => {
    assert.equal(parseLabels(volumeUsers()[0].Labels)['com.docker.compose.project'], PROJECT)
    assert.deepEqual(parseLabels(''), {})
    assert.deepEqual(parseLabels({ a: 'b' }), { a: 'b' })
  })

  test('parses JSON lines and JSON arrays', () => {
    assert.equal(parseJsonLines(readFixture('volume-users.jsonl')).length, 2)
    assert.equal(parseJsonLines(readFixture('volume-inspect.json')).length, 1)
    assert.deepEqual(parseJsonLines('  \n'), [])
  })

  test('volume identity keeps only fields that change on recreation', () => {
    assert.deepEqual(volumeIdentity(volumeInspect()), {
      Name: TARGET_VOLUME,
      CreatedAt: '2026-11-13T18:00:00Z',
      Mountpoint: '/var/lib/docker/volumes/grimoire-target-pgdata/_data',
    })
    assert.equal(volumeIdentity([]), null)
    assert.equal(volumeIdentity(null), null)
  })

  test('parses commands and rejects unknown flags', () => {
    assert.deepEqual(parseArguments(['start', '--no-build']), {
      command: 'start',
      noBuild: true,
      unknown: [],
      extra: [],
    })
    assert.deepEqual(parseArguments(['reset', '--volumes']).unknown, ['--volumes'])
    assert.deepEqual(parseArguments(['stop', 'now']).extra, ['now'])
    assert.deepEqual(parseArguments(['restart-gates']), {
      command: 'restart-gates',
      noBuild: false,
      unknown: [],
      extra: [],
    })
  })
})

describe('restart gates wiring', () => {
  const source = readFileSync(join(repositoryRoot, 'scripts', 'target', 'stack.mjs'), 'utf8')
  const body = (name) => {
    const start = source.indexOf(`export async function ${name}(`)
    assert.notEqual(start, -1, `${name} is not defined`)
    return source.slice(start, source.indexOf('\n}\n', start))
  }

  test('usage says restart-gates resets the target volume', () => {
    assert.match(usage, /restart-gates/)
    assert.match(usage, /restart-gates resets the target volume/)
    assert.match(usage, new RegExp(TARGET_VOLUME))
  })

  test('a manual restart-gates runs the reset guards before anything else', () => {
    const gates = body('restartGates')
    const guard = gates.indexOf('guardDestructive()')
    assert.notEqual(guard, -1)
    assert.ok(guard < gates.indexOf('containerId('))
    assert.ok(guard < gates.indexOf('runRestartGates('))
  })

  test('validate runs restart-gates after a passing verify and stops the stack afterwards', () => {
    const validate = body('validate')
    const verify = validate.indexOf('await verify()')
    const gates = validate.indexOf('await restartGates()')
    assert.ok(verify > -1 && gates > verify)
    const exit = validate.indexOf('process.exitCode', verify)
    assert.ok(exit > verify && exit < gates)
    assert.ok(validate.indexOf('stop()', gates) > gates)
  })

  test('only validate and CI invoke restart-gates: no root script, and the test is registered', () => {
    const manifest = JSON.parse(readFileSync(join(repositoryRoot, 'package.json'), 'utf8'))
    assert.equal(Object.hasOwn(manifest.scripts, 'target:restart-gates'), false)
    assert.ok(Object.values(manifest.scripts).every((script) => !/restart-gates(?!\.test)/.test(script)))
    assert.match(manifest.scripts['test:target-scripts'], /scripts\/target\/restart-gates\.test\.mjs/)
  })

  test('CI runs restart-gates right after verifying the runtime image', () => {
    const workflow = readFileSync(join(repositoryRoot, '.github', 'workflows', 'ci.yml'), 'utf8')
    const verify = workflow.indexOf('run: node scripts/target/stack.mjs verify')
    const gates = workflow.indexOf('run: node scripts/target/stack.mjs restart-gates')
    assert.ok(verify > -1 && gates > verify)
    assert.equal(workflow.slice(verify, gates).match(/- name:/g)?.length, 1)
  })
})

describe('verify public surface checks', () => {
  const source = readFileSync(join(repositoryRoot, 'scripts', 'target', 'stack.mjs'), 'utf8')
  const verifyStart = source.indexOf('export async function verify(')
  const verifyBody = source.slice(verifyStart, source.indexOf('\n}\n', verifyStart))
  const checkBody = (name) => {
    const start = verifyBody.indexOf(`await check('${name}`)
    assert.notEqual(start, -1, `verify has no check named ${name}`)
    return verifyBody.slice(start, verifyBody.indexOf('\n  })\n', start))
  }

  test('the health check requires the X-Trace-Id header', () => {
    assert.match(checkBody('GET /api/health'), /headers\.get\('x-trace-id'\)/)
  })

  test('the documentation check requires no-cache, nosniff, and a 404 for the unguarded callback page', () => {
    const docs = checkBody('GET /api/docs')
    assert.match(docs, /headers\.get\('cache-control'\) === 'no-cache'/)
    assert.match(docs, /headers\.get\('x-content-type-options'\) === 'nosniff'/)
    assert.match(docs, /\/api\/docs\/oauth2-redirect\.html/)
    assert.match(docs, /unguarded\.status === 404/)
  })
})

describe('stop keeps every volume', () => {
  const stackScript = join(repositoryRoot, 'scripts', 'target', 'stack.mjs')

  // delivery-and-operability "Stop a legacy-connected target safely": `stop` runs
  // `compose down` once, against the target project, and never asks it to delete a
  // volume. A stand-in `docker` first on PATH records the call, so no real Docker runs.
  test('stop runs compose down for the target project without --volumes or -v', { skip: process.platform === 'win32' }, () => {
    const directory = mkdtempSync(join(tmpdir(), 'grimoire-stack-stop-'))
    try {
      const log = join(directory, 'docker-calls.log')
      const fakeDocker = join(directory, 'docker')
      writeFileSync(
        fakeDocker,
        '#!/bin/sh\nprintf \'%s\\n\' "$@" >> "$GRIMOIRE_TEST_DOCKER_LOG"\nprintf \'%s\\n\' "--end-of-call--" >> "$GRIMOIRE_TEST_DOCKER_LOG"\n',
      )
      chmodSync(fakeDocker, 0o755)

      const result = spawnSync(process.execPath, [stackScript, 'stop'], {
        cwd: repositoryRoot,
        encoding: 'utf8',
        env: {
          ...process.env,
          PATH: `${directory}${delimiter}${process.env.PATH ?? ''}`,
          GRIMOIRE_TEST_DOCKER_LOG: log,
        },
      })

      assert.equal(result.status, 0, result.stderr)
      const calls = readFileSync(log, 'utf8')
        .split('--end-of-call--\n')
        .filter((call) => call.length > 0)
      assert.equal(calls.length, 1, `expected one docker call, got ${JSON.stringify(calls)}`)
      const args = calls[0].trimEnd().split('\n')
      assert.equal(args[0], 'compose')
      assert.equal(args[args.indexOf('--project-name') + 1], PROJECT)
      assert.ok(args.includes('down'), `stop did not run compose down: ${args.join(' ')}`)
      for (const flag of ['--volumes', '-v', '--rmi']) {
        assert.equal(args.includes(flag), false, `stop passed ${flag}: ${args.join(' ')}`)
      }
      assert.equal(
        args.some((arg) => /^-[a-z]*v[a-z]*$/.test(arg)),
        false,
        `stop passed a short volume flag: ${args.join(' ')}`,
      )
    } finally {
      rmSync(directory, { recursive: true, force: true })
    }
  })
})
