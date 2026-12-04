Status: plan review closed after two rounds and claimed 2026-12-04; built on `change/fix-frontend-cold-load-test-timeouts/1`; Decision 2's fallback taken during task 3.1 plan review round 3 and implementation review closed; merged into `main` and archived 2026-12-04.

Rules:
- One contributor builds the change on `change/fix-frontend-cold-load-test-timeouts/1`. The branch was cut before the claim, from `617af7c0` with `main` merged, to measure the prototype; after the claim it merges `main` before its first commit, and its `write-set.json` matches `main`'s. Nothing is pushed.
- Tests run only in disposable stacks: `grimoire-validate` through `pnpm validate`. Never `grimoire-app`.
- Before each commit: `pnpm validate` (or, for an openspec-only commit, `pnpm run check:openspec` and `pnpm run check:docs`), `pnpm check:naming`, and `pnpm check:write-set`. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate fix-frontend-cold-load-test-timeouts --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design (two rounds, closed 2026-12-04; a third after Decision 2's fallback, closed the same day)
- [x] 1.3 Land the plan on `main` (`fix-frontend-navigation-test-flakes` archived as `d0ae4570`), set `write-set.json` to `building`, and claim it with `pnpm change:claim fix-frontend-cold-load-test-timeouts`. Then merge `main` into the branch. Landed as `2ca6827f`, claimed as `5aa8fa34`, merged into the branch as `63a781c4`

## 2. Fix (review tier T1)

- [x] 2.1 `src/frontend/src/app/routeViews.ts`: `shellSlotLoaders` and `loadShellSlots(loaders = shellSlotLoaders)` per design Decision 3; widen `loadRouteViews`'s comment to the new requirement
- [x] 2.2 `src/frontend/src/app/routeViews.test.ts`: `loadShellSlots` calls every given loader and settles only after the last resolves; `shellSlotLoaders` holds the three collection loaders by identity, and every `defineAsyncComponent(` call in `AppShell.vue`, read as text, passes a bare loader name, the same names in the same order (Decision 3)
- [x] 2.3 Each file in the design's table "Every File With An In-Test Load" awaits `loadRouteViews([...])` with its routes, and `loadShellSlots()` where marked, at the top level of the module (Decisions 1 and 2)
- [x] 2.4 Rerun the design's probe over the full suite twice, recording the load (identity is the check, so load does not change it), logging to a scratch file: every in-test first load is of a route or slot that file loads up front, or of a sibling route that imports the same module (identity, not time; times are recorded for information). Record the result in the design's Evidence

## 3. Evidence And Review

- [x] 3.1 Side by side under load: at least three rounds of `main` (name the commit, with `fix-frontend-navigation-test-flakes` merged) and the branch, concurrent full `pnpm --filter @grimoire/frontend exec vitest run`s with the JSON reporter, at load near 100 or above, with each up-front load on the branch timed (a temporary timing wrapper, removed after). On the branch, none of the design's named tests fails, no test fails at the 5 second budget or in a wait, and no `beforeAll` load passes 7 seconds (otherwise take Decision 2's fallback; taken 2026-12-04); record loads, results, hook times, and any failure on `main` in the design's Evidence, replacing the prototype table
- [x] 3.2 Merge the current `main` into the branch; then `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass; record them in the design
- [x] 3.3 Independent implementation review until no material findings remain, recorded in the design; `git diff main -- src/frontend` adds or changes no `timeout`, `testTimeout`, or `hookTimeout`. Commit
- [x] 3.4 After the merge into `main`, archive with spec sync on `main`. Merged into `main` 2026-12-04
