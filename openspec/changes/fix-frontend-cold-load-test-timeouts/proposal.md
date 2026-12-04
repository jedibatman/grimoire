## Why

Two kinds of Vitest failure remain when the machine is busy, on `main` and with `fix-frontend-navigation-test-flakes` alike. That change measured both and left them out of scope.

1. **Awaited first renders run past Vitest's 5 second test budget near load 100.** `DeckImportPanel.test.ts` "previews a pasted list…", `DeckWorkspaceView.test.ts` "shows a loading status, then the deck header…", `adminAnalytics.test.ts` "starts empty, looks a user up by email…", and the first tests of the collection list, the catalog list, and `productEvents.test.ts`. Each is the first test of its file, and the cold load of the view it renders runs inside it: the deck view alone took 2.6 seconds at load 36, and in side-by-side runs at load 47 to 155 on `main`, `DeckImportPanel` failed at 5 seconds in every round and `DeckWorkspaceView` in three of four.
2. **The app shell's async slot components load cold inside a wait.** `AppShell.vue` passes `loadCatalogListContext`, `loadCatalogListBanner`, and `loadCatalogPrintAction` to `defineAsyncComponent`, so a catalog page's first render inside the shell loads them inside the next 1000 millisecond `findBy`. `productEvents.test.ts` "records an add-print create…" failed once at its `findByRole('button', { name: 'Add this pack card' })`.

The design's measurements show the cold load dominates the deck and admin first tests: with the views already loaded, they ran at 0.4 to 1.4 seconds where they took 1.3 to 2.6 seconds cold at the same load. For the catalog, collection, and `productEvents` first tests it is a fifth to about two thirds of the time, and the side-by-side rounds show that removing it is enough to keep every named test inside its budget.

**Status: claimed 2026-12-04 after two plan review rounds; built on `change/fix-frontend-cold-load-test-timeouts/1`; Decision 2's fallback, taken during task 3.1, passed a third plan review round; implementation review closed with no material findings.**

## What Changes

- **A shell-slot helper** in `src/frontend/src/app/routeViews.ts`: `loadShellSlots(loaders = shellSlotLoaders)` awaits the three loaders the shell passes to `defineAsyncComponent` (design Decision 3).
- **Every test file that renders a lazy module loads it with a top-level `await`**, while Vitest collects the file and outside every test and hook budget, whether or not its tests await the navigation: 23 files, from a loader probe over every router and the shell's slot loaders in the full suite (design, Every File With An In-Test Load). Eleven already load some views for un-awaited navigations; their lists grow.
- **The requirement widens.** "Navigation Test Waits Exclude Cold View Loads" becomes "Frontend Tests Load Lazy Modules Before Their Tests": the rule covers awaited renders and the shell's slots, and drops the test-order exemption.

No timeout is raised. No route, view, component, bundle, or dependency changes.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `vue-frontend-application`: "Navigation Test Waits Exclude Cold View Loads" is renamed "Frontend Tests Load Lazy Modules Before Their Tests" and widened.

## Impact

- **Files:** `src/frontend/src/app/routeViews.ts` and `routeViews.test.ts`, and 23 test files (design, Every File With An In-Test Load). All are test-only; nothing in the app imports `routeViews.ts`.
- **Coordination:** builds on `fix-frontend-navigation-test-flakes`, merged into `main` as `29cdccbd` and archived as `d0ae4570`, which released its eleven files and put its requirement into the main spec. No path overlaps the `building` changes `track-and-shorten-validation` and `clone-migrated-test-databases`.
- **Not in scope:** the time left in a long first test once its modules are loaded (the deck import flow still took 2.5 to 3.1 seconds at load 47 to 138); loading CSS or transforms faster; a global Vitest setup file, which `fix-frontend-navigation-test-flakes` measured at about 30% more suite work.
