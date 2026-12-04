## Context

Every feature route component is an `import()` loader ("Feature-Owned Frontend Registration"). Vitest runs each test file in its own module graph, so the first time a file reaches a route, the loader makes Vite transform and evaluate that view and every component it imports. When a test opens a route with `renderApp(path)`, `router.isReady()` waits for that load under the test's 5 second budget, and nothing races it; an awaited `router.push` is the same. When a test clicks a link, or the page redirects on its own, the load starts without the test awaiting it, and the next `findBy` or `waitFor` gives it 1000 milliseconds, Testing Library's default.

Both failing tests are the first in their files, and both click into a view the file has not loaded:

| Test | Click target | First load of |
| --- | --- | --- |
| `rulesSupport.test.ts` "shows a Rules Support link after Catalog and opens the overview" | Rules Support | `RulesSupportOverview.vue` and its components |
| `glossary.test.ts` "shows a Glossary link after Rules Support and opens the list" | Glossary | `GlossaryListView.vue` and its components |

Both views render their `h1` unconditionally (`RulesSupportOverview.vue`, `GlossaryListView.vue`), before their query answers. The session guard in `router.ts`'s `beforeResolve` answers from cache, because the navigation link only appears once a signed-in session is cached. So the wait for the heading covers only the view's load and its first render.

### Measurements (2026-12-04, unmodified `main` at `cbeb5179`)

A temporary probe in the Rules Support test timed a cold `import()` of `RulesSupportOverview.vue` before rendering, then the click-to-heading interval with the view already loaded:

| Run | Load average | Cold import | Click to heading, view loaded |
| --- | --- | --- | --- |
| The file alone | 7 | 91 ms | 10 ms |
| Full suite | 7 | 384 ms | 51 ms |

Without the probe's import, click to heading was 101 ms alone and 305 ms in the full suite: the import is most of the interval. Under load the import grows past the 1000 ms window. With 28 busy-loop processes and two full suites at once (load 31 to 77), the Rules Support test failed in 4 of 4 suites; with 14 busy loops and one suite (load 12 to 27) it passed 3 of 3. The glossary test did not fail in these runs, but it has the same shape and failed in the owner's runs.

### Every Test With The Same Race

A second temporary probe, a Vitest setup file that mocks `vue-router`'s `createRouter`, wrapped the loader of every route in every router the suite builds, including the routers that feature test harnesses build themselves, and logged each view's first load in a file with the router's matched-route count and the test name. One full run listed 22 first loads after a finished navigation, in 12 files. Two are awaited `router.push` calls and have no race: `settings.test.ts` "reads settings again on return after a failed read, but not after a good one" (`home`), and `glossary.test.ts` "shows no Glossary link to an anonymous visitor and sends them to sign in" (`log-in`, through the sign-in redirect the push awaits). The other 20 follow a click, a form submission, or a redirect the page makes, then wait with the default timeout. They are the same defect; the two named tests are the ones whose views were large enough to lose the race first.

| File | Routes loaded cold after a navigation the test does not await |
| --- | --- |
| `src/app/rulesSupport.test.ts` | `rules-support` |
| `src/app/glossary.test.ts` | `glossary`, `glossary-mechanic` |
| `src/app/antiforgeryRotation.test.ts` | `catalog`, `check-email`, `log-in` |
| `src/app/authorizeContinue.test.ts` | `check-email`, `home` |
| `src/app/collection.test.ts` | `catalog` |
| `src/app/collectionImport.test.ts` | `collection` |
| `src/app/identities.test.ts` | `catalog`, `check-email`, `log-in` |
| `src/app/session.test.ts` | `catalog`, `check-email`, `home` |
| `src/features/admin/adminAnalytics.test.ts` | `home` |
| `src/features/collection/productEvents.test.ts` | `catalog`, `collection-new` |
| `src/features/decks/DeckFormView.test.ts` | `deck` (its harness builds a router from the decks routes) |

To rerun the probe, add a temporary setup file inside `src/frontend` (outside it, `vi.mock('vue-router')` does not apply) that calls `vi.mock('vue-router', ...)` with an inline factory (the factory is hoisted, so it cannot use variables declared outside it), returns the real module with a `createRouter` that wraps each route's function `component` before creating the router, and on the wrapper's first call per loader function logs the newest router's `currentRoute.value.matched.length` with `globalThis.__vitest_worker__.current`'s file and test name. Run `vitest run` with that setup file through a temporary config, read the lines whose matched count is above zero, and remove both files.

## Goals / Non-Goals

**Goals:** take the cold view load out of every un-awaited navigation's wait, without raising a timeout, and record the rule for the next navigation test.

**Non-Goals:**
- Awaited navigations, and views an earlier step of the same file already loads. They have no race.
- Preloading route chunks in the app. Users load each chunk once over the network, which is a different budget, and the bundle budgets govern it.
- A global Vitest setup file that loads every view. Measured on 2026-12-04 at load 7, two runs each: the suite took 8.1 to 8.2 s and 68 s of CPU without it, and 10.6 to 11.3 s and 88 to 91 s of CPU with it. That is about 30% more work in every `pnpm validate`, spent mostly in the 50 files that never navigate.
- A permanent guard that fails a test on a cold un-awaited load. It would need a hook in `createAppRouter`, which is application code. The requirement, the helper's comment, and the probe recipe above cover the next test.

