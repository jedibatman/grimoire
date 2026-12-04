import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { createHash } from 'node:crypto'
import { chmodSync, closeSync, existsSync, globSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, symlinkSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { delimiter, dirname, join, resolve } from 'node:path'
import { describe, test } from 'node:test'
import { fileURLToPath } from 'node:url'

import {
  CACHE_VOLUME_KEY,
  EXPECTED_CONNECTIONS,
  FORBIDDEN_CONNECTIONS,
  IMPORT_DIRECTORY,
  PASSWORD_VARIABLES,
  PROFILES,
  PROFILE_MARKER,
  PROFILE_VARIABLES,
  VALIDATE_PROFILE,
  DATA_VOLUME_KEY,
  USERS_COUNT_SQL,
  USERS_DATABASE_SQL,
  USERS_TABLE_SQL,
  backupFileName,
  classifyVolumeInspect,
  usersCountPlan,
  checkInheritedProfile,
  decideReset,
  parseCount,
  profileEnvironment,
  stackVolumes,
  takeProfile,
  EF_CONTEXTS,
  TEST_PROJECTS,
  VALIDATE_LANES,
  VALIDATE_OUTPUT_DIRECTORY,
  VALIDATE_STRIPPED_VARIABLES,
  XUNIT_REPORT_FILE,
  SEED_DIRECTORY,
  SEED_IMAGE_DIRECTORY,
  SEED_IMAGE_HASH_SCRIPT,
  SEED_MANIFEST,
  WORKER_CHECKIN_SQL,
  catalogBootstrapComposeArgs,
  oneShotComposeArgs,
  takeJsonPath,
  finishJsonReport,
  runToJsonReport,
  checkTopology,
  checkComposeConfig as checkComposeConfigAt,
  checkDockerEndpoint,
  checkPasswordEnvironment,
  checkConnectionString,
  checkVolumeInspect,
  checkVolumeUsers,
  collectLaneResults,
  compareSeedBundles,
  ensureImportDirectory,
  findComposeEnvironment,
  formatDuration,
  hashSeedDirectory,
  isDeniedVolumeName,
  parseArguments,
  parseJsonLines,
  parseLabels,
  parseSha256Listing,
  repositoryRoot,
  runLane,
  concurrentSteps,
  assemblyReportLine,
  summarizeXunitReports,
  usage,
  validateLanes,
  validatePrefix,
  volumeIdentity,
  CHECKS_DIRECTORY,
  VALIDATE_LOCK_DIRECTORY_VARIABLE,
  checkShapeRows,
  collectFeatureChecks,
  loadCheckModules,
  VALIDATE_LOCK_VARIABLE,
  acquireValidateLock,
  validateLockDirectory,
  childEnvironment,
  commandTakesValidateLock,
  withValidateLock,
} from './stack.mjs'

const fixtures = join(dirname(fileURLToPath(import.meta.url)), 'fixtures')
const readFixture = (name) => readFileSync(join(fixtures, name), 'utf8')
const APP = PROFILES.app
const PROJECT = APP.project
const DATA_VOLUME = APP.dataVolume
const CACHE_VOLUME = APP.cacheVolume
const STACK_VOLUMES = stackVolumes(APP)
// Rendered `docker compose config --format json` for each profile.
const composeConfig = () => JSON.parse(readFixture('compose-config.app.json'))
const validateConfig = () => JSON.parse(readFixture('compose-config.validate.json'))
const volumeInspect = () => JSON.parse(readFixture('volume-inspect.json'))
const volumeUsers = () => parseJsonLines(readFixture('volume-users.jsonl'))
// The fixtures show the repository root as /repo.
const FIXTURE_ROOT = '/repo'
const checkComposeConfig = (config, profile = APP) => checkComposeConfigAt(config, { root: FIXTURE_ROOT, profile })
const importMount = (service, config) =>
  config.services[service].volumes.find((mount) => mount.target === '/imports')

describe('volume denylist', () => {
  test('allows each profile its own volume names and denies a missing name', () => {
    assert.equal(isDeniedVolumeName(undefined), true)
    assert.equal(isDeniedVolumeName(DATA_VOLUME, APP), false)
    assert.equal(isDeniedVolumeName(CACHE_VOLUME, APP), false)
    assert.equal(isDeniedVolumeName(VALIDATE_PROFILE.dataVolume, VALIDATE_PROFILE), false)
    assert.equal(isDeniedVolumeName(VALIDATE_PROFILE.cacheVolume, VALIDATE_PROFILE), false)
  })

  test('the validate profile denies every grimoire-app- volume', () => {
    for (const name of [DATA_VOLUME, CACHE_VOLUME, 'grimoire-app-anything']) {
      assert.equal(isDeniedVolumeName(name, VALIDATE_PROFILE), true, name)
    }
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
    assert.deepEqual(findComposeEnvironment({ PATH: '/bin', GRIMOIRE_DB_PORT: '55433' }), [])
  })
})

describe('compose config guard', () => {
  test('accepts the committed app topology', () => {
    assert.deepEqual(checkComposeConfig(composeConfig()), [])
  })

  test('refuses a different project name', () => {
    const config = { ...composeConfig(), name: 'grimoire' }
    assert.match(checkComposeConfig(config).join('\n'), /project name is "grimoire"/)
  })

  test('refuses a volume that resolves to a foreign name', () => {
    const config = composeConfig()
    config.volumes[DATA_VOLUME_KEY].name = 'foreign_postgres-data'
    assert.match(checkComposeConfig(config).join('\n'), /pgdata resolves to "foreign_postgres-data", expected grimoire-app-pgdata/)
  })

  test('refuses an external volume', () => {
    const config = composeConfig()
    config.volumes[DATA_VOLUME_KEY].external = true
    assert.match(checkComposeConfig(config).join('\n'), /is external/)
  })

  test('refuses extra volumes and foreign volume mounts', () => {
    const config = composeConfig()
    config.volumes['postgres-data'] = { name: 'foreign_postgres-data' }
    config.services['web'].volumes = [{ type: 'volume', source: 'postgres-data', target: '/data' }]
    const problems = checkComposeConfig(config).join('\n')
    assert.match(problems, /expected only catalog-cache and pgdata/)
    assert.match(problems, /web mounts volume "postgres-data"/)
  })

  test('refuses missing input', () => {
    assert.notDeepEqual(checkComposeConfig(undefined), [])
  })
})

describe('compose config guard: stack volumes and mounts', () => {
  test('the committed topology declares exactly the two stack volumes', () => {
    const { volumes } = composeConfig()
    assert.deepEqual(Object.keys(volumes).sort(), Object.keys(STACK_VOLUMES).sort())
    for (const [key, name] of Object.entries(STACK_VOLUMES)) {
      assert.equal(volumes[key].name, name)
      assert.equal(volumes[key].labels['grimoire.disposable'], 'false')
    }
  })

  test('only the validate volumes are labelled disposable; the app volumes say false', () => {
    assert.equal(APP.disposable, false)
    assert.equal(VALIDATE_PROFILE.disposable, true)
    for (const volume of Object.values(validateConfig().volumes)) {
      assert.equal(volume.labels['grimoire.disposable'], 'true')
    }
    const appLabelledDisposable = composeConfig()
    appLabelledDisposable.volumes[DATA_VOLUME_KEY].labels['grimoire.disposable'] = 'true'
    assert.match(checkComposeConfig(appLabelledDisposable).join('\n'), /pgdata lacks label grimoire\.disposable=false/)
    const validateUnlabelled = validateConfig()
    validateUnlabelled.volumes[CACHE_VOLUME_KEY].labels['grimoire.disposable'] = 'false'
    assert.match(
      checkComposeConfig(validateUnlabelled, VALIDATE_PROFILE).join('\n'),
      /catalog-cache lacks label grimoire\.disposable=true/,
    )
  })

  test('the committed worker mounts the cache volume and a read-only import bind', () => {
    const worker = composeConfig().services['worker']
    assert.ok(worker.volumes.some((mount) => mount.type === 'volume' && mount.source === CACHE_VOLUME_KEY))
    const imports = importMount('worker', composeConfig())
    assert.equal(imports.type, 'bind')
    assert.equal(imports.source, `${FIXTURE_ROOT}/${IMPORT_DIRECTORY}`)
    assert.equal(imports.read_only, true)
    assert.equal(importMount('web', composeConfig()).read_only, true)
  })

  test('refuses a missing cache volume declaration', () => {
    const config = composeConfig()
    delete config.volumes[CACHE_VOLUME_KEY]
    assert.match(checkComposeConfig(config).join('\n'), /volumes are \["pgdata"\]/)
  })

  test('refuses a cache volume with another name or no disposable label', () => {
    const renamed = composeConfig()
    renamed.volumes[CACHE_VOLUME_KEY].name = 'foreign_catalog-cache'
    const problems = checkComposeConfig(renamed).join('\n')
    assert.match(problems, /catalog-cache resolves to "foreign_catalog-cache", expected grimoire-app-catalog-cache/)

    const unlabelled = composeConfig()
    delete unlabelled.volumes[CACHE_VOLUME_KEY].labels
    assert.match(checkComposeConfig(unlabelled).join('\n'), /catalog-cache lacks label grimoire.disposable=false/)

    const pgdata = composeConfig()
    pgdata.volumes[DATA_VOLUME_KEY].labels['grimoire.disposable'] = 'keep'
    assert.match(checkComposeConfig(pgdata).join('\n'), /pgdata lacks label grimoire.disposable=false/)
  })

  test('refuses an external cache volume', () => {
    const config = composeConfig()
    config.volumes[CACHE_VOLUME_KEY].external = true
    assert.match(checkComposeConfig(config).join('\n'), /catalog-cache is external/)
  })

  test('refuses each stack volume on a service it does not belong to', () => {
    const worker = composeConfig()
    worker.services['worker'].volumes.push({ type: 'volume', source: DATA_VOLUME_KEY, target: '/data' })
    assert.match(checkComposeConfig(worker).join('\n'), /worker mounts volume "pgdata"/)

    const web = composeConfig()
    web.services['web'].volumes.push({ type: 'volume', source: CACHE_VOLUME_KEY, target: '/cache' })
    assert.match(checkComposeConfig(web).join('\n'), /web mounts volume "catalog-cache"/)

    const migrate = composeConfig()
    migrate.services['migrate'].volumes = [{ type: 'volume', source: CACHE_VOLUME_KEY, target: '/cache' }]
    assert.match(checkComposeConfig(migrate).join('\n'), /migrate mounts volume "catalog-cache"/)
  })

  for (const service of ['web', 'worker']) {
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
    importMount('worker', config).source = `${FIXTURE_ROOT}/.tmp/catalog-imports/scryfall`
    assert.deepEqual(checkComposeConfig(config), [])
  })

  for (const source of [
    `${FIXTURE_ROOT}/.tmp`,
    `${FIXTURE_ROOT}/.tmp/stack`,
    `${FIXTURE_ROOT}/.tmp/catalog-imports/../stack`,
    `${FIXTURE_ROOT}/.tmp/catalog-imports-other`,
    FIXTURE_ROOT,
    '/',
    `/var/lib/docker/volumes/${DATA_VOLUME}/_data`,
  ]) {
    test(`refuses a bind that resolves outside .tmp/catalog-imports: ${source}`, () => {
      const config = composeConfig()
      importMount('worker', config).source = source
      assert.match(
        checkComposeConfig(config).join('\n'),
        /service worker binds .*; it may bind only \.tmp\/catalog-imports/,
      )
    })
  }

  test('refuses binds on services that may not bind, and extra binds on db', () => {
    const migrate = composeConfig()
    migrate.services['migrate'].volumes = [
      { type: 'bind', source: `${FIXTURE_ROOT}/.tmp/catalog-imports`, target: '/imports', read_only: true },
    ]
    assert.match(checkComposeConfig(migrate).join('\n'), /migrate binds .*; it may bind only nothing/)

    const db = composeConfig()
    db.services['db'].volumes.push({ type: 'bind', source: `${FIXTURE_ROOT}/.tmp/catalog-imports`, target: '/x', read_only: true })
    assert.match(checkComposeConfig(db).join('\n'), /db binds .*; it may bind only scripts\/postgres-init/)
  })

  test('refuses mount types other than volume and bind', () => {
    const config = composeConfig()
    config.services['worker'].volumes.push({ type: 'tmpfs', target: '/scratch' })
    assert.match(checkComposeConfig(config).join('\n'), /worker has a "tmpfs" mount/)
  })

})

