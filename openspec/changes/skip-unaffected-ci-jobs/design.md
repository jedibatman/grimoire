## Context

`.github/workflows/ci.yml` (`Validate`) runs on every push to `main` and every pull request, with no path filter, in one concurrency group per ref with `cancel-in-progress: true`. A run on 12/18/2026 (run 50319944844, for `32044542`, a one-line spec follow-up) took 73.6 job-minutes: `backend` 6.0, five `integration` shards 6.0 to 12.1 each, `integration-shards` 0.2, `frontend` 2.0, four `browser` shards 5.0 to 7.9, `image` 1.9, and `openspec-governance` 0.7. The repository is public, so its GitHub-hosted runner minutes are free. Two identical rulesets ("Protect main" and "main") block deletion and force pushes on `main`; neither requires a status check. Only GitHub-owned and `docker/*` actions are allowed.

What each job reads, from the repository today:

- `openspec-governance`: the OpenSpec tree, the docs, and every file the naming scan reads.
- `frontend`: `pnpm frontend:check` and `pnpm test:scripts`. `src/frontend/src/app/designSystemGuide.test.ts` reads `docs/design/design-system.md`; `scripts/ios/event-contract.test.mjs` reads `openspec/specs` and `openspec/changes` (`path.join(root, "openspec", "specs")`).
- `backend`, `integration`, `integration-shards`, `browser`, `image`: `src/backend`, `tests`, `src/frontend` (the browser tests, `src/frontend/scripts/release.mjs`, and the release build of `src/frontend/src`), `src/contracts`, `src/catalog-seed`, `scripts/stack`, `scripts/rules-coverage/data`, `scripts/postgres-init` (mounted by `compose.yml`), the Dockerfile and its allowlist `.dockerignore`, and the root package and SDK files. None reads `openspec/**` or a Markdown file under `docs/` or at the root: their sources name those paths only in comments, in prose (`scripts/rules-coverage/README.md`), or as URL routes (`/api/docs`, `"docs/index.html"` in `ApiDocumentationTests`), and `.dockerignore` keeps them out of the image's build context. The only MSBuild item outside its project is `scripts/rules-coverage/data/capability-taxonomy.json`.

Of the last 25 pushes to `main` (GitHub's activity log, each push's whole range), 3 changed only specs or docs, 18 changed code with specs or docs, 3 changed code, iOS, and specs, and 1 changed code only. On 12/17/2026, `be02e523` (code) was pushed at 20:58 and `f55caf8f` (specs) at 21:09, while a run takes about 12 minutes.

## Goals / Non-Goals

**Goals:**

- A push or pull request that changes only light paths runs `openspec-governance` and `frontend` and skips the heavy jobs.
- Any other change runs every job, as today, with the same steps.
- Every push to `main` gets its own run, which a later push never cancels.
- Every doubt runs everything: no base, an unreadable base, a manual run, or a failure in the classifier.
- The light list stays true: a heavy job that starts reading a light path, or a workflow edit that loosens the skip, fails a test.

**Non-Goals:**

- Skipping for iOS-only changes. None of the last 25 pushes changed iOS without code; `src/ios` and `scripts/ios` stay heavy, which keeps the guard simple.
- Splitting the heavy jobs further by path (for example, skipping `browser` for a backend-only change). Each heavy job reads code from both sides; the saving is uncertain and the map would be fragile.
- Required status checks, branch rules, or a change to any job's steps.

## Decisions

### 1. One output, `heavy`, and the skip condition

The `changes` job ("Changed files") sets one output, `heavy`, `true` or `false`, and prints why: the base and head it compared, the changed paths, and the first path that is not light, or "only light paths". Heavy jobs (`backend`, `integration`, `browser`, `image`) add `needs: changes` and `if: ${{ !cancelled() && needs.changes.outputs.heavy != 'false' }}`: only an explicit `false` skips them, so a `changes` job that fails, or ends without writing its output, still runs everything. `integration-shards`, which today runs `if: ${{ !cancelled() }}` after the shards, gets `needs: [changes, integration]` and the same condition, so it never runs against shards that were skipped.

`openspec-governance` and `frontend` do not depend on `changes`, so they start at once, as today.

**Alternatives:** a workflow-level `paths-ignore` (it would skip `openspec-governance` too, the one job a spec change needs, and the governance spec requires it to run independently); a third-party paths-filter action (not allowed); one output per heavy job (Non-Goals).

### 2. The diff

- **Push:** `git diff -z --no-renames --name-only <before> <sha>` (`-z` keeps each path whole: no quoting, no trimming), with `before` from `github.event.before`. `--no-renames` lists a rename's old and new path, so a file moved out of a light path counts. The job checks out `github.sha` at depth 1 and fetches `before` at depth 1; `git diff` needs only the two trees.
- **Pull request:** the head is `github.sha`, the merge commit GitHub checks out, and the base is its first parent (`<sha>^1`), so the diff is exactly the pull request's change against the base it merges into. The job checks out at depth 2 for a pull request, and runs everything unless `<sha>^2` exists, so a checkout that is not a merge commit never diffs against the branch's own previous commit.
- **Everything runs** when `before` is empty or forty zeros, when the fetch fails, on `workflow_dispatch`, on an empty diff, and on any error. The script catches every error, writes `heavy=true`, prints the reason, and exits 0. If the step still fails before writing the output, the output is empty, which is not `false` (Decision 1).