## Decisions

### 1. A helper that awaits the routes' own loaders

`src/frontend/src/app/routeViews.ts` exports `loadRouteViews(names: readonly string[], routes: readonly RouteRecordRaw[] = featureRoutes): Promise<void>`. It looks each name up among the top-level records of `routes`, by default `featureRoutes` from `src/app/features.ts`, the list the router is built from, and awaits each route's `component` loader. It throws `Unknown route <name>.` for a missing name and `Route <name> has no lazy component loader.` when the record has no function `component`. After the `typeof` check it casts the component to `() => Promise<unknown>`, because `featureProblems` in `features.ts` already rejects any manifest whose route components are not functions, and `RouteRecordRaw['component']` also admits functional components. No manifest nests routes under `children` today, so the lookup reads top-level records only; a nested name would throw `Unknown route`.

The `routes` parameter exists so `routeViews.test.ts` can prove both failures with a small route list. Using the route's own loader instead of an `import('@/features/...')` path means the test keeps no copy of the view's path, a renamed view needs no test edit, and `app` code does not import a feature's internal module, which the lint boundaries refuse ("Import features through their public index.ts entrypoint", dynamic imports included). The file sits beside `adminFixtures.ts`, `catalogFixtures.ts`, `collectionFixtures.ts`, and `rulesSupportFixtures.ts`, the existing test-only modules in `src/app`; nothing in the app imports it, so it never reaches a bundle.

### 2. Load in `beforeAll`, not in the test

Each of the eleven files in the table above awaits `loadRouteViews([...])` in its `beforeAll`, with that file's routes from the table. The cold load then runs under Vitest's 10 second hook budget, outside any test's 5 second budget and outside every wait. Module caching keeps it loaded for the file; each test still builds its own router, which calls the same loader on navigation and gets the loaded module at once. What the tests assert does not change.

Raising the wait's timeout was rejected: it hides any future slowdown of the view itself and still races on a slower machine.

## Risks / Trade-offs

- **The tests no longer see a cold route load.** Nothing asserted on it before, and the bundle budgets and release browser checks cover real chunk loading.
- **The waits still cover the first render and the shell's small async components.** About 51 ms at load 7 for the Rules Support overview, well inside 1000 ms. `AppShell.vue` also loads its catalog slot components with `defineAsyncComponent`, which can load cold inside a wait: under load near 85 it failed `productEvents` "records an add-print create…" once in three rounds (Evidence). The change removes the route view load from the wait, not every cost; the shell's async components are a follow-up.
- **The exemption follows test order.** A file run with `-t` or `.only` may skip the step that loaded a view; such runs are usually on an idle machine, and the file's own `beforeAll` list covers every view the full file needs.
- **Other load-sensitive tests remain.** The round 2 reviewer saw first-render tests at load near 110 reach Vitest's 5 second test limit on awaited loads (`adminAnalytics`, `DeckWorkspaceView`, `DeckImportPanel`, `productEvents`). The Evidence runs saw the same on `main` and the fix alike. Those are awaited navigations, outside this change; the gate in task 3.1 counts only navigation-wait failures and records any other failure against the same run on `main`. They are a follow-up.
- **A new navigation test can still be written the old way.** The requirement, the helper's comment, and the probe recipe name the rule; the review of that change checks it.

## Evidence

**Probe after the fix (task 2.4).** The `createRouter` probe, extended to time each first load, over the full suite on the branch: 61 files and 1423 tests passed. It logged 81 first router loads, 22 of them after a finished navigation. All 20 rows of the table now resolve in 0 to 0.2 ms, because each file loaded the view in `beforeAll`. The only cold loads after a navigation are the two awaited ones: `log-in` in `glossary.test.ts` (25.8 ms) and `home` in `settings.test.ts` (11.7 ms).

**Red and green under synthetic load (task 3.1).** 28 busy-loop processes and two concurrent full `vitest run`s per round, three rounds each:

| Code | Load averages at round start | Navigation-wait failures | Other failures |
| --- | --- | --- | --- |
| `main` at `b9e6a07c` | 11, 53, 82 | Rules Support in 6 of 6 suites; Glossary in 2 of 6; `productEvents` "records each add tile with its context" in 1 of 6 | None |
| The fix | 31, 130, 122 | None | First-render tests at Vitest's 5 second limit, in every round: `adminAnalytics` "starts empty, looks a user up…", `DeckImportPanel`, `DeckWorkspaceView`, and once each `PlaytestView`, `collection.test.ts` "adds a print through the dialog…", and `productEvents` "records an add-print create…" |

The fix's rounds ran under far higher load, because another session's `pnpm validate` started partway through, so a fair comparison needed `main` and the fix side by side.

