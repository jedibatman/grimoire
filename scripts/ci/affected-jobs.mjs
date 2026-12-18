#!/usr/bin/env node
// Decides whether a push or pull request can affect CI's heavy jobs (the .NET build and tests, the
// integration and browser shards, and the image check). Node only, no dependencies.
//
//   affected-jobs.mjs
//
// Reads GITHUB_EVENT_NAME, GITHUB_EVENT_PATH, and GITHUB_SHA, lists the changed files with git,
// and appends `heavy=true` or `heavy=false` to GITHUB_OUTPUT. It writes `false` only when it read a
// base, the diff is not empty, and every changed path is light; every other case, an error
// included, writes `true`. It always exits 0, so a doubt runs every job.
// The design is openspec/changes/skip-unaffected-ci-jobs/design.md.

import { appendFileSync, readFileSync } from 'node:fs'
import { execFileSync } from 'node:child_process'
import { resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

/**
 * The light paths, which no heavy job reads: every file under `folders`, and Markdown files directly
 * at the root or anywhere under `markdownFolders`. The guard below looks for exactly these names
 * (`openspec`, `docs`, and `.md`); widening this list means widening the guard with it.
 */
export const LIGHT_PATHS = Object.freeze({ folders: Object.freeze(['openspec/']), markdownFolders: Object.freeze(['docs/']) })

/** Whether no heavy job reads the path. */
export function isLightPath(path) {
  if (LIGHT_PATHS.folders.some((folder) => path.startsWith(folder))) return true
  if (!path.endsWith('.md')) return false
  return !path.includes('/') || LIGHT_PATHS.markdownFolders.some((folder) => path.startsWith(folder))
}

/** Classifies a list of changed paths: heavy unless the list is not empty and every path is light. */
export function classify(paths) {
  if (paths.length === 0) return { heavy: true, reason: 'the diff listed no files' }
  const heavyPath = paths.find((path) => !isLightPath(path))
  if (heavyPath !== undefined) return { heavy: true, reason: `${JSON.stringify(heavyPath)} is not a light path` }
  return { heavy: false, reason: 'only light paths changed' }
}

const ZERO_SHA = /^0+$/u

// `git diff -z` ends each path with a NUL and never quotes or trims it.
function changedPaths(output) {
  return output.split('\0').filter((path) => path.length > 0)
}

/** Lists the changed paths for the event, or returns a reason to run everything. */
export function listChanges({ eventName, event, sha }, git) {
  if (eventName === 'push') {
    const before = event?.before
    if (typeof before !== 'string' || before.length === 0 || ZERO_SHA.test(before)) {
      return { reason: 'the push has no before commit' }
    }
    try {
      git(['fetch', '--no-tags', '--depth=1', 'origin', before])
    } catch {
      return { reason: `could not fetch the before commit ${before}` }
    }
    return { base: before, head: sha, paths: changedPaths(git(['diff', '-z', '--no-renames', '--name-only', before, sha])) }
  }
  if (eventName === 'pull_request') {
    // GitHub checks out the merge commit; its first parent is the base it merges into.
    try {
      git(['rev-parse', '--verify', '--quiet', `${sha}^2`])
    } catch {
      return { reason: `${sha} is not a merge commit` }
    }
    return { base: `${sha}^1`, head: sha, paths: changedPaths(git(['diff', '-z', '--no-renames', '--name-only', `${sha}^1`, sha])) }
  }
  if (eventName === 'workflow_dispatch') return { reason: 'a manual run runs every job' }
  return { reason: `the ${eventName || 'unknown'} event runs every job` }
}

function runGit(args) {
  return execFileSync('git', args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] })
}

