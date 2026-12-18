import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join } from 'node:path'
import { describe, test } from 'node:test'
import { fileURLToPath } from 'node:url'

import {
  classify,
  HEAVY_JOBS,
  dockerignoreProblems,
  findLightReferences,
  HEAVY_CONDITION,
  HEAVY_INPUTS,
  isLightPath,
  isScannedSource,
  LIGHT_PATHS,
  main,
  readWorkflow,
  stripComments,
  workflowShapeProblems,
} from './affected-jobs.mjs'

const repositoryRoot = join(dirname(fileURLToPath(import.meta.url)), '..', '..')

describe('isLightPath', () => {
  for (const path of ['openspec/specs/x/spec.md', 'openspec/changes/a/write-set.json', 'docs/architecture.md', 'docs/design/design-system.md', 'README.md', 'AGENTS.md']) {
    test(`${path} is light`, () => assert.equal(isLightPath(path), true))
  }
  for (const path of ['openspec-x/a.md', 'docs/x.txt', 'docs/images/a.png', 'src/docs.md', 'src/README.md', 'src/ios/x.md', 'src/ios/App.swift', 'scripts/ios/a.mjs', '.github/workflows/ci.yml', 'pnpm-lock.yaml', 'Dockerfile', 'newfolder/a.md']) {
    test(`${path} is heavy`, () => assert.equal(isLightPath(path), false))
  }
})

test('the light paths are the three the guard looks for', () => {
  // The guard matches `openspec`, `docs`, and `.md` by name. Widening the light paths without
  // widening findLightReferences would let a heavy job read a light path unseen.
  assert.deepEqual(LIGHT_PATHS, { folders: ['openspec/'], markdownFolders: ['docs/'] })
})

describe('classify', () => {
  test('an empty list is heavy', () => assert.equal(classify([]).heavy, true))
  test('an all-light list is light', () => assert.deepEqual(classify(['openspec/a.md', 'docs/b.md', 'README.md']), { heavy: false, reason: 'only light paths changed' }))
  test('one heavy path makes it heavy and is named', () => {
    const result = classify(['openspec/a.md', 'src/backend/X.cs', 'docs/b.md'])
    assert.equal(result.heavy, true)
    assert.match(result.reason, /src\/backend\/X\.cs/u)
  })
})

/** Runs main with a stubbed git and a temporary GITHUB_OUTPUT; returns the output file and the log. */
function run(eventName, event, git) {
  const directory = mkdtempSync(join(tmpdir(), 'affected-jobs-'))
  try {
    const eventPath = join(directory, 'event.json')
    const outputPath = join(directory, 'output')
    writeFileSync(eventPath, JSON.stringify(event))
    writeFileSync(outputPath, '')
    const calls = []
    const log = []
    const code = main({
      env: { GITHUB_EVENT_NAME: eventName, GITHUB_EVENT_PATH: eventPath, GITHUB_SHA: 'head-sha', GITHUB_OUTPUT: outputPath },
      git: (args) => {
        calls.push(args)
        return git(args)
      },
      print: (line) => log.push(line),
    })
    return { code, output: readFileSync(outputPath, 'utf8'), calls, log }
  } finally {
    rmSync(directory, { recursive: true, force: true })
  }
}

const diffing = (paths) => (args) => (args[0] === 'diff' ? paths.map((path) => `${path}\0`).join('') : '')

