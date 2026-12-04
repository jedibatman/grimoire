Status: plan review closed after three rounds, 2026-12-04.

Rules:
- One contributor builds the change on `change/fix-frontend-navigation-test-flakes/1`, cut from `main` after the claim. Nothing is pushed.
- Tests run only in disposable stacks: `grimoire-validate` through `pnpm validate`. Never `grimoire-app`.
- Before each commit: `pnpm validate` (or, for an openspec-only commit, `pnpm run check:openspec` and `pnpm run check:docs`), `pnpm check:naming`, and `pnpm check:write-set`. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate fix-frontend-navigation-test-flakes --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design (three rounds, closed 2026-12-04)
- [ ] 1.3 Land the plan on `main`, set `write-set.json` to `building`, and claim it with `pnpm change:claim fix-frontend-navigation-test-flakes`

## 2. Fix (review tier T1)

- [ ] 2.1 `src/frontend/src/app/routeViews.ts`: `loadRouteViews(names, routes = featureRoutes)` per design Decision 1
- [ ] 2.2 `src/frontend/src/app/routeViews.test.ts`: `loadRouteViews` resolves and calls the loader for a declared route, rejects an unknown name with `Unknown route <name>.`, and rejects a record without a loader with `Route <name> has no lazy component loader.`
- [ ] 2.3 Each of the eleven test files in the design's table "Every Test With The Same Race" awaits `loadRouteViews([...])` in its `beforeAll` with that file's routes (Decision 2)
- [ ] 2.4 Rerun the design's `createRouter` probe over the full suite: every first load after a finished navigation is one of the two awaited navigations. Record the output in the design's Evidence

## 3. Evidence And Review

- [ ] 3.1 Red and green under load: with 28 busy-loop processes and two concurrent full `pnpm --filter @grimoire/frontend exec vitest run`s, the Rules Support test fails on `main` (name the commit), and with the fix no test fails in a navigation wait, in at least three rounds; record loads and results in the design's Evidence, with any other failure set against the same rounds on `main`
- [ ] 3.2 Merge the current `main` into the branch; then `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass; record them in the design
- [ ] 3.3 Independent implementation review until no material findings remain, recorded in the design. Commit
- [ ] 3.4 After the orchestrator merges the branch into `main`, archive with spec sync on `main`