/** Runs the classification; always returns 0. */
export function main({ env = process.env, git = runGit, read = (file) => readFileSync(file, 'utf8'), write = appendFileSync, print = console.log } = {}) {
  let decision
  try {
    const event = env.GITHUB_EVENT_PATH ? JSON.parse(read(env.GITHUB_EVENT_PATH)) : {}
    const changes = listChanges({ eventName: env.GITHUB_EVENT_NAME, event, sha: env.GITHUB_SHA }, git)
    if (changes.paths === undefined) {
      decision = { heavy: true, reason: changes.reason }
    } else {
      print(`Compared ${changes.base} with ${changes.head}; ${changes.paths.length} changed path(s):`)
      // JSON-quoted, so a path with a newline or `::` cannot read as a workflow command.
      for (const path of changes.paths) print(`  ${JSON.stringify(path)}`)
      decision = { ...classify(changes.paths), base: changes.base }
    }
  } catch (error) {
    decision = { heavy: true, reason: `the classification failed: ${error.message}` }
  }
  print(`heavy=${decision.heavy}: ${decision.reason}`)
  if (!decision.heavy && env.GITHUB_STEP_SUMMARY) {
    try {
      write(
        env.GITHUB_STEP_SUMMARY,
        `Heavy jobs skipped: ${decision.reason} (compared with \`${decision.base}\`). This run tests no code. The latest run that ran every job is the latest test of the code; if it failed, was cancelled, or is older than the last code change, start a manual run.\n`,
      )
    } catch (error) {
      print(`could not write GITHUB_STEP_SUMMARY: ${error.message}`)
    }
  }
  if (env.GITHUB_OUTPUT) {
    try {
      write(env.GITHUB_OUTPUT, `heavy=${decision.heavy}\n`)
    } catch (error) {
      // An unset output reads as empty, which the heavy jobs treat as true.
      print(`could not write GITHUB_OUTPUT: ${error.message}`)
    }
  }
  return 0
}

// The guard: no heavy job's sources may read a light path. See the design, Decision 5.

/** Tracked paths the heavy jobs read, as git pathspecs. */
export const HEAVY_INPUTS = [
  'src/backend/',
  'tests/',
  'src/frontend/',
  'src/contracts/',
  'scripts/stack/',
  'scripts/ci/check-integration-shards.mjs',
  'scripts/rules-coverage/data/',
  'scripts/rules-coverage/*.mjs',
  'scripts/postgres-init/',
  'Dockerfile',
  '.dockerignore',
  'compose.yml',
  'global.json',
  '.config/dotnet-tools.json',
  'package.json',
  'pnpm-workspace.yaml',
]

/** The heavy jobs' own blocks in .github/workflows/ci.yml are scanned too; see `readWorkflow`. */

/** Generated or prose files under the heavy inputs that the guard does not read. */
export function isScannedSource(path) {
  if (path.endsWith('.md')) return false
  if (path === 'src/frontend/src/api/generated/schema.ts') return false
  return !/(^|\/)(node_modules|dist)\//u.test(path)
}