Tags and other branches do not trigger the workflow (`branches: [main]`), and the rulesets block force pushes to `main`, so a missing `before` on `main` is rare.

### 3. One run per push to `main`

Today's group, `validate-${{ github.workflow }}-${{ github.ref }}` with `cancel-in-progress: true`, cancels a push's run when the next push lands. With a light-only push diffed against its own `before`, that would leave the earlier push's code untested while `main` shows green. Turning cancellation off is not enough: GitHub keeps only one pending run per group, so a third push would replace the second's pending run.

The group becomes `validate-${{ github.workflow }}-${{ github.ref }}-${{ github.event_name != 'pull_request' && github.run_id || 'pr' }}`. Each push to `main`, and each manual run, gets its own group, so no such run is cancelled or replaced; a pull request keeps one group per ref and still cancels its own superseded runs, which is safe because each pull-request run diffs against its base, not the previous run. Runs for close pushes now overlap; minutes are free and the jobs share nothing.

### 4. Light paths

A path is light when it is under `openspec/`, or it is a Markdown file (`*.md`) at the repository root or under `docs/`. The list lives in `scripts/ci/affected-jobs.mjs` as one exported constant and function; the workflow calls the script and names no paths itself. A path matching none of them is heavy.

### 5. The guard

`scripts/ci/affected-jobs.test.mjs` checks two things.

**Heavy sources read no light path.** It reads every tracked text file under the heavy jobs' inputs: `src/backend/`, `tests/`, `src/frontend/` (excluding `node_modules`, the generated schema, and `dist`), `src/contracts/`, `scripts/stack/`, `scripts/ci/check-integration-shards.mjs` (run by `integration-shards`), `scripts/rules-coverage/` (`data/` and `*.mjs` only; its `README.md` is prose), `scripts/postgres-init/`, `Dockerfile`, `.dockerignore`, and `compose.yml`. It skips Markdown files, binary files, and fixtures with a NUL byte; `src/catalog-seed` is data, not code, and is not scanned. It strips comments (XML comment blocks; lines whose first non-blank text is `//`, `///`, `*`, `<!--`, or `#` before whitespace, `!`, or the line's end, so a JavaScript `#field` stays code; a leading `/* … */` and a leading `*/`; and the text after `//` on a code line outside a string), and fails on any remaining:

- a quoted or template string (`'…'`, `"…"`, or backticks) with `openspec` as a path segment (`'openspec'`, `'../openspec'`, `` `${root}/openspec` ``, `$"{root}/openspec"`);
- a quoted or template string ending in `.md`, or in `.md?…` or `.md#…` (any Markdown file named from code, including a bundler import such as `README.md?raw`);
- a quoted or template string with `docs` as a segment at its start or after `./`, `../`, or `}/` (`join(root, 'docs', …)`, `'../docs/x.md'`, `` `${root}/docs` ``);
- outside strings (YAML, the Dockerfile): `openspec/` or `docs/`, `./openspec` or `../docs` before `:`, a space, or the line's end, and a `./…/*.md` path (`- ./docs:/srv/docs`).

A string that starts with `/` and has no `..` segment, no `openspec` segment, and no Markdown ending is a URL route (`/api/docs`, `/docs/oauth2-redirect`) and does not fail; `root + '/../../docs/x'` and `root + '/README.md'` do. An allow list in the test names each remaining hit by its file and its exact text, with the reason, so a new read in an allowed file still fails; it starts with `src/frontend/src/app/designSystemGuide.test.ts` (runs in `frontend`, which always runs) and `tests/Grimoire.Server.IntegrationTests/Http/ApiDocumentationTests.cs` (`"docs/index.html"`, a URL fragment of the API docs route), and any other hit the build finds, each checked against Context. `.dockerignore` must not re-include `openspec` or a `*.md` path.

**The workflow keeps its skip.** The test parses `.github/workflows/ci.yml` and fails unless each heavy job (`backend`, `integration`, `integration-shards`, `browser`, `image`) lists `changes` in `needs` and has exactly the Decision 1 condition, `openspec-governance` and `frontend` do not depend on `changes`, `workflow_dispatch` is a trigger, and the concurrency group is Decision 3's. So an edit to `== 'true'`, which would skip everything when the classifier fails, fails a test.

The guard runs in `pnpm test:scripts`, so in `pnpm validate` and in the `frontend` job, which always runs. It needs no YAML library: a hand-written indentation reader finds each job block and reads `needs` written as one name, as `[a, b]`, or as a list.