describe('main', () => {
  test('a light-only push skips the heavy jobs', () => {
    const result = run('push', { before: 'before-sha' }, diffing(['openspec/a.md', 'docs/b.md']))
    assert.equal(result.code, 0)
    assert.equal(result.output, 'heavy=false\n')
    assert.deepEqual(result.calls, [
      ['fetch', '--no-tags', '--depth=1', 'origin', 'before-sha'],
      ['diff', '-z', '--no-renames', '--name-only', 'before-sha', 'head-sha'],
    ])
  })

  test('prints each path JSON-quoted, so a name cannot read as a workflow command', () => {
    const result = run('push', { before: 'before-sha' }, diffing(['openspec/a\n::error::x.md']))
    assert.ok(result.log.includes('  "openspec/a\\n::error::x.md"'))
  })

  test('a skip writes a step summary naming the before commit; a run of everything writes none', () => {
    const summaries = []
    const options = (eventName, before, paths) => ({
      env: { GITHUB_EVENT_NAME: eventName, GITHUB_EVENT_PATH: 'event.json', GITHUB_SHA: 'head-sha', GITHUB_OUTPUT: 'out', GITHUB_STEP_SUMMARY: 'summary' },
      read: () => JSON.stringify({ before }),
      write: (file, text) => {
        if (file === 'summary') summaries.push(text)
      },
      git: diffing(paths),
      print: () => {},
    })
    main(options('push', 'before-sha', ['docs/a.md']))
    assert.equal(summaries.length, 1)
    assert.match(summaries[0], /compared with `before-sha`\)\. This run tests no code\./u)
    main(options('push', 'before-sha', ['src/backend/X.cs']))
    assert.equal(summaries.length, 1)
  })

  test('names a heavy path JSON-quoted in the reason', () => {
    const result = run('push', { before: 'before-sha' }, diffing(['src/x\n::error::injected']))
    assert.equal(result.log.at(-1), 'heavy=true: "src/x\\n::error::injected" is not a light path')
  })

  test('a push with code runs everything', () => {
    assert.equal(run('push', { before: 'before-sha' }, diffing(['openspec/a.md', 'src/backend/X.cs'])).output, 'heavy=true\n')
  })

  test('a pull request diffs the merge commit against its first parent', () => {
    const result = run('pull_request', { pull_request: { base: { sha: 'stale' } } }, diffing(['docs/a.md']))
    assert.equal(result.output, 'heavy=false\n')
    assert.deepEqual(result.calls, [
      ['rev-parse', '--verify', '--quiet', 'head-sha^2'],
      ['diff', '-z', '--no-renames', '--name-only', 'head-sha^1', 'head-sha'],
    ])
  })

  test('a pull request whose checkout is not a merge commit runs everything', () => {
    const git = (args) => {
      if (args[0] === 'rev-parse') throw new Error('unknown revision')
      return 'docs/a.md\0'
    }
    const result = run('pull_request', {}, git)
    assert.equal(result.output, 'heavy=true\n')
    assert.match(result.log.at(-1), /not a merge commit/u)
  })

  test('a path is never trimmed', () => {
    assert.equal(run('push', { before: 'before-sha' }, diffing(['README.md '])).output, 'heavy=true\n')
  })

  test('a push event without a before key runs everything', () => {
    const result = run('push', {}, diffing(['docs/a.md']))
    assert.equal(result.output, 'heavy=true\n')
    assert.deepEqual(result.calls, [])
  })

  test('a failed output write still exits 0 and leaves the output unset', () => {
    const log = []
    const code = main({
      env: { GITHUB_EVENT_NAME: 'workflow_dispatch', GITHUB_OUTPUT: 'out' },
      write: () => {
        throw new Error('disk full')
      },
      print: (line) => log.push(line),
    })
    assert.equal(code, 0)
    assert.match(log.at(-1), /could not write GITHUB_OUTPUT: disk full/u)
  })

  test('a rename out of docs lists both paths and runs everything', () => {
    const git = (args) => {
      if (args[0] !== 'diff') return ''
      assert.ok(args.includes('--no-renames'))
      return 'docs/a.md\0src/frontend/a.md\0'
    }
    assert.equal(run('push', { before: 'before-sha' }, git).output, 'heavy=true\n')
  })

  test('a new branch runs everything without calling git', () => {
    const result = run('push', { before: '0000000000000000000000000000000000000000' }, diffing(['docs/a.md']))
    assert.equal(result.output, 'heavy=true\n')
    assert.deepEqual(result.calls, [])
  })

  test('a failed fetch runs everything', () => {
    const git = (args) => {
      if (args[0] === 'fetch') throw new Error('not our ref')
      return 'docs/a.md\0'
    }
    const result = run('push', { before: 'gone' }, git)
    assert.equal(result.output, 'heavy=true\n')
    assert.match(result.log.at(-1), /could not fetch/u)
  })

  test('an empty diff runs everything', () => {
    assert.equal(run('push', { before: 'before-sha' }, diffing([])).output, 'heavy=true\n')
  })

  test('a manual run runs everything', () => {
    const result = run('workflow_dispatch', {}, diffing(['docs/a.md']))
    assert.equal(result.output, 'heavy=true\n')
    assert.deepEqual(result.calls, [])
  })

  test('a thrown error runs everything and still exits 0', () => {
    const result = run('push', { before: 'before-sha' }, (args) => {
      if (args[0] === 'diff') throw new Error('boom')
      return ''
    })
    assert.equal(result.code, 0)
    assert.equal(result.output, 'heavy=true\n')
    assert.match(result.log.at(-1), /boom/u)
  })

  test('an unreadable event runs everything', () => {
    const log = []
    let written = ''
    const code = main({
      env: { GITHUB_EVENT_NAME: 'push', GITHUB_EVENT_PATH: 'missing.json', GITHUB_OUTPUT: 'out' },
      read: () => '{not json',
      write: (_file, text) => {
        written += text
      },
      git: () => 'docs/a.md\0',
      print: (line) => log.push(line),
    })
    assert.equal(code, 0)
    assert.equal(written, 'heavy=true\n')
  })
})

