Status: built, reviewed, landed 12/18/2026; archived.

Rules:
- One contributor builds the change on `change/skip-unaffected-ci-jobs/a`, cut from `main` after the claim.
- Change no job's steps beyond what the design names. Never touch the `grimoire-app` Compose project.
- Before each commit: `pnpm validate` (or, for an openspec-only commit, `pnpm run check:openspec` and `pnpm run check:docs`), `pnpm check:naming`, and `pnpm check:write-set` on the branch. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate skip-unaffected-ci-jobs --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design's Review Record (two rounds, closed 12/18/2026)
- [x] 1.3 The Repository Owner approves the plan; record the date (approved 12/18/2026)
- [x] 1.4 Set `write-set.json` to `building` and claim it on `main` with `pnpm change:claim skip-unaffected-ci-jobs`

## 2. Classifier (review tier T2)

- [x] 2.1 `scripts/ci/affected-jobs.test.mjs`, failing first: `isLightPath` for each light rule and its near misses (`openspec-x/`, `docs/x.txt`, `docs.md` under `src/`, `src/README.md`, and `src/ios/x.md`, all heavy); `classify` for an empty list, an all-light list, and a list with one heavy path (heavy, naming that path); the CLI with a stubbed git runner for a push, a pull request (base `<sha>^1`, and everything when `<sha>^2` is missing), a rename out of `docs/` (both paths listed, heavy), a new branch (`before` of forty zeros), a failed fetch, `workflow_dispatch`, and a thrown error, each writing the design's `heavy` value to a temporary `GITHUB_OUTPUT` and exiting 0
- [x] 2.2 `scripts/ci/affected-jobs.mjs` per Decisions 2 and 4, with `--no-renames`; the 2.1 tests pass
- [x] 2.3 Same test file: the source guard per Decision 5, failing first against temporary fixtures that read `openspec/specs`, `path.join(root, "openspec")`, `'../docs/x.md'`, and `'README.md'` in code lines, passing on a comment and on a `/api/docs` route, and passing on the repository; each allow-list entry names its file and reason
- [x] 2.4 Same test file: the workflow-shape check per Decision 5, failing first against a fixture workflow whose `backend` uses `== 'true'` and one whose `frontend` needs `changes`

## 3. Workflow and Docs (review tier T3; human approval of the workflow change on the integration page)

- [x] 3.1 `.github/workflows/ci.yml`: `workflow_dispatch`; Decision 3's concurrency group; the `changes` job ("Changed files", `ubuntu-24.04`, a 5-minute timeout, checkout at depth 1 for a push and 2 for a pull request, Node 24, the script) with output `heavy`; `needs: changes` and the Decision 1 condition on `backend`, `integration`, `browser`, and `image`; `integration-shards` with `needs: [changes, integration]` and the same condition; `openspec-governance` and `frontend` unchanged; the 2.4 check passes on it
- [x] 3.2 `docs/architecture.md` "Delivery Gates": the `changes` job row, the light paths, what always runs, one run per push, the fail-safe, and the manual run; the Xcode paragraph no longer says CI minutes are metered (they are free on this public repository)
- [x] 3.3 `AGENTS.md` Docker and CI: "for each change that can affect them" (Decision 7)

## 4. Evidence and Review

- [x] 4.1 `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass on the branch; record them in the design
- [x] 4.2 Independent implementation review at the groups' tiers (T2 for group 2; T3, six reviewers, for group 3 and the whole change) until no material findings remain, recorded in the design
- [x] 4.3 After the owner's go-ahead: merge into `main` and upload it; record the landing run (every job runs, the workflow changed) and one manual run (`gh workflow run ci.yml --ref main`, every job) in the design
- [x] 4.4 Archive with spec sync on `main`, upload it, and record the archive run (only `changes`, `openspec-governance`, and `frontend` run) in the archived design
