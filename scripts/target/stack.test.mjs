import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { chmodSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { delimiter, dirname, join } from 'node:path'
import { describe, test } from 'node:test'
import { fileURLToPath } from 'node:url'

import {
  CACHE_VOLUME,
  CACHE_VOLUME_KEY,
  EXPECTED_CONNECTIONS,
  FORBIDDEN_CONNECTIONS,
  IMPORT_DIRECTORY,
  PASSWORD_VARIABLES,
  PHOENIX_VOLUME,
  PROJECT,
  TARGET_VOLUME,
  TARGET_VOLUMES,
  VALIDATE_STRIPPED_VARIABLES,
  SEED_DIRECTORY,
  SEED_IMAGE_DIRECTORY,
  SEED_MANIFEST,
  WORKER_CHECKIN_SQL,
  catalogBootstrapComposeArgs,
  oneShotComposeArgs,
  checkComposeConfig as checkComposeConfigAt,
  checkDockerEndpoint,
  checkPasswordEnvironment,
  checkTargetConnectionString,
  checkVolumeInspect,
  checkVolumeUsers,
  ensureImportDirectory,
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
// The fixture is `docker compose config --format json` with the repository root shown as /repo.
const FIXTURE_ROOT = '/repo'
const checkComposeConfig = (config) => checkComposeConfigAt(config, { root: FIXTURE_ROOT })
const importMount = (service, config) =>
  config.services[service].volumes.find((mount) => mount.target === '/imports')

describe('volume denylist', () => {
  test('denies the Phoenix volume and every grimoire_ volume', () => {
    assert.equal(isDeniedVolumeName(PHOENIX_VOLUME), true)
    assert.equal(isDeniedVolumeName('grimoire_deps'), true)
    assert.equal(isDeniedVolumeName('grimoire_anything'), true)
    assert.equal(isDeniedVolumeName(undefined), true)
  })

  test('allows only the target volume name shape', () => {
    assert.equal(isDeniedVolumeName(TARGET_VOLUME), false)
    assert.equal(isDeniedVolumeName(CACHE_VOLUME), false)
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
    assert.match(problems, /expected only target-catalog-cache and target-pgdata/)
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

describe('compose config guard: target volumes and mounts', () => {
  test('the committed topology declares exactly the two disposable target volumes', () => {
    const { volumes } = composeConfig()
    assert.deepEqual(Object.keys(volumes).sort(), Object.keys(TARGET_VOLUMES).sort())
    for (const [key, name] of Object.entries(TARGET_VOLUMES)) {
      assert.equal(volumes[key].name, name)
      assert.equal(volumes[key].labels['grimoire.target'], 'disposable')
    }
  })

  test('the committed worker mounts the cache volume and a read-only import bind', () => {
    const worker = composeConfig().services['target-worker']
    assert.ok(worker.volumes.some((mount) => mount.type === 'volume' && mount.source === CACHE_VOLUME_KEY))
    const imports = importMount('target-worker', composeConfig())
    assert.equal(imports.type, 'bind')
    assert.equal(imports.source, `${FIXTURE_ROOT}/${IMPORT_DIRECTORY}`)
    assert.equal(imports.read_only, true)
    assert.equal(importMount('target-web', composeConfig()).read_only, true)
  })

  test('refuses a missing cache volume declaration', () => {
    const config = composeConfig()
    delete config.volumes[CACHE_VOLUME_KEY]
    assert.match(checkComposeConfig(config).join('\n'), /volumes are \["target-pgdata"\]/)
  })

  test('refuses a cache volume with another name, a denied name, or no disposable label', () => {
    const renamed = composeConfig()
    renamed.volumes[CACHE_VOLUME_KEY].name = 'grimoire_catalog-cache'
    const problems = checkComposeConfig(renamed).join('\n')
    assert.match(problems, /target-catalog-cache resolves to "grimoire_catalog-cache", expected grimoire-target-catalog-cache/)
    assert.match(problems, /target-catalog-cache resolves to denied name/)

    const unlabelled = composeConfig()
    delete unlabelled.volumes[CACHE_VOLUME_KEY].labels
    assert.match(checkComposeConfig(unlabelled).join('\n'), /target-catalog-cache lacks label grimoire.target=disposable/)

    const pgdata = composeConfig()
    pgdata.volumes['target-pgdata'].labels['grimoire.target'] = 'keep'
    assert.match(checkComposeConfig(pgdata).join('\n'), /target-pgdata lacks label grimoire.target=disposable/)
  })

  test('refuses an external cache volume', () => {
    const config = composeConfig()
    config.volumes[CACHE_VOLUME_KEY].external = true
    assert.match(checkComposeConfig(config).join('\n'), /target-catalog-cache is external/)
  })

  test('refuses each target volume on a service it does not belong to', () => {
    const worker = composeConfig()
    worker.services['target-worker'].volumes.push({ type: 'volume', source: 'target-pgdata', target: '/data' })
    assert.match(checkComposeConfig(worker).join('\n'), /target-worker mounts volume "target-pgdata"/)

    const web = composeConfig()
    web.services['target-web'].volumes.push({ type: 'volume', source: CACHE_VOLUME_KEY, target: '/cache' })
    assert.match(checkComposeConfig(web).join('\n'), /target-web mounts volume "target-catalog-cache"/)

    const migrate = composeConfig()
    migrate.services['target-migrate'].volumes = [{ type: 'volume', source: CACHE_VOLUME_KEY, target: '/cache' }]
    assert.match(checkComposeConfig(migrate).join('\n'), /target-migrate mounts volume "target-catalog-cache"/)
  })

  for (const service of ['target-web', 'target-worker']) {
    test(`refuses a writable import bind on ${service}`, () => {
      for (const readOnly of [false, undefined]) {
        const config = composeConfig()
        const mount = importMount(service, config)
        if (readOnly === undefined) {
          delete mount.read_only
        } else {
          mount.read_only = readOnly
        }
        assert.match(
          checkComposeConfig(config).join('\n'),
          new RegExp(`service ${service} binds \\.tmp/catalog-imports writable; it must be read-only`),
        )
      }
    })
  }

  test('accepts an import bind of a directory inside .tmp/catalog-imports', () => {
    const config = composeConfig()
    importMount('target-worker', config).source = `${FIXTURE_ROOT}/.tmp/catalog-imports/scryfall`
    assert.deepEqual(checkComposeConfig(config), [])
  })

  for (const source of [
    `${FIXTURE_ROOT}/.tmp`,
    `${FIXTURE_ROOT}/.tmp/target-stack`,
    `${FIXTURE_ROOT}/.tmp/catalog-imports/../target-stack`,
    `${FIXTURE_ROOT}/.tmp/catalog-imports-other`,
    FIXTURE_ROOT,
    '/',
    `/var/lib/docker/volumes/${TARGET_VOLUME}/_data`,
  ]) {
    test(`refuses a bind that resolves outside .tmp/catalog-imports: ${source}`, () => {
      const config = composeConfig()
      importMount('target-worker', config).source = source
      assert.match(
        checkComposeConfig(config).join('\n'),
        /service target-worker binds .*; it may bind only \.tmp\/catalog-imports/,
      )
    })
  }

  test('refuses binds on services that may not bind, and extra binds on target-db', () => {
    const migrate = composeConfig()
    migrate.services['target-migrate'].volumes = [
      { type: 'bind', source: `${FIXTURE_ROOT}/.tmp/catalog-imports`, target: '/imports', read_only: true },
    ]
    assert.match(checkComposeConfig(migrate).join('\n'), /target-migrate binds .*; it may bind only nothing/)

    const db = composeConfig()
    db.services['target-db'].volumes.push({ type: 'bind', source: `${FIXTURE_ROOT}/.tmp/catalog-imports`, target: '/x', read_only: true })
    assert.match(checkComposeConfig(db).join('\n'), /target-db binds .*; it may bind only scripts\/target\/postgres-init/)
  })

  test('refuses mount types other than volume and bind', () => {
    const config = composeConfig()
    config.services['target-worker'].volumes.push({ type: 'tmpfs', target: '/scratch' })
    assert.match(checkComposeConfig(config).join('\n'), /target-worker has a "tmpfs" mount/)
  })

  test('refuses a legacy catalog connection on any service, even empty', () => {
    for (const service of ['target-web', 'target-worker', 'target-migrate', 'target-db']) {
      const config = composeConfig()
      config.services[service].environment.ConnectionStrings__LegacyCatalog = ''
      assert.match(
        checkComposeConfig(config).join('\n'),
        new RegExp(`${service} ConnectionStrings__LegacyCatalog: must not be set`),
      )
    }
  })

  test('the committed topology sets no legacy catalog connection', () => {
    for (const service of Object.values(composeConfig().services)) {
      assert.equal(Object.hasOwn(service.environment ?? {}, 'ConnectionStrings__LegacyCatalog'), false)
    }
  })
})

describe('import directory', () => {
  test('creates .tmp/catalog-imports when missing and keeps existing files', () => {
    const root = mkdtempSync(join(tmpdir(), 'grimoire-imports-'))
    try {
      const directory = ensureImportDirectory(root)
      assert.equal(existsSync(directory), true)
      writeFileSync(join(directory, 'cards.json'), '[]')
      ensureImportDirectory(root)
      assert.equal(readFileSync(join(directory, 'cards.json'), 'utf8'), '[]')
    } finally {
      rmSync(root, { recursive: true, force: true })
    }
  })

  test('refuses a symbolic link for the import directory or .tmp', { skip: process.platform === 'win32' }, () => {
    for (const linked of [IMPORT_DIRECTORY, '.tmp']) {
      const root = mkdtempSync(join(tmpdir(), 'grimoire-imports-'))
      const elsewhere = mkdtempSync(join(tmpdir(), 'grimoire-elsewhere-'))
      try {
        mkdirSync(join(root, '.tmp'), { recursive: true })
        if (linked === '.tmp') {
          rmSync(join(root, '.tmp'), { recursive: true })
        }
        symlinkSync(elsewhere, join(root, linked))
        assert.throws(() => ensureImportDirectory(root), /must be a real directory inside the repository/)
      } finally {
        rmSync(root, { recursive: true, force: true })
        rmSync(elsewhere, { recursive: true, force: true })
      }
    }
  })

  test('refuses a linked .tmp before creating anything through it', { skip: process.platform === 'win32' }, () => {
    const root = mkdtempSync(join(tmpdir(), 'grimoire-imports-'))
    const elsewhere = mkdtempSync(join(tmpdir(), 'grimoire-elsewhere-'))
    try {
      symlinkSync(elsewhere, join(root, '.tmp'))
      assert.throws(() => ensureImportDirectory(root), /must be a real directory inside the repository/)
      assert.equal(existsSync(join(elsewhere, 'catalog-imports')), false)
    } finally {
      rmSync(root, { recursive: true, force: true })
      rmSync(elsewhere, { recursive: true, force: true })
    }
  })

  test('refuses a file where the .tmp directory belongs', () => {
    const root = mkdtempSync(join(tmpdir(), 'grimoire-imports-'))
    try {
      writeFileSync(join(root, '.tmp'), '')
      assert.throws(() => ensureImportDirectory(root), /must be a real directory inside the repository/)
    } finally {
      rmSync(root, { recursive: true, force: true })
    }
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

  test('the committed topology gives target-web and target-worker no migration connection', () => {
    assert.deepEqual(Object.keys(FORBIDDEN_CONNECTIONS).sort(), ['target-web', 'target-worker'])
    for (const [service, variables] of Object.entries(FORBIDDEN_CONNECTIONS)) {
      const environment = composeConfig().services[service].environment
      for (const variable of variables) {
        assert.equal(Object.hasOwn(environment, variable), false, `${service} ${variable}`)
      }
    }
  })

  test('target-worker uses the web role on target-db', () => {
    assert.deepEqual(EXPECTED_CONNECTIONS['target-worker'], { ConnectionStrings__Platform: 'grimoire_web' })
  })

  test('refuses target-worker carrying the migrator credential, even empty', () => {
    const migrations = composeConfig().services['target-migrate'].environment.ConnectionStrings__PlatformMigrations
    for (const value of [migrations, '']) {
      const problems = checkComposeConfig(
        setEnv(composeConfig(), 'target-worker', 'ConnectionStrings__PlatformMigrations', value),
      ).join('\n')
      assert.match(problems, /target-worker ConnectionStrings__PlatformMigrations: must not be set/)
      assert.doesNotMatch(problems, /grimoire_migrator_local_only/)
    }
  })

  test('refuses target-worker on the migrator role, another database, or no connection', () => {
    const migrations = composeConfig().services['target-migrate'].environment.ConnectionStrings__PlatformMigrations
    assert.match(
      checkComposeConfig(setEnv(composeConfig(), 'target-worker', 'ConnectionStrings__Platform', migrations)).join('\n'),
      /target-worker ConnectionStrings__Platform: username is not grimoire_web/,
    )
    assert.match(
      checkComposeConfig(
        setEnv(
          composeConfig(),
          'target-worker',
          'ConnectionStrings__Platform',
          'Host=host.docker.internal;Port=5432;Database=grimoire_dev;Username=grimoire_web;Password=x',
        ),
      ).join('\n'),
      /target-worker ConnectionStrings__Platform: host is not target-db/,
    )
    const missing = composeConfig()
    delete missing.services['target-worker']
    assert.match(checkComposeConfig(missing).join('\n'), /target-worker ConnectionStrings__Platform: is missing/)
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
  test('strips the external e2e target', () => {
    assert.deepEqual(VALIDATE_STRIPPED_VARIABLES, ['GRIMOIRE_E2E_BASE_URL'])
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

  const cacheInspect = () => {
    const inspect = volumeInspect()
    inspect[0].Name = CACHE_VOLUME
    inspect[0].Mountpoint = `/var/lib/docker/volumes/${CACHE_VOLUME}/_data`
    inspect[0].Labels['com.docker.compose.volume'] = CACHE_VOLUME_KEY
    return inspect
  }

  test('accepts the Compose-created catalog cache volume under its own key', () => {
    assert.deepEqual(checkVolumeInspect(cacheInspect(), CACHE_VOLUME_KEY), [])
  })

  test('refuses a volume checked under the other target key', () => {
    assert.match(checkVolumeInspect(cacheInspect(), 'target-pgdata').join('\n'), /expected grimoire-target-pgdata/)
    assert.match(checkVolumeInspect(volumeInspect(), CACHE_VOLUME_KEY).join('\n'), /expected grimoire-target-catalog-cache/)
  })

  test('refuses a cache volume without the disposable label or from another project', () => {
    const unlabelled = cacheInspect()
    delete unlabelled[0].Labels['grimoire.target']
    assert.match(checkVolumeInspect(unlabelled, CACHE_VOLUME_KEY).join('\n'), /lacks label grimoire.target=disposable/)
    const foreign = cacheInspect()
    foreign[0].Labels['com.docker.compose.project'] = 'grimoire'
    assert.match(checkVolumeInspect(foreign, CACHE_VOLUME_KEY).join('\n'), /project label is "grimoire"/)
  })

  test('refuses a key that is not a target volume', () => {
    assert.match(checkVolumeInspect(volumeInspect(), 'postgres-data').join('\n'), /not a target volume key/)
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
      force: false,
      unknown: [],
      extra: [],
    })
    assert.deepEqual(parseArguments(['reset', '--volumes']).unknown, ['--volumes'])
    assert.deepEqual(parseArguments(['stop', 'now']).extra, ['now'])
    assert.deepEqual(parseArguments(['restart-gates']), {
      command: 'restart-gates',
      noBuild: false,
      force: false,
      unknown: [],
      extra: [],
    })
  })

  test('only catalog-bootstrap accepts --force', () => {
    assert.deepEqual(parseArguments(['catalog-bootstrap', '--force', '--no-build']), {
      command: 'catalog-bootstrap',
      noBuild: true,
      force: true,
      unknown: [],
      extra: [],
    })
    assert.equal(parseArguments(['catalog-bootstrap']).force, false)
    for (const command of ['start', 'reset', 'validate']) {
      assert.deepEqual(parseArguments([command, '--force']), {
        command,
        noBuild: false,
        force: false,
        unknown: ['--force'],
        extra: [],
      })
    }
    assert.deepEqual(parseArguments(['catalog-bootstrap', '--from-file']).unknown, ['--from-file'])
    assert.deepEqual(parseArguments(['catalog-bootstrap', 'seed']).extra, ['seed'])
  })

  test('catalog-sync and jobs forward their own arguments and keep --no-build', () => {
    assert.deepEqual(
      parseArguments(['catalog-sync', '--force', '--from-file', '/imports/cards.json', '--no-build', '--sets-from-file=/imports/sets.json']),
      {
        command: 'catalog-sync',
        noBuild: true,
        force: false,
        unknown: [],
        extra: [],
        forward: ['--force', '--from-file', '/imports/cards.json', '--sets-from-file=/imports/sets.json'],
      },
    )
    assert.deepEqual(parseArguments(['jobs', 'run-schedule', 'daily-signal']), {
      command: 'jobs',
      noBuild: false,
      force: false,
      unknown: [],
      extra: [],
      forward: ['run-schedule', 'daily-signal'],
    })
    assert.deepEqual(parseArguments(['jobs', 'list', '--state', 'discarded', '--no-build']).forward, ['list', '--state', 'discarded'])
    assert.deepEqual(parseArguments(['jobs']).forward, [])
    assert.equal(parseArguments(['catalog-bootstrap', '--force']).forward, undefined)
  })
})

describe('restart gates wiring', () => {
  const source = readFileSync(join(repositoryRoot, 'scripts', 'target', 'stack.mjs'), 'utf8')
  const body = (name) => {
    const start = source.indexOf(`export async function ${name}(`)
    assert.notEqual(start, -1, `${name} is not defined`)
    return source.slice(start, source.indexOf('\n}\n', start))
  }

  test('usage says restart-gates resets the target volumes', () => {
    assert.match(usage, /restart-gates/)
    assert.match(usage, /restart-gates resets the target volume/)
    assert.match(usage, new RegExp(TARGET_VOLUME))
    assert.match(usage, new RegExp(CACHE_VOLUME))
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

  test('validate and CI check pending model changes for every context, including CatalogDbContext', () => {
    const contexts = ['PlatformDbContext', 'AccountsDbContext', 'OperationsDbContext', 'CatalogDbContext']
    const validate = body('validate')
    const workflow = readFileSync(join(repositoryRoot, '.github', 'workflows', 'ci.yml'), 'utf8')
    const loop = /for context in ([A-Za-z ]+); do/.exec(workflow)?.[1]?.trim().split(/\s+/)
    assert.deepEqual(loop, contexts)
    assert.match(validate, new RegExp(contexts.map((context) => `'${context}'`).join(', ')))
  })

  test('start creates the import directory, then brings up web and worker together', () => {
    const start = body('start')
    const ensure = start.indexOf('ensureImportDirectory()')
    const up = start.indexOf("'up',")
    assert.ok(start.indexOf('guardConfiguration()') < ensure && ensure > -1 && ensure < up)
    assert.match(start.slice(up), /'target-web', 'target-worker'\]/)
  })

  test('reset deletes both target volumes through the guarded wipe, never the import directory', () => {
    assert.match(body('reset'), /wipeTargetVolumes\(\)/)
    const wipeStart = source.indexOf('function wipeTargetVolumes(')
    const wipe = source.slice(wipeStart, source.indexOf('\n}\n', wipeStart))
    assert.match(wipe, /guardDestructive\(\)/)
    assert.match(wipe, /Object\.entries\(TARGET_VOLUMES\)/)
    assert.doesNotMatch(wipe, /IMPORT_DIRECTORY|catalog-imports|rmSync/)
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

  test('readiness expects catalog state not_ready on a clean stack', () => {
    const ready = checkBody('GET /health/ready')
    assert.match(ready, /catalog\?\.state === 'not_ready'/)
    assert.doesNotMatch(ready, /'absent'/)
  })

  test('verify requires a running, healthy worker on the shared image', () => {
    assert.match(checkBody('target-worker is running and healthy'), /'running healthy'/)
    assert.match(checkBody('migrate, web, and worker run the same image digest'), /\["worker"\]/)
    assert.match(checkBody('web and worker mount /imports read-only'), /RW === false/)
  })

  test('verify requires the worker scheduler to have a current check-in', () => {
    const body = checkBody('target-worker scheduler has a current check-in in qrtz_scheduler_state')
    assert.match(body, /WORKER_CHECKIN_SQL/)
    assert.match(body, /current >= 1/)
    assert.match(WORKER_CHECKIN_SQL, /FROM grimoire_operations\.qrtz_scheduler_state/)
    assert.match(WORKER_CHECKIN_SQL, /sched_name = 'grimoire'/)
    assert.match(WORKER_CHECKIN_SQL, /last_checkin_time \+ checkin_interval \* 10000 \+ 75000000/)
    assert.match(WORKER_CHECKIN_SQL, />= \(extract\(epoch FROM clock_timestamp\(\)\) \* 10000000\)::bigint \+ 621355968000000000/)
  })

  test('verify asserts that no inspect-legacy command exists', () => {
    assert.match(checkBody('no inspect-legacy command exists'), /usage/)
  })

  test('the documentation check requires no-cache, nosniff, and a 404 for the unguarded callback page', () => {
    const docs = checkBody('GET /api/docs')
    assert.match(docs, /headers\.get\('cache-control'\) === 'no-cache'/)
    assert.match(docs, /headers\.get\('x-content-type-options'\) === 'nosniff'/)
    assert.match(docs, /\/api\/docs\/oauth2-redirect\.html/)
    assert.match(docs, /unguarded\.status === 404/)
  })
})

describe('no inspect-legacy command', () => {
  const stackScript = join(repositoryRoot, 'scripts', 'target', 'stack.mjs')

  test('usage and package.json no longer offer it', () => {
    assert.doesNotMatch(usage, /inspect-legacy/)
    const manifest = JSON.parse(readFileSync(join(repositoryRoot, 'package.json'), 'utf8'))
    assert.equal(Object.hasOwn(manifest.scripts, 'target:inspect-legacy'), false)
    assert.ok(Object.values(manifest.scripts).every((script) => !/inspect-legacy/.test(script)))
  })

  test('stack.mjs rejects it as an unknown command without calling Docker', () => {
    const result = spawnSync(process.execPath, [stackScript, 'inspect-legacy'], {
      cwd: repositoryRoot,
      encoding: 'utf8',
      env: { ...process.env, PATH: '' },
    })
    assert.equal(result.status, 2, result.stderr)
    assert.match(result.stderr, /^Usage: /)
  })
})

describe('stop keeps every volume', () => {
  const stackScript = join(repositoryRoot, 'scripts', 'target', 'stack.mjs')

  // delivery-and-operability "Stop the target safely": `stop` runs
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

describe('catalog-sync and jobs', () => {
  const stackScript = join(repositoryRoot, 'scripts', 'target', 'stack.mjs')
  const source = readFileSync(stackScript, 'utf8')
  const bodyStart = source.indexOf('export function oneShot(')
  const oneShotBody = source.slice(bodyStart, source.indexOf('\n}\n', bodyStart))

  // Design Decision 12: one-shot target-web containers like catalog-bootstrap's, with the
  // mode's own arguments after the mode.
  test('run a removed one-shot target-web container in their mode', () => {
    assert.deepEqual(oneShotComposeArgs('catalog-sync', []), ['run', '--rm', 'target-web', 'catalog-sync'])
    assert.deepEqual(oneShotComposeArgs('catalog-sync', ['--force', '--from-file', '/imports/cards.json']), [
      'run',
      '--rm',
      'target-web',
      'catalog-sync',
      '--force',
      '--from-file',
      '/imports/cards.json',
    ])
    assert.deepEqual(oneShotComposeArgs('jobs', ['run-schedule', 'daily-signal']), [
      'run',
      '--rm',
      'target-web',
      'jobs',
      'run-schedule',
      'daily-signal',
    ])
    assert.deepEqual(oneShotComposeArgs('jobs', ['retry', '7']), ['run', '--rm', 'target-web', 'jobs', 'retry', '7'])
    for (const flag of ['--service-ports', '-P', '--publish', '-p', '--no-deps', '--volume', '-v']) {
      assert.equal(oneShotComposeArgs('jobs', ['list']).slice(0, 4).includes(flag), false, flag)
    }
    assert.throws(() => oneShotComposeArgs('reset', []), /not a forwarding one-shot mode/)
  })

  test('guard the configuration and create the import mount before running, and keep the exit code', () => {
    assert.notEqual(bodyStart, -1)
    const guard = oneShotBody.indexOf('guardConfiguration()')
    const imports = oneShotBody.indexOf('ensureImportDirectory()')
    const runs = oneShotBody.indexOf('oneShotComposeArgs(')
    assert.ok(guard > -1 && imports > guard && runs > imports)
    assert.match(oneShotBody, /allowFailure: true/)
    assert.match(oneShotBody, /process\.exitCode = result\.status/)
    assert.match(oneShotBody, /if \(!noBuild\)/)
  })

  test('package.json offers both and usage names every subcommand', () => {
    const manifest = JSON.parse(readFileSync(join(repositoryRoot, 'package.json'), 'utf8'))
    assert.equal(manifest.scripts['target:catalog-sync'], 'node scripts/target/stack.mjs catalog-sync')
    assert.equal(manifest.scripts['target:jobs'], 'node scripts/target/stack.mjs jobs')
    assert.match(usage, /catalog-sync \[--force\] \[--from-file <path>\] \[--sets-from-file <path>\] \[--no-build\]/)
    assert.match(usage, /jobs list \[--queue <queue>\] \[--state <state>\] \| retry <id> \| cancel <id> \| run-schedule <name> \[--no-build\]/)
  })

  test('main dispatches both to the one-shot run', () => {
    const mainStart = source.indexOf('export async function main(')
    const mainBody = source.slice(mainStart, source.indexOf('\n}\n', mainStart))
    assert.match(mainBody, /case 'catalog-sync':\n\s+case 'jobs':\n\s+return oneShot\(command, \{ forward, noBuild \}\)/)
  })
})

describe('catalog-bootstrap', () => {
  const stackScript = join(repositoryRoot, 'scripts', 'target', 'stack.mjs')
  const source = readFileSync(stackScript, 'utf8')
  const bodyStart = source.indexOf('export function catalogBootstrap(')
  const bootstrapBody = source.slice(bodyStart, source.indexOf('\n}\n', bodyStart))

  // Design Decision 12: a one-shot target-web container reading the image's seed copy,
  // with no published port and no cache volume, forwarding only --force.
  test('runs a removed one-shot target-web container in catalog-bootstrap mode', () => {
    assert.deepEqual(catalogBootstrapComposeArgs({ force: false }), ['run', '--rm', 'target-web', 'catalog-bootstrap'])
    assert.deepEqual(catalogBootstrapComposeArgs({ force: true }), [
      'run',
      '--rm',
      'target-web',
      'catalog-bootstrap',
      '--force',
    ])
    for (const flag of ['--service-ports', '-P', '--publish', '-p', '--no-deps', '--volume', '-v']) {
      assert.equal(catalogBootstrapComposeArgs({ force: true }).includes(flag), false, flag)
    }
  })

  test('guards the configuration and creates the import mount before running, and keeps the exit code', () => {
    assert.notEqual(bodyStart, -1)
    const guard = bootstrapBody.indexOf('guardConfiguration()')
    const imports = bootstrapBody.indexOf('ensureImportDirectory()')
    const runs = bootstrapBody.indexOf('catalogBootstrapComposeArgs(')
    assert.ok(guard > -1 && imports > guard && runs > imports)
    assert.match(bootstrapBody, /allowFailure: true/)
    assert.match(bootstrapBody, /process\.exitCode = result\.status/)
    assert.match(bootstrapBody, /if \(!noBuild\)/)
  })

  test('the target-web service it runs carries the import mount and no cache volume', () => {
    const web = composeConfig().services['target-web']
    assert.equal(importMount('target-web', composeConfig())?.read_only, true)
    assert.equal(
      (web.volumes ?? []).some((mount) => mount.source === CACHE_VOLUME_KEY),
      false,
      'target-web must not mount the catalog cache',
    )
    assert.equal(web.environment.Catalog__CacheDirectory, undefined)
  })

  test('package.json offers it and usage names --force', () => {
    const manifest = JSON.parse(readFileSync(join(repositoryRoot, 'package.json'), 'utf8'))
    assert.equal(manifest.scripts['target:catalog-bootstrap'], 'node scripts/target/stack.mjs catalog-bootstrap')
    assert.match(usage, /catalog-bootstrap \[--force\] \[--no-build\]/)
  })

  test('rejects an unknown argument without calling Docker', () => {
    const result = spawnSync(process.execPath, [stackScript, 'catalog-bootstrap', '--from-file', 'cards.json'], {
      cwd: repositoryRoot,
      encoding: 'utf8',
      env: { ...process.env, PATH: '' },
    })
    assert.equal(result.status, 2, result.stderr)
    assert.match(result.stderr, /^Usage: /)
  })

  test('the image ships the committed seed bundle and verify checks it', () => {
    const ignore = readFileSync(join(repositoryRoot, 'Dockerfile.target.dockerignore'), 'utf8').split('\n')
    assert.ok(ignore.includes('!src/priv/catalog/mtg'), 'the build context must include the seed bundle')
    assert.equal(ignore.includes('!src/priv'), false, 'only the seed bundle may enter the build context')
    const dockerfile = readFileSync(join(repositoryRoot, 'Dockerfile.target'), 'utf8')
    assert.match(dockerfile, new RegExp(`^COPY src/priv/catalog/mtg \\./catalog-seed/mtg$`, 'm'))
    assert.equal(SEED_IMAGE_DIRECTORY, '/app/catalog-seed/mtg')
    assert.ok(existsSync(join(repositoryRoot, SEED_DIRECTORY, SEED_MANIFEST)))
    const verifyStart = source.indexOf('export async function verify(')
    const verifyBody = source.slice(verifyStart, source.indexOf('\n}\n', verifyStart))
    assert.match(verifyBody, /the image carries the committed catalog seed bundle/)
  })
})