describe('the source guard', () => {
  test('strips comment lines, XML comment blocks, and trailing // comments outside strings', () => {
    const text = ["// openspec/specs", "# docs/x.md", " * see README.md", "<!--", "  (docs/decisions/0004)", "-->", "const url = 'https://example.com/a' // docs/x.md"].join('\n')
    assert.deepEqual(findLightReferences(text), [])
    assert.match(stripComments("const url = 'https://example.com'"), /https:\/\/example\.com/u)
  })

  const reads = {
    'a path': "readFileSync('openspec/specs/x/spec.md')",
    'a path segment': 'path.join(root, "openspec", "specs")',
    'a relative docs path': "readFileSync('../docs/x.md')",
    'a docs segment': "join(root, 'docs', 'design')",
    'a Markdown file': "readFileSync(join(root, 'README.md'))",
    'a template string into docs': 'readFileSync(`${root}/docs/x.txt`)',
    'a template string naming Markdown': 'readFileSync(`${root}/README.md`)',
    'an interpolated C# string': 'File.ReadAllText($"{root}/openspec")',
    'a folder without a slash': "existsSync('../openspec')",
    'a current-folder docs path': "readdirSync('./docs')",
    'a climb from a leading slash': "readFileSync(__dirname + '/../../docs/x.md')",
    'a leading-slash openspec path': 'File.ReadAllText(AppContext.BaseDirectory + "/../../../../openspec/specs/a/spec.md")',
    'a leading-slash Markdown file': "readFileSync(root + '/README.md')",
    'a leading-slash climb into docs': "readFileSync(root + '/../../docs/a.json')",
    'a leading-slash openspec folder': "readdirSync(root + '/openspec/specs')",
    'a bare path in YAML': '      - ./openspec/specs:/specs',
    'a bare folder mount': '      - ./openspec:/openspec:ro',
    'a bare docs mount': '      - ./docs:/srv/docs',
    'a bare Markdown mount': '      - ./README.md:/x',
    'a private field': "  #spec = readFileSync('openspec/specs/x')",
    'a raw Markdown import': "import readme from '../../../README.md?raw'",
    'a raw Markdown import from the root': "import readme from '/README.md?raw'",
    'code after a closing comment': '*/ readFileSync("openspec/x")',
    'code after a one-line block comment': "/* setup */ readFileSync('openspec/specs/x')",
    'an MSBuild property climbing to openspec': '<GrimoireSpecs>$(MSBuildProjectDirectory)/../../../openspec/specs</GrimoireSpecs>',
    'an MSBuild property climbing to docs': '<GrimoireGuide>../../../docs/design/design-system.md</GrimoireGuide>',
    'an MSBuild property naming the root README': '<GrimoireReadme>$(MSBuildProjectDirectory)/../../../README.md</GrimoireReadme>',
    'an MSBuild item under a root property': '<None Include="$(RepoRoot)openspec/specs/**" />',
    'an MSBuild docs glob': '<None Include="$(RepoRoot)docs/**" />',
    'a backslash docs glob': '<None Include="..\\..\\..\\docs\\**" />',
    'a verbatim C# docs path': 'Path.Combine(root, @"..\\..\\docs")',
    'an interpolated backslash docs path': 'File.ReadAllText($"{root}\\docs")',
    'a quoted Compose mount from a variable': '      - "${PWD}/openspec:/specs:ro"',
    'a bare Compose mount from a variable': '      - ${PWD}/docs:/srv/docs',
    'a brace glob': "glob('{openspec,docs}/**')",
    'a workflow step reading docs': '        run: cat docs/a.md',
    'a workflow step passing openspec': '        run: node scripts/x.mjs openspec/specs',
    'a Markdown glob': "globSync('**/*.md')",
    'an unbraced variable before docs': '      - $PWD/docs:/srv/docs',
    'a workspace variable before docs': '        run: cat $GITHUB_WORKSPACE/docs/a.html',
    'a quoted variable before docs': '        run: ls "$GITHUB_WORKSPACE"/docs',
    'a variable before Markdown': '        run: cat $ROOT/README.md',
  }
  for (const [name, text] of Object.entries(reads)) {
    test(`fails on ${name}`, () => assert.notDeepEqual(findLightReferences(text), []))
  }

  const shellReads = {
    'a bare folder in a command': '        run: tar czf x.tgz docs openspec',
    'a working directory': '        working-directory: docs',
    'a listing': '        run: ls openspec',
  }
  for (const [name, text] of Object.entries(shellReads)) {
    test(`fails on ${name} in a workflow step`, () => {
      assert.notDeepEqual(findLightReferences(text, { bareWords: true }), [])
      assert.deepEqual(findLightReferences(text.replace(/docs|openspec/gu, 'src')), [])
    })
  }

  for (const text of ["app.MapGet('/api/docs/{x}')", 'Get("/docs/oauth2-redirect")', "const docs = load()", '"check:docs": "node scripts/check_docs.mjs"', '"check:openspec": "node scripts/check_openspec_governance.mjs"', "check('GET /api/docs serves the docs CSP')", '"Identity:Clients:docs:Type=public"', "readFileSync(join(root, 'scripts/rules-coverage/README.md'))", "/* openspec/specs */", '#!/usr/bin/env node', '#if DEBUG', '// readFileSync("openspec/specs")', "const docsUrl = 'https://x/docs'"]) {
    test(`passes on ${text}`, () => assert.deepEqual(findLightReferences(text), []))
  }

  test('a .dockerignore that re-includes a light path, or is not an allowlist, fails', () => {
    assert.deepEqual(dockerignoreProblems('*\n!src/backend\n!openspec\n!README.md\n!docs/x\n'), [
      '!openspec brings a light path back',
      '!README.md brings a light path back',
      '!docs/x brings a light path back',
    ])
    assert.equal(dockerignoreProblems('*\n!*\n').length, 1)
    assert.equal(dockerignoreProblems('*\n!**\n').length, 1)
    assert.equal(dockerignoreProblems('# comment\n.env\n').length, 1)
    assert.deepEqual(dockerignoreProblems('# allowlist\n*\n\n!src/backend\n'), [])
  })

  // Each entry is one hit the guard finds in a heavy input that is not a heavy job reading a light path.
  const ALLOWED = [
    {
      file: 'src/frontend/src/app/designSystemGuide.test.ts',
      text: 'docs/design/design-system.md',
      reason: 'a Vitest unit test, run only by frontend:check in the frontend job, which always runs',
    },
    {
      file: 'tests/Grimoire.Server.IntegrationTests/Http/ApiDocumentationTests.cs',
      text: 'docs/index.html',
      reason: 'an InlineData URL location under the API docs route, not a file',
    },
    { file: 'package.json', text: '@fission-ai/openspec', reason: 'the OpenSpec CLI package, which only the governance job runs' },
    { file: 'pnpm-workspace.yaml', text: '@fission-ai/openspec', reason: 'the OpenSpec CLI package, which only the governance job runs' },
  ]

  test('no heavy job source names a light path', () => {
    const files = execFileSync('git', ['ls-files', '--', ...HEAVY_INPUTS], { cwd: repositoryRoot, encoding: 'utf8' })
      .split('\n')
      .filter(Boolean)
      .filter(isScannedSource)
    assert.ok(files.length > 1000, `only ${files.length} files matched the heavy inputs`)
    const hits = []
    for (const file of files) {
      const bytes = readFileSync(join(repositoryRoot, file))
      if (bytes.includes(0)) continue
      for (const hit of findLightReferences(bytes.toString('utf8'))) hits.push({ file, ...hit })
    }
    // The heavy jobs' own steps.
    const workflow = readWorkflow(readFileSync(join(repositoryRoot, '.github/workflows/ci.yml'), 'utf8'))
    for (const name of HEAVY_JOBS) {
      for (const hit of findLightReferences(workflow.jobs[name].text, { bareWords: true })) hits.push({ file: '.github/workflows/ci.yml', ...hit, line: workflow.jobs[name].line + hit.line - 1 })
    }
    const isAllowed = (hit) => ALLOWED.some((entry) => entry.file === hit.file && entry.text === hit.text)
    assert.deepEqual(hits.filter((hit) => !isAllowed(hit)).map((hit) => `${hit.file}:${hit.line} ${hit.text}`), [])
    for (const entry of ALLOWED) assert.ok(hits.some((hit) => hit.file === entry.file && hit.text === entry.text), `${entry.file} no longer needs its allow-list entry`)
  })

  test('the image build context leaves out every light path', () => {
    assert.deepEqual(dockerignoreProblems(readFileSync(join(repositoryRoot, '.dockerignore'), 'utf8')), [])
  })

  test('no heavy input is a symbolic link, which the scan would follow past its target path', () => {
    const links = execFileSync('git', ['ls-files', '-s', '--', ...HEAVY_INPUTS], { cwd: repositoryRoot, encoding: 'utf8' })
      .split('\n')
      .filter((line) => line.startsWith('120000 '))
    assert.deepEqual(links, [])
  })
})