// `#` starts a comment only before whitespace, `!`, or the line's end, so `#field = …` is code.
const COMMENT_LINE = /^\s*(\/\/|#(?=\s|!|$)|\*|<!--)/u

/** Drops XML comment blocks, comment lines, and the `//` tail of a code line (outside a string). */
export function stripComments(text) {
  return text
    .replace(/<!--[\s\S]*?-->/gu, (comment) => comment.replace(/[^\n]/gu, ''))
    .split('\n')
    .map((whole) => {
      let line = whole
      // A line that opens with `/*` is a comment up to its `*/`, or to its end; one that opens
      // with `*/` closes a comment and is code after it.
      if (/^\s*\*\//u.test(line)) line = line.slice(line.indexOf('*/') + 2)
      else if (/^\s*\/\*/u.test(line)) {
        const close = line.indexOf('*/')
        if (close === -1) return ''
        line = line.slice(close + 2)
      }
      if (COMMENT_LINE.test(line)) return ''
      let quote = null
      for (let index = 0; index < line.length; index += 1) {
        const character = line[index]
        if (quote) {
          if (character === '\\') index += 1
          else if (character === quote) quote = null
        } else if (character === "'" || character === '"' || character === '`') {
          quote = character
        } else if (character === '/' && line[index + 1] === '/') {
          return line.slice(0, index)
        }
      }
      return line
    })
    .join('\n')
}

const STRING = /(['"`])((?:\\.|(?!\1)[^\\\n])*)\1/gu
// Characters that end a path: whitespace, quotes, XML and MSBuild brackets, interpolation braces,
// and list or expression punctuation. `:` splits a Compose mount or a URL into its parts.
// A quoted string outside which a path goes on (`"$ROOT"/docs`) is replaced by STRING_MARK.
const STRING_MARK = '\u0001'
const TOKEN_BREAK = /[\s'"`<>(){}[\],;|&+=:\u0001]/u
// Characters after which a leading `/` continues a root rather than starting a URL route.
const ROOT_END = new Set(['}', ')', STRING_MARK])
// Markdown, including a bundler import such as `README.md?raw`.
const MARKDOWN = /\.md([?#].*)?$/u

/**
 * Whether a path-like token names a light path. `whole` says the token is an entire quoted string,
 * so `join(root, 'docs')` counts while `check:docs` or "the docs page" does not. `before` is the
 * character in front of the token, so `{root}/docs` and `$(Root)/docs` count while a URL route such
 * as `/docs/oauth2-redirect` or `/api/docs` does not. Markdown counts unless its path starts in a
 * folder below the root other than `docs` (`scripts/rules-coverage/README.md` is not light).
 */
function namesLightPath(token, before, whole) {
  const segments = token.split(/[/\\]+/u)
  const named = segments.filter((segment) => segment && segment !== '.')
  if (MARKDOWN.test(token)) {
    return named.length === 1 || named[0].startsWith('*') || named.includes('..') || named.includes('docs') || named.includes('openspec') || ROOT_END.has(before) || named[0].startsWith('$')
  }
  return namesFolder(segments, 'openspec', before, whole) || namesFolder(segments, 'docs', before, whole)
}

// A folder name counts at the start of a token that goes on (`docs/x`) or is a whole string, after
// `.` or `..`, or after an interpolated root (`{root}/docs`). `openspec` counts at any depth, since
// no URL route or package uses it; `docs` deeper in a path (`/api/docs`) is a route.
function namesFolder(segments, name, before, whole) {
  const index = segments.indexOf(name)
  if (index === -1) return false
  if (index === 0) return whole || segments.length > 1
  if (name === 'openspec') return true
  const previous = segments[index - 1]
  if (previous === '.' || previous === '..') return true
  if (previous.startsWith('$')) return true
  return index === 1 && previous === '' && ROOT_END.has(before)
}

// `{openspec,docs}/**` names each folder in the braces.
function expandBraces(text) {
  return text.replace(/\{([\w.-]+(?:,[\w.-]+)+)\}\//gu, (_match, names) => names.split(',').map((name) => `${name}/`).join(' '))
}

function tokenHits(raw, quoted, bareWords = false) {
  const text = expandBraces(raw)
  const hits = []
  let start = 0
  for (let index = 0; index <= text.length; index += 1) {
    if (index === text.length || TOKEN_BREAK.test(text[index])) {
      const token = text.slice(start, index)
      const whole = quoted && start === 0 && index === text.length && text === raw
      if (token && (namesLightPath(token, start > 0 ? text[start - 1] : '', whole) || (bareWords && !quoted && (token === 'docs' || token === 'openspec')))) hits.push(token)
      start = index + 1
    }
  }
  return hits
}

/**
 * The light-path references left in code once comments are stripped, one per token. With
 * `bareWords`, for shell text such as a workflow's steps, a bare `docs` or `openspec` outside quotes
 * counts too (`tar czf x.tgz docs`, `working-directory: openspec`).
 */
export function findLightReferences(text, { bareWords = false } = {}) {
  const hits = []
  stripComments(text)
    .split('\n')
    .forEach((line, index) => {
      const add = (token) => hits.push({ line: index + 1, text: token })
      const outside = line.replace(STRING, (_whole, _quote, value) => {
        tokenHits(value, true).forEach(add)
        return STRING_MARK
      })
      tokenHits(outside, false, bareWords).forEach(add)
    })
  return hits
}

/** Problems with a .dockerignore that could bring a light path into the build context. */
export function dockerignoreProblems(text) {
  const rules = text
    .split('\n')
    .map((line) => line.trim())
    .filter((line) => line && !line.startsWith('#'))
  const problems = []
  if (rules[0] !== '*') problems.push('the first rule is not `*`, so the build context is not an allowlist')
  for (const rule of rules.filter((line) => line.startsWith('!'))) {
    if (/^!\**(\/\**)*$/u.test(rule) || tokenHits(rule.slice(1), true).length > 0) problems.push(`${rule} brings a light path back`)
  }
  return problems
}

// The workflow's shape. A small indentation reader for .github/workflows/ci.yml, which uses
// two-space indents and plain scalars.

function blockUnder(lines, start, indent) {
  const block = []
  for (let index = start + 1; index < lines.length; index += 1) {
    const line = lines[index]
    if (line.trim() === '' || line.trimStart().startsWith('#')) continue
    if (line.length - line.trimStart().length <= indent) break
    block.push(line)
  }
  return block
}

function keyLine(line, indent) {
  const match = new RegExp(`^ {${indent}}([\\w-]+):(.*)$`, 'u').exec(line)
  return match ? { key: match[1], value: match[2].trim() } : null
}

function parseNeeds(value, block) {
  if (value.startsWith('[')) return value.slice(1, -1).split(',').map((name) => name.trim()).filter(Boolean)
  if (value) return [value]
  return block.filter((line) => /^\s*- /u.test(line)).map((line) => line.replace(/^\s*- /u, '').trim())
}

/** Reads the triggers, the concurrency group, and each job's `needs`, `if`, first line, and text. */
export function readWorkflow(text) {
  const lines = text.split('\n')
  const workflow = { triggers: [], concurrencyGroup: null, jobs: {} }
  lines.forEach((line, index) => {
    const top = keyLine(line, 0)
    if (!top) return
    const block = blockUnder(lines, index, 0)
    if (top.key === 'on') workflow.triggers = block.map((child) => keyLine(child, 2)).filter(Boolean).map((child) => child.key)
    if (top.key === 'concurrency') workflow.concurrencyGroup = block.map((child) => keyLine(child, 2)).find((child) => child?.key === 'group')?.value ?? null
    if (top.key === 'jobs') {
      block.forEach((jobLine) => {
        const job = keyLine(jobLine, 2)
        if (!job) return
        const jobIndex = lines.indexOf(jobLine, index)
        const jobBlock = blockUnder(lines, jobIndex, 2)
        let end = jobIndex + 1
        while (end < lines.length && !(lines[end].trim() && !lines[end].trimStart().startsWith('#') && lines[end].length - lines[end].trimStart().length <= 2)) end += 1
        const entry = { needs: [], if: null, line: jobIndex + 1, text: lines.slice(jobIndex, end).join('\n') }
        jobBlock.forEach((child, childIndex) => {
          const field = keyLine(child, 4)
          if (field?.key === 'needs') entry.needs = parseNeeds(field.value, blockUnder(jobBlock, childIndex, 4))
          if (field?.key === 'if') entry.if = field.value
        })
        workflow.jobs[job.key] = entry
      })
    }
  })
  return workflow
}

export const HEAVY_JOBS = ['backend', 'integration', 'integration-shards', 'browser', 'image']
export const ALWAYS_JOBS = ['openspec-governance', 'frontend']
export const HEAVY_CONDITION = "${{ !cancelled() && needs.changes.outputs.heavy != 'false' }}"
export const CONCURRENCY_GROUP = "validate-${{ github.workflow }}-${{ github.ref }}-${{ github.event_name != 'pull_request' && github.run_id || 'pr' }}"

/** Problems with the workflow's skip wiring; empty when it matches the design. */
export function workflowShapeProblems(text) {
  const workflow = readWorkflow(text)
  const problems = []
  const changes = workflow.jobs.changes
  if (!changes) problems.push('there is no changes job')
  else {
    // `heavy` comes only from the classifier, and every step has its own timeout, so a hung step
    // fails the job (an empty output: every job runs) before the job's own limit cancels it.
    if (!/\n {4}outputs:\n {6}heavy: \$\{\{ steps\.classify\.outputs\.heavy \}\}\n/u.test(changes.text)) problems.push('changes does not take heavy from steps.classify')
    if (!/\n {8}id: classify\n(?: {8}[\w-]+:[^\n]*\n)*? {8}run: node scripts\/ci\/affected-jobs\.mjs\n/u.test(`${changes.text}\n`)) problems.push('the classify step does not run node scripts/ci/affected-jobs.mjs')
    if (changes.text.includes('GITHUB_OUTPUT')) problems.push('a changes step writes GITHUB_OUTPUT itself')
    const steps = changes.text.match(/\n {6}- /gu)?.length ?? 0
    const stepTimeouts = changes.text.match(/\n {8}timeout-minutes: \d+\n/gu)?.length ?? 0
    if (steps === 0 || stepTimeouts !== steps) problems.push(`changes has ${steps} steps but ${stepTimeouts} step timeouts`)
  }
  for (const name of HEAVY_JOBS) {
    const job = workflow.jobs[name]
    if (!job) problems.push(`there is no ${name} job`)
    else {
      if (!job.needs.includes('changes')) problems.push(`${name} does not need changes`)
      if (job.if !== HEAVY_CONDITION) problems.push(`${name} runs if ${job.if ?? 'always'}, not ${HEAVY_CONDITION}`)
    }
  }
  if (!workflow.jobs['integration-shards']?.needs.includes('integration')) problems.push('integration-shards does not need integration')
  for (const name of ALWAYS_JOBS) {
    const job = workflow.jobs[name]
    if (!job) problems.push(`there is no ${name} job`)
    else if (job.needs.includes('changes')) problems.push(`${name} waits for changes`)
  }
  if (!workflow.triggers.includes('workflow_dispatch')) problems.push('workflow_dispatch is not a trigger')
  if (workflow.concurrencyGroup !== CONCURRENCY_GROUP) problems.push(`the concurrency group is ${workflow.concurrencyGroup}, not ${CONCURRENCY_GROUP}`)
  return problems
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  process.exitCode = main()
}
