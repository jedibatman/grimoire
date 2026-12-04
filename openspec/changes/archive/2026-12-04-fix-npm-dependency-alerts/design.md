## Context

Dependabot listed 60 open alerts on `main` on 2026-12-04 (`gh api "repos/jedibatman/grimoire/dependabot/alerts?state=open&per_page=100"`): 3 critical, 21 high, 31 moderate, 5 low. Fifty-four are on `pnpm-lock.yaml` and six on `src/frontend/package.json` (the direct `vite` and `vitest` pins, which repeat lockfile alerts). Every package is a frontend build, lint, or test tool, or the OpenSpec CLI's own dependency.

The release image cannot carry any of them. Its `frontend` stage runs `pnpm install` and `vite build`; the runtime stage copies only the built `wwwroot` and the published .NET output, with no Node runtime ("Release-Shaped Image"). The one thing that crosses is the Vue runtime code Vite bundles; `@vue/server-renderer`, the alerted Vue package, is server-side rendering, which the app does not import.

## Goals / Non-Goals

**Goals:** close every alert that a version inside the current major lines fixes, with the smallest lockfile change that does it, and record a rule for the next batch.

**Non-Goals:** major upgrades; a CI audit gate; Dependabot configuration; upgrading packages no advisory names.

## Alert Inventory

"Exposure" says where the package runs. None ships in the release image.

