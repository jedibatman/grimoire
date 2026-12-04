## Context

`fix-frontend-navigation-test-flakes` added `loadRouteViews` (`src/frontend/src/app/routeViews.ts`) and loaded, in `beforeAll`, the 20 route views that eleven test files reach through a navigation they do not await. Its rule exempted awaited navigations, because nothing races them: `router.isReady()` waits for the view as long as the test lets it. Its own load runs found that exemption is where the next failures are. The test lets the load run only as long as Vitest's default 5 second budget for the whole test, and near load 100 a large view's cold load, plus the test's real work, passes it. Its Evidence also found the shell's async slot components loading inside a 1000 millisecond wait, the same defect as its own through a different loader.

Vitest gives each test file its own module graph. In a full run the Vite server transforms each module once for all files, but each file still evaluates every module it imports, and the first file to ask for a module also waits for its transform. The only lazy modules in the app are the route views (`import()` components in each feature's `index.ts`) and the three catalog slot components `AppShell.vue` passes to `defineAsyncComponent` (`loadCatalogListContext`, `loadCatalogListBanner`, `loadCatalogPrintAction` from `@/features/collection`). A repository search for `import(` and `defineAsyncComponent(` outside tests and comments finds no others.

### Measurements (2026-12-04)

**The first test of each named file is the slow one.** A full `vitest run` on `main` at `2c2223e6`, load 8 to 14:

| File | First test | Median of the file's other tests |
| --- | --- | --- |
| `DeckImportPanel.test.ts` | 1924 ms | about 140 ms |
| `DeckWorkspaceView.test.ts` | 1615 ms | about 110 ms |
| `adminAnalytics.test.ts` | 1358 ms | about 95 ms |
| `catalog.test.ts` | 862 ms | about 85 ms |
| `collection.test.ts` | 834 ms | about 100 ms |

**Loading the views first removes most of it in the deck and admin files, and a fifth to about two thirds elsewhere.** The six named files together, three runs without and three with a temporary setup file that loaded every route view and the shell's slots in `beforeAll`, alternating, at load 51 to 58 from other sessions (first test, milliseconds):

| File | Cold | Views loaded first |
| --- | --- | --- |
| `DeckImportPanel` | 2647, 2549, 1667 | 1364, 906, 983 |
| `DeckWorkspaceView` | 2197, 2027, 1399 | 641, 365, 417 |
| `adminAnalytics` | 1419, 1517, 1335 | 859, 478, 609 |
| `productEvents` | 1533, 1369, 1147 | 997, 698, 896 |
| `collection` | 1470, 1493, 942 | 998, 544, 561 |
| `catalog` | 1342, 1176, 763 | 1016, 628, 625 |

**Where the deck import test's time goes.** A temporary copy of its first test with timing marks, run alone at load about 40: `renderDeckRoute` (which awaits the deck view's load through `router.isReady()`) took 1258 and 962 ms cold, and 41 and 44 ms with the views loaded first; every later step together took about 400 ms either way. So the cold load dominates the awaited first render; the rest of the first test is its real work, about a quarter of the cold total. For the catalog, collection, and `productEvents` first tests, loaded views still left 544 to 1016 ms against about 85 to 100 ms for later tests, so there the cold load is a fifth to about two thirds of the time; the side-by-side rounds (Evidence) are what show its removal is enough.

### Every File With An In-Test Load

