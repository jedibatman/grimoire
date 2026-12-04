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

To rerun the probe, extend that change's `createRouter` recipe: in the same temporary setup file, also `vi.mock('@/features/collection', ...)` with an inline factory that returns the real module with the three slot loaders wrapped, and append, for each loader's first call, its time and `globalThis.__vitest_worker__.current`'s type and name to a scratch file with `appendFileSync` (writing to stdout loses lines under some reporters). Read the lines logged while a test (not a hook) runs. With this change, those lines show only re-awaits of modules the file already loaded up front, usually under 10 ms but up to about 80 ms under load, which is the logging's own scheduling. Small views can load cold in under 10 ms too, so the check is identity, not time: every in-test first load must be of a route or slot the file loads up front, or of a sibling route whose loader imports the same module (about 0.1 ms). To see every cold load regardless of order, make `loadRouteViews` and `loadShellSlots` no-ops for the probe run.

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

Each file in the table loads its routes, and the shell's slots where marked, before its tests run (Decision 2 says when). The awaited exemption goes: an awaited load has no wait to lose, but it spends the test's 5 second budget, and the Evidence shows that is enough to fail near load 100. Covering only the six named files was rejected: the small loads are the same defect at a smaller size, a test that grows would cross whatever threshold was picked, and loading a module before the tests costs nothing the test would not pay anyway. The test-order exemption also goes, because each file now lists everything its tests render.

### 2. With a top-level `await`, while Vitest collects the file

Each file awaits its loads at the top level of the module, so they run while Vitest imports the file to collect its tests. Vitest's runner calls `runner.importFile(filepath, "collect")` with no timeout (`@vitest/runner` 4.1.12), so no test or hook budget covers the load. A failed load still fails the file, naming the route.

The plan first kept the loads in `beforeAll`, as `fix-frontend-navigation-test-flakes` placed them, under the hook's 10 second budget, with a top-level `await` as the fallback if any hook load measured in task 3.1 passed 7 seconds. Task 3.1's first three rounds (C1 to C3, Evidence) measured hook loads of 5.8 to 7.4 seconds for the deck files at load 63 to 134, because every file starts at once and the deck view's transform and evaluation contend with all of them. The fallback was taken on 2026-12-04: a margin under 1.4 to 1 is the next load-dependent failure. Raising `testTimeout` or `hookTimeout` stays rejected: it hides a slower view and still fails on a slower machine.

The cost is that an import that never settles would hang its file rather than time out. A transform or evaluation error rejects, so the file fails; nothing in a view's module waits on the network or a timer.

### 3. A helper for the shell's slots beside `loadRouteViews`

`routeViews.ts` exports `shellSlotLoaders`, the three loaders `AppShell.vue` passes to `defineAsyncComponent`, imported from `@/features/collection` as the shell imports them, and `loadShellSlots(loaders = shellSlotLoaders): Promise<void>`, which awaits each. A file whose tests render a catalog page inside the shell adds `await loadShellSlots()` beside its `loadRouteViews` call. The `loaders` parameter lets `routeViews.test.ts` prove the helper awaits every loader with held promises. The list could drift if the shell gains a slot, so `routeViews.test.ts` also reads `AppShell.vue` as text (`?raw`) and asserts that every `defineAsyncComponent(` call there passes a bare loader name, and that those names are, in order, the ones in `shellSlotLoaders`, and that the list holds the three collection loaders by identity. Exporting the list from application code for tests alone was rejected.

`loadRouteViews` keeps its signature and errors. Its comment widens to the new rule and names the top-level `await`.

### 4. Rename and widen the requirement

"Navigation Test Waits Exclude Cold View Loads" becomes "Frontend Tests Load Lazy Modules Before Their Tests". It keeps the navigation scenario and the unknown-route scenario, drops the awaited and test-order exemptions, and adds a scenario for the awaited large view and one for the shell slot. A second requirement beside the first was rejected: the two would overlap, and the first's exemption would contradict the second.

## Interfaces

- **Consumes:** `featureRoutes` (`src/app/features.ts`); the three slot loaders exported by `src/features/collection/index.ts`; the existing `loadRouteViews`.
- **Produces:** `shellSlotLoaders` and `loadShellSlots` in `src/app/routeViews.ts`, test-only. The lint boundaries already let `src/app` import a feature's `index.ts`, and let feature tests import `@/app/routeViews`, as `fix-frontend-navigation-test-flakes` does.

## Review Focus

- Every file in the table, and no other, awaits its loads at the top level, and no `beforeAll` load remains; each list matches the probe.
- No timeout changes anywhere; no application code changes.
- The helper tests fail against a helper that calls loaders without awaiting them.
- The Evidence comes from runs of `main` and the branch side by side, not from separate runs at different loads.

## Risks / Trade-offs

