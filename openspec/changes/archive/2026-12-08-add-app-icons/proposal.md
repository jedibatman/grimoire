## Why

The Repository Owner made Grimoire's emblem (a gold-trimmed book with a prism gem, ringed by five coloured gems) and wants it wherever the app needs an icon that represents itself. The shell already uses it, but only one 192-pixel file stands in for every icon: the browser scales it down for the tab, Apple devices scale it for the home screen, and there is no web app manifest with a name and a 512-pixel icon for Android's Add To Home Screen.

**Status: drafted 12/8/2026 at the Repository Owner's request, relayed by the session that started this one. Plan review closed in round 2 with no further material findings. Built on `change/add-app-icons/a`, validated, and reviewed at T1 with no material findings; merged into `main` and archived with spec sync 12/8/2026.**

## What Changes

- **Icon sizes.** Three new PNGs made from the owner's 1024-pixel source art, beside the two emblem files already in `src/frontend/src/assets/brand/`: 32 pixels for the tab, 180 for the Apple touch icon, and 512 for the manifest. The existing 192-pixel file serves as the 192 icon. The 1.5 MB source is not committed.
- **Shell links.** `index.html` links the 32 and 192 PNGs as icons and the 180 PNG as the `apple-touch-icon`, all through Vite, so each is a content-hashed file under `/app-assets/assets/`.
- **Web app manifest.** A small Vite plugin in `vite.config.ts` emits a content-hashed `.webmanifest` (name Grimoire, start `/`, display `browser`, the 192 and 512 icons) and links it from the shell. The development server serves the same manifest at a fixed path.
- **Docs.** `docs/architecture.md` SPA Hosting names the icons and the manifest; the design guide's Visual Direction names the emblem as the app icon, and its Known Gaps no longer says there is no web manifest.

No backend, route, schema, dependency, CI, or Compose change. The header mark and the signed-out home image already show the emblem and do not change.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `vue-frontend-application`: gains "Application Icons".

## Impact

- **Frontend:** `src/frontend/index.html`, `src/frontend/vite.config.ts`, and three new PNGs under `src/frontend/src/assets/brand/`.
- **Tests:** `src/frontend/e2e/shell.e2e.ts` (shared with `deck-builder-loop`) gains one release-shell test.
- **Docs:** `docs/architecture.md` and `docs/design/design-system.md`, both shared.
- **Unchanged:** `SpaHosting`, the shell's security headers, `release.mjs`, `AppShell.vue`, `SignedOutHome.vue`, the two existing emblem files, the separate recognition lab repository, and the `grimoire-app` project.
