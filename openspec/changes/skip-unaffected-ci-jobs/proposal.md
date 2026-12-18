## Why

Every push to `main` and every pull request runs the whole `Validate` workflow: 14 jobs and about 74 job-minutes, with the slowest job taking about 12 minutes. A push that changes only specs or docs still runs the .NET build and tests, five integration-test shards, four browser-test shards, and the Docker image check, though none of them reads a spec or a doc. A one-line spec follow-up to `add-collection-backup-format` on 12/18/2026 (`32044542`) ran all 14.

Of the last 25 pushes to `main`, 3 changed only specs or docs. They were the record-and-archive pushes that end a change, which the OpenSpec process produces every time a change finishes. The repository is public, so GitHub-hosted runner minutes cost nothing; the gain is time and fewer pointless runs. The Repository Owner asked for this on 12/18/2026 and chose to finish `track-and-shorten-validation`, which held the workflow file, first (archived 12/18/2026).

**Status: drafted 12/18/2026; plan reviewed and approved 12/18/2026; built and reviewed on `change/skip-unaffected-ci-jobs/a`.**

## What Changes

- **A `changes` job.** It runs first and lists the files the push or pull request changed: a push against its `before` commit, a pull request against the base it merges into. It sets one output, `heavy`, to `true` unless every changed path is a light path.
- **Light paths.** Files under `openspec/`, and Markdown files at the repository root or under `docs/`. No heavy job reads them today. Anything else, including iOS files, a path the list does not name, the workflow, the CI scripts, and the lockfiles, makes `heavy` true.
- **One run per push to `main`.** A later push no longer cancels an earlier push's run, so a spec-only push can never hide an earlier code push that went untested.
- **Heavy jobs are skipped only when `heavy` is false:** `backend`, the five `integration` shards, `integration-shards`, the four `browser` shards, and `image`. `openspec-governance` and `frontend` always run, with no wait on `changes`: they are the cheap jobs, and the frontend unit tests and the script tests read specs and docs.
- **Fail-safe.** A push whose `before` commit is missing or all zeros, a base that cannot be fetched, a manual run (`workflow_dispatch`, which this change adds), or any error in `changes` runs every job.
- **A guard.** A script test fails when a heavy job's sources name a light path in code, or when the workflow's heavy jobs lose their skip condition, so the light list cannot drift into something a heavy job reads.
- **The gate requirement.** "Compact Validation Gate" runs CI's full gate on each change classified heavy, and governance and frontend checks on every change; `AGENTS.md` says the same.
- **Docs.** `docs/architecture.md` "Delivery Gates" names the `changes` job, the light paths, the manual run, and that runner minutes are free on this public repository (it says metered today).

A spec-only or docs-only push drops from about 74 job-minutes to about 3. A push with any code change runs exactly what it runs today.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `delivery-and-operability`: adds "CI Runs The Jobs A Change Can Affect" and modifies "Compact Validation Gate" (its CI sentence).

## Impact

- **CI:** `.github/workflows/ci.yml`.
- **Scripts:** `scripts/ci/affected-jobs.mjs` and its tests, run by `pnpm test:scripts` (in `pnpm validate` and the `frontend` job).
- **Docs:** `docs/architecture.md` (shared with five other changes; this change edits only "Delivery Gates") and `AGENTS.md` (one sentence under Docker and CI).
- **Sequencing:** `clone-migrated-test-databases` (`planned`) also modifies "Compact Validation Gate"; this change archives first and that one rebases its delta.
- **Unchanged:** every job's steps, `pnpm validate`, the application, and the `grimoire-app` project.
