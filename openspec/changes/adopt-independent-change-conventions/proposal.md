## Why

The owner wants to run several changes at once, each in its own Claude session and worktree, and have them merge without hand-negotiated file splits. On 2026-12-01 `add-collection-import` and `switch-bundles-to-compiled-cards` (4a) had to run together, and the only workable answer was a prose, file-by-file ownership split (`add-collection-import` design, Decision 15). The cause is structural: every feature adds a line to the same app-wide lists (the router, the navigation, the API barrel, the OpenAPI and diagnostics expectation lists, the stack verifier), so any two features collide on those files even when their real work is disjoint. Nothing checks the ownership claims either; they live in prose and are enforced by memory.

The fix is the same one the backend already uses for diagnostic events (`DiagnosticEvents.<Feature>.cs` partials) and feature modules (`IFeatureModule`, discovered by reflection): each feature adds its own file and a small collector discovers it. With that in place, two changes touch the same file only when their work truly overlaps, and a machine-checked write set catches that at claim time instead of at merge time.

**Status: drafted 2026-12-01; plan review closed after five rounds with no further material feedback (design, Plan Review Evidence). Approved by the Repository Owner on 2026-12-01, with the slice A sharing exception; `main` is the trunk. No implementation has started.**

## What Changes

- **Feature-owned registration (frontend).** Each feature's `index.ts` exports a `feature` manifest (its routes and its primary-navigation entries), and each lazy feature declares its budget group in its own `budget.json`. The router, `AppShell.vue`, and the budget script collect them by pattern (Vite's `import.meta.glob` in the app), so adding a feature adds no line to `router.ts`, `AppShell.vue`, or the budget script. Feature code may import an API adapter module (`@/api/<module>`) directly, so a new adapter needs no line in `src/api/index.ts`. The entrypoint lint rule selects `src/features/*/index.ts` by pattern and forbids pulling the feature's own modules into the initial bundle.
- **Feature-owned expectations (backend tests).** `AppOpenApiDocumentTests` reads each area's path prefixes, tag, paths, problem types, and operation rules from one expectations class per area, discovered by reflection. `DiagnosticEventRegistryTests` becomes a partial class with one file per feature, like `DiagnosticEvents`.
- **Feature-owned stack checks.** The stack verifier's per-feature probes (anonymous and tokenless route checks, shape-version gates) move to `scripts/stack/checks/<feature>.mjs`, loaded in name order. `test:scripts` selects its test files by pattern.
- **Declared, checked write sets.** Each active change may carry `write-set.json`: its phase (`planned` or `building`), owned, shared, and excluded paths, and diagnostic event id ranges. `pnpm check:openspec` fails when two `building` changes claim the same owned path, overlapping event ids, or the same spec requirement. `pnpm change:claim` is the one way to start or widen a build, committing the claim on the trunk only when it passes. `pnpm check:write-set` fails when a branch's diff leaves its change's declared set, read from the trunk.
- **One validation at a time.** `pnpm validate` takes a lock shared by all worktrees, because they share the `grimoire-validate` stack.
- **Generated contracts are regenerated, never merged.** `.gitattributes` marks the two OpenAPI documents and `schema.ts` with Git's built-in `binary` merge driver, so a two-sided change always stops as a conflict without merge markers. One root command, `pnpm contract:regenerate`, rebuilds all three.
- **Per-consumer Catalog contracts (recommendation).** New consumers of Catalog get their own contract file and their own `Internal/<Consumer>Support/**` area that registers itself through a Catalog-internal interface `CatalogModule` discovers, so Catalog keeps one `IFeatureModule`. Existing contracts are not refactored.
- **Branch flow.** A new guide, `docs/development/parallel-changes.md`, documents: propose on the trunk, claim with `pnpm change:claim`, build on a short-lived `change/<name>/<part>` branch in its own worktree, merge back after `pnpm validate`, archive on the trunk, and keep branches until the owner retires them. The one trunk is `main` (the owner's decision, 2026-12-01). It recommends pushing it to `origin` so GitHub CI referees merges; that needs the owner's explicit approval and is not taken by this change.

No product behavior, route, schema, data, identity, or dependency changes.

## Capabilities

### New Capabilities

<!-- None. Each item extends an existing capability. -->

### Modified Capabilities

- `openspec-change-governance`: adds "Declared Change Write Sets", "Serialized Change Claims", "Branch Write-Set Check", "Topic Branch Integration Flow", and "Generated Contracts Are Regenerated, Not Merged".
- `vue-frontend-application`: adds "Feature-Owned Frontend Registration"; after `add-collection-import` archives, also modifies "Collection Experience" so its entrypoint wording includes the feature manifest (task 4.12).
- `modern-dotnet-platform`: adds "Feature-Owned Contract And Diagnostic Expectations" and "Per-Consumer Catalog Contracts".
- `delivery-and-operability`: adds "Feature-Owned Stack Verification Checks".

## Impact

- **Frontend:** `src/frontend/src/app/router.ts`, `src/frontend/src/app/AppShell.vue`, every `src/frontend/src/features/*/index.ts` (manifest export), new `budget.json` files, a new `src/frontend/src/app/features.ts` collector and its test, `src/frontend/eslint.config.js`, `src/frontend/scripts/check-boundaries.mjs`, `src/frontend/scripts/check-bundle-budgets.mjs`, and the app tests that build the router. Bundle composition is unchanged: route components stay `import()` loaders, and the home view stays lazy.
- **Backend:** `tests/Grimoire.Server.IntegrationTests/OpenApi/**` and `tests/Grimoire.Server.IntegrationTests/Diagnostics/**`; in production code only `Features/Catalog/Internal/CatalogModule.cs` and a new `Features/Catalog/Internal/Composition/` area, with `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`.
- **Scripts:** `scripts/stack/stack.mjs` (check loader and validate lock), new `scripts/stack/checks/*.mjs`, `scripts/stack/stack.test.mjs`, a new `scripts/openspec_write_sets.mjs` with its test, `scripts/contracts/contract-merge.test.mjs`, `scripts/check_openspec_governance.mjs` and its test, and the root `package.json` scripts.
- **Repository:** new `.gitattributes`; `.github/workflows/ci.yml` gains the write-set diff step on `change/*` pull requests.
- **OpenSpec:** `write-set.json` for each active change being built, written by the orchestrator with the owner's approval.
- **Documentation:** new `docs/development/parallel-changes.md`, listed in `docs/README.md`; `AGENTS.md`; the contract regeneration section of `docs/development/development.md`.
- **Data, schema, identity, routes, dependencies:** none.