describe('compose config guard: profiles', () => {
  test('the app profile accepts only the app configuration', () => {
    assert.deepEqual(checkComposeConfig(composeConfig(), APP), [])
    const problems = checkComposeConfig(validateConfig(), APP).join('\n')
    assert.match(problems, /project name is "grimoire-validate", expected grimoire-app/)
    assert.match(problems, /expected grimoire-app-pgdata/)
  })

  test('the validate profile names only grimoire-validate volumes, ports 4110 and 55434, and its own image', () => {
    const config = validateConfig()
    assert.deepEqual(checkComposeConfig(config, VALIDATE_PROFILE), [])
    assert.equal(config.name, 'grimoire-validate')
    assert.deepEqual(
      Object.values(config.volumes).map((volume) => volume.name).sort(),
      ['grimoire-validate-catalog-cache', 'grimoire-validate-pgdata'],
    )
    assert.equal(config.services.web.ports[0].published, '4110')
    assert.equal(config.services.db.ports[0].published, '55434')
    for (const service of ['migrate', 'web', 'worker']) {
      assert.equal(config.services[service].image, 'grimoire-validate:local')
      assert.equal(config.services[service].environment.Identity__Issuer, 'http://localhost:4110')
    }
    const text = JSON.stringify(config)
    assert.doesNotMatch(text, /grimoire-app/)
    assert.doesNotMatch(text, /:4100|"4100"|55433/)
  })

  test('the app configuration names only grimoire-app volumes', () => {
    const config = composeConfig()
    assert.deepEqual(
      Object.values(config.volumes).map((volume) => volume.name).sort(),
      ['grimoire-app-catalog-cache', 'grimoire-app-pgdata'],
    )
    assert.doesNotMatch(JSON.stringify(config), /grimoire-validate/)
  })

  test('the validate profile refuses the app configuration and any grimoire-app volume', () => {
    const problems = checkComposeConfig(composeConfig(), VALIDATE_PROFILE).join('\n')
    assert.match(problems, /project name is "grimoire-app", expected grimoire-validate/)
    assert.match(problems, /pgdata resolves to denied name "grimoire-app-pgdata"/)
    assert.match(problems, /web publishes .*expected 127\.0\.0\.1:4110/)
    assert.match(problems, /db publishes .*expected 127\.0\.0\.1:55434/)
    assert.match(problems, /web image is "grimoire-app:local", expected grimoire-validate:local/)
    assert.match(problems, /web Identity__Issuer is "http:\/\/localhost:4100", expected http:\/\/localhost:4110/)
  })

  test('refuses a port that is not the profile port or not on loopback', () => {
    const moved = validateConfig()
    moved.services.db.ports[0].published = '55433'
    assert.match(checkComposeConfig(moved, VALIDATE_PROFILE).join('\n'), /db publishes .*expected 127\.0\.0\.1:55434/)
    const open = validateConfig()
    open.services.web.ports[0].host_ip = '0.0.0.0'
    assert.match(checkComposeConfig(open, VALIDATE_PROFILE).join('\n'), /web publishes .*expected 127\.0\.0\.1:4110/)
  })

  test('each profile is its own project with its own volumes, ports, image, and issuer', () => {
    assert.deepEqual(
      Object.values(PROFILES).map(({ name, project, dataVolume, cacheVolume, webPort, dbPort, image, issuer }) => ({
        name,
        project,
        dataVolume,
        cacheVolume,
        webPort,
        dbPort,
        image,
        issuer,
      })),
      [
        {
          name: 'app',
          project: 'grimoire-app',
          dataVolume: 'grimoire-app-pgdata',
          cacheVolume: 'grimoire-app-catalog-cache',
          webPort: 4100,
          dbPort: 55433,
          image: 'grimoire-app:local',
          issuer: 'http://localhost:4100',
        },
        {
          name: 'validate',
          project: 'grimoire-validate',
          dataVolume: 'grimoire-validate-pgdata',
          cacheVolume: 'grimoire-validate-catalog-cache',
          webPort: 4110,
          dbPort: 55434,
          image: 'grimoire-validate:local',
          issuer: 'http://localhost:4110',
        },
      ],
    )
    for (const profile of Object.values(PROFILES)) {
      assert.notEqual(profile.project, 'grimoire')
    }
  })
})

