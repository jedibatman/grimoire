## Context

Open Dependabot alerts on `main` at `575a287e`, 2026-12-24 (`gh api "repos/jedibatman/grimoire/dependabot/alerts?state=open"`):

| Alert | Package | Advisory | Severity | Locked | Fixed in | Brought in by |
| --- | --- | --- | --- | --- | --- | --- |
| 65 | `parse5` | GHSA-wp8c-jm64-5g84 | High | 8.0.1 | 8.1.1 | `jsdom` 29.1.1 (`^8.0.1`) |
| 64 | `semver` | GHSA-rfgr-cjwv-66j6 | Moderate | 7.8.5 | 7.8.6 | `@typescript-eslint/typescript-estree`, `eslint-plugin-vue`, `is-bun-module` |
| 62 | `glob` | GHSA-qxr8-q827-836c | Moderate | 13.0.7 | 14.0.6 | `js-beautify` 2.0.3 (`^13.0.6`) |
| 51 | `minimatch` | GHSA-g3hv-75wg-m249 | Moderate | 10.2.6 | 11.0.1 | `glob` 13.0.7 (`^10.2.2`), `editorconfig` 3.0.2 (`~10.2.4`) |
| 54 | `minimatch` | GHSA-c859-jr93-m5j4 | Moderate | 10.2.6 | 11.0.8 | the same two |

`js-beautify` comes from `@testing-library/vue` 8.1.0 → `@vue/test-utils` 2.6.0, and brings `editorconfig`. Each of these is the newest release its parent allows, and `js-beautify` 2.0.3 is the newest release of all.

### Why Dependabot's Own Updates Fail

Its run of 2026-12-23 for `parse5` (and those of 2026-12-18 for `semver` and `glob`) ended in `security_update_not_possible`. For an indirect dependency, Dependabot runs `pnpm update parse5@8.1.1 --lockfile-only --no-save -r`. Run on a copy of this lockfile, pnpm 10.17.1 exits 0 and leaves `parse5` at 8.0.1; the same command without the version moves it to 8.1.1. So for `parse5` the failure is in how Dependabot calls pnpm, not in the dependency ranges, and it will likely recur for other indirect dependencies here. For `glob` and `minimatch`, no version inside the declared ranges is fixed, so Dependabot could not have succeeded either way. Nothing in the repository's configuration causes this, and this change adds no Dependabot configuration.

## Goals / Non-Goals

**Goals:** leave no version in `pnpm-lock.yaml` inside an open alert's range, with the smallest lockfile change that does it.

**Non-Goals:** a new major version of a direct dependency; Dependabot configuration; a CI audit gate; upgrading packages no advisory names.

## Decisions

### 1. `parse5` and `semver`: refresh the lockfile