const shapedWorkflow = (overrides = {}) => {
  const job = (name, needs, condition) =>
    [`  ${name}:`, `    name: ${name}`, ...(needs ? [`    needs: ${needs}`] : []), ...(condition ? [`    if: ${condition}`] : []), '    runs-on: ubuntu-24.04', '    steps:', '      - run: echo'].join('\n')
  const heavy = (name, needs = 'changes') => job(name, overrides[name]?.needs ?? needs, overrides[name]?.if ?? HEAVY_CONDITION)
  return [
    'name: Validate',
    'on:',
    '  push:',
    '    branches:',
    '      - main',
    '  pull_request:',
    '  workflow_dispatch:',
    'concurrency:',
    "  group: validate-${{ github.workflow }}-${{ github.ref }}-${{ github.event_name != 'pull_request' && github.run_id || 'pr' }}",
    '  cancel-in-progress: true',
    'jobs:',
    overrides.changesJob ??
      [
        '  changes:',
        '    name: Changed files',
        '    runs-on: ubuntu-24.04',
        '    timeout-minutes: 10',
        '    outputs:',
        '      heavy: ${{ steps.classify.outputs.heavy }}',
        '    steps:',
        '      - name: Check out repository',
        '        timeout-minutes: 2',
        '        uses: actions/checkout@v6.0.2',
        '      - name: Classify the changed files',
        '        id: classify',
        '        timeout-minutes: 2',
        '        run: node scripts/ci/affected-jobs.mjs',
      ].join('\n'),
    job('openspec-governance', overrides['openspec-governance']?.needs),
    heavy('backend'),
    heavy('integration'),
    [`  integration-shards:`, '    needs:', '      - changes', '      - integration', `    if: ${HEAVY_CONDITION}`, '    steps:', '      - run: echo'].join('\n'),
    job('frontend', overrides.frontend?.needs),
    heavy('browser', '[changes]'),
    heavy('image'),
    '',
  ].join('\n')
}