describe('compose.yml requires every profile variable', () => {
  const composeText = readFileSync(join(repositoryRoot, 'compose.yml'), 'utf8')

  test('every profile variable is a required ${VAR:?} interpolation, never a default', () => {
    for (const variable of Object.keys(PROFILE_VARIABLES)) {
      assert.match(composeText, new RegExp(`\\$\\{${variable}:\\?`), variable)
      assert.doesNotMatch(composeText, new RegExp(`\\$\\{${variable}(:?-|\\})`), `${variable} must not have a default`)
    }
  })

  test('the project, volumes, ports, issuer, and image come only from profile variables', () => {
    assert.match(composeText, /^name: \$\{GRIMOIRE_PROJECT:\?/m)
    const definitions = composeText.replace(/^\s*#.*$/gm, '')
    assert.doesNotMatch(definitions, /grimoire-app|grimoire-validate|4100|4110|55433|55434/)
    const interpolations = [...definitions.matchAll(/\$\{([A-Z0-9_]+)(:[?-])?/g)]
    for (const [, name, operator] of interpolations) {
      if (Object.hasOwn(PROFILE_VARIABLES, name)) {
        assert.equal(operator, ':?', name)
      } else {
        assert.ok(PASSWORD_VARIABLES.includes(name), `${name} is neither a profile nor a password variable`)
      }
    }
  })

  test('the profile environment carries every variable compose.yml requires', () => {
    assert.deepEqual(profileEnvironment(VALIDATE_PROFILE), {
      GRIMOIRE_PROJECT: 'grimoire-validate',
      GRIMOIRE_DATA_VOLUME: 'grimoire-validate-pgdata',
      GRIMOIRE_CACHE_VOLUME: 'grimoire-validate-catalog-cache',
      GRIMOIRE_WEB_PORT: '4110',
      GRIMOIRE_DB_PORT: '55434',
      GRIMOIRE_ISSUER: 'http://localhost:4110',
      GRIMOIRE_IMAGE: 'grimoire-validate:local',
      GRIMOIRE_DISPOSABLE: 'true',
    })
    assert.equal(profileEnvironment(APP).GRIMOIRE_DISPOSABLE, 'false')
  })

  // Runs the real `docker compose config`, which only renders the file. Skipped where the
  // Docker CLI or its Compose plugin is missing, or with GRIMOIRE_SKIP_DOCKER_TESTS=1.
  const composeAvailable =
    process.env.GRIMOIRE_SKIP_DOCKER_TESTS !== '1' && spawnSync('docker', ['compose', 'version'], { encoding: 'utf8' }).status === 0
  const skipDocker = composeAvailable ? false : 'docker compose is not available (or GRIMOIRE_SKIP_DOCKER_TESTS=1)'
  const cleanEnvironment = () => {
    const env = { PATH: process.env.PATH ?? '', HOME: process.env.HOME ?? '' }
    for (const name of ['DOCKER_CONFIG', 'DOCKER_CONTEXT', 'DOCKER_HOST']) {
      if (process.env[name] !== undefined) {
        env[name] = process.env[name]
      }
    }
    return env
  }
  const renderConfig = (env) =>
    spawnSync(
      'docker',
      [
        'compose',
        '--project-directory',
        repositoryRoot,
        '--file',
        join(repositoryRoot, 'compose.yml'),
        '--env-file',
        join(repositoryRoot, 'scripts', 'stack', 'compose.env'),
        'config',
        '--format',
        'json',
      ],
      { cwd: repositoryRoot, encoding: 'utf8', env },
    )

  test('docker compose config fails with none of the variables set', { skip: skipDocker }, () => {
    const result = renderConfig(cleanEnvironment())
    assert.notEqual(result.status, 0, result.stdout)
    assert.match(result.stderr, /set by scripts\/stack\/stack\.mjs/)
  })

  for (const profile of Object.values(PROFILES)) {
    test(`docker compose config for the ${profile.name} profile passes checkComposeConfig`, { skip: skipDocker }, () => {
      const result = renderConfig({ ...cleanEnvironment(), ...profileEnvironment(profile) })
      assert.equal(result.status, 0, result.stderr)
      assert.deepEqual(checkComposeConfigAt(JSON.parse(result.stdout), { profile }), [])
    })
  }
})

describe('inherited profile variables', () => {
  const inherited = (profile, extra = {}) => ({ ...profileEnvironment(profile), [PROFILE_MARKER]: profile.name, ...extra })

  test('an environment without profile variables passes', () => {
    assert.deepEqual(checkInheritedProfile({ PATH: '/bin' }, APP), [])
  })

  test('refuses any profile variable a parent stack.mjs did not set', () => {
    assert.match(checkInheritedProfile({ GRIMOIRE_PROJECT: 'grimoire' }, APP).join('\n'), /unset GRIMOIRE_PROJECT/)
    assert.match(checkInheritedProfile({ GRIMOIRE_IMAGE: 'grimoire-app:local' }, APP).join('\n'), /unset GRIMOIRE_IMAGE/)
  })

  test('accepts values a parent set for the same profile, exactly', () => {
    assert.deepEqual(checkInheritedProfile(inherited(VALIDATE_PROFILE), VALIDATE_PROFILE), [])
    assert.deepEqual(checkInheritedProfile(inherited(APP), APP), [])
  })

  test('refuses values set for the other profile or changed by one variable', () => {
    assert.notDeepEqual(checkInheritedProfile(inherited(VALIDATE_PROFILE), APP), [])
    assert.notDeepEqual(checkInheritedProfile(inherited(APP), VALIDATE_PROFILE), [])
    assert.notDeepEqual(checkInheritedProfile(inherited(VALIDATE_PROFILE, { GRIMOIRE_DATA_VOLUME: 'grimoire-app-pgdata' }), VALIDATE_PROFILE), [])
    const unmarked = inherited(VALIDATE_PROFILE)
    delete unmarked[PROFILE_MARKER]
    assert.notDeepEqual(checkInheritedProfile(unmarked, VALIDATE_PROFILE), [])
  })

  test('stack.mjs refuses an inherited profile variable before calling Docker', () => {
    const result = spawnSync(process.execPath, [join(repositoryRoot, 'scripts', 'stack', 'stack.mjs'), 'stop'], {
      cwd: repositoryRoot,
      encoding: 'utf8',
      env: { ...process.env, PATH: '', GRIMOIRE_PROJECT: 'grimoire' },
    })
    assert.equal(result.status, 1)
    assert.match(result.stderr, /Refusing:[\s\S]*unset GRIMOIRE_PROJECT/)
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

  test('the committed topology resolves every connection to db', () => {
    for (const [service, variables] of Object.entries(EXPECTED_CONNECTIONS)) {
      for (const [variable, username] of Object.entries(variables)) {
        const text = composeConfig().services[service].environment[variable]
        assert.deepEqual(checkConnectionString(text, username), [], `${service} ${variable}`)
      }
    }
  })

  test('refuses a password that smuggles another host and database', () => {
    const smuggled =
      'Host=db;Port=5432;Database=grimoire;Username=grimoire_web;Password=x;Host=host.docker.internal;Database=grimoire_dev'
    const problems = checkComposeConfig(
      setEnv(composeConfig(), 'web', 'ConnectionStrings__Platform', smuggled),
    ).join('\n')
    assert.match(problems, /web ConnectionStrings__Platform: repeats key "host"/)
    assert.match(problems, /repeats key "database"/)
  })

  test('refuses Npgsql aliases that would override a checked key', () => {
    const aliased =
      'Host=db;Port=5432;Database=grimoire;Username=grimoire_migrator;Password=x;Server=elsewhere;DB=grimoire_dev'
    const problems = checkComposeConfig(
      setEnv(composeConfig(), 'migrate', 'ConnectionStrings__PlatformMigrations', aliased),
    ).join('\n')
    assert.match(problems, /unexpected key "server"/)
    assert.match(problems, /unexpected key "db"/)
  })

  test('refuses the wrong host, database, port, or username', () => {
    assert.deepEqual(
      checkConnectionString(
        'Host=elsewhere;Port=5432;Database=grimoire_dev;Username=postgres;Password=x',
        'grimoire_web',
      ),
      ['host is not db', 'database is not grimoire', 'username is not grimoire_web'],
    )
    assert.deepEqual(
      checkConnectionString(
        'Host=db;Port=5433;Database=grimoire;Username=grimoire_web;Password=x',
        'grimoire_web',
      ),
      ['port is not 5432'],
    )
  })

  test('the committed topology gives web and worker no migration connection', () => {
    assert.deepEqual(Object.keys(FORBIDDEN_CONNECTIONS).sort(), ['web', 'worker'])
    for (const [service, variables] of Object.entries(FORBIDDEN_CONNECTIONS)) {
      const environment = composeConfig().services[service].environment
      for (const variable of variables) {
        assert.equal(Object.hasOwn(environment, variable), false, `${service} ${variable}`)
      }
    }
  })

  test('worker uses the web role on db', () => {
    assert.deepEqual(EXPECTED_CONNECTIONS['worker'], { ConnectionStrings__Platform: 'grimoire_web' })
  })

  test('refuses worker carrying the migrator credential, even empty', () => {
    const migrations = composeConfig().services['migrate'].environment.ConnectionStrings__PlatformMigrations
    for (const value of [migrations, '']) {
      const problems = checkComposeConfig(
        setEnv(composeConfig(), 'worker', 'ConnectionStrings__PlatformMigrations', value),
      ).join('\n')
      assert.match(problems, /worker ConnectionStrings__PlatformMigrations: must not be set/)
      assert.doesNotMatch(problems, /grimoire_migrator_local_only/)
    }
  })

  test('refuses worker on the migrator role, another database, or no connection', () => {
    const migrations = composeConfig().services['migrate'].environment.ConnectionStrings__PlatformMigrations
    assert.match(
      checkComposeConfig(setEnv(composeConfig(), 'worker', 'ConnectionStrings__Platform', migrations)).join('\n'),
      /worker ConnectionStrings__Platform: username is not grimoire_web/,
    )
    assert.match(
      checkComposeConfig(
        setEnv(
          composeConfig(),
          'worker',
          'ConnectionStrings__Platform',
          'Host=host.docker.internal;Port=5432;Database=grimoire_dev;Username=grimoire_web;Password=x',
        ),
      ).join('\n'),
      /worker ConnectionStrings__Platform: host is not db/,
    )
    const missing = composeConfig()
    delete missing.services['worker']
    assert.match(checkComposeConfig(missing).join('\n'), /worker ConnectionStrings__Platform: is missing/)
  })

  test('refuses web carrying the migrator credential, even empty', () => {
    const migrations = composeConfig().services['migrate'].environment.ConnectionStrings__PlatformMigrations
    for (const value of [migrations, '']) {
      const problems = checkComposeConfig(
        setEnv(composeConfig(), 'web', 'ConnectionStrings__PlatformMigrations', value),
      ).join('\n')
      assert.match(problems, /web ConnectionStrings__PlatformMigrations: must not be set/)
      assert.doesNotMatch(problems, /grimoire_migrator_local_only/)
    }
  })

  test('refuses migrate without its migration connection', () => {
    const config = composeConfig()
    delete config.services['migrate'].environment.ConnectionStrings__PlatformMigrations
    assert.match(
      checkComposeConfig(config).join('\n'),
      /migrate ConnectionStrings__PlatformMigrations: is missing/,
    )
  })

  test('refuses migrate using the web connection for migrations', () => {
    const config = composeConfig()
    const web = config.services['migrate'].environment.ConnectionStrings__Platform
    const problems = checkComposeConfig(
      setEnv(config, 'migrate', 'ConnectionStrings__PlatformMigrations', web),
    ).join('\n')
    assert.match(problems, /PlatformMigrations: username is not grimoire_migrator/)
  })

  test('refuses quoting, missing values, and bare segments', () => {
    assert.match(
      checkConnectionString(
        'Host=db;Port=5432;Database=grimoire;Username=grimoire_web;Password="a;Host=x"',
        'grimoire_web',
      ).join('\n'),
      /quoting/,
    )
    assert.deepEqual(checkConnectionString(undefined, 'grimoire_web'), ['is missing'])
    assert.match(
      checkConnectionString('Host=db;garbage', 'grimoire_web').join('\n'),
      /without key=value/,
    )
    const missing = composeConfig()
    delete missing.services['web'].environment.ConnectionStrings__Platform
    assert.match(checkComposeConfig(missing).join('\n'), /web ConnectionStrings__Platform: is missing/)
  })

  test('never echoes connection values in problems', () => {
    const problems = checkConnectionString(
      'Host=db;Port=5432;Database=grimoire;Username=grimoire_web;Password=s3cret;Password=s3cret2',
      'grimoire_web',
    ).join('\n')
    assert.doesNotMatch(problems, /s3cret/)
  })
})

describe('password environment guard', () => {
  test('accepts unset, empty, and plain values', () => {
    assert.deepEqual(
      checkPasswordEnvironment({ GRIMOIRE_WEB_PASSWORD: 'Plain_value-123', GRIMOIRE_DB_ADMIN_PASSWORD: '' }),
      [],
    )
  })

  for (const value of ['x;Host=elsewhere', 'a=b', 'quote"d', "quote'd", 'with space', 'tab\there', 'line\nbreak']) {
    test(`refuses ${JSON.stringify(value)} without echoing it`, () => {
      const problems = checkPasswordEnvironment({ GRIMOIRE_MIGRATOR_PASSWORD: value })
      assert.deepEqual(problems, [
        "GRIMOIRE_MIGRATOR_PASSWORD must not contain ';', '=', quotes, braces, or whitespace",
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

describe('validate prefix and lanes', () => {
  const labels = (steps) => steps.flatMap((step) => (step.concurrent ? labels(step.concurrent) : [step.label]))

  test('the prefix restores, checks format beside the frontend, builds, and publishes the release before any lane', () => {
    assert.deepEqual(labels(validatePrefix()), [
      'dotnet tool restore',
      'dotnet format src/backend/Grimoire.slnx --verify-no-changes',
      'pnpm run frontend:check',
      'dotnet build src/backend/Grimoire.slnx -c Release',
      'pnpm --filter @grimoire/frontend run release:prepare',
    ])
    const group = validatePrefix()[1]
    assert.deepEqual(labels(group.concurrent), ['dotnet format src/backend/Grimoire.slnx --verify-no-changes', 'pnpm run frontend:check'])
    assert.deepEqual(group.concurrent.map((step) => step.log), ['format.log', 'frontend-check.log'])
    assert.ok(validatePrefix().every((step, index) => index === 1 || !step.concurrent), 'only format and frontend:check run together')
  })

  test('three lanes, every step of the gate exactly once', () => {
    assert.deepEqual(VALIDATE_LANES, ['dotnet', 'frontend', 'stack'])
    const lanes = validateLanes()
    const all = [...labels(validatePrefix()), ...VALIDATE_LANES.flatMap((lane) => labels(lanes[lane]))]
    assert.equal(new Set(all).size, all.length)
    assert.equal(all.length, 5 + 1 + 1 + 7)
  })

  test('the dotnet lane only tests, without building, with one fixed-name xUnit report per module', () => {
    const steps = labels(validateLanes().dotnet)
    assert.equal(steps.length, 1)
    const [testStep] = steps
    assert.match(testStep, /^dotnet test --solution src\/backend\/Grimoire\.slnx -c Release --no-build /)
    assert.match(testStep, new RegExp(`--report-xunit --report-xunit-filename ${XUNIT_REPORT_FILE} `))
    assert.match(testStep, /--results-directory \S*validate\S*test-results --results-directory-layout per-module$/)
    assert.deepEqual(TEST_PROJECTS, ['Grimoire.GameRules.Tests', 'Grimoire.Server.Tests', 'Grimoire.Server.IntegrationTests'])
  })

  test('the frontend lane runs Playwright against the staged release without republishing', () => {
    assert.deepEqual(labels(validateLanes().frontend), [
      'pnpm --filter @grimoire/frontend run e2e',
    ])
  })

  test('the stack lane runs the script tests, checks every EF context, then builds the image before the Compose phase', () => {
    const steps = labels(validateLanes().stack)
    assert.equal(steps.length, 7)
    assert.equal(steps[0], 'pnpm run test:scripts')
    const efSteps = steps.slice(1, 5)
    assert.deepEqual(EF_CONTEXTS, ['PlatformDbContext', 'AccountsDbContext', 'OperationsDbContext', 'CatalogDbContext'])
    assert.deepEqual(
      efSteps.map((label) => / --context (\w+) /.exec(label)?.[1]),
      EF_CONTEXTS,
    )
    for (const label of efSteps) {
      assert.match(label, /has-pending-model-changes .* --configuration Release --no-build$/)
    }
    assert.equal(steps[5], 'docker build --file Dockerfile --tag grimoire-validate:local .')
    assert.match(steps[6], /^compose stack: /)
  })

  test('the output directory is under the ignored .tmp', () => {
    assert.equal(VALIDATE_OUTPUT_DIRECTORY.split(/[\\/]/)[0], '.tmp')
  })
})

describe('validate lane outcomes', () => {
  const directory = () => mkdtempSync(join(tmpdir(), 'validate-lanes-'))
  const script = (code) => ['--input-type=module', '--eval', code]

  const node = (label, code, log) => ({ label, command: process.execPath, args: ['--input-type=module', '--eval', code], log })

  // Each child marks that it started, then waits (up to 30s) for the other's mark: both can pass
  // only if they ran at the same time.
  const rendezvous = (root, mine, theirs, line) =>
    `import { existsSync, writeFileSync } from 'node:fs'
writeFileSync(${JSON.stringify(join(root, mine))}, '')
const by = Date.now() + 30000
while (!existsSync(${JSON.stringify(join(root, theirs))})) {
  if (Date.now() > by) process.exit(9)
  await new Promise((r) => setTimeout(r, 20))
}
console.log(${JSON.stringify(line)})`

  test('concurrent steps run at once, each logged and recorded as its own step of the group', async () => {
    const root = directory()
    try {
      const results = []
      await concurrentSteps(results, 'prefix', {
        label: 'first + second',
        concurrent: [
          node('first', rendezvous(root, 'first.mark', 'second.mark', 'one'), 'first.log'),
          node('second', rendezvous(root, 'second.mark', 'first.mark', 'two'), 'second.log'),
        ],
      }, { directory: root })
      assert.deepEqual(results.map((result) => [result.lane, result.label, result.group, result.outcome]), [
        ['prefix', 'first', 'first + second', 'passed'],
        ['prefix', 'second', 'first + second', 'passed'],
      ])
      assert.match(readFileSync(join(root, 'first.log'), 'utf8'), /one/)
      assert.match(readFileSync(join(root, 'second.log'), 'utf8'), /two/)
    } finally {
      rmSync(root, { recursive: true, force: true })
    }
  })

  test('a concurrent step is recorded as soon as it finishes, and the group ends in declared order', async () => {
    const root = directory()
    try {
      const results = []
      const release = join(root, 'release')
      const running = concurrentSteps(results, 'prefix', {
        label: 'slow + fast',
        concurrent: [
          node('slow', rendezvous(root, 'slow.mark', 'release', 'slow'), 'slow.log'),
          node('fast', "console.log('fast')", 'fast.log'),
        ],
      }, { directory: root })
      const by = Date.now() + 30000
      while (results.length === 0 && Date.now() < by) {
        await new Promise((resolveWait) => setTimeout(resolveWait, 20))
      }
      assert.deepEqual(results.map((result) => result.label), ['fast'], 'an interrupt now would still record the finished step')
      writeFileSync(release, '')
      await running
      assert.deepEqual(results.map((result) => result.label), ['slow', 'fast'])
    } finally {
      rmSync(root, { recursive: true, force: true })
    }
  })

  test('a failed concurrent step fails the group by name after both finish, and a signal carries to the history', async () => {
    const root = directory()
    try {
      const results = []
      await assert.rejects(
        concurrentSteps(results, 'prefix', {
          concurrent: [
            node('format', "console.log('bad format'); process.exit(2)", 'format.log'),
            node('check', "await new Promise((r) => setTimeout(r, 500)); console.log('fine')", 'check.log'),
          ],
        }, { directory: root }),
        (error) => error.message === 'validate failed in format' && error.signal === undefined,
      )
      assert.deepEqual(results.map((result) => [result.label, result.outcome]), [['format', 'failed'], ['check', 'passed']])
      await assert.rejects(
        concurrentSteps([], 'prefix', {
          concurrent: [node('one', 'process.exit(1)', 'one.log'), node('two', 'process.exit(1)', 'two.log')],
        }, { directory: root }),
        { message: 'validate failed in one and two' },
      )
      const interrupted = []
      await assert.rejects(
        concurrentSteps(interrupted, 'prefix', {
          concurrent: [
            node('a', "process.kill(process.pid, 'SIGINT')", 'a.log'),
            node('b', "console.log('fine')", 'b.log'),
          ],
        }, { directory: root }),
        (error) => error.message === 'validate failed in a' && error.signal === 'SIGINT',
      )
      assert.equal(interrupted[0].signal, 'SIGINT')
      assert.equal(interrupted[1].signal, undefined)
    } finally {
      rmSync(root, { recursive: true, force: true })
    }
  })

  test('a lane passes only on exit 0 with no signal, and a failure shows its log tail', async () => {
    const root = directory()
    try {
      const passed = await runLane('ok', { argv: script("console.log('fine')"), directory: root })
      assert.equal(passed.passed, true)
      assert.equal(passed.signal, undefined)
      const exited = await runLane('exit', { argv: script("console.log('boom'); process.exit(3)"), directory: root })
      assert.equal(exited.passed, false)
      assert.match(readFileSync(join(root, 'exit.log'), 'utf8'), /boom/)
      const killed = await runLane('signal', { argv: script("process.kill(process.pid, 'SIGTERM')"), directory: root })
      assert.equal(killed.passed, false)
      assert.equal(killed.signal, 'SIGTERM', 'the history records a lane ended by SIGINT or SIGTERM as interrupted')
    } finally {
      rmSync(root, { recursive: true, force: true })
    }
  })

  test('a lane without a readable results file fails whatever its exit code', () => {
    const root = directory()
    try {
      writeFileSync(join(root, 'good.json'), JSON.stringify([{ lane: 'good', label: 'step', outcome: 'passed', milliseconds: 5 }]))
      writeFileSync(join(root, 'torn.json'), '[{"lane":')
      const lanes = [
        { lane: 'good', passed: true },
        { lane: 'missing', passed: true },
        { lane: 'torn', passed: true },
        { lane: 'failed', passed: false },
      ]
      writeFileSync(join(root, 'failed.json'), '[]')
      const results = []
      assert.deepEqual(collectLaneResults(lanes, results, root), ['missing', 'torn', 'failed'])
      assert.deepEqual(
        results.map((result) => [result.lane, result.outcome]),
        [['good', 'passed'], ['missing', 'failed'], ['torn', 'failed']],
      )
    } finally {
      rmSync(root, { recursive: true, force: true })
    }
  })
})

describe('validate reporting', () => {
  test('formats durations as seconds or minutes and padded seconds', () => {
    assert.equal(formatDuration(0), '0s')
    assert.equal(formatDuration(42_400), '42s')
    assert.equal(formatDuration(59_600), '1m00s')
    assert.equal(formatDuration(187_000), '3m07s')
    assert.equal(formatDuration(1_003_000), '16m43s')
  })

  test('summarizes assemblies and sorts collections slowest first', () => {
    const report = `<?xml version="1.0" encoding="utf-8"?>
<assemblies>
  <assembly name="/build/Grimoire.Server.IntegrationTests.dll" total="5" passed="3" failed="1" skipped="1" time="12.5">
    <collection total="3" passed="2" failed="1" skipped="0" name="persistence-postgresql" time="10.25">
      <test name="a" type="T" time="1" />
    </collection>
    <collection total="2" passed="1" failed="0" skipped="1" name="Test collection for Grimoire.Tests.HealthTests (id: 0a1b2c)" time="2.25" />
  </assembly>
</assemblies>`
    const other = `<assemblies><assembly name="C:\\build\\Grimoire.Server.Tests.dll" total="2" passed="1" failed="0" skipped="0" not-run="1" time="0.5">
  <collection total="1" passed="1" failed="0" skipped="0" name="Test collection for &quot;quoted&quot; &amp; more" time="20"></collection>
</assembly></assemblies>`
    const { assemblies, collections } = summarizeXunitReports([report, other])
    assert.deepEqual(assemblies, [
      { name: 'Grimoire.Server.IntegrationTests.dll', total: 5, passed: 3, failed: 1, skipped: 1, errors: 0, notRun: 0, time: 12.5 },
      { name: 'Grimoire.Server.Tests.dll', total: 2, passed: 1, failed: 0, skipped: 0, errors: 0, notRun: 1, time: 0.5 },
    ])
    assert.deepEqual(
      collections.map((collection) => [collection.assembly, collection.name, collection.total, collection.skipped, collection.time]),
      [
        ['Grimoire.Server.Tests.dll', 'Test collection for "quoted" & more', 1, 0, 20],
        ['Grimoire.Server.IntegrationTests.dll', 'persistence-postgresql', 3, 0, 10.25],
        ['Grimoire.Server.IntegrationTests.dll', 'Grimoire.Tests.HealthTests', 2, 1, 2.25],
      ],
    )
  })

  test('the .NET test report names explicit tests that did not run, only when there are some', () => {
    const assembly = { name: 'Grimoire.Server.Tests.dll', total: 8, passed: 6, failed: 0, skipped: 0, errors: 0, time: 72 }
    assert.equal(
      assemblyReportLine({ ...assembly, notRun: 2 }),
      'Grimoire.Server.Tests.dll: 8 tests, 6 passed, 0 failed, 0 skipped, 0 errors, 2 not run (explicit), 1m12s',
    )
    assert.equal(
      assemblyReportLine({ ...assembly, total: 6, notRun: 0 }),
      'Grimoire.Server.Tests.dll: 6 tests, 6 passed, 0 failed, 0 skipped, 0 errors, 1m12s',
    )
  })

  test('an empty or report-less input yields nothing', () => {
    assert.deepEqual(summarizeXunitReports([]), { assemblies: [], collections: [] })
    assert.deepEqual(summarizeXunitReports(['<assemblies />']), { assemblies: [], collections: [] })
  })
})

describe('volume label guard', () => {
  test('accepts the Compose-created data volume', () => {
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

  test('the validate profile refuses the app data volume even with forged labels', () => {
    const inspect = volumeInspect()
    assert.equal(inspect[0].Name, DATA_VOLUME)
    inspect[0].Labels['com.docker.compose.project'] = VALIDATE_PROFILE.project
    inspect[0].Labels['grimoire.disposable'] = String(VALIDATE_PROFILE.disposable)
    const problems = checkVolumeInspect(inspect, DATA_VOLUME_KEY, VALIDATE_PROFILE)
    assert.match(problems.join('\n'), /is on the denylist/)
    assert.equal(problems.some((problem) => problem.includes('label')), false, 'only the name is wrong')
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

  test('refuses a volume checked under the other volume key', () => {
    assert.match(checkVolumeInspect(cacheInspect(), DATA_VOLUME_KEY).join('\n'), /expected grimoire-app-pgdata/)
    assert.match(checkVolumeInspect(volumeInspect(), CACHE_VOLUME_KEY).join('\n'), /expected grimoire-app-catalog-cache/)
  })

  test('refuses a cache volume without the disposable label or from another project', () => {
    const unlabelled = cacheInspect()
    delete unlabelled[0].Labels['grimoire.disposable']
    assert.match(checkVolumeInspect(unlabelled, CACHE_VOLUME_KEY).join('\n'), /lacks label grimoire.disposable=false/)
    const foreign = cacheInspect()
    foreign[0].Labels['com.docker.compose.project'] = 'grimoire'
    assert.match(checkVolumeInspect(foreign, CACHE_VOLUME_KEY).join('\n'), /project label is "grimoire"/)
  })

  test('a validate volume must carry grimoire.disposable=true before it is deleted', () => {
    const validateInspect = () => {
      const inspect = volumeInspect()
      inspect[0].Name = VALIDATE_PROFILE.dataVolume
      inspect[0].Labels['com.docker.compose.project'] = VALIDATE_PROFILE.project
      inspect[0].Labels['grimoire.disposable'] = 'true'
      return inspect
    }
    assert.deepEqual(checkVolumeInspect(validateInspect(), DATA_VOLUME_KEY, VALIDATE_PROFILE), [])
    const notDisposable = validateInspect()
    notDisposable[0].Labels['grimoire.disposable'] = 'false'
    assert.match(
      checkVolumeInspect(notDisposable, DATA_VOLUME_KEY, VALIDATE_PROFILE).join('\n'),
      /lacks label grimoire\.disposable=true/,
    )
  })

  test('refuses a key that is not a stack volume', () => {
    assert.match(checkVolumeInspect(volumeInspect(), 'postgres-data').join('\n'), /not a stack volume key/)
  })
})

describe('volume user guard', () => {
  test('allows its own containers before down but refuses foreign ones', () => {
    assert.deepEqual(checkVolumeUsers(volumeUsers(), { allowOwnProject: true }), [
      'volume is used by container someone-else',
    ])
  })

  test('refuses every remaining container after down', () => {
    assert.equal(checkVolumeUsers(volumeUsers(), { allowOwnProject: false }).length, 2)
  })

  test('passes when nothing uses the volume', () => {
    assert.deepEqual(checkVolumeUsers([], { allowOwnProject: false }), [])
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
      Name: DATA_VOLUME,
      CreatedAt: '2026-11-13T18:00:00Z',
      Mountpoint: '/var/lib/docker/volumes/grimoire-app-pgdata/_data',
    })
    assert.equal(volumeIdentity([]), null)
    assert.equal(volumeIdentity(null), null)
  })

  const parsed = (fields) => ({
    profile: APP,
    profileError: null,
    noBuild: false,
    force: false,
    discardData: false,
    noBackup: false,
    unknown: [],
    extra: [],
    ...fields,
  })

  test('parses commands and rejects unknown flags', () => {
    assert.deepEqual(parseArguments(['start', '--no-build']), parsed({ command: 'start', noBuild: true }))
    assert.deepEqual(parseArguments(['reset', '--volumes']).unknown, ['--volumes'])
    assert.deepEqual(parseArguments(['stop', 'now']).extra, ['now'])
    assert.deepEqual(parseArguments(['restart-gates']), parsed({ command: 'restart-gates', profile: VALIDATE_PROFILE }))
  })

  test('validate-lane takes exactly one lane name and is listed as internal', () => {
    assert.deepEqual(parseArguments(['validate-lane', 'dotnet']).extra, ['dotnet'])
    assert.match(usage, /validate-lane dotnet\|frontend\|stack \(internal/)
  })

  test('only catalog-bootstrap accepts --force', () => {
    assert.deepEqual(
      parseArguments(['catalog-bootstrap', '--force', '--no-build']),
      parsed({ command: 'catalog-bootstrap', noBuild: true, force: true }),
    )
    assert.equal(parseArguments(['catalog-bootstrap']).force, false)
    for (const command of ['start', 'reset']) {
      assert.deepEqual(parseArguments([command, '--force']), parsed({ command, unknown: ['--force'] }))
    }
    assert.deepEqual(
      parseArguments(['validate', '--force']),
      parsed({ command: 'validate', profile: VALIDATE_PROFILE, unknown: ['--force'] }),
    )
    assert.deepEqual(parseArguments(['catalog-bootstrap', '--from-file']).unknown, ['--from-file'])
    assert.deepEqual(parseArguments(['catalog-bootstrap', 'seed']).extra, ['seed'])
  })

  test('only reset accepts --discard-data and --no-backup', () => {
    assert.deepEqual(
      parseArguments(['reset', '--discard-data', '--no-backup', '--profile', 'app']),
      parsed({ command: 'reset', discardData: true, noBackup: true }),
    )
    assert.equal(parseArguments(['reset']).discardData, false)
    for (const command of ['start', 'stop', 'catalog-bootstrap', 'validate']) {
      assert.deepEqual(parseArguments([command, '--discard-data', '--no-backup']).unknown, ['--discard-data', '--no-backup'])
      assert.equal(parseArguments([command, '--discard-data']).discardData, false)
    }
  })

  test('catalog-sync and jobs forward their own arguments and keep --no-build', () => {
    assert.deepEqual(
      parseArguments(['catalog-sync', '--force', '--from-file', '/imports/cards.json', '--no-build', '--sets-from-file=/imports/sets.json']),
      parsed({
        command: 'catalog-sync',
        noBuild: true,
        forward: ['--force', '--from-file', '/imports/cards.json', '--sets-from-file=/imports/sets.json'],
      }),
    )
    assert.deepEqual(
      parseArguments(['jobs', 'run-schedule', 'daily-signal']),
      parsed({ command: 'jobs', forward: ['run-schedule', 'daily-signal'] }),
    )
    assert.deepEqual(parseArguments(['jobs', 'list', '--state', 'discarded', '--no-build']).forward, ['list', '--state', 'discarded'])
    assert.deepEqual(parseArguments(['jobs']).forward, [])
    assert.equal(parseArguments(['catalog-bootstrap', '--force']).forward, undefined)
  })

  test('forwarding commands take --profile for themselves and never forward it', () => {
    const sync = parseArguments(['catalog-sync', '--profile', 'validate', '--force'])
    assert.equal(sync.profile, VALIDATE_PROFILE)
    assert.deepEqual(sync.forward, ['--force'])
    const jobs = parseArguments(['jobs', 'list', '--profile=validate', '--state', 'available'])
    assert.equal(jobs.profile, VALIDATE_PROFILE)
    assert.deepEqual(jobs.forward, ['list', '--state', 'available'])
  })
})

describe('profile selection', () => {
  test('the default profile is app, and --profile validate picks grimoire-validate', () => {
    for (const command of ['start', 'stop', 'status', 'logs', 'reset', 'verify', 'catalog-bootstrap', 'catalog-sync', 'jobs']) {
      assert.equal(parseArguments([command]).profile, APP, command)
      assert.equal(parseArguments([command, '--profile', 'validate']).profile, VALIDATE_PROFILE, command)
      assert.equal(parseArguments([command, '--profile=validate']).profile, VALIDATE_PROFILE, command)
      assert.equal(parseArguments([command, '--profile', 'app']).profile, APP, command)
    }
  })

  test('validate, validate-lane, and restart-gates always run the validate profile', () => {
    for (const command of ['validate', 'validate-lane', 'restart-gates']) {
      assert.equal(parseArguments([command]).profile, VALIDATE_PROFILE, command)
      assert.equal(parseArguments([command, '--profile', 'validate']).profileError, null, command)
      assert.match(parseArguments([command, '--profile', 'app']).profileError, /runs only the validate profile/, command)
    }
  })

  test('takeProfile strips the flag in both forms and reports bad values', () => {
    assert.deepEqual(takeProfile(['--no-build', '--profile', 'validate', 'x']), {
      rest: ['--no-build', 'x'],
      profile: 'validate',
      error: null,
    })
    assert.deepEqual(takeProfile(['--profile=app']), { rest: [], profile: 'app', error: null })
    assert.deepEqual(takeProfile([]), { rest: [], profile: undefined, error: null })
    assert.match(takeProfile(['--profile']).error, /needs app or validate/)
    assert.match(takeProfile(['--profile', '--no-build']).error, /needs app or validate/)
    assert.match(takeProfile(['--profile', 'grimoire']).error, /unknown profile "grimoire"/)
    assert.match(takeProfile(['--profile', 'app', '--profile', 'validate']).error, /twice/)
  })

  test('an unknown profile exits 2 without calling Docker', () => {
    const result = spawnSync(
      process.execPath,
      [join(repositoryRoot, 'scripts', 'stack', 'stack.mjs'), 'stop', '--profile', 'grimoire'],
      { cwd: repositoryRoot, encoding: 'utf8', env: { ...process.env, PATH: '' } },
    )
    assert.equal(result.status, 2)
    assert.match(result.stderr, /unknown profile "grimoire"/)
  })
})

describe('reset users guard', () => {
  test('wipes a database with no users without asking for a flag', () => {
    assert.equal(decideReset({ count: 0, discardData: false, noBackup: false }).action, 'wipe')
  })

  test('refuses a database with users unless --discard-data', () => {
    const decision = decideReset({ count: 3, discardData: false, noBackup: false })
    assert.equal(decision.action, 'refuse')
    assert.match(decision.reason, /3 user\(s\).*pnpm reset --discard-data/)
  })

  test('--discard-data backs the users up before the wipe', () => {
    assert.equal(decideReset({ count: 3, discardData: true, noBackup: false }).action, 'backup')
  })

  test('--discard-data --no-backup wipes without a backup', () => {
    assert.equal(decideReset({ count: 3, discardData: true, noBackup: true }).action, 'wipe')
  })

  test('an unknown count is refused unless --discard-data --no-backup', () => {
    assert.equal(decideReset({ count: null, discardData: false, noBackup: false }).action, 'refuse')
    const backupOnly = decideReset({ count: null, discardData: true, noBackup: false })
    assert.equal(backupOnly.action, 'refuse')
    assert.match(backupOnly.reason, /--discard-data --no-backup/)
    assert.equal(decideReset({ count: null, discardData: true, noBackup: true }).action, 'wipe')
  })

  test('--no-backup alone is refused whatever the count', () => {
    for (const count of [0, 3, null]) {
      const decision = decideReset({ count, discardData: false, noBackup: true })
      assert.equal(decision.action, 'refuse')
      assert.match(decision.reason, /--no-backup needs --discard-data/)
    }
  })

  test('the count queries only read the catalog and the users table', () => {
    assert.equal(USERS_DATABASE_SQL, "SELECT count(*) FROM pg_database WHERE datname = 'grimoire'")
    assert.equal(USERS_TABLE_SQL, "SELECT count(*) FROM pg_class WHERE oid = to_regclass('public.users')")
    assert.equal(USERS_COUNT_SQL, 'SELECT count(*) FROM public.users')
  })

  test('parseCount accepts only a plain non-negative integer', () => {
    assert.equal(parseCount('0\n'), 0)
    assert.equal(parseCount(' 42 '), 42)
    for (const text of ['', '-1', '1.5', 'x', '1\n2', null, undefined]) {
      assert.equal(parseCount(text), null, JSON.stringify(text))
    }
  })

  test('backups are named for their UTC instant', () => {
    assert.equal(backupFileName(new Date('2026-11-23T17:15:00.123Z')), '20261123T171500Z.dump')
  })

  test('a docker volume inspect is found, missing, or an error, never a silent miss', () => {
    assert.deepEqual(classifyVolumeInspect({ status: 0, stdout: '[{"Name":"v"}]', stderr: '' }), {
      inspect: [{ Name: 'v' }],
      error: null,
    })
    assert.deepEqual(
      classifyVolumeInspect({ status: 1, stdout: '[]', stderr: 'Error response from daemon: get grimoire-app-pgdata: no such volume\n' }),
      { inspect: null, error: null },
    )
    for (const stderr of ['Cannot connect to the Docker daemon at unix:///var/run/docker.sock', '']) {
      const state = classifyVolumeInspect({ status: 1, stdout: '', stderr })
      assert.equal(state.inspect, null)
      assert.match(state.error, /docker volume inspect exited 1/)
    }
    assert.match(classifyVolumeInspect({ status: 0, stdout: 'not json', stderr: '' }).error, /unreadable/)
  })

  test('the count plan uses the wipe inspect: missing is no users, an inspect error is unknown', () => {
    const found = { inspect: [{ Name: DATA_VOLUME }], error: null }
    const missing = { inspect: null, error: null }
    const failed = { inspect: null, error: 'docker volume inspect exited 1: daemon down' }
    const flags = { discardData: false, noBackup: false }
    assert.equal(usersCountPlan(found, flags), 'count')
    assert.equal(usersCountPlan(missing, flags), 'none')
    assert.equal(usersCountPlan(failed, flags), 'unknown')
    assert.equal(usersCountPlan(undefined, flags), 'unknown')
    assert.equal(usersCountPlan(found, { discardData: true, noBackup: true }), 'unknown')
    assert.equal(usersCountPlan(found, { discardData: true, noBackup: false }), 'count')
    // An unknown count refuses unless --discard-data --no-backup.
    assert.equal(decideReset({ count: null, ...flags }).action, 'refuse')
    assert.equal(decideReset({ count: null, discardData: true, noBackup: false }).action, 'refuse')
  })

  test('--discard-data --no-backup says plainly that it deletes without a backup, whether or not the database can start', () => {
    const unknown = decideReset({ count: null, discardData: false, noBackup: false }).reason
    assert.match(unknown, /nothing was deleted/)
    assert.match(unknown, /WITHOUT a backup, whether or not the database can start/)
    assert.match(decideReset({ count: null, discardData: true, noBackup: true }).reason, /WITHOUT a backup.*cannot be recovered/)
    assert.match(decideReset({ count: 2, discardData: true, noBackup: true }).reason, /WITHOUT a backup.*cannot be recovered/)
    assert.match(usage, /--discard-data --no-backup deletes the data WITHOUT a backup, whether or not the database can start/)
    const header = readFileSync(join(repositoryRoot, 'scripts', 'stack', 'stack.mjs'), 'utf8').split('\nimport ')[0]
    assert.match(header, /--discard-data --no-backup\n\/\/\s+deletes the data WITHOUT counting users or taking a backup, whether\n\/\/\s+or not the database can start/)
  })

  test('the wipe inspects each volume once, refuses an inspect error, and hands the guard that same result', () => {
    const source = readFileSync(join(repositoryRoot, 'scripts', 'stack', 'stack.mjs'), 'utf8')
    const bodyOf = (name) => {
      const start = source.indexOf(`function ${name}(`)
      assert.notEqual(start, -1, `${name} is not defined`)
      return source.slice(start, source.indexOf('\n}\n', start))
    }
    const wipe = bodyOf('wipeStackVolumes')
    const beforeStop = wipe.slice(0, wipe.indexOf('stop()'))
    assert.equal(beforeStop.match(/volumeState\(/g)?.length, 1, 'one inspect per volume before stop')
    assert.doesNotMatch(beforeStop, /inspectVolume\(/)
    assert.match(beforeStop, /states\[key\]\.error[\s\S]*could not inspect/)
    assert.match(wipe, /guardUsers\(\{ discardData, noBackup, dataVolume: states\[DATA_VOLUME_KEY\] \}\)/)
    const guard = bodyOf('guardUsers')
    assert.doesNotMatch(guard, /inspectVolume\(|volumeState\(/, 'the guard never inspects again')
    assert.match(guard, /usersCountPlan\(dataVolume, \{ discardData, noBackup \}\)/)
  })

  test('the guard runs in the app profile only, after the volume checks and before stop, and backs up with pg_dump', () => {
    const source = readFileSync(join(repositoryRoot, 'scripts', 'stack', 'stack.mjs'), 'utf8')
    const bodyOf = (name) => {
      const start = source.indexOf(`function ${name}(`)
      assert.notEqual(start, -1, `${name} is not defined`)
      return source.slice(start, source.indexOf('\n}\n', start))
    }
    const wipe = bodyOf('wipeStackVolumes')
    assert.ok(wipe.indexOf('refuse(before)') < wipe.indexOf('guardUsers('), 'the guard runs after the volume checks')
    assert.ok(wipe.indexOf('guardUsers(') < wipe.indexOf('stop()'), 'the guard runs before stop')
    assert.match(bodyOf('guardUsers'), /activeProfile\.name !== PROFILES\.app\.name/)
    assert.match(bodyOf('backupDatabase'), /'pg_dump', '-U', 'postgres', '-Fc', 'grimoire'/)
    assert.match(bodyOf('backupDatabase'), /flag: 'wx'/)
  })
})

describe('restart gates wiring', () => {
  const source = readFileSync(join(repositoryRoot, 'scripts', 'stack', 'stack.mjs'), 'utf8')
  const body = (name) => {
    const start = source.indexOf(`export async function ${name}(`)
    assert.notEqual(start, -1, `${name} is not defined`)
    return source.slice(start, source.indexOf('\n}\n', start))
  }

  test('usage says restart-gates resets the validate volumes', () => {
    assert.match(usage, /restart-gates/)
    assert.match(usage, /restart-gates resets the validate volumes/)
    assert.match(usage, new RegExp(VALIDATE_PROFILE.dataVolume))
    assert.match(usage, new RegExp(VALIDATE_PROFILE.cacheVolume))
  })

  test('restart-gates refuses to run outside the validate profile', () => {
    assert.match(body('restartGates'), /activeProfile !== VALIDATE_PROFILE|activeProfile\.name !== VALIDATE_PROFILE\.name/)
  })

  test('a manual restart-gates runs the reset guards before anything else', () => {
    const gates = body('restartGates')
    const guard = gates.indexOf('guardDestructive()')
    assert.notEqual(guard, -1)
    assert.ok(guard < gates.indexOf('containerId('))
    assert.ok(guard < gates.indexOf('runRestartGates('))
  })

  test('validate runs restart-gates after a passing verify and stops the stack afterwards', () => {
    const gate = body('stackGate')
    const wipe = gate.indexOf('wipeStackVolumes()')
    const verify = gate.indexOf('await verify()')
    const gates = gate.indexOf('await restartGates()')
    assert.ok(wipe > -1 && verify > wipe && gates > verify)
    const exit = gate.indexOf('process.exitCode', verify)
    assert.ok(exit > verify && exit < gates)
    assert.ok(gate.indexOf('stop()', gates) > gates)
  })

  test('validate refuses a running stack and checks the reset guards before any step, and the stack lane repeats it', () => {
    const validate = body('validate')
    const refusal = validate.indexOf('refuseRunningStack()')
    assert.ok(refusal > -1 && refusal < validate.indexOf('validatePrefix()'))
    const lane = body('validateLane')
    assert.ok(lane.indexOf("lane === 'stack'") < lane.indexOf('refuseRunningStack()'))
    assert.ok(lane.indexOf('refuseRunningStack()') < lane.indexOf('for (const step of steps)'))
    const refuseStart = source.indexOf('function refuseRunningStack(')
    const refuse = source.slice(refuseStart, source.indexOf('\n}\n', refuseStart))
    assert.match(refuse, /compose\(\['ps', '--all', '-q'\]/)
    assert.match(refuse, /guardDestructive\(\)/)
  })

  test('validate refuses, then empties its output directory, then runs the prefix', () => {
    const validate = body('validate')
    const refusal = validate.indexOf('refuseRunningStack()')
    const empty = validate.indexOf('rmSync(validateOutput')
    const prefix = validate.indexOf('validatePrefix()')
    assert.ok(refusal > -1 && empty > refusal && prefix > empty)
    assert.match(validate, /collectLaneResults\(lanes, results\)/)
  })

  test('validate records every run that starts its first step in the history, and nothing before', () => {
    const validate = body('validate')
    const refusal = validate.indexOf('refuseRunningStack()')
    const report = validate.indexOf('rmSync(PLAYWRIGHT_REPORT_FILE')
    const tracking = validate.indexOf('startRunTracking(')
    const recorder = validate.indexOf('installInterruptRecorder(')
    const tryBlock = validate.indexOf('  try {\n')
    const prefix = validate.indexOf('validatePrefix()')
    const lanes = validate.indexOf('runLane(lane)')
    assert.ok(refusal > -1 && report > refusal && tracking > report && recorder > tracking && tryBlock > recorder && prefix > tryBlock)
    assert.ok(report < lanes, 'the old Playwright report is gone before the lanes start')
    const finallyBlock = validate.slice(validate.indexOf('} finally {'))
    const tryBody = validate.slice(tryBlock, validate.indexOf('} finally {'))
    assert.match(tryBody, /passed = true\n {2}$/, 'the outcome flag is the try block\'s last statement')
    const summary = finallyBlock.indexOf('printSummary(')
    const record = finallyBlock.indexOf('recordRun(')
    const remove = finallyBlock.indexOf('removeInterruptRecorder()')
    assert.ok(finallyBlock.indexOf('printTestReport()') < summary && summary < record && record < remove)
    assert.match(validate, /guard: history/g)
    assert.equal(validate.match(/guard: history/g).length, 2, 'the interrupt and finally paths share one once-flag')
    assert.doesNotMatch(validate, /process\.exit\(|release\(/, 'an interrupt never exits or releases the lock itself')
    const lane = body('validateLane')
    assert.doesNotMatch(lane, /recordRun|installInterruptRecorder|startRunTracking/, 'a direct validate-lane writes no history')
  })

  test('validate lets a pending signal reach the recorder before each prefix step, the lanes, and recording', () => {
    const validate = body('validate')
    assert.match(
      validate,
      /for \(const step of validatePrefix\(\)\) \{\n {6}await yieldToSignals\(\)\n {6}await \(step\.concurrent \? concurrentSteps\(results, 'prefix', step\) : timedStep\(results, 'prefix', step\)\)/,
    )
    const lanesYield = validate.indexOf('await yieldToSignals()', validate.indexOf("timedStep(results, 'prefix', step)"))
    assert.ok(lanesYield > -1 && lanesYield < validate.indexOf('runLane(lane)'), 'a yield before the lanes start')
    const finallyBlock = validate.slice(validate.indexOf('} finally {'))
    const recordYield = finallyBlock.indexOf('await yieldToSignals()')
    assert.ok(recordYield > finallyBlock.indexOf('printSummary(') && recordYield < finallyBlock.indexOf('recordRun('), 'a yield just before recording')
  })

  test('a step or lane ended by a signal carries it to the history', () => {
    const bodyOf = (name) => {
      const start = source.indexOf(`function ${name}(`)
      assert.notEqual(start, -1, `${name} is not defined`)
      return source.slice(start, source.indexOf('\n}\n', start))
    }
    assert.match(bodyOf('run'), /error\.signal = result\.signal/)
    assert.match(bodyOf('timedStep'), /record\('failed', error\?\.signal\)/)
    assert.match(bodyOf('timedStep'), /\.\.\.\(signal \? \{ signal \} : \{\}\)/)
  })

  test('only validate and CI invoke restart-gates: no root script, and the test is registered', () => {
    const manifest = JSON.parse(readFileSync(join(repositoryRoot, 'package.json'), 'utf8'))
    assert.equal(Object.hasOwn(manifest.scripts, 'restart-gates'), false)
    assert.ok(Object.values(manifest.scripts).every((script) => !/restart-gates(?!\.test)/.test(script)))
    assert.equal(manifest.scripts['test:scripts'], 'node --test "scripts/*/**/*.test.mjs"')
    assert.ok(globSync('scripts/*/**/*.test.mjs', { cwd: repositoryRoot }).includes('scripts/stack/restart-gates.test.mjs'))
    assert.ok(globSync('scripts/*/**/*.test.mjs', { cwd: repositoryRoot }).includes('scripts/stack/validate-history.test.mjs'))
    assert.equal(manifest.scripts['validate:history'], 'node scripts/stack/validate-history.mjs')
  })

  test('validate and CI check pending model changes for the same contexts', () => {
    const workflow = readFileSync(join(repositoryRoot, '.github', 'workflows', 'ci.yml'), 'utf8')
    const loop = /for context in ([A-Za-z ]+); do/.exec(workflow)?.[1]?.trim().split(/\s+/)
    assert.deepEqual(loop, EF_CONTEXTS)
  })

  test('start creates the import directory, then brings up web and worker together', () => {
    const start = body('start')
    const ensure = start.indexOf('ensureImportDirectory()')
    const up = start.indexOf("'up',")
    assert.ok(start.indexOf('guardConfiguration()') < ensure && ensure > -1 && ensure < up)
    assert.match(start.slice(up), /'web', 'worker'\]/)
  })

  test('reset deletes both stack volumes through the guarded wipe, never the import directory', () => {
    assert.match(body('reset'), /wipeStackVolumes\(\{ discardData, noBackup \}\)/)
    const wipeStart = source.indexOf('function wipeStackVolumes(')
    const wipe = source.slice(wipeStart, source.indexOf('\n}\n', wipeStart))
    assert.match(wipe, /guardDestructive\(\)/)
    assert.match(wipe, /Object\.entries\(stackVolumes\(\)\)/)
    assert.doesNotMatch(wipe, /IMPORT_DIRECTORY|catalog-imports|rmSync/)
  })

  test('CI runs restart-gates right after verifying the runtime image', () => {
    const workflow = readFileSync(join(repositoryRoot, '.github', 'workflows', 'ci.yml'), 'utf8')
    const verify = workflow.indexOf('run: node scripts/stack/stack.mjs verify --profile validate')
    const gates = workflow.indexOf('run: node scripts/stack/stack.mjs restart-gates')
    assert.ok(verify > -1 && gates > verify)
    assert.equal(workflow.slice(verify, gates).match(/- name:/g)?.length, 1)
  })
})

describe('verify public surface checks', () => {
  const source = readFileSync(join(repositoryRoot, 'scripts', 'stack', 'stack.mjs'), 'utf8')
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
    assert.match(checkBody('worker is running and healthy'), /'running healthy'/)
    assert.match(checkBody('migrate, web, and worker run the same image digest'), /\["worker"\]/)
    assert.match(checkBody('web and worker mount /imports read-only'), /RW === false/)
  })

  test('verify checks the cache mount against the active profile cache volume', () => {
    assert.match(verifyBody, /const \{ [^}]*\bcacheVolume\b[^}]*\} = activeProfile/)
    const mounts = checkBody('web and worker mount /imports read-only; only the worker mounts the catalog cache')
    assert.match(mounts, /mount\.Name === cacheVolume\)/)
    assert.doesNotMatch(mounts, /CACHE_VOLUME\b/)
  })

  test('verify requires the worker scheduler to have a current check-in', () => {
    const body = checkBody('worker scheduler has a current check-in in qrtz_scheduler_state')
    assert.match(body, /WORKER_CHECKIN_SQL/)
    assert.match(body, /current >= 1/)
    assert.match(WORKER_CHECKIN_SQL, /FROM grimoire_operations\.qrtz_scheduler_state/)
    assert.match(WORKER_CHECKIN_SQL, /sched_name = 'grimoire'/)
    assert.match(WORKER_CHECKIN_SQL, /last_checkin_time \+ checkin_interval \* 10000 \+ 75000000/)
    assert.match(WORKER_CHECKIN_SQL, />= \(extract\(epoch FROM clock_timestamp\(\)\) \* 10000000\)::bigint \+ 621355968000000000/)
  })

  test('the public document check requires the catalog and collection operations', () => {
    const openapi = checkBody('GET /api/openapi')
    assert.match(openapi, /paths\.includes\('\/api\/v1\/catalog\/mtg\/cards'\)/)
    assert.match(openapi, /paths\.includes\('\/api\/v1\/cards'\) && paths\.includes\('\/api\/v1\/cards\/\{id\}'\)/)
  })

  test('verify runs the feature checks between the response-header checks and the health check', () => {
    const feature = verifyBody.indexOf('for (const { name, run } of featureChecks)')
    assert.notEqual(feature, -1, 'verify does not run the feature checks')
    assert.ok(verifyBody.indexOf("await check('account responses forbid framing and caching'") < feature)
    assert.ok(feature < verifyBody.indexOf("await check('GET /api/health answers the fixed body'"))
    assert.match(verifyBody, /collectFeatureChecks\(await loadCheckModules\(\), \{ baseUrl, fetch, expect, psql \}\)/)
    assert.doesNotMatch(verifyBody, /PROBES|GATE_SQL/)
  })

  test('verify fails a check whose name an earlier check already took', () => {
    const helper = verifyBody.slice(verifyBody.indexOf('const check = async'), verifyBody.indexOf('const expect ='))
    assert.match(helper, /if \(results\.some\(\(result\) => result\.name === name\)\) \{\s+results\.push\(\{ name, ok: false \}\)/)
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
  const stackScript = join(repositoryRoot, 'scripts', 'stack', 'stack.mjs')
  const skip = process.platform === 'win32'

  // `stop` runs `compose down` once, against the profile's project, and never asks it to
  // delete a volume. A stand-in `docker` first on PATH records each call's arguments and
  // the profile variables it received, so no real Docker runs.
  const runStop = (args, extraEnv = {}) => {
    const directory = mkdtempSync(join(tmpdir(), 'grimoire-stack-stop-'))
    try {
      const log = join(directory, 'docker-calls.log')
      const fakeDocker = join(directory, 'docker')
      const recordEnv = Object.keys(PROFILE_VARIABLES)
        .map((name) => `printf 'env:${name}=%s\\n' "\${${name}-<unset>}" >> "$GRIMOIRE_TEST_DOCKER_LOG"\n`)
        .join('')
      writeFileSync(
        fakeDocker,
        '#!/bin/sh\nprintf \'%s\\n\' "$@" >> "$GRIMOIRE_TEST_DOCKER_LOG"\n' +
          recordEnv +
          'printf \'%s\\n\' "--end-of-call--" >> "$GRIMOIRE_TEST_DOCKER_LOG"\n',
      )
      chmodSync(fakeDocker, 0o755)
      const env = {
        ...process.env,
        PATH: `${directory}${delimiter}${process.env.PATH ?? ''}`,
        GRIMOIRE_TEST_DOCKER_LOG: log,
        [VALIDATE_LOCK_DIRECTORY_VARIABLE]: join(directory, 'validate.lock'),
      }
      for (const name of [...Object.keys(PROFILE_VARIABLES), PROFILE_MARKER, VALIDATE_LOCK_VARIABLE]) {
        delete env[name]
      }
      const result = spawnSync(process.execPath, [stackScript, 'stop', ...args], {
        cwd: repositoryRoot,
        encoding: 'utf8',
        env: { ...env, ...extraEnv },
      })
      const calls = existsSync(log)
        ? readFileSync(log, 'utf8')
            .split('--end-of-call--\n')
            .filter((call) => call.length > 0)
            .map((call) => {
              const lines = call.trimEnd().split('\n')
              return {
                args: lines.filter((line) => !line.startsWith('env:')),
                env: Object.fromEntries(
                  lines.filter((line) => line.startsWith('env:')).map((line) => line.slice(4).split(/=(.*)/s).slice(0, 2)),
                ),
              }
            })
        : []
      return { result, calls }
    } finally {
      rmSync(directory, { recursive: true, force: true })
    }
  }

  const assertDownWithoutVolumes = (args) => {
    assert.equal(args[0], 'compose')
    assert.ok(args.includes('down'), `stop did not run compose down: ${args.join(' ')}`)
    for (const flag of ['--volumes', '-v', '--rmi']) {
      assert.equal(args.includes(flag), false, `stop passed ${flag}: ${args.join(' ')}`)
    }
    assert.equal(
      args.some((arg) => /^-[a-z]*v[a-z]*$/.test(arg)),
      false,
      `stop passed a short volume flag: ${args.join(' ')}`,
    )
  }

  test('stop runs compose down for the app project without --volumes or -v', { skip }, () => {
    const { result, calls } = runStop([])
    assert.equal(result.status, 0, result.stderr)
    assert.equal(calls.length, 1, `expected one docker call, got ${JSON.stringify(calls)}`)
    assert.equal(calls[0].args[calls[0].args.indexOf('--project-name') + 1], PROJECT)
    assertDownWithoutVolumes(calls[0].args)
  })

  test('the compose call alone receives the profile variables', { skip }, () => {
    const { result, calls } = runStop([])
    assert.equal(result.status, 0, result.stderr)
    assert.deepEqual(calls[0].env, profileEnvironment(APP))
  })

  test('stop --profile validate stops grimoire-validate with its own variables', { skip }, () => {
    const { result, calls } = runStop(['--profile', 'validate'])
    assert.equal(result.status, 0, result.stderr)
    assert.equal(calls.length, 1)
    assert.equal(calls[0].args[calls[0].args.indexOf('--project-name') + 1], 'grimoire-validate')
    assert.deepEqual(calls[0].env, profileEnvironment(VALIDATE_PROFILE))
    assertDownWithoutVolumes(calls[0].args)
  })

  test('a nested stack.mjs accepts the variables a parent set for the same profile', { skip }, () => {
    const inherited = { ...profileEnvironment(VALIDATE_PROFILE), [PROFILE_MARKER]: 'validate' }
    const same = runStop(['--profile', 'validate'], inherited)
    assert.equal(same.result.status, 0, same.result.stderr)
    const other = runStop([], inherited)
    assert.notEqual(other.result.status, 0)
    assert.match(other.result.stderr, /unset GRIMOIRE_/)
    assert.equal(other.calls.length, 0)
  })
})

describe('catalog-sync and jobs', () => {
  const stackScript = join(repositoryRoot, 'scripts', 'stack', 'stack.mjs')
  const source = readFileSync(stackScript, 'utf8')
  const bodyStart = source.indexOf('export function oneShot(')
  const oneShotBody = source.slice(bodyStart, source.indexOf('\n}\n', bodyStart))

  // One-shot web containers like catalog-bootstrap's, with the mode's own arguments after
  // the mode.
  test('run a removed one-shot web container in their mode', () => {
    assert.deepEqual(oneShotComposeArgs('catalog-sync', []), ['run', '--rm', 'web', 'catalog-sync'])
    assert.deepEqual(oneShotComposeArgs('catalog-sync', ['--force', '--from-file', '/imports/cards.json']), [
      'run',
      '--rm',
      'web',
      'catalog-sync',
      '--force',
      '--from-file',
      '/imports/cards.json',
    ])
    assert.deepEqual(oneShotComposeArgs('jobs', ['run-schedule', 'daily-signal']), [
      'run',
      '--rm',
      'web',
      'jobs',
      'run-schedule',
      'daily-signal',
    ])
    assert.deepEqual(oneShotComposeArgs('jobs', ['retry', '7']), ['run', '--rm', 'web', 'jobs', 'retry', '7'])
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

  test('a JSON report run streams into a file with -T and the profile environment', () => {
    const streams = oneShotBody.indexOf('runToJsonReport(')
    assert.ok(streams > oneShotBody.indexOf('ensureImportDirectory()'))
    assert.match(
      oneShotBody,
      /runToJsonReport\(\s*'docker',\s*\[\.\.\.composeBase\(activeProfile\), \.\.\.oneShotComposeArgs\(mode, forward, \{ captureStdout: true \}\)\],\s*jsonPath,/,
    )
    assert.match(oneShotBody, /env: \{ \.\.\.childEnvironment\(\), \.\.\.profileEnvironment\(activeProfile\) \}/)
    assert.match(oneShotBody, /process\.exitCode = runToJsonReport\(/)
    // captureStdout is what adds -T, so the container's stdout is never a terminal.
    assert.ok(oneShotComposeArgs('playtest-coverage', [], { captureStdout: true }).includes('-T'))
  })

  test('package.json offers both and usage names every subcommand', () => {
    const manifest = JSON.parse(readFileSync(join(repositoryRoot, 'package.json'), 'utf8'))
    assert.equal(manifest.scripts['catalog:sync'], 'node scripts/stack/stack.mjs catalog-sync')
    assert.equal(manifest.scripts.jobs, 'node scripts/stack/stack.mjs jobs')
    assert.match(usage, /catalog-sync \[--force\] \[--from-file <path>\] \[--sets-from-file <path>\] \[--no-build\]/)
    assert.match(usage, /jobs list \[--queue <queue>\] \[--state <state>\] \| retry <id> \| cancel <id> \| run-schedule <name> \[--no-build\]/)
  })

  test('main dispatches both to the one-shot run', () => {
    const mainStart = source.indexOf('export async function main(')
    const mainBody = source.slice(mainStart, source.indexOf('\n}\n', mainStart))
    assert.match(
      mainBody,
      /case 'catalog-sync':\n\s+case 'jobs':\n\s+case 'rules-ingest':\n\s+case 'banlist-ingest':\n\s+case 'playtest-coverage':\n\s+return oneShot\(command, \{ forward, noBuild, jsonPath \}\)/,
    )
  })
})

describe('playtest commands', () => {
  test('rules-ingest and banlist-ingest forward their own arguments to a one-shot web container', () => {
    const rules = parseArguments(['rules-ingest', '--file', 'rules.txt', '--rules-version', '2026-11-14', '--no-build', '--profile', 'validate'])
    assert.equal(rules.profile, VALIDATE_PROFILE)
    assert.equal(rules.noBuild, true)
    assert.equal(rules.profileError, null)
    assert.deepEqual(rules.forward, ['--file', 'rules.txt', '--rules-version', '2026-11-14'])
    assert.equal(rules.jsonPath, undefined)
    assert.deepEqual(oneShotComposeArgs('rules-ingest', rules.forward), [
      'run',
      '--rm',
      'web',
      'rules-ingest',
      '--file',
      'rules.txt',
      '--rules-version',
      '2026-11-14',
    ])
    assert.deepEqual(parseArguments(['banlist-ingest', '--file=banlist.json']).forward, ['--file=banlist.json'])
    assert.deepEqual(oneShotComposeArgs('banlist-ingest', ['--file', 'banlist.json']), ['run', '--rm', 'web', 'banlist-ingest', '--file', 'banlist.json'])
  })

  test('playtest-coverage keeps --json for the host and forwards a bare --json', () => {
    const coverage = parseArguments(['playtest-coverage', '--commander-catalog', '--json', '.tmp/coverage.json', '--no-build'])
    assert.equal(coverage.profileError, null)
    assert.equal(coverage.jsonPath, '.tmp/coverage.json')
    assert.deepEqual(coverage.forward, ['--commander-catalog', '--json'])
    assert.deepEqual(parseArguments(['playtest-coverage', '--json=out.json']).forward, ['--json'])
    assert.equal(parseArguments(['playtest-coverage', '--commander-catalog']).jsonPath, undefined)
    assert.deepEqual(oneShotComposeArgs('playtest-coverage', coverage.forward, { captureStdout: true }), [
      'run',
      '--rm',
      '-T',
      'web',
      'playtest-coverage',
      '--commander-catalog',
      '--json',
    ])
    assert.match(parseArguments(['playtest-coverage', '--json']).profileError, /--json needs a host path/)
    assert.match(parseArguments(['playtest-coverage', '--json', '--commander-catalog']).profileError, /--json needs a host path/)
    assert.match(parseArguments(['playtest-coverage', '--json', 'a.json', '--json=b.json']).profileError, /--json may appear once/)
    // Only the coverage command owns --json; the ingest commands forward it unchanged.
    assert.deepEqual(parseArguments(['rules-ingest', '--json', 'x']).forward, ['--json', 'x'])
    assert.deepEqual(takeJsonPath(['--a', '--json', 'p', '--b']), { rest: ['--a', '--json', '--b'], jsonPath: 'p', error: null })
  })

  test('the JSON report is kept only for a successful run that printed JSON', (t) => {
    const errors = t.mock.method(console, 'error', () => {})
    const files = new Map()
    const renames = []
    const removed = []
    const printed = []
    const io = {
      read: (path) => files.get(path),
      append: (path, text) => files.set(path, files.get(path) + text),
      rename: (from, to) => renames.push({ from, to, text: files.get(from) }),
      remove: (path) => removed.push(path),
      print: (text) => printed.push(text),
    }
    files.set('/caller/out/report.json.1.tmp', '{"ok":true}')
    assert.equal(finishJsonReport('/caller/out/report.json', '/caller/out/report.json.1.tmp', 0, io), 0)
    assert.deepEqual(renames, [{ from: '/caller/out/report.json.1.tmp', to: '/caller/out/report.json', text: '{"ok":true}\n' }])
    assert.deepEqual(removed, [])
    assert.match(errors.mock.calls.at(-1).arguments[0], /^report written to \/caller\/out\/report\.json$/)

    files.set('/t.tmp', 'unavailable')
    assert.equal(finishJsonReport('/target', '/t.tmp', 3, io), 3)
    assert.deepEqual(printed, ['unavailable'])
    assert.equal(finishJsonReport('/target', '/t.tmp', null, io), 1)

    files.set('/t.tmp', 'not json')
    assert.equal(finishJsonReport('/target', '/t.tmp', 0, io), 1)
    assert.match(errors.mock.calls.at(-1).arguments[0], /^the report was not JSON; no file was written$/)
    assert.equal(renames.length, 1)
    assert.deepEqual(removed, ['/t.tmp', '/t.tmp', '/t.tmp'])
  })

  test('a report that cannot be written exits 1 and removes the temporary file', (t) => {
    const errors = t.mock.method(console, 'error', () => {})
    const removed = []
    const failing = {
      read: () => '{}',
      append: () => {},
      rename: () => {
        throw Object.assign(new Error('is a directory'), { code: 'EISDIR' })
      },
      remove: (path) => removed.push(path),
      print: () => {},
    }
    assert.equal(finishJsonReport('/caller/out', '/caller/out.1.tmp', 0, failing), 1)
    assert.deepEqual(removed, ['/caller/out.1.tmp'])
    assert.equal(errors.mock.calls.at(-1).arguments[0], 'the report could not be written to /caller/out: EISDIR')
  })

  test('a report larger than any capture buffer is streamed to the file whole', (t) => {
    t.mock.method(console, 'error', () => {})
    const dir = mkdtempSync(join(tmpdir(), 'grimoire-json-report-'))
    t.after(() => rmSync(dir, { recursive: true, force: true }))
    // 80 strings of 1 MiB each: a valid JSON document of a little over 80 MiB, with no final LF.
    const script = "const s = JSON.stringify('x'.repeat(1048576)); process.stdout.write('['); for (let i = 0; i < 80; i++) process.stdout.write((i ? ',' : '') + s); process.stdout.write(']')"
    const status = runToJsonReport(process.execPath, ['-e', script], 'nested/report.json', { env: process.env, cwd: dir })
    assert.equal(status, 0)
    const item = JSON.stringify('x'.repeat(1048576))
    const expected = createHash('sha256')
    expected.update('[')
    for (let i = 0; i < 80; i++) {
      expected.update((i ? ',' : '') + item)
    }
    expected.update(']\n')
    const written = readFileSync(join(dir, 'nested', 'report.json'))
    assert.ok(written.length > 80 * 1024 * 1024)
    assert.equal(createHash('sha256').update(written).digest('hex'), expected.digest('hex'))
    assert.deepEqual(readdirSync(join(dir, 'nested')), ['report.json'])
  })

  test('a spawn error closes and removes the temporary file and is rethrown', (t) => {
    const dir = mkdtempSync(join(tmpdir(), 'grimoire-json-report-'))
    t.after(() => rmSync(dir, { recursive: true, force: true }))
    const closed = []
    const failures = [
      () => ({ error: Object.assign(new Error('spawn docker ENOENT'), { code: 'ENOENT' }) }),
      () => {
        throw Object.assign(new Error('invalid argument'), { code: 'ERR_INVALID_ARG_VALUE' })
      },
    ]
    for (const spawn of failures) {
      assert.throws(
        () => runToJsonReport('docker', [], 'report.json', { env: process.env, cwd: dir, spawn, close: (fd) => closed.push(closeSync(fd)) }),
        /ENOENT|invalid argument/,
      )
      assert.deepEqual(readdirSync(dir), [])
    }
    assert.equal(closed.length, 2)
  })

  test('a temporary file that cannot be opened exits 1 and runs nothing', (t) => {
    const errors = t.mock.method(console, 'error', () => {})
    const spawned = []
    const status = runToJsonReport('docker', [], 'report.json', {
      cwd: '/caller',
      mkdir: () => {},
      open: () => {
        throw Object.assign(new Error('permission denied'), { code: 'EACCES' })
      },
      spawn: (...args) => spawned.push(args),
    })
    assert.equal(status, 1)
    assert.deepEqual(spawned, [])
    assert.equal(errors.mock.calls.at(-1).arguments[0], 'the report could not be written to /caller/report.json: EACCES')
  })

  test('a report whose directory cannot be created exits 1 and runs nothing', (t) => {
    const errors = t.mock.method(console, 'error', () => {})
    const dir = mkdtempSync(join(tmpdir(), 'grimoire-json-report-'))
    t.after(() => rmSync(dir, { recursive: true, force: true }))
    writeFileSync(join(dir, 'blocker'), '')
    const spawned = []
    const status = runToJsonReport('docker', ['compose'], 'blocker/sub/report.json', {
      env: process.env,
      cwd: dir,
      spawn: (...args) => spawned.push(args),
    })
    assert.equal(status, 1)
    assert.deepEqual(spawned, [])
    assert.match(errors.mock.calls.at(-1).arguments[0], /^the report could not be written to .*blocker\/sub\/report\.json: ENOTDIR$/)
  })

  test('the configuration check keeps one web instance and the worker in worker mode', () => {
    assert.deepEqual(checkTopology(composeConfig()), [])

    const scaled = composeConfig()
    scaled.services.web.scale = 2
    assert.match(checkComposeConfig(scaled).join('\n'), /service web declares scale 2/)

    const replicated = composeConfig()
    replicated.services.web.deploy = { replicas: 3 }
    assert.match(checkComposeConfig(replicated).join('\n'), /service web declares deploy\.replicas 3/)

    const single = composeConfig()
    single.services.web.deploy = { replicas: 1 }
    assert.deepEqual(checkTopology(single), [])

    const workerAsWeb = composeConfig()
    workerAsWeb.services.worker.command = ['web']
    assert.match(checkComposeConfig(workerAsWeb).join('\n'), /service worker runs \["web"\], expected only the worker mode/)
  })

  test('package.json offers the three commands and usage names them', () => {
    const manifest = JSON.parse(readFileSync(join(repositoryRoot, 'package.json'), 'utf8'))
    assert.equal(manifest.scripts['rules:ingest'], 'node scripts/stack/stack.mjs rules-ingest')
    assert.equal(manifest.scripts['banlist:ingest'], 'node scripts/stack/stack.mjs banlist-ingest')
    assert.equal(manifest.scripts['playtest:coverage'], 'node scripts/stack/stack.mjs playtest-coverage')
    assert.match(usage, /rules-ingest \(--file <name> \| --url <https-url>\) \[--rules-version <v>\] \[--effective-date <yyyy-mm-dd>\]/)
    assert.match(usage, /banlist-ingest --file <name>/)
    assert.match(usage, /playtest-coverage .*--commander-catalog\)/)
  })

  test('web resolves Playtesting:ImportDirectory to the read-only /imports mount', () => {
    for (const config of [composeConfig(), validateConfig()]) {
      assert.equal(config.services.web.environment.Playtesting__ImportDirectory, '/imports')
      assert.equal(config.services.worker.environment.Playtesting__ImportDirectory, undefined)
    }
    const composeFile = readFileSync(join(repositoryRoot, 'compose.yml'), 'utf8')
    assert.equal(composeFile.match(/Playtesting__ImportDirectory: \/imports/g)?.length, 1)
  })
})

describe('catalog-bootstrap', () => {
  const stackScript = join(repositoryRoot, 'scripts', 'stack', 'stack.mjs')
  const source = readFileSync(stackScript, 'utf8')
  const bodyStart = source.indexOf('export function catalogBootstrap(')
  const bootstrapBody = source.slice(bodyStart, source.indexOf('\n}\n', bodyStart))

  // A one-shot web container reading the image's seed copy, with no published port and no
  // cache volume, forwarding only --force.
  test('runs a removed one-shot web container in catalog-bootstrap mode', () => {
    assert.deepEqual(catalogBootstrapComposeArgs({ force: false }), ['run', '--rm', 'web', 'catalog-bootstrap'])
    assert.deepEqual(catalogBootstrapComposeArgs({ force: true }), [
      'run',
      '--rm',
      'web',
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

  test('the web service it runs carries the import mount and no cache volume', () => {
    const web = composeConfig().services['web']
    assert.equal(importMount('web', composeConfig())?.read_only, true)
    assert.equal(
      (web.volumes ?? []).some((mount) => mount.source === CACHE_VOLUME_KEY),
      false,
      'web must not mount the catalog cache',
    )
    assert.equal(web.environment.Catalog__CacheDirectory, undefined)
  })

  test('package.json offers it and usage names --force', () => {
    const manifest = JSON.parse(readFileSync(join(repositoryRoot, 'package.json'), 'utf8'))
    assert.equal(manifest.scripts['catalog:bootstrap'], 'node scripts/stack/stack.mjs catalog-bootstrap')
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
    const ignore = readFileSync(join(repositoryRoot, '.dockerignore'), 'utf8').split('\n')
    assert.ok(ignore.includes('!src/catalog-seed/mtg'), 'the build context must include the seed bundle')
    assert.equal(ignore.includes('!src/catalog-seed'), false, 'only the seed bundle may enter the build context')
    assert.ok(
      ignore.includes('!scripts/rules-coverage/data/capability-taxonomy.json'),
      'the build context must include the capability taxonomy the server embeds',
    )
    assert.equal(ignore.includes('!scripts'), false, 'only the taxonomy file may enter the build context from scripts')
    const dockerfile = readFileSync(join(repositoryRoot, 'Dockerfile'), 'utf8')
    assert.match(dockerfile, new RegExp(`^COPY src/catalog-seed/mtg \\./catalog-seed/mtg$`, 'm'))
    assert.match(dockerfile, /^COPY scripts\/rules-coverage\/data\/capability-taxonomy\.json scripts\/rules-coverage\/data\/$/m)
    assert.equal(SEED_IMAGE_DIRECTORY, '/app/catalog-seed/mtg')
    assert.ok(existsSync(join(repositoryRoot, SEED_DIRECTORY, SEED_MANIFEST)))
    const verifyStart = source.indexOf('export async function verify(')
    const verifyBody = source.slice(verifyStart, source.indexOf('\n}\n', verifyStart))
    assert.match(verifyBody, /the image carries the committed catalog seed bundle/)
    assert.match(
      verifyBody,
      /compareSeedBundles\(committed, parseSha256Listing\(execWeb\(SEED_IMAGE_HASH_SCRIPT\)\)\)/,
      'verify must compare every seed file by SHA-256',
    )
    assert.equal(SEED_IMAGE_HASH_SCRIPT, 'cd /app/catalog-seed/mtg && find . -type f -exec sha256sum {} +')
    assert.deepEqual([...hashSeedDirectory(join(repositoryRoot, SEED_DIRECTORY)).keys()].sort(), [
      'default_cards_seed.json.gz',
      SEED_MANIFEST,
      'rules_support_manifest.jsonl',
      'sets_seed.json',
      'symbology_seed.json',
    ])
  })
})

describe('seed bundle comparison', () => {
  const writeBundle = (files) => {
    const directory = mkdtempSync(join(tmpdir(), 'grimoire-seed-'))
    for (const [path, content] of Object.entries(files)) {
      mkdirSync(dirname(join(directory, path)), { recursive: true })
      writeFileSync(join(directory, path), content)
    }
    return directory
  }
  const committedFiles = {
    'manifest.json': '{"version":1}\n',
    'nested/cards.json.gz': Buffer.from([0x1f, 0x8b, 0x08, 0x00]),
  }
  // What busybox `sha256sum` prints inside the image for a directory's files.
  const imageListing = (files) => {
    const directory = writeBundle(files)
    try {
      return [...hashSeedDirectory(directory)].map(([path, hash]) => `${hash}  ./${path}`).join('\n')
    } finally {
      rmSync(directory, { recursive: true, force: true })
    }
  }
  const committed = () => {
    const directory = writeBundle(committedFiles)
    try {
      return hashSeedDirectory(directory)
    } finally {
      rmSync(directory, { recursive: true, force: true })
    }
  }

  test('local files .dockerignore re-excludes are not compared', () => {
    const directory = writeBundle({
      ...committedFiles,
      '.DS_Store': 'finder',
      'nested/.DS_Store': 'finder',
      '.env': 'SECRET=1',
      'nested/.env.local': 'SECRET=2',
    })
    try {
      const hashes = hashSeedDirectory(directory)
      assert.deepEqual([...hashes.keys()].sort(), ['manifest.json', 'nested/cards.json.gz'])
      assert.deepEqual(compareSeedBundles(hashes, parseSha256Listing(imageListing(committedFiles))), [])
    } finally {
      rmSync(directory, { recursive: true, force: true })
    }
  })

  test('a byte-identical image copy matches', () => {
    const hashes = committed()
    assert.deepEqual([...hashes.keys()].sort(), ['manifest.json', 'nested/cards.json.gz'])
    assert.ok([...hashes.values()].every((hash) => /^[0-9a-f]{64}$/.test(hash)))
    assert.deepEqual(compareSeedBundles(hashes, parseSha256Listing(imageListing(committedFiles))), [])
  })

  test('one changed byte in a non-manifest file is a mismatch that names the file', () => {
    const changed = { ...committedFiles, 'nested/cards.json.gz': Buffer.from([0x1f, 0x8b, 0x08, 0x01]) }
    const problems = compareSeedBundles(committed(), parseSha256Listing(imageListing(changed)))
    assert.equal(problems.length, 1, problems.join('; '))
    assert.match(problems[0], /^nested\/cards\.json\.gz differs \(sha256 [0-9a-f]{64} in the image, [0-9a-f]{64} committed\)$/)
  })

  test('a missing or an extra file is a mismatch', () => {
    const { 'nested/cards.json.gz': _omitted, ...missing } = committedFiles
    assert.deepEqual(compareSeedBundles(committed(), parseSha256Listing(imageListing(missing))), [
      'nested/cards.json.gz is missing from the image',
    ])
    assert.deepEqual(
      compareSeedBundles(committed(), parseSha256Listing(imageListing({ ...committedFiles, 'extra.json': '{}' }))),
      ['extra.json is in the image but not committed'],
    )
  })

  test('an empty committed bundle or an unreadable listing never passes', () => {
    assert.deepEqual(compareSeedBundles(new Map(), new Map()), ['the committed seed bundle has no files'])
    assert.throws(() => parseSha256Listing('not-a-hash  ./manifest.json'), /unreadable sha256sum line/)
  })
})

// Scenario "Reject generated drift": each generated-contract check fails and names the stale
// artifact when one byte changes. Both checks run against scratch copies; the checked-in
// contracts are only read.
describe('generated contract drift', () => {
  const frontend = join(repositoryRoot, 'src', 'frontend')
  const openapiDirectory = join(repositoryRoot, 'src', 'backend', 'Grimoire.Server', 'openapi')
  const appDocument = join(openapiDirectory, 'grimoire.json')
  const publicDocument = join(openapiDirectory, 'grimoire-public.json')
  const browserContract = join(frontend, 'src', 'api', 'generated', 'schema.ts')
  const snapshot = () => [appDocument, publicDocument, browserContract].map((path) => readFileSync(path))
  /** A copy of `buffer` with the byte at `marker`'s first occurrence plus `offset` set to `byte`. */
  const changeOneByte = (buffer, marker, offset, byte) => {
    const at = buffer.indexOf(marker)
    assert.ok(at > -1, `no ${marker} to change`)
    const copy = Buffer.from(buffer)
    assert.notEqual(copy[at + offset], byte.charCodeAt(0))
    copy[at + offset] = byte.charCodeAt(0)
    return copy
  }
  const withScratch = (prefix, body) => {
    const directory = mkdtempSync(join(tmpdir(), prefix))
    const before = snapshot()
    try {
      return body(directory)
    } finally {
      rmSync(directory, { recursive: true, force: true })
      assert.deepEqual(snapshot(), before, 'the checked-in contracts are unchanged')
    }
  }

  describe('browser contract (src/frontend/scripts/contract.mjs check)', () => {
    // A scratch frontend root: a copy of the script, the checked-in schema.ts, and a link to
    // the installed dependencies. The script resolves its output file from its own location.
    const runCheck = ({ schema, document } = {}) =>
      withScratch('grimoire-contract-check-', (root) => {
        mkdirSync(join(root, 'scripts'))
        writeFileSync(join(root, 'scripts', 'contract.mjs'), readFileSync(join(frontend, 'scripts', 'contract.mjs')))
        mkdirSync(join(root, 'src', 'api', 'generated'), { recursive: true })
        writeFileSync(join(root, 'src', 'api', 'generated', 'schema.ts'), schema ?? readFileSync(browserContract))
        symlinkSync(join(frontend, 'node_modules'), join(root, 'node_modules'), 'dir')
        let documentPath = appDocument
        if (document) {
          documentPath = join(root, 'grimoire.json')
          writeFileSync(documentPath, document)
        }
        return spawnSync(process.execPath, [join(root, 'scripts', 'contract.mjs'), 'check'], {
          cwd: root,
          encoding: 'utf8',
          env: { ...process.env, GRIMOIRE_OPENAPI_DOCUMENT: documentPath },
        })
      })

    test('the installed generator is present', () => {
      assert.ok(
        existsSync(join(frontend, 'node_modules', 'openapi-typescript', 'package.json')),
        'run pnpm install first: the drift check needs openapi-typescript',
      )
    })

    test('an unchanged scratch copy passes', () => {
      const result = runCheck()
      assert.equal(result.status, 0, result.stderr)
      assert.match(result.stdout, /^Browser contract matches /)
    })

    test('one changed byte in the checked-in schema.ts fails and names it', () => {
      const result = runCheck({ schema: changeOneByte(readFileSync(browserContract), 'export interface paths', 7, 'J') })
      assert.equal(result.status, 1, result.stdout)
      assert.match(result.stderr, /^Browser contract drift: src\/api\/generated\/schema\.ts does not match /)
      assert.match(result.stderr, /contract:generate/)
    })

    test('one changed byte in the OpenAPI document makes the committed schema.ts stale and names it', () => {
      const result = runCheck({ document: changeOneByte(readFileSync(appDocument), '"/health/', 4, '1') })
      assert.equal(result.status, 1, result.stdout)
      assert.match(result.stderr, /^Browser contract drift: src\/api\/generated\/schema\.ts does not match \S*grimoire\.json\. /)
    })
  })

  describe('OpenAPI documents (GrimoireCheckOpenApiDocument in Grimoire.Server.csproj)', () => {
    const dotnet = spawnSync('dotnet', ['--version'], { encoding: 'utf8' })
    // CI installs the SDK for this job, so a missing SDK there fails instead of skipping.
    const skip = dotnet.status === 0 || process.env.CI ? false : 'the dotnet SDK is not on PATH'
    const project = join(repositoryRoot, 'src', 'backend', 'Grimoire.Server', 'Grimoire.Server.csproj')
    // Runs only the drift target. The generated directory holds byte copies of the checked-in
    // documents (what a clean build generates), and the checked-in paths point at scratch
    // copies, so neither the real documents nor obj/ is written.
    const runServer = ({ target, publicCopy } = {}) =>
      withScratch('grimoire-openapi-check-', (root) => {
        mkdirSync(join(root, 'generated'))
        writeFileSync(join(root, 'generated', 'grimoire.json'), readFileSync(appDocument))
        writeFileSync(join(root, 'generated', 'grimoire_public.json'), readFileSync(publicDocument))
        writeFileSync(join(root, 'grimoire.json'), target ?? readFileSync(appDocument))
        writeFileSync(join(root, 'grimoire-public.json'), publicCopy ?? readFileSync(publicDocument))
        return spawnSync(
          'dotnet',
          [
            'msbuild',
            project,
            '-nologo',
            '-nodeReuse:false',
            '-t:GrimoireCheckOpenApiDocument',
            '-p:OpenApiGenerateDocuments=true',
            '-p:UpdateOpenApiDocument=false',
            `-p:OpenApiDocumentsDirectory=${join(root, 'generated')}`,
            `-p:GrimoireCheckedInOpenApiDocument=${join(root, 'grimoire.json')}`,
            `-p:GrimoireCheckedInPublicOpenApiDocument=${join(root, 'grimoire-public.json')}`,
          ],
          { cwd: repositoryRoot, encoding: 'utf8' },
        )
      })

    test('identical documents pass', { skip }, () => {
      const result = runServer()
      assert.equal(result.status, 0, result.stdout + result.stderr)
    })

    test('one changed byte in grimoire.json fails and names it', { skip }, () => {
      const result = runServer({ target: changeOneByte(readFileSync(appDocument), '"/health/', 4, '1') })
      assert.equal(result.status, 1, result.stdout + result.stderr)
      assert.match(result.stdout, /error : OpenAPI drift: openapi\/grimoire\.json differs from the generated document/)
      assert.doesNotMatch(result.stdout, /grimoire-public\.json differs/)
    })

    test('one changed byte in grimoire-public.json fails and names it', { skip }, () => {
      const result = runServer({ publicCopy: changeOneByte(readFileSync(publicDocument), '"/api/', 2, 'q') })
      assert.equal(result.status, 1, result.stdout + result.stderr)
      assert.match(result.stdout, /error : OpenAPI drift: openapi\/grimoire-public\.json differs from the generated public document/)
      assert.doesNotMatch(result.stdout, /grimoire\.json differs/)
    })
  })
})

describe('feature check modules', () => {
  const writeModule = (directory, file, source) => writeFileSync(join(directory, file), source)
  const scratch = (t) => {
    const directory = mkdtempSync(join(tmpdir(), 'grimoire-stack-checks-'))
    t.after(() => rmSync(directory, { recursive: true, force: true }))
    return directory
  }
  const named = (...names) => `export function checks() { return ${JSON.stringify(names)}.map((name) => ({ name, run() {} })) }\n`

  test('the repository modules load in file-name order and name every check once', async () => {
    const modules = await loadCheckModules()
    assert.deepEqual(modules.map(({ file }) => file), ['analytics.mjs', 'catalog.mjs', 'collection.mjs'])
    const checks = collectFeatureChecks(modules, { baseUrl: '', fetch, expect() {}, psql() {} })
    assert.equal(checks.length, 7)
    assert.equal(new Set(checks.map(({ name }) => name)).size, 7)
    assert.ok(readdirSync(CHECKS_DIRECTORY).filter((file) => file.endsWith('.test.mjs')).length >= 3)
  })

  test('test files are skipped and modules load in ordinal order', async (t) => {
    const directory = scratch(t)
    // Ordinal order puts Z (0x5a) before _ (0x5f) before a (0x61); a locale order would not.
    writeModule(directory, 'a.mjs', named('a'))
    writeModule(directory, '_m.mjs', named('_m'))
    writeModule(directory, 'Z.mjs', named('Z'))
    writeModule(directory, 'a.test.mjs', 'throw new Error("a test file was loaded")\n')
    writeModule(directory, 'notes.txt', 'not a module\n')
    const modules = await loadCheckModules(directory)
    assert.deepEqual(modules.map(({ file }) => file), ['Z.mjs', '_m.mjs', 'a.mjs'])
    assert.deepEqual(collectFeatureChecks(modules, {}).map(({ name }) => name), ['Z', '_m', 'a'])
  })

  test('a module without a checks function fails and names the module', async (t) => {
    const directory = scratch(t)
    writeModule(directory, 'broken.mjs', 'export const checks = []\n')
    await assert.rejects(loadCheckModules(directory), /scripts\/stack\/checks\/broken\.mjs exports no checks function/)
  })

  test('a malformed check list fails and names the module', () => {
    const module = (checks) => [{ file: 'odd.mjs', module: { checks: () => checks } }]
    assert.throws(() => collectFeatureChecks(module('nope'), {}), /odd\.mjs answered no list of checks/)
    assert.throws(() => collectFeatureChecks(module([{ name: 'x' }]), {}), /odd\.mjs answered a check without a name and a run function/)
    assert.throws(() => collectFeatureChecks(module([{ name: '', run() {} }]), {}), /odd\.mjs answered a check without/)
  })

  test('two checks with one name fail and name both modules', async (t) => {
    const directory = scratch(t)
    writeModule(directory, 'one.mjs', named('shared name'))
    writeModule(directory, 'two.mjs', named('shared name'))
    assert.throws(
      () => collectFeatureChecks([{ file: 'one.mjs', module: { checks: () => [{ name: 'same', run() {} }, { name: 'same', run() {} }] } }], {}),
      /checks\/one\.mjs and scripts\/stack\/checks\/one\.mjs both name a check "same"/,
    )
    const modules = await loadCheckModules(directory)
    assert.throws(
      () => collectFeatureChecks(modules, {}),
      /checks\/one\.mjs and scripts\/stack\/checks\/two\.mjs both name a check "shared name"/,
    )
  })

  test('the shape-row check accepts exactly the expected rows', () => {
    assert.deepEqual(checkShapeRows('a|v1\nb|v2', { a: 'v1', b: 'v2' }), [])
    assert.deepEqual(checkShapeRows('a|v1', { a: 'v1', b: 'v2' }), ['no b shape row'])
    assert.deepEqual(checkShapeRows('a|v1|x', { a: 'v1' }), ['unexpected shape row "a|v1|x"'])
  })
})

describe('the validate-profile lock', () => {
  const LIVE = 101
  const SECOND = 202
  const CHILD = 303

  function lockDirectory(t) {
    const root = mkdtempSync(join(tmpdir(), 'grimoire-validate-lock-'))
    t.after(() => rmSync(root, { recursive: true, force: true }))
    return join(root, 'grimoire-validate-profile.lock')
  }

  const options = (lockDir, pid, alive, extra = {}) => ({ lockDir, env: {}, pid, worktree: `/worktrees/${pid}`, command: 'validate', alive, ...extra })

  test('a held lock refuses another command and names the holder', (t) => {
    const lockDir = lockDirectory(t)
    const first = acquireValidateLock(options(lockDir, LIVE, () => true))
    assert.equal(first.reentered, false)
    assert.throws(
      () => acquireValidateLock(options(lockDir, SECOND, (pid) => pid === LIVE, { command: 'reset' })),
      /grimoire-validate stack is in use by `validate` \(process 101\) in worktree \/worktrees\/101/,
    )
    first.release()
    assert.equal(existsSync(lockDir), false)
  })

  test('a second command in the same worktree is refused too', (t) => {
    const lockDir = lockDirectory(t)
    acquireValidateLock(options(lockDir, LIVE, () => true, { worktree: '/same' }))
    assert.throws(() => acquireValidateLock(options(lockDir, SECOND, () => true, { worktree: '/same' })), /in use by `validate` \(process 101\)/)
  })

  test('a stale lock is reclaimed once its holder and every registered process have ended', (t) => {
    const lockDir = lockDirectory(t)
    acquireValidateLock(options(lockDir, LIVE, () => true))
    const second = acquireValidateLock(options(lockDir, SECOND, (pid) => pid === SECOND))
    assert.equal(second.reentered, false)
    assert.equal(JSON.parse(readFileSync(join(lockDir, 'holder.json'), 'utf8')).pid, SECOND)
    assert.deepEqual(readdirSync(dirname(lockDir)), ['grimoire-validate-profile.lock'])
  })

  test('a child carrying the token proceeds and registers itself', (t) => {
    const lockDir = lockDirectory(t)
    const holder = acquireValidateLock(options(lockDir, LIVE, () => true))
    const child = acquireValidateLock(options(lockDir, CHILD, () => true, { env: { [VALIDATE_LOCK_VARIABLE]: holder.token }, command: 'validate-lane' }))
    assert.equal(child.reentered, true)
    assert.ok(existsSync(join(lockDir, 'pids', String(CHILD))))
    child.release()
    assert.equal(existsSync(join(lockDir, 'pids', String(CHILD))), false)
    assert.ok(existsSync(lockDir))
    assert.throws(
      () => acquireValidateLock(options(lockDir, SECOND, () => true, { env: { [VALIDATE_LOCK_VARIABLE]: 'not-the-token' } })),
      /in use by/,
    )
  })

  test('an orphaned registered child keeps the lock held after its holder ends', (t) => {
    const lockDir = lockDirectory(t)
    const holder = acquireValidateLock(options(lockDir, LIVE, () => true))
    acquireValidateLock(options(lockDir, CHILD, () => true, { env: { [VALIDATE_LOCK_VARIABLE]: holder.token } }))
    assert.throws(() => acquireValidateLock(options(lockDir, SECOND, (pid) => pid === CHILD)), /in use by `validate` \(process 101\)/)
  })

  test('the lock is released when the command fails, and children get the token meanwhile', async (t) => {
    const lockDir = lockDirectory(t)
    const lockOptions = { lockDir, env: {}, alive: () => true }
    let seen
    await assert.rejects(
      withValidateLock('verify', 'validate', () => {
        seen = childEnvironment()[VALIDATE_LOCK_VARIABLE]
        assert.ok(existsSync(lockDir))
        throw new Error('verify failed')
      }, lockOptions),
      /verify failed/,
    )
    assert.match(seen, /^[0-9a-f]{32}$/)
    assert.equal(existsSync(lockDir), false)
    assert.equal(childEnvironment()[VALIDATE_LOCK_VARIABLE], undefined)
  })

  test('every command that acts on the validate profile takes the lock, apart from status and logs', () => {
    const covered = ['validate', 'validate-lane', 'restart-gates', 'start', 'stop', 'reset', 'verify', 'catalog-bootstrap',
      'catalog-sync', 'jobs', 'rules-ingest', 'banlist-ingest', 'playtest-coverage']
    for (const command of covered) {
      assert.equal(commandTakesValidateLock(command, 'validate'), true, command)
      assert.equal(commandTakesValidateLock(command, 'app'), false, command)
    }
    for (const command of ['status', 'logs', 'unknown']) {
      assert.equal(commandTakesValidateLock(command, 'validate'), false, command)
    }
  })

  test('the lock lives in the common Git directory unless a test points it elsewhere', () => {
    assert.match(validateLockDirectory(repositoryRoot, {}), /grimoire-validate-profile\.lock$/)
    assert.doesNotMatch(validateLockDirectory(repositoryRoot, {}), /worktrees/)
    assert.equal(validateLockDirectory(repositoryRoot, { [VALIDATE_LOCK_DIRECTORY_VARIABLE]: '/scratch/lock' }), '/scratch/lock')
  })

  test('the app profile never takes the lock', async (t) => {
    const lockDir = lockDirectory(t)
    assert.equal(await withValidateLock('reset', 'app', () => existsSync(lockDir), { lockDir }), false)
  })
})
