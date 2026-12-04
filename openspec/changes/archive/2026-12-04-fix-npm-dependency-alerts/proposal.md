## Why

The repository went public on 2026-12-04, and GitHub then reported 60 open Dependabot alerts on `main`, all against npm packages in `pnpm-lock.yaml` and `src/frontend/package.json`: 3 critical (`handlebars`, `cross-spawn`), 21 high, and the rest moderate or low. None of the affected packages reaches the release image, whose runtime stage holds only the published .NET output and the built Vue assets, with no Node runtime and no `node_modules` ("Release-Shaped Image"). They are build, lint, test, and governance tooling. They still run on the owner's machine and on CI, and a public alert list should show only what cannot be fixed yet.

**Status: plan review closed after two rounds, 2026-12-04.**

## What Changes

- **Direct upgrades within their major versions** in `src/frontend/package.json`, each to an exact pin: `vue` 3.5.40 → 3.5.46, `vite` 8.1.5 → 8.1.7, `vitest` 4.1.10 → 4.1.12, `eslint` 10.7.0 → 10.16.0, `eslint-plugin-boundaries` 7.1.0 → 7.4.5, `typescript-eslint` 8.65.0 → 8.74.0 (design Decision 1).
- **Transitive refreshes within their parents' declared ranges** in `pnpm-lock.yaml`, among them `undici` 7.30.5, `postcss` 8.5.34, `nanoid` 3.3.20, `source-map-js` 1.3.0, `postcss-selector-parser` 7.2.1, `brace-expansion` 2.1.8 and 5.1.2, `handlebars` 4.7.10, `@vue/test-utils` 2.6.0, and `zod` 4.6.7 (design Decision 2).
- **One scoped override** in `pnpm-workspace.yaml`: `@fission-ai/openspec>cross-spawn` → 7.1.2, because OpenSpec 1.4.1, pinned by governance, pins `cross-spawn` 7.0.6 exactly, and no 1.x release moves it (design Decisions 3 and 4).
- **Left open, by design:** the two `minimatch` alerts and one `glob` advisory in the `@testing-library/vue` → `@vue/test-utils` → `js-beautify` chain, whose only fixes are new major versions of `minimatch` and `glob` (design Decision 5).
- **A requirement** that records how a security fix chooses between these routes, so the next alert batch follows the same rules.

No route, contract, schema, runtime image content, or pinned pnpm or OpenSpec version changes.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `delivery-and-operability`: gains "npm Dependency Security Fixes" (exact pins, the upgrade-then-refresh-then-scoped-override order, majors only through their own change, and governance pins untouched).

## Impact

- **Files:** `src/frontend/package.json`, `pnpm-lock.yaml`, and `pnpm-workspace.yaml`.
- **Exposure:** development and CI tooling only. The release image is unchanged apart from the Vue runtime code Vite bundles into the built assets, which moves from 3.5.40 to 3.5.46.
- **Coordination:** no path overlaps `fix-linux-ci-test-failures` or `track-and-shorten-validation`. The root `package.json`, which `track-and-shorten-validation` shares, is not touched (design Decision 3).
- **Not in scope:** major upgrades (`minimatch` 11 and `glob` 14 under `js-beautify`, `jsdom` 31, OpenSpec 2), a CI audit gate, and Dependabot configuration.