**Gate (task 3.2).** On the branch, with `main` at `2c2223e6` already its base, after the implementation review's fixes: `pnpm validate` passed in 10 minutes 4 seconds, starting at load 9 to 38. Every prefix step and lane passed: frontend check 26 s, .NET tests 9 minutes 9 seconds (GameRules 1710 passed, Server.IntegrationTests 5041 passed, Server.Tests 445 passed, none failed), browser lane 5 minutes 27 seconds, stack lane 3 minutes 47 seconds. `pnpm check:naming` reported no hits, and `pnpm check:write-set` passed on the commit.

**Side by side under real load.** With no busy loops, while another worktree's `pnpm validate` held the load at 85 to 104, each round ran `main` (`2c2223e6`, in a scratch worktree) and the fix concurrently, three rounds, with Vitest's JSON reporter:

| Round | Load | `main` | The fix |
| --- | --- | --- | --- |
| 1 | 104 | 5 failed: Rules Support, Glossary, glossary detail ("Unable to find role=heading"), and two deck tests at 5 s | 2 failed: the same two deck tests at 5 s |
| 2 | 94 | 8 failed: Rules Support, Glossary, `productEvents` add tile (route still `collection`), and five tests at 5 s | 2 failed: the two deck tests at 5 s |
| 3 | 85 | 4 failed: Rules Support, Glossary, and the two deck tests at 5 s | 5 failed: four tests at 5 s, and `productEvents` "records an add-print create…" at its first `findByRole('button', { name: 'Add this pack card' })` |

Every navigation-wait failure on `main` is gone with the fix. The failures left on both sides are of two other kinds, outside this change:
- **Awaited first renders past the 5 second test limit** (`DeckImportPanel`, `DeckWorkspaceView`, `adminAnalytics`, `collection` list, catalog list, `productEvents` index events). The route load is awaited there, so the whole test, not one wait, runs out of time.
- **A shell async component loaded cold inside a wait.** "Add this pack card" comes from `AppShell.vue`'s `defineAsyncComponent(loadCatalogPrintAction)`, which loads after the awaited render, inside the 1000 ms `findBy`. It is the same kind of defect as this change's, through a different loader; Risks names it as a follow-up.

## Plan Review Evidence

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1 | Independent general-purpose agent, 2026-12-04 | M1: the requirement covered awaited router calls, which `glossary.test.ts` and `settings.test.ts` already break. M2: `productEvents.test.ts` has the same race and the Non-Goals said no other test did. Minor: the Non-Goals contradicted Decision 2 on the glossary detail; the loader call needs a cast; the not-a-loader failure had no test; nested names; "independent of machine load" overclaimed; measurements predate the dependency bump on `main`; tasks lacked the merge of `main` before the gate | Requirement limited to navigations the test does not await. A loader probe over the full suite replaced the spot checks and found the racing first loads in 10 files, all now in scope (Every Test With The Same Race). A global setup file was measured and rejected (Non-Goals). Helper takes a `routes` argument and casts after the check; nested names noted. Goals reworded. Task 3.1 names its `main` commit; task 3.2 merges `main` first |
| 2 | Independent general-purpose agent, 2026-12-04 | M1: `src/features/decks/DeckFormView.test.ts` races on `deck` through its harness's own router, which the `createAppRouter` probe could not see | Probe redone as a `createRouter` mock over every router (it reproduced the table and found this row); the file is in the table, task 2.3, and the write set. Minor: the gate counts navigation-wait failures only and baselines others against `main`; Risks name the shell's async components and the test-order limit; the requirement is renamed so it does not claim independence from load, and its loader clause matches what `featureProblems` enforces; coordination note names `keep-reversible-card-prints` |
| 3 | Independent general-purpose agent, 2026-12-04 | None. It reran the `createRouter` probe twice from `src/frontend` (60 files, 1419 tests passed; 22 first loads after a finished navigation in 12 files, the 20 in the table plus the 2 awaited) and confirmed `loadRouteViews(['deck'])` calls the same loader the deck harness's router calls. Minor: the prose counts were one too high; the probe recipe lacked the loader key, the hoisted factory, and the setup file's location; the fixture list was incomplete | Counts corrected to 20 and 22, recipe completed, fixture list completed. No further material findings |

## Implementation Review

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| 1 | Independent general-purpose agent, 2026-12-04 | None. It checked fidelity to Decisions 1 and 2 and the write set, that `loadRouteViews(['deck'])` calls the decks harness's own loader, that a rejecting `beforeAll` fails its file loudly while `server.listen` and `close` stay paired, the evidence commits and counts, eslint, `vue-tsc`, and the 12 changed test files (310 tests). Minor: two imports out of their neighbors' order; the first helper test did not prove the loader is awaited; task 2.4 was reworded to "every cold first load" when ticked, because the probe still logs the 20 warmed loads at 0 to 0.2 ms | Imports moved beside `router`. The test now holds the loader on a promise and fails against a helper that calls without awaiting (checked by mutation). The rewording is recorded here. No further material findings |