| Package | Alerts (severity) | Locked | Fixed by | Route | Brought in by | Exposure |
| --- | --- | --- | --- | --- | --- | --- |
| `handlebars` | 3 (2 critical, 1 moderate) | 4.7.9 | 4.7.10 | Direct: `eslint-plugin-boundaries` 7.4.5, whose `@boundaries/elements` 3.3.4 pins 4.7.10 | `eslint-plugin-boundaries` | Lint |
| `cross-spawn` | 2 (1 critical, 1 high) | 7.0.6 | 7.1.0 | Refresh under `eslint` (`^7.0.6`); scoped override under OpenSpec, which pins 7.0.6 | `eslint`, `@fission-ai/openspec`, `glob` 10 via `foreground-child` | Lint, governance |
| `vite` | 10 (2 high, 6 moderate, 2 low) | 8.1.5 | 8.1.6 | Direct: 8.1.7 | direct | Dev server, build |
| `vitest`, `@vitest/mocker` | 4 (moderate) | 4.1.10 | 4.1.12 | Direct: 4.1.12 | direct | Test |
| `@vue/server-renderer` | 1 (high) | 3.5.40 | 3.5.42 | Direct: `vue` 3.5.46 | `vue` | Not imported; build only |
| `source-map-js` | 1 (high) | 1.2.1 | 1.2.2 | Refresh: 1.3.0 | Vue compiler, `postcss` | Build |
| `nanoid` | 1 (high) | 3.3.16 | 3.3.18 | Refresh: 3.3.20 | `postcss` | Build |
| `postcss` | 1 (moderate) | 8.5.21 | 8.5.23 | Refresh: 8.5.34 | `vite`, Vue compiler | Build |
| `postcss-selector-parser` | 1 (moderate) | 7.1.4 | 7.1.6 | Refresh: 7.2.1 | `eslint-plugin-vue` | Lint |
| `undici` | 23 (7 high, 13 moderate, 3 low) | 7.28.0 | 7.30.1 | Refresh: 7.30.5 (`jsdom` 29.1.1 declares `^7.25.0`) | `jsdom` | Test |
| `brace-expansion` | 10 (8 high, 2 moderate) | 2.1.2, 5.0.7 | 2.1.7, 5.0.12 | Refresh: 2.1.8, 5.1.2, following `minimatch` | `minimatch` | Lint, test |
| `glob` | 1 (moderate) | 10.5.0 | 13.0.7 | Refresh: `@vue/test-utils` 2.6.0 (inside `@testing-library/vue`'s `^2.4.1`) brings `js-beautify` 2.0.3 and `glob` 13.0.7 | `js-beautify` | Test |
| `minimatch` | 2 (moderate) | 9.0.9, 10.2.5 | 11.0.8 | Lint paths: direct `eslint` 10.16.0 and `typescript-eslint` 8.74.0 move to 11.0.10. Test path: **left open** (Decision 5) | `eslint`, `typescript-eslint`, `js-beautify` | Lint, test |

`pnpm audit` on the trial lockfile also names two advisories outside the 60: `zod` 4.4.3 under OpenSpec (GHSA-mrhx-c7xc-m3w5, high, fixed in 4.6.6), which Dependabot listed as alert 41 and auto-dismissed; OpenSpec declares `^4.0.17`, so a refresh to 4.6.7 fixes it. And `glob` 13.0.5 to 14.0.5 (GHSA-qxr8-q827-836c, moderate, published 2026-12-01, fixed only in 14.0.6), which covers the 13.0.7 that closes alert 52, so Dependabot will open a new alert for it after the merge.

## Decisions

### 1. Direct upgrades: the smallest move that fixes, at least a week old

Each direct dependency an advisory reaches takes the newest patch of its current minor version published by 2026-11-27, a week before this change. When no patch of the current minor fixes it, it takes the newest release in its current major version published by that date. It stays an exact pin. A week lets a bad publish be noticed and pulled.

| Package | From | To | Why that version |
| --- | --- | --- | --- |
| `vue` | 3.5.40 | 3.5.46 (2026-11-20) | Patch; 3.5.47 is one day old |
| `vite` | 8.1.5 | 8.1.7 (2026-11-09) | Patch |
| `vitest` | 4.1.10 | 4.1.12 (2026-10-15) | Patch; brings `@vitest/mocker` 4.1.12 |
| `eslint` | 10.7.0 | 10.16.0 (2026-11-27) | `minimatch` 11 arrives only from 10.15.0 |
| `typescript-eslint` | 8.65.0 | 8.74.0 (2026-11-23) | `typescript-estree` takes `minimatch` 11 only from 8.73.0 |
| `eslint-plugin-boundaries` | 7.1.0 | 7.4.5 (2026-11-25) | 7.1.0 has no later patch; 7.1.0 pins `handlebars` 4.7.9 |

Packages no advisory reaches keep their pins, including `eslint-plugin-vue`, whose 10.13.0 is four days old and would add an unmet `vue-eslint-parser` peer.

### 2. Transitive refreshes stay inside the declared ranges

`pnpm update -r --lockfile-only <names>` re-resolves only the named packages, each within the ranges its parents declare, so the lockfile moves no further than the advisories need. The names are `@vue/test-utils`, `undici`, `postcss`, `postcss-selector-parser`, `nanoid`, `source-map-js`, `cross-spawn`, `brace-expansion`, `handlebars`, `glob`, `@vitest/mocker`, and `zod`. A transitive package may cross a major version this way, as `js-beautify` 1 → 2 and `glob` 10 → 13 do under `@vue/test-utils` 2.6.0, and as `minimatch` 10 → 11 does under the new `eslint`; the new requirement allows that because a parent's own release chose it. Transitive versions are not held to Decision 1's week: their parents' ranges choose them, and an override to hold them back would be the very override Decision 4 rations. `cross-spawn` 7.1.0 to 7.1.2, the only fixed line, are all younger than a week.

### 3. The override lives in `pnpm-workspace.yaml`

pnpm 10 reads `overrides` from `pnpm-workspace.yaml`, which already holds the repository's other pnpm settings (`onlyBuiltDependencies`, `peerDependencyRules`) with a comment on each. JSON in `package.json` cannot carry the comment the new requirement asks for. Keeping it there also leaves the root `package.json`, which `track-and-shorten-validation` shares, untouched. The Dockerfile already copies `pnpm-workspace.yaml` into the `frontend` stage, so the frozen install there reads the same settings.

### 4. One scoped override: `@fission-ai/openspec>cross-spawn` → 7.1.2

"Repository-pinned OpenSpec CLI" holds OpenSpec at 1.4.1. Every 1.x release that lists `cross-spawn`, 1.4.0 through 1.17.0, pins 7.0.6 exactly, so neither an upgrade nor a refresh reaches 7.1.0. The entry's comment names GHSA-ghv9-86vm-4v8m and GHSA-m6qr-m48x-3xhh and says to remove it once the pinned OpenSpec depends on `cross-spawn` 7.1.0 or later. The override is scoped to OpenSpec, so `eslint`'s own `cross-spawn` follows its range. It is the only override: every other alert closes through Decisions 1 and 2.

### 5. The `js-beautify` chain is left open

`@testing-library/vue` → `@vue/test-utils` → `js-beautify` → `glob` 13 and `editorconfig` 3 → `minimatch` 10. `glob` 13.0.7 declares `minimatch` `^10.2.2` and `editorconfig` 3.0.2 declares `~10.2.4`, and no 10.x release fixes alerts 51 and 54. GHSA-qxr8-q827-836c is fixed only in `glob` 14. Closing them needs `minimatch` 11 and `glob` 14 under packages that declare 10 and 13: two overrides across major versions, which the new requirement routes to their own change. The exposure is close to none: `@vue/test-utils` calls `js-beautify` only to format `.html()` output, and `src/frontend` makes no `.html()` call and no snapshot.

## Risks / Trade-offs

- **Lint rules shift with `eslint` 10.16.0 and `typescript-eslint` 8.74.0.** `pnpm validate` runs lint with `--max-warnings 0`; the trial's lint passed clean. A new finding would need a frontend source edit, which is outside the write set: it stops the build and widens the write set through `pnpm change:claim` first.
- **`@vue/test-utils` 2.6.0 changes component-test helpers.** The 1,419 frontend tests are the proof.
- **The lockfile diff is large** (about 1,200 lines), mostly integrity and peer-suffix churn from the `vue`, `vite`, and `eslint` moves, plus patch re-resolution under re-suffixed peers (`semver` 7.8.5 → 7.8.6 under `vue-eslint-parser`).
- **Two frontend tests flake under full-suite load on unmodified `main`.** `glossary.test.ts` "shows a Glossary link after Rules Support" and `rulesSupport.test.ts` "shows a Rules Support link after Catalog" failed in two full `vitest run`s on `main` at `24bda332` and pass alone. They are not this change's; the evidence records them if they recur.

## Evidence

Trial on a detached worktree of `main` at `24bda332`, 2026-12-04: the frozen install succeeds, including the Dockerfile's filtered `pnpm install --frozen-lockfile --filter @grimoire/frontend` (which fails with `ERR_PNPM_LOCKFILE_CONFIG_MISMATCH` when the override is removed, so pnpm reads it from `pnpm-workspace.yaml`); `pnpm audit` reports only the Decision 5 chain (2 `minimatch`, 1 `glob`) and the `zod` advisory before its refresh; and `pnpm --filter @grimoire/frontend run check` passes contract, lint, boundary, and type checks, then stops at the unit tests on the same two flakes as `main`. Build and bundle budgets are not yet run on the new versions; task 3.1 covers them.

Build on `change/fix-npm-dependency-alerts/1`, cut from `main` at `46a66c0e`, 2026-12-04 (tasks 2.1 to 2.4): the lockfile resolves `vue`/`@vue/server-renderer` 3.5.46 (`vue-router`'s `@vue-macros/common` keeps its own 3.5.40 compiler copy, build-time only, which no advisory reaches), `vite` 8.1.7, `vitest`/`@vitest/mocker` 4.1.12, `handlebars` 4.7.10, `cross-spawn` 7.1.2 (one version; the lockfile records the override), `undici` 7.30.5, `postcss` 8.5.34, `nanoid` 3.3.20, `source-map-js` 1.3.0, `postcss-selector-parser` 7.2.1, `brace-expansion` 2.1.8 and 5.1.2, `glob` 13.0.7, `zod` 4.6.7, and `minimatch` 11.0.10 on every path but the Decision 5 chain's 10.2.6 (and 5.1.9, which no advisory reaches). `@fission-ai/openspec` stays 1.4.1. `pnpm install --frozen-lockfile` passes. `pnpm audit`: 0 critical, 0 high, 3 moderate, 0 low, namely GHSA-g3hv-75wg-m249 and GHSA-c859-jr93-m5j4 on `minimatch` 10.2.6 and GHSA-qxr8-q827-836c on `glob` 13.0.7.

Gate runs on the build, 2026-12-04, with other repositories' jobs loading the machine:
- Run 1 (load 56): stopped in the frontend unit tests on `rulesSupport.test.ts` "shows a Rules Support link after Catalog", the flake that also fails on unmodified `main` (Risks).
- Run 2 (load 21): every lane passed but one test. Frontend check (lint, types, 1,419 unit tests, build, bundle budgets), release Playwright, script tests, EF model checks, image build, and the clean-volume stack start, verify, and restart gates passed; `Grimoire.Server.Tests` 445 and `Grimoire.GameRules.Tests` 1,710 passed. `Grimoire.Server.IntegrationTests` passed 5,040 and failed `JobLifecyclePostgreSqlTests.Case15StuckSignalRowIsRescuedSoTheNextDailySignalRuns`, a known minute-boundary flake this change cannot reach (no .NET input changed); it passed when rerun alone.
- Run 3 (load 24, on the merge of `main` at `03784d77`, which added only OpenSpec archive files): stopped again in the frontend unit tests on the same `rulesSupport.test.ts` flake.

Every lane has passed on this code, but no single run has passed end to end: two pre-existing, load-sensitive flakes (one frontend, one .NET) have each stopped a run. Task 3.1 stays open until one run passes, on a quieter machine or after those flakes are fixed.

End-to-end gate, 2026-12-04: after the orchestrator merged the branch into `main` (`1d516a1c`, index equal to the branch tree) and `fix-frontend-navigation-test-flakes` fixed the frontend flake, `pnpm validate` passed in one run on the merge of that fix with `main` at `a39dfe79`, which contains this change: every step and lane passed with 0 failures in 13m54s at a starting load of 8.09 on 14 CPUs. `pnpm check:naming` and `pnpm check:write-set` (5 paths, all claimed) pass.

After the owner-approved upload of `main` (`24bda332..2c2223e6`, 2026-12-04), Dependabot's open list shows exactly the Decision 5 alerts: 51 and 54 (`minimatch`) and 62 (`glob`, GHSA-qxr8-q827-836c), which replaces 52 as expected. The other 58 are closed.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1 (plan) | Independent general-purpose reviewer, 2026-12-04 | (1) The requirement's major-version rule forbade the plan's own transitive major moves (`minimatch` 11, `glob` 13, `js-beautify` 2). (2) Decision 1's rule ("newest week-old release in the major") did not produce `vite` 8.1.7 and did not explain `eslint-plugin-boundaries` 7.4.5. Minor: per-package severity and manifest counts; `zod` was auto-dismissed alert 41, not missed; the `glob` 13.0.7 trade; Decision 5 exposure; write-set gap for a lint fix; Evidence overclaimed build and budgets; no refresh scenario; task 2.3 names; override comment | Requirement scopes the major rule to direct dependencies and overrides and lets transitive packages cross majors through the first two routes, with a refresh scenario; Decision 1 states one rule with a version table; counts, `zod`, `glob`, exposure, Evidence, Risks, task 2.3, task 3.3, and the override comment corrected |
| 2 (plan) | Same reviewer, 2026-12-04 | None. It replayed tasks 2.1 to 2.3 from `main` and got a lockfile byte-identical to the trial's; `pnpm audit` then names only the Decision 5 chain. Minor: `@vitest/mocker` in the refresh list is a no-op once `vitest` is pinned; the week rule is design policy, not a requirement | Kept both as they are. Plan review closed: no further material findings |
| 1 (implementation) | Independent general-purpose reviewer, 2026-12-04 | None. It mapped all 60 alert ranges against the lockfile (58 closed; 51 and 54 open on `minimatch` 10.2.6; 52 closed, with GHSA-qxr8 now on `glob` 13.0.7), found no unexplained version jumps, and confirmed the override, pins, ticks, and Evidence. Minor: Evidence implied no 3.5.40 Vue compiler remains; `semver` patch move unexplained; `check:write-set` must run after the commit | Evidence and Risks reworded; `check:write-set` rerun after the commit. No further material findings |
