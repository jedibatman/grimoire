## Why

GitHub lists five open Dependabot alerts on `main` (read 2026-12-24), all against `pnpm-lock.yaml`: `parse5` (high), and `semver`, `glob`, and two for `minimatch` (moderate). `fix-npm-dependency-alerts` left the `glob` and `minimatch` alerts open because the only fixed versions are new major versions that no parent accepts, which the "npm Dependency Security Fixes" requirement sends to a change of its own. This is that change. The `parse5` and `semver` advisories were published after it, on 2026-11-19 and 2026-12-15, and a lockfile refresh fixes both.

None of the four packages reaches the release image, which holds only the published .NET output and the built Vue assets ("Release-Shaped Image"). They are test and lint tooling, and the `glob` and `minimatch` copies the alerts name are installed but never loaded.

**Status: approved by the Repository Owner, built, reviewed, merged into `main`, and uploaded 2026-12-24; all five alerts closed; archived.**

## What Changes

- **A lockfile refresh** within the ranges the parents declare: `parse5` 8.0.1 → 8.1.1 and `semver` 7.8.5 → 7.8.6 (design Decision 1).
- **One scoped override that removes an unused package** in `pnpm-workspace.yaml`: `@vue/test-utils>js-beautify` → `-`, with a comment naming the advisories and the removal condition. `@vue/test-utils` 2.6.0 declares `js-beautify` but ships its own copy inside its bundle and never loads the package. Without it, `glob`, `minimatch` 10, and 12 other packages leave the lockfile, and all three alerts close (design Decision 2).
- **A rule for such removals:** when a change may remove a package a parent declares, and what it must prove.

No `package.json`, route, contract, schema, or release image content changes, and the pinned pnpm and OpenSpec versions stay.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `delivery-and-operability`: "npm Dependency Security Fixes" gains the removal of a transitive package its parent never loads.

## Impact

- **Files:** `pnpm-lock.yaml` and `pnpm-workspace.yaml`.
- **Coordination:** no change that is `building` or `planned` claims either file, or touches this requirement.
- **Not in scope:** major upgrades of direct dependencies (`jsdom` 31), a CI audit gate, and Dependabot configuration.
