import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join } from 'node:path'
import { describe, test } from 'node:test'
import { fileURLToPath } from 'node:url'

import {
  classify,
  dockerignoreLightIncludes,
  findLightReferences,
  HEAVY_CONDITION,
  HEAVY_INPUTS,
  isLightPath,
  isScannedSource,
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

const diffing = (paths) => (args) => (args[0] === 'diff' ? `${paths.join('\n')}\n` : '')

describe('main', () => {
  test('a light-only push skips the heavy jobs', () => {
    const result = run('push', { before: 'before-sha' }, diffing(['openspec/a.md', 'docs/b.md']))
    assert.equal(result.code, 0)
    assert.equal(result.output, 'heavy=false\n')
    assert.deepEqual(result.calls, [
      ['fetch', '--no-tags', '--depth=1', 'origin', 'before-sha'],
      ['diff', '--no-renames', '--name-only', 'before-sha', 'head-sha'],
    ])
  })

  test('a push with code runs everything', () => {
    assert.equal(run('push', { before: 'before-sha' }, diffing(['openspec/a.md', 'src/backend/X.cs'])).output, 'heavy=true\n')
  })

  test('a pull request diffs the merge commit against its first parent', () => {
    const result = run('pull_request', { pull_request: { base: { sha: 'stale' } } }, diffing(['docs/a.md']))
    assert.equal(result.output, 'heavy=false\n')
    assert.deepEqual(result.calls, [['diff', '--no-renames', '--name-only', 'HEAD^1', 'HEAD']])
  })

  test('a rename out of docs lists both paths and runs everything', () => {
    const git = (args) => {
      if (args[0] !== 'diff') return ''
      assert.ok(args.includes('--no-renames'))
      return 'docs/a.md\nsrc/frontend/a.md\n'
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
      return 'docs/a.md\n'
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
    const result = run('pull_request', {}, () => {
      throw new Error('boom')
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
      git: () => 'docs/a.md\n',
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
    'a template string': 'readFileSync(`${root}/docs/x.txt`.replace("x", "y") + `README.md`)',
    'a bare path in YAML': '      - ./openspec/specs:/specs',
  }
  for (const [name, text] of Object.entries(reads)) {
    test(`fails on ${name}`, () => assert.notDeepEqual(findLightReferences(text), []))
  }

  for (const text of ["app.MapGet('/api/docs/{x}')", 'Get("/docs/oauth2-redirect")', 'Get("/docs/guide.md")', "fetch('/openspec/a')", '// readFileSync("openspec/specs")', "const docsUrl = 'https://x/docs'"]) {
    test(`passes on ${text}`, () => assert.deepEqual(findLightReferences(text), []))
  }

  test('a .dockerignore that re-includes a light path fails', () => {
    assert.deepEqual(dockerignoreLightIncludes('*\n!src/backend\n!openspec\n!README.md\n!docs\n'), ['!openspec', '!README.md', '!docs'])
    assert.deepEqual(dockerignoreLightIncludes('*\n!src/backend\n'), [])
  })

  // Each entry is a hit the guard finds in a heavy input that is not a read of a light path by a heavy job.
  const ALLOWED = [
    { file: 'src/frontend/src/app/designSystemGuide.test.ts', reason: 'a Vitest unit test, run by the frontend job, which always runs' },
    { file: 'tests/Grimoire.Server.IntegrationTests/Http/ApiDocumentationTests.cs', reason: '"docs/index.html" is a fragment of the API docs URL, not a file' },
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
      for (const hit of findLightReferences(bytes.toString('utf8'))) hits.push(`${file}:${hit.line} ${hit.text}`)
    }
    const allowed = new Set(ALLOWED.map((entry) => entry.file))
    assert.deepEqual(hits.filter((hit) => !allowed.has(hit.slice(0, hit.indexOf(':')))), [])
    for (const entry of ALLOWED) assert.ok(hits.some((hit) => hit.startsWith(`${entry.file}:`)), `${entry.file} no longer needs its allow-list entry`)
  })

  test('the image build context leaves out every light path', () => {
    assert.deepEqual(dockerignoreLightIncludes(readFileSync(join(repositoryRoot, '.dockerignore'), 'utf8')), [])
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
    job('changes'),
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

  test('.github/workflows/ci.yml is wired as the design says', { todo: 'group 3 edits ci.yml' }, () => {
    assert.deepEqual(workflowShapeProblems(readFileSync(join(repositoryRoot, '.github/workflows/ci.yml'), 'utf8')), [])
  })
})
