## Why

Two Vitest component tests fail when the machine is busy and pass alone: `src/app/rulesSupport.test.ts` "shows a Rules Support link after Catalog and opens the overview" and `src/app/glossary.test.ts` "shows a Glossary link after Rules Support and opens the list". On 2026-12-04 both failed in 2 of 2 full `vitest run`s on unmodified `main`, and they stopped two `pnpm validate` runs for `fix-npm-dependency-alerts` (load 24 to 56 on 14 CPUs).

Each test is the first in its file. It renders the home page, waits for the router, then clicks a navigation link into a lazy route whose view that file has not loaded yet. The router's `import()` then makes Vite transform the view and its components inside the 1000 millisecond window of the `findByRole` that waits for the heading. Measured in this change's design: the cold import takes 91 milliseconds alone and 384 milliseconds in a full run at load 7, while everything else between the click and the heading takes 51 milliseconds. Under heavier load the import alone passes a second.

**Status: plan review closed after three rounds; built, validated, and reviewed on `change/fix-frontend-navigation-test-flakes/1`, 2026-12-04.**

## What Changes

- **A test helper**, `src/frontend/src/app/routeViews.ts`, exporting `loadRouteViews(names, routes = featureRoutes)`. It finds each named route in the collected feature routes and awaits its `import()` loader, failing on an unknown name or a route whose component is not a loader (design Decision 1).
- **Eleven test files** call it in `beforeAll` for the routes they reach through a navigation they do not await, so the cold view load runs under the hook's 10 second budget instead of inside the wait (design Decision 2). A loader probe over every router in the full suite found these 20 racing first loads; the two named tests are the first to lose the race (design, Every Test With The Same Race).
- **A requirement** that records the rule, so the next navigation test follows it.

No timeout is raised. No route, view, router behavior, bundle, or dependency changes.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `vue-frontend-application`: gains "Navigation Test Waits Exclude Cold View Loads".

## Impact

- **Files:** `src/frontend/src/app/routeViews.ts` and `routeViews.test.ts` (new, test-only), and eleven test files: `rulesSupport`, `glossary`, `antiforgeryRotation`, `authorizeContinue`, `collection`, `collectionImport`, `identities`, and `session` under `src/frontend/src/app/`, `src/frontend/src/features/admin/adminAnalytics.test.ts`, `src/frontend/src/features/collection/productEvents.test.ts`, and `src/frontend/src/features/decks/DeckFormView.test.ts`.
- **Coordination:** no path overlaps the `building` changes `track-and-shorten-validation`, `fix-npm-dependency-alerts`, and `keep-reversible-card-prints`. The second merged into `main` as `1d516a1c` and is not yet archived; these flakes stopped its gate runs.
- **Not in scope:** awaited navigations, which have no race; preloading route chunks in the app; a global Vitest setup file, measured at about 30% more suite work (design Non-Goals).