- **An import that never settles hangs its file.** Decision 2 explains why none does today; CI's job `timeout-minutes` bounds it.
- **Filtered runs pay every collected file's loads.** With `-t` or `.only`, a file with no matching test used to skip its `beforeAll`; now it still loads its modules while it is collected. That costs time, never a failure.
- **Lists drift.** A new view or slot rendered by an existing file loads in-test until someone adds it. The requirement and probe recipe name the check; review of that change applies it.
- **Tests no longer see a cold load.** Nothing asserts on one; the bundle budgets and the release browser checks cover real chunk loading.

## Evidence

**Prototype rounds, 2026-12-04.** Against `main` at `1f35a499`, which lacked `fix-frontend-navigation-test-flakes`, with the loads in `beforeAll`: four rounds at load 47 to 155, `main` failed 3 or 4 tests in each (both deck first tests at 5 s in three rounds, `DeckImportPanel` alone in the fourth, plus that change's Rules Support and Glossary waits); the prototype passed every test. These rounds motivated the plan; the rounds below replace them.

**Probe (task 2.4).** Two full runs of the probe recipe on the branch, made before Decision 2's fallback with the loads in `beforeAll` (the lists are unchanged since; the C and D load logs show the same 33 file and helper pairs), and one after it (below), logging to a scratch file, at load 53 to 58 (other sessions held the machine above the planned 30; identity, the check, does not depend on load): 61 files and 1424 of 1425 tests passed in each. The one failure is `routeViews.test.ts`'s shell-source guard, because the probe replaces the slot loaders with anonymous wrappers; it passes without the probe. Each run logged 81 in-test first loads; 76 are of routes or slots the file loads up front, and the other 5 are `catalog-print`, `collection-edit`, and `deck-edit`, sibling routes whose loaders import the same module as a listed route (`CatalogDetailView.vue`, `CollectionFormView.vue`, `DeckFormView.vue`), at 0.1 to 0.2 ms. The slowest re-await was 77 ms (`collection-new` in `productEvents`, run 2), the logging's own scheduling under load. The run after the fallback, on the final code at load 14 to 16, gave the same result: 81 in-test first loads, the same 5 sibling routes, the slowest at 0.8 ms; all 21 slot loads ran while Vitest collected their files (the probe logs the file's suite as the current task).

**Red and green, side by side (task 3.1).** Each round ran `main` at `5aa8fa34` (with `fix-frontend-navigation-test-flakes` merged and archived, in a scratch worktree) and the branch concurrently, full `vitest run` with the JSON reporter, with 45 busy-loop processes started 25 seconds before. A temporary wrapper, since removed, appended each load's duration to a scratch file.

Rounds C1 to C3, with the loads in `beforeAll`:

| Round | Load at start, middle, end | `main` | The branch | Longest load |
| --- | --- | --- | --- | --- |
| C1 | 63, 77, 115 | 2 failed at 5 s: `DeckImportPanel`, `DeckWorkspaceView` first tests | 1425 passed; slowest test 2.8 s | 7.4 s (`DeckWorkspaceView` hook) |
| C2 | 105, 107, 122 | 3 failed at 5 s: the same two and `adminAnalytics` "starts empty…" | 1425 passed; slowest 2.6 s | 5.8 s (both deck hooks) |
| C3 | 112, 115, 134 | 2 failed at 5 s: the deck first tests | 1425 passed; slowest 2.1 s | 6.5 s (`DeckImportPanel` hook) |

C1 passed the 7 second trigger, so Decision 2's fallback was taken. Rounds D1 to D3, with the loads at the top level:

| Round | Load at start, middle, end | `main` | The branch | Longest load |
| --- | --- | --- | --- | --- |
| D1 | 90, 119, 157 | passed; `DeckImportPanel` first test 4.6 s, `DeckWorkspaceView` 3.0 s | 1425 passed; slowest test 1.8 s | 3.6 s (deck files, at collection) |
| D2 | 134, 131, 139 | passed; `DeckImportPanel` 4.3 s, `DeckWorkspaceView` 3.7 s | 1425 passed; slowest 1.6 s | 3.9 s |
| D3 | 120, 145, 168 | 2 failed at 5 s: the deck first tests; `adminAnalytics` 4.2 s | 1425 passed; slowest 3.1 s (the deck import first test) | 6.7 s |

Across the six rounds `main` failed in four (C1 to C3 and D3), every time at Vitest's 5 second limit in a named first test; the branch failed nothing. With the loads out of the tests, the six named first tests took at most 3.1 s (`DeckImportPanel`), 2.3 s (catalog and collection lists), 2.1 s (`productEvents` index events), 2.0 s (`DeckWorkspaceView`), and 1.8 s (`adminAnalytics`). `main` passed 1420 of its 1423 tests at worst; the branch has two more, the new helper tests.