describe('the workflow shape', () => {
  test('reads needs written as a name, a flow list, and a block list', () => {
    const workflow = readWorkflow(shapedWorkflow())
    assert.deepEqual(workflow.jobs.backend.needs, ['changes'])
    assert.deepEqual(workflow.jobs.browser.needs, ['changes'])
    assert.deepEqual(workflow.jobs['integration-shards'].needs, ['changes', 'integration'])
    assert.deepEqual(workflow.triggers, ['push', 'pull_request', 'workflow_dispatch'])
  })

  test('a workflow wired as the design says has no problems', () => assert.deepEqual(workflowShapeProblems(shapedWorkflow()), []))

  test("a heavy job that runs only on an explicit 'true' fails", () => {
    const problems = workflowShapeProblems(shapedWorkflow({ backend: { if: "${{ needs.changes.outputs.heavy == 'true' }}" } }))
    assert.equal(problems.length, 1)
    assert.match(problems[0], /^backend runs if/u)
  })

  test('a heavy job that does not wait for changes fails', () => {
    assert.deepEqual(workflowShapeProblems(shapedWorkflow({ image: { needs: 'backend' } })), ['image does not need changes'])
  })

  test('an always-run job that waits for changes fails', () => {
    assert.deepEqual(workflowShapeProblems(shapedWorkflow({ frontend: { needs: 'changes' } })), ['frontend waits for changes'])
  })

  test('a workflow with the old concurrency group or no manual trigger fails', () => {
    const text = shapedWorkflow().replace('  workflow_dispatch:\n', '').replace(/-\$\{\{ github\.event_name[^\n]*/u, '')
    assert.equal(workflowShapeProblems(text).length, 2)
  })

  test('a changes job whose output does not come from the classifier fails', () => {
    const hardCoded = shapedWorkflow().replace('heavy: ${{ steps.classify.outputs.heavy }}', 'heavy: "false"')
    assert.deepEqual(workflowShapeProblems(hardCoded), ['changes does not take heavy from steps.classify'])
    const echoed = shapedWorkflow().replace('run: node scripts/ci/affected-jobs.mjs', 'run: echo heavy=false >> "$GITHUB_OUTPUT"')
    assert.deepEqual(workflowShapeProblems(echoed), ['the classify step does not run node scripts/ci/affected-jobs.mjs', 'a changes step writes GITHUB_OUTPUT itself'])
  })

  test('an unnamed changes step without its own timeout fails', () => {
    const text = shapedWorkflow().replace('        run: node scripts/ci/affected-jobs.mjs', '        run: node scripts/ci/affected-jobs.mjs\n      - run: echo unnamed')
    assert.deepEqual(workflowShapeProblems(text), ['changes has 3 steps but 2 step timeouts'])
  })

  test('a changes step without its own timeout fails', () => {
    const text = shapedWorkflow().replace('        timeout-minutes: 2\n        uses:', '        uses:')
    assert.deepEqual(workflowShapeProblems(text), ['changes has 2 steps but 1 step timeouts'])
  })

  test('.github/workflows/ci.yml is wired as the design says', () => {
    assert.deepEqual(workflowShapeProblems(readFileSync(join(repositoryRoot, '.github/workflows/ci.yml'), 'utf8')), [])
  })
})
