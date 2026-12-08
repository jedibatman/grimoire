Status: drafted 12/8/2026; plan review closed in round 2 with no further material findings (design, Review Record). Built on `change/add-app-icons/a`, validated, and reviewed at T1 with no material findings; merged into `main` and archived with spec sync 12/8/2026.

Rules:
- One contributor builds the change on `change/add-app-icons/a`, cut from `main` after the claim; it merges `main` often, and its `write-set.json` matches `main`'s.
- Browser checks run only against disposable stacks (the release test servers and `grimoire-validate`). Never `grimoire-app`.
- The new shell test fails on `main` before the code that makes it pass.
- Before each commit: `pnpm validate` (or, for an openspec-only commit, `pnpm run check:openspec` and `pnpm run check:docs`), `pnpm check:naming`, and `pnpm check:write-set`. Commit unsigned.

## 1. Plan

- [x] 1.1 Run `pnpm exec openspec validate add-app-icons --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design
- [x] 1.3 Land the plan on `main`, set `write-set.json` to `building`, claim it with `pnpm change:claim add-app-icons`, and cut `change/add-app-icons/a`

## 2. Icons And Manifest (review tier T1)

- [x] 2.1 `src/frontend/e2e/shell.e2e.ts`: the release-shell icon test of design Decision 5, which fails on `main`, and `webmanifest` in the cache test's asset pattern
- [x] 2.2 `src/frontend/src/assets/brand/`: `grimoire-emblem-32.png`, `grimoire-emblem-180.png`, and `grimoire-emblem-512.png`, made with the commands in Decision 1
- [x] 2.3 `src/frontend/index.html`: the 32 and 192 `icon` links and the 180 `apple-touch-icon` link
- [x] 2.4 `src/frontend/vite.config.ts`: the `webManifest()` plugin of Decision 2, for build and the development server; the shell test passes

## 3. Documentation (review tier T0)

- [x] 3.1 `docs/architecture.md` SPA Hosting: the shell's icons and manifest, content-hashed under `/app-assets/assets/`, display `browser`, and no `/favicon.ico`
- [x] 3.2 `docs/design/design-system.md`: Visual Direction says the emblem is the app icon, with its files and sizes; Known Gaps keeps "no print style" and drops the web manifest

## 4. Acceptance

- [x] 4.1 Against the `grimoire-validate` stack (never `grimoire-app`), record in the design's Evidence the tab icon in a browser, the manifest and its icons, and the home-screen icon added from Safari in the iOS Simulator, with the default of the "Open as Web App" switch and whether the icon opens Safari or a web app window
- [x] 4.2 Both spec scenarios are covered by the passing shell test
- [x] 4.3 `pnpm validate`, `pnpm check:naming`, and `pnpm check:write-set` pass on the branch; record them in the design

## 5. Review And Archive

- [x] 5.1 Independent implementation review at tier T1 until no material findings remain, recorded in the design
- [x] 5.2 After the merge into `main`, archive with spec sync on `main`