Both fixed versions lie inside the ranges every parent declares, so `pnpm update -r --lockfile-only parse5 semver` is enough (the requirement's second route). `parse5` 8.1.1 brings `entities` 9.0.0 in place of 8.0.0. The command also moves `vue-eslint-parser` to `eslint-scope` 9.1.3, which brings `@types/estree` 1.0.11, inside its declared range; `eslint` keeps 9.1.2, so the lockfile holds both. That is pnpm's re-resolution, not something an advisory needs.

`jsdom` 31 would also raise `parse5`, but it is a new major version of a direct dependency and is not needed.

### 2. `glob` and `minimatch`: remove `js-beautify` from under `@vue/test-utils`

The three alerts sit in one chain, `@vue/test-utils` → `js-beautify` → `glob` and `editorconfig` → `minimatch` 10. No release in it takes the fixes, and nothing here loads it: `@vue/test-utils` 2.6.0 carries `js-beautify`'s formatter inside its own bundle, and its published runtime files import only `vue`, `@vue/compiler-dom`, and `@vue/server-renderer`; its type declarations do not name `js-beautify` either. The `require('js-beautify')` strings in its bundles are inside a comment. Inside `js-beautify`, `glob` and `editorconfig` load only from its command line, which nothing here runs.

pnpm's `-` override value removes a dependency. `'@vue/test-utils>js-beautify': '-'` takes 14 packages out of the lockfile and adds none: `js-beautify`, `editorconfig`, `glob` 13.0.7, `minimatch` 10.2.6, `path-scurry`, `lru-cache`, `minipass`, `nopt`, `abbrev`, `config-chain`, `ini`, `proto-list`, `js-cookie`, and `@one-ini/wasm`.

The comment names GHSA-qxr8-q827-836c, GHSA-g3hv-75wg-m249, and GHSA-c859-jr93-m5j4, and says to remove the entry once `@vue/test-utils` stops declaring `js-beautify`, or starts loading it.

Considered and not chosen: overriding `js-beautify>glob` to 14.0.9 and `editorconfig>minimatch` to 11.0.10. It also clears the alerts, but forces two packages across a major version under parents that do not declare it, downloads more, and leaves the unused chain in place to raise the next alert.

### 3. One change for both routes

The requirement sends a fix that needs a new major version to its own OpenSpec change so that it gets its own decision and review. This change exists for that chain; the two refreshes ride along because they touch the same file and need no decision.

## Risks / Trade-offs

- **A later `@vue/test-utils` could load `js-beautify` again.** Every component test imports `@vue/test-utils` through `@testing-library/vue`, so a release that loads it at import would fail the frontend unit tests at once with a missing module. One that loads it only inside `.html()` would go unnoticed until a test calls `.html()`, which none does today; that test would then fail with the same clear error. The comment says what to do.
- **The override outlives its need.** The comment states when to remove it.
- **New advisories may name these versions later.** They would open new alerts and follow the same requirement.

## Evidence

Trial, 2026-12-24, on scratch copies of `package.json`, `src/frontend/package.json`, `pnpm-workspace.yaml`, and `pnpm-lock.yaml` with `--lockfile-only` (metadata only, no package downloaded): after Decisions 1 and 2, `pnpm audit` reports no known vulnerabilities, both `package.json` files are unchanged, and the lockfile holds `parse5` 8.1.1, `semver` 7.8.6, no `glob`, and `minimatch` 11.0.10 and 5.1.9 (which no alert's range covers).

Build on `change/close-remaining-npm-alerts/1`, cut from `main` at `37002794`, 2026-12-24 (tasks 2.1 to 2.4), in a new worktree with no earlier `node_modules`:
- The lockfile is byte-identical to the trial's. Both `package.json` files are unchanged. It holds `parse5` 8.1.1, `semver` 7.8.6, and `minimatch` 11.0.10 and 5.1.9, and no `glob`; `@fission-ai/openspec` stays 1.4.1.
- The frozen install downloaded four packages, `parse5` 8.1.1, `entities` 9.0.0, `eslint-scope` 9.1.3, and `@types/estree` 1.0.11, and took the other 508 from the local store.
- `pnpm audit`: no known vulnerabilities found.
- `js-beautify` does not resolve from `@vue/test-utils` (`MODULE_NOT_FOUND`). Its CommonJS and ES module files both load, and an uncommitted Vitest test got indented markup from `mount(...).html()` on a nested list.

Gate runs, 2026-12-24:
- Run 1 (load 770, while another session ran the iPhone simulator tests): .NET format passed; the frontend check stopped in the unit tests, 2,426 passed and 5 failed, each on Vitest's 5-second timeout, in `admin`, `catalog`, `collection`, `collectionLookup`, and `quickAdd`. Those five files passed alone (199 tests), as did the steps the stop skipped: the dev-proxy check, the build, and the bundle budgets.
- Run 2 (load 7, same files): `pnpm validate` passed in 10m14s. Frontend unit tests 2,431 passed; .NET 1,710, 5,908, and 461 passed, none failed, 12 explicit tests not run; the browser tests, image build, and `grimoire-validate` stack checks passed. `pnpm check:naming` and `pnpm check:write-set` passed on the committed build.

After the merge: the Repository Owner approved the merge and upload on 2026-12-24. `main` had gained only another change's plan files under `openspec/`, so the code merged is the code Run 2 validated, and the governance checks were rerun on the combined tree. GitHub received `main` at `7bde5e2e` and marked alerts 51, 54, 62, 64, and 65 fixed, with none dismissed and no open alert left.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1 (plan) | Independent general-purpose reviewer, 2026-12-24 | (1) The task meant to prove the first plan's two overrides (`js-beautify>glob` 14.0.9, `editorconfig>minimatch` 11.0.10) could pass without proving them: `js-beautify`'s command line swallows `editorconfig` errors, and a glob argument rewrites files in place. Minor: removing `js-beautify` was not considered; removal conditions unstated; `path-scurry` and `eslint-scope` moves under-reported; archive ordered before the alert check; Dependabot claim overstated | Took the removal route, which replaces both overrides and that task (Decision 2, task 2.3, and the delta spec); wrote the removal condition; corrected the `eslint-scope` and Dependabot statements; moved the archive after the alert check |
| 2 (plan) | Same reviewer, 2026-12-24 | (1) The kept scenario "Only a new major version fixes it" said such an advisory stays open until a major upgrade, which contradicted closing it by removal. Minor: "no route above" ambiguous; task 2.3 needs a clean install; two wording errors in Decision 2 and Risks. Confirmed the 14 removed packages, the load claims, and that pnpm 10.17.1 accepts and enforces the `-` override in full and filtered frozen checks | Scenario, requirement, task 2.3, Decision 2, and Risks corrected |
| 3 (plan) | Same reviewer, 2026-12-24 | None | Plan review closed: no further material findings |
| 1 (implementation) | Independent general-purpose reviewer, 2026-12-24 | None. It checked every open alert's range against the lockfile, traced what `@vue/test-utils` loads, and confirmed full and filtered frozen checks accept the override. Minor: the bundles hold commented `require('js-beautify')` strings | Decision 2 says so. No further material findings |