### 6. Manual run

`on:` gains `workflow_dispatch:` with no inputs, so the owner can run everything on demand from the Actions tab or `gh workflow run ci.yml --ref main`.

### 7. The gate requirement and `AGENTS.md`

"Compact Validation Gate" says "CI SHALL run the same logical gate" with no condition. This change modifies that sentence to run the gate on every push and pull request classified heavy, and the governance and frontend checks on every one, pointing to the new requirement. `AGENTS.md` ("CI runs the governance … and image checks the main specs require") gains "for each change that can affect them". `clone-migrated-test-databases` (`planned`) also modifies "Compact Validation Gate": this change builds and archives first, and that change rebases its delta on the synced text before it claims.

## Interfaces

**Produces:** `scripts/ci/affected-jobs.mjs` with `isLightPath(path)`, `classify(paths)` returning `{ heavy, reason }`, and a CLI that reads the event (`GITHUB_EVENT_NAME`, `GITHUB_EVENT_PATH`, `GITHUB_SHA`), runs the fetch and diff through an injectable runner, writes `heavy=<true|false>` to `GITHUB_OUTPUT`, and prints the reason. The `changes` job with output `heavy`.

**Consumes:** nothing new.

## Risks / Trade-offs

- **A wrong skip.** If a heavy job comes to read a light path, a light-only change could break it unseen until the next code push, which runs everything. The guard (Decision 5) catches a path or a path segment written in code; it cannot catch a name built at run time from other strings, or a read through a tool that takes a glob. None exists today.
- **A skipped job reads as success.** GitHub shows skipped jobs as skipped and the run as successful. No status check is required, so nothing waits on a job that never runs.
- **The heavy jobs wait for `changes`.** About 15 to 25 seconds before they start on a code change, against a run of about 12 minutes.
- **Overlapping runs.** Pushes to `main` no longer cancel earlier runs, so two runs can overlap. They share no state; caches are keyed by content.
- **Pushes that skip are rare.** 3 of the last 25. The change pays off at the end of every OpenSpec change and costs a classifier and its tests.

## Review Focus

- Every path to `heavy=false` requires a readable base, a non-empty diff, and every path light; every other path, including an exception, yields `true` (Decision 2).
- No push to `main` can leave its code untested: its run is never cancelled, and its diff is against its own `before` (Decision 3).
- The heavy jobs skip only on an explicit `false`, and `integration-shards` cannot run against skipped shards (Decision 1).
- The guard's comment stripping and URL exemption do not hide a real read; each allow-list entry is justified (Decision 5).
- No heavy job reads a light path (Context), checked again at review.

## Open Questions

None.

## Evidence

To be recorded at build: the script tests and `pnpm validate`; after the owner's go-ahead, the landing push's run (the workflow changed, so every job runs), one manual run (`gh workflow run ci.yml --ref main`, every job), and the archive push's run (spec-only, so only `changes`, `openspec-governance`, and `frontend` run). The pull-request path is covered by the script's tests with a stubbed git, not by a live pull request.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan review 1 (12/18/2026) | Independent reviewer | 4: a later push's `cancel-in-progress` could cancel a code push's run while the light push's diff skips the heavy jobs, leaving code untested on `main`; the ADDED requirement contradicted "Compact Validation Gate" ("CI SHALL run the same logical gate"); the guard missed paths built from parts (`path.join(root, "openspec", "specs")`), exempted `../docs/` with its leading-`/` rule, and left out heavy inputs (`release.mjs`, `src/frontend/src`, `src/contracts`, `scripts/postgres-init`); tier T1 was too low for a CI-gating change. Minor: the pull-request base (`base.sha` can be stale), no live evidence of the manual run, no test of the workflow's shape, facts (`32044542` is a follow-up, not the archive; two rulesets; `docs/architecture.md` says minutes are metered) | Decision 3 (one run per push); MODIFIED "Compact Validation Gate" and `AGENTS.md` (Decision 7); the guard widened to path segments, Markdown strings, and the full input list, with URL routes only exempt and a workflow-shape check (Decision 5); tiers T2 (classifier) and T3 (workflow); the pull-request base is the merge commit's first parent; the manual run in Evidence; light paths narrowed to `openspec/**` and Markdown under `docs/` and the root (iOS stays heavy); facts corrected |
| Plan review 2 (12/18/2026) | Same reviewer | None; all four round-1 findings fixed. The group expression works for push and pull-request events; the MODIFIED requirement equals main apart from the CI sentence; the guard needs no dependency. Minor (4): the `docs` rule was not codeable as written; a wrong precedent for the workflow reader; manual runs shared the pull-request group; "minutes are free" to confirm with the owner | The `docs` and `.md` rules use quoted and template strings; `ApiDocumentationTests.cs` on the allow list; the reader is a hand-written indentation reader; manual runs get their own group (`!= 'pull_request'`); the plan page states that minutes are free on this public repository. No further material findings |