**Gate (task 3.2).** On the branch, with `main` at `5aa8fa34` merged in as `63a781c4` and the top-level loads in place: `pnpm validate` passed in 12 minutes 10 seconds, starting at load about 75. Every prefix step and lane passed: frontend check 24 s, .NET tests 10 minutes 57 seconds (GameRules 1710 passed, Server.IntegrationTests 5049 passed, Server.Tests 445 passed, none failed), browser lane 5 minutes 27 seconds, stack lane 3 minutes 7 seconds. After it, plan review round 3 moved one import in `AnalyticsDashboardView.test.ts`; eslint and that file's 26 tests passed again. `pnpm check:naming` reported no hits, and `pnpm check:write-set` passed.

After the implementation review's fixes (`211d2f0b`) and a merge of `main` at `ea0c9c80` (`981c1f86`, CI and script files only), `pnpm validate` passed again in 22 minutes 57 seconds: frontend check 24 s, .NET tests 22 minutes 4 seconds under other sessions' load (GameRules 1710, Server.IntegrationTests 5049, Server.Tests 445 passed, none failed), browser lane 6 minutes 24 seconds, stack lane 3 minutes 45 seconds. `pnpm check:naming` reported no hits; `pnpm check:write-set` found 29 changed paths, all inside the declared set.

The shell-slot failure did not recur on `main` in these rounds; it failed once in three rounds in `fix-frontend-navigation-test-flakes`'s Evidence. The probe is this change's proof for it: before the change the slots loaded inside tests in seven files, and after it, in none.

## Plan Review Evidence

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1 | Independent general-purpose agent, 2026-12-04 | M1: the requirement forbade any test from cold-loading a module in its budget, which the helpers' own default-list tests do. It reran the probe with the helpers turned into no-ops at load about 52 and found in-test first loads in exactly the table's 23 files and routes; it confirmed the harness routers use the feature route records and that `hookTimeout` is 10 s. Minor: overstated proposal range and dominance claim; the 2.5 to 3.1 s figures credited to the wrong load; the Evidence table mixes in the predecessor; the hook margin rests on one round; the probe recipe lost lines through stdout; the branch's order of steps; task 1.3's gate already met; a cheap guard against slot-list drift; the 3000 ms waits in the admin tests could read as violations | The requirement exempts the helpers' own tests and speaks of tests that render a lazy module. The default-list test now checks identity and reads `AppShell.vue` as text instead of loading (Decision 3, task 2.2). Proposal and design figures corrected; dominance stated per file; Review Focus and Evidence say task 3.1 replaces the prototype table; task 3.1 times every hook load, with a 7 s trigger for Decision 2's fallback; the probe recipe appends to a file and can disable the helpers; tasks name the merge after the claim; Non-Goals name the 3000 ms waits |
| 2 | Independent general-purpose agent, 2026-12-04 | None. It confirmed each round 1 fix, matched all 23 files' lists to the table and the 25 changed paths to the write set, and ran an archive against a scratch copy of `main`'s specs: the rename and modification apply. Minor: one deck test failed in three of four rounds, not four; the slowest-test figures were not attributed; the probe's time bar could not tell a small cold load from a re-await; the slot guard missed an inline loader; no task checked that no timeout changed; "a quarter to a half" understated the range | Proposal and design corrected; Evidence names the slowest test; task 2.4 checks identity; the guard also counts every `defineAsyncComponent(` call; task 3.3 checks the diff for timeouts. No further material findings |
| 3 | Independent general-purpose agent, 2026-12-04, after Decision 2's fallback | None. It confirmed collection is untimed in `@vitest/runner` 4.1.12 (`importFile(filepath, "collect")` without a timer, worker RPC with `timeout: -1`), that a rejected load fails the file with the route's name, that no changed file uses `vi.mock` or needs anything before its loads, lint and types, and the C and D numbers against the raw reports. Minor: "failed in five" was four; the probe predated the fallback; the probe recipe still said `beforeAll`; task 2.4's load bar was not met; a load range started at 62; the requirement did not name the hook budget; filtered runs now pay every collected file's loads; the unknown-route scenario said setup; one import out of order | Counts and ranges corrected; probe rerun on the final code (Evidence); recipe and task 2.4 reworded; the requirement names test and hook budgets and the collection failure; Risks name filtered runs; import moved. No further material findings |

## Implementation Review

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1 | Independent general-purpose agent, 2026-12-04, on `662dcaa4` in a scratch worktree | None. It matched all 23 files to the table and the 7 slot files, found no `beforeAll` load left and nothing outside the write set, no timeout setting added and no application code changed, both merges clean under `--remerge-diff`, and every Evidence figure against the raw reports. By mutation: a helper that does not await fails its test, a fourth inline `defineAsyncComponent` fails the guard, and an unknown route at the top level fails its file naming the route. A full `vitest run` passed 1425 tests. Minor: the probe recipe's re-await range was too narrow; no test proved `loadShellSlots` passes a rejection through (`Promise.allSettled` survived); the guard fails on a comment naming `defineAsyncComponent(`; the commit subject named only the tests | Range corrected; a rejection test added; the guard's comment names the comment case. No further material findings |