A probe setup file mocked `vue-router`'s `createRouter` to wrap every route's loader in every router the suite builds (the recipe in `fix-frontend-navigation-test-flakes`'s design), and mocked `@/features/collection` to wrap the three slot loaders. It logged each loader's first call with its time and whether a test or a hook was running. One full run on `617af7c0` (that change's branch) at load about 36 logged in-test first loads in 23 files; a second run on this change's prototype found five more small ones (accounts confirm views, at 4 to 45 ms). The largest: `deck` 2576 and 2585 ms (`DeckImportPanel`, `DeckWorkspaceView`), `admin` 1366 ms (`adminAnalytics`) and 1234 ms (`admin.test.ts`), `playtest` 1094 ms, `catalog` 845 ms, `settings` 698 ms, `home` 493 ms (`admin.test.ts`), `collection` 456 ms, `decks` 417 ms. The slots loaded inside tests in seven files, some still loading after their test ended.

| File | Routes | Shell slots |
| --- | --- | --- |
| `src/app/admin.test.ts` | `admin`, `admin-job`, `home`, `log-in` | |
| `src/app/analytics.test.ts` | `collection`, `log-in` | |
| `src/app/antiforgeryRotation.test.ts` | `catalog`, `check-email`, `log-in`, `magic-link-confirm` | yes |
| `src/app/authorizeContinue.test.ts` | `check-email`, `external-approval-confirm`, `home`, `log-in`, `magic-link-confirm` | |
| `src/app/catalog.test.ts` | `catalog`, `catalog-card`, `home`, `log-in` | yes |
| `src/app/collection.test.ts` | `catalog`, `catalog-card`, `collection`, `collection-card`, `collection-new`, `log-in` | yes |
| `src/app/collectionImport.test.ts` | `collection`, `collection-import` | |
| `src/app/glossary.test.ts` | `glossary`, `glossary-mechanic`, `home`, `log-in` | |
| `src/app/home.test.ts` | `home` | |
| `src/app/identities.test.ts` | `catalog`, `check-email`, `external-approval-confirm`, `log-in`, `settings` | yes |
| `src/app/linkTokens.test.ts` | `collection`, `email-change-confirm`, `external-approval-confirm`, `home`, `log-in`, `magic-link-confirm`, `settings` | |
| `src/app/rulesSupport.test.ts` | `catalog-card`, `home`, `rules-support`, `rules-support-format` | yes |
| `src/app/session.test.ts` | `catalog`, `check-email`, `home`, `log-in`, `magic-link-confirm` | yes |
| `src/app/settings.test.ts` | `email-change-confirm`, `home`, `log-in`, `magic-link-confirm`, `settings` | |
| `src/features/accounts/accounts.test.ts` | `check-email`, `external-approval-confirm`, `log-in`, `magic-link-confirm` | |
| `src/features/admin/adminAnalytics.test.ts` | `admin`, `home` | |
| `src/features/analytics/AnalyticsDashboardView.test.ts` | `analytics` | |
| `src/features/collection/productEvents.test.ts` | `catalog`, `catalog-card`, `collection`, `collection-card`, `collection-new` | yes |
| `src/features/decks/DeckFormView.test.ts` | `deck`, `deck-new` | |
| `src/features/decks/DeckImportPanel.test.ts` | `deck` | |
| `src/features/decks/DeckListView.test.ts` | `decks` | |
| `src/features/decks/DeckWorkspaceView.test.ts` | `deck` | |
| `src/features/playtest/PlaytestView.test.ts` | `playtest` | |

The table includes the routes `fix-frontend-navigation-test-flakes` already loads. Several route names share one loader function (`magic-link` and `magic-link-confirm`, for instance); the table names the route the probe saw. A file's own harness router (decks, playtest, analytics, accounts) builds from the same feature route records, or from inline loaders of the same modules, so loading through `featureRoutes` loads the module that router uses.

To rerun the probe, extend that change's `createRouter` recipe: in the same temporary setup file, also `vi.mock('@/features/collection', ...)` with an inline factory that returns the real module with the three slot loaders wrapped, and append, for each loader's first call, its time and `globalThis.__vitest_worker__.current`'s type and name to a scratch file with `appendFileSync` (writing to stdout loses lines under some reporters). Read the lines logged while a test (not a hook) runs. With this change, those lines show only re-awaits of modules the file already loaded through `beforeAll`, at 1 to 7 ms under load, which is the logging's own scheduling. Small views can load cold in under 10 ms too, so the check is identity, not time: every in-test first load must be of a route or slot the file loads in `beforeAll`. To see every cold load regardless of order, make `loadRouteViews` and `loadShellSlots` no-ops for the probe run.

## Goals / Non-Goals

**Goals:** take every lazy module's cold load out of every test's time budget and every wait, without raising a timeout, and widen the requirement so the next test follows the rule.

**Non-Goals:**
- The time left in a test once its modules are loaded. The slowest test in rounds A1 to A3, at load 47 to 138, was the deck import test's first case, at 2.5 to 3.1 seconds (Evidence); it is a long flow, and its real work is not a defect.
- Faster transforms or CSS processing (`css: true`), or Vitest's experimental module cache. Each would change every test's environment to save time that this change moves out of the budget instead.
- A global setup file that loads every view: measured by `fix-frontend-navigation-test-flakes` at about 30% more suite work, and still true here (each file would evaluate views it never renders).
- A permanent guard that fails a test on an in-test cold load. It would need a hook in application code; the requirement, the helpers' comments, and the probe recipe cover the next test.
- Application code. `AppShell.vue` keeps its own `defineAsyncComponent` calls; the bundle and its budgets are unchanged.
- The explicit 3000 ms waits in `admin.test.ts` and `adminAnalytics.test.ts`. Their comments justify them by slow jsdom queries over large tables, not module loading, so the requirement does not reach them.

## Decisions

### 1. Load every lazy module a file's tests render, awaited or not

Each file in the table loads its routes, and the shell's slots where marked, before its tests run. The awaited exemption goes: an awaited load has no wait to lose, but it spends the test's 5 second budget, and the Evidence shows that is enough to fail near load 100. Covering only the six named files was rejected: the small loads are the same defect at a smaller size, a test that grows would cross whatever threshold was picked, and loading a module before the tests costs nothing the test would not pay anyway. The test-order exemption also goes, because each file now lists everything its tests render.

### 2. In `beforeAll`, under the hook's 10 second budget

The loads stay in `beforeAll`, as `fix-frontend-navigation-test-flakes` placed them: one budget per file, reported as a hook failure when exceeded. Measured at load 105 to 155, the longest hook load was 4.7 seconds (both deck files, which load together at the start of the run with every other file), and the others at most 3.8 seconds. A top-level `await` in each test module would load during collection, which Vitest does not time at all; it is the fallback, taken if any hook load measured in task 3.1 passes 7 seconds. Raising `testTimeout` or `hookTimeout` was rejected: it hides a slower view and still fails on a slower machine.

### 3. A helper for the shell's slots beside `loadRouteViews`

`routeViews.ts` exports `shellSlotLoaders`, the three loaders `AppShell.vue` passes to `defineAsyncComponent`, imported from `@/features/collection` as the shell imports them, and `loadShellSlots(loaders = shellSlotLoaders): Promise<void>`, which awaits each. A file whose tests render a catalog page inside the shell adds `beforeAll(() => loadShellSlots())`. The `loaders` parameter lets `routeViews.test.ts` prove the helper awaits every loader with held promises. The list could drift if the shell gains a slot, so `routeViews.test.ts` also reads `AppShell.vue` as text (`?raw`) and asserts that every `defineAsyncComponent(` call there passes a bare loader name, and that those names are, in order, the ones in `shellSlotLoaders`, and that the list holds the three collection loaders by identity. Exporting the list from application code for tests alone was rejected.

`loadRouteViews` keeps its signature and errors. Its comment widens to the new rule.

### 4. Rename and widen the requirement

"Navigation Test Waits Exclude Cold View Loads" becomes "Frontend Tests Load Lazy Modules Before Their Tests". It keeps the navigation scenario and the unknown-route scenario, drops the awaited and test-order exemptions, and adds a scenario for the awaited large view and one for the shell slot. A second requirement beside the first was rejected: the two would overlap, and the first's exemption would contradict the second.

## Interfaces

- **Consumes:** `featureRoutes` (`src/app/features.ts`); the three slot loaders exported by `src/features/collection/index.ts`; the existing `loadRouteViews`.
- **Produces:** `shellSlotLoaders` and `loadShellSlots` in `src/app/routeViews.ts`, test-only. The lint boundaries already let `src/app` import a feature's `index.ts`, and let feature tests import `@/app/routeViews`, as `fix-frontend-navigation-test-flakes` does.

## Review Focus

- Every file in the table, and no other, gains or widens its `beforeAll`; each list matches the probe.
- No timeout changes anywhere; no application code changes.
- The helper tests fail against a helper that calls loaders without awaiting them.
- The Evidence comes from runs of `main` and the branch side by side, not from separate runs at different loads. Until task 3.1 runs against a `main` that has `fix-frontend-navigation-test-flakes`, the gain on the files that change already covered is partly that change's.

## Risks / Trade-offs

- **Hook budget near load 150.** 4.7 seconds of 10. If it nears the budget on a slower machine, Decision 2's fallback moves the loads to collection.
- **Lists drift.** A new view or slot rendered by an existing file loads in-test until someone adds it. The requirement and probe recipe name the check; review of that change applies it.
- **Tests no longer see a cold load.** Nothing asserts on one; the bundle budgets and the release browser checks cover real chunk loading.

## Evidence

**Red and green, side by side.** Each round ran `main` at `1f35a499` (in a scratch worktree, without `fix-frontend-navigation-test-flakes`) and the prototype of this change (on `617af7c0` with `1f35a499` merged in) concurrently, full `vitest run` with the JSON reporter, with 60 busy-loop processes started 25 seconds before:

| Round | Load at start, middle, end | `main` | This change |
| --- | --- | --- | --- |
| A1 | 47, 64, 126 | 4 failed: `DeckImportPanel` and `DeckWorkspaceView` first tests at 5 s, Rules Support, Glossary | 1423 passed; slowest test 2.5 s (the deck import first test) |
| A2 | 111, 113, 135 | the same 4 | 1423 passed; slowest 3.1 s (the same) |
| A3 | 132, 132, 138 | the same 4 | 1423 passed; slowest 2.6 s (the same) |
| B1 | 105, —, 155 | 3 failed: `DeckImportPanel` at 5 s, Rules Support, Glossary | 1423 passed; slowest 1.5 s; longest hook load 4.7 s |

In round A3 on `main`, the other named first tests ran at 4.7 s (`productEvents` index events), 4.6 s (`adminAnalytics`), and 4.1 s (`collection`), just inside the budget. Rules Support and Glossary are `fix-frontend-navigation-test-flakes`'s failures, which `1f35a499` lacks.

The prototype's 4.7 s hook load comes from round B1 alone. Task 3.1's rounds, against a `main` with `fix-frontend-navigation-test-flakes` merged, replace this table and time every hook load.

## Plan Review Evidence

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1 | Independent general-purpose agent, 2026-12-04 | M1: the requirement forbade any test from cold-loading a module in its budget, which the helpers' own default-list tests do. It reran the probe with the helpers turned into no-ops at load about 52 and found in-test first loads in exactly the table's 23 files and routes; it confirmed the harness routers use the feature route records and that `hookTimeout` is 10 s. Minor: overstated proposal range and dominance claim; the 2.5 to 3.1 s figures credited to the wrong load; the Evidence table mixes in the predecessor; the hook margin rests on one round; the probe recipe lost lines through stdout; the branch's order of steps; task 1.3's gate already met; a cheap guard against slot-list drift; the 3000 ms waits in the admin tests could read as violations | The requirement exempts the helpers' own tests and speaks of tests that render a lazy module. The default-list test now checks identity and reads `AppShell.vue` as text instead of loading (Decision 3, task 2.2). Proposal and design figures corrected; dominance stated per file; Review Focus and Evidence say task 3.1 replaces the prototype table; task 3.1 times every hook load, with a 7 s trigger for Decision 2's fallback; the probe recipe appends to a file and can disable the helpers; tasks name the merge after the claim; Non-Goals name the 3000 ms waits |
| 2 | Independent general-purpose agent, 2026-12-04 | None. It confirmed each round 1 fix, matched all 23 files' lists to the table and the 25 changed paths to the write set, and ran an archive against a scratch copy of `main`'s specs: the rename and modification apply. Minor: one deck test failed in three of four rounds, not four; the slowest-test figures were not attributed; the probe's time bar could not tell a small cold load from a re-await; the slot guard missed an inline loader; no task checked that no timeout changed; "a quarter to a half" understated the range | Proposal and design corrected; Evidence names the slowest test; task 2.4 checks identity; the guard also counts every `defineAsyncComponent(` call; task 3.3 checks the diff for timeouts. No further material findings |

## Implementation Review

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
