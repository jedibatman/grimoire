## Context

On 12/8/2026 the Repository Owner asked for their Grimoire emblem to be the app's icon everywhere the app needs one. The source is a 1024 × 1024 opaque PNG of about 1.5 MB, the owner's own art, kept outside the repository.

The app already shows that art. `src/frontend/src/assets/brand/grimoire-emblem.png` (192 pixels) is the shell's only `icon` and `apple-touch-icon`, and the header mark (`AppShell.vue`); `grimoire-emblem-320.png` is the signed-out home image (`SignedOutHome.vue`). Both came from the same art: a fresh Lanczos resample of the source differs from them by an RMSE of 3.6% (192) and 2.8% (320), which is resampling, not different art.

What is missing:

| Need | Today |
| --- | --- |
| Tab icon | The 192-pixel file, scaled down by the browser |
| Apple home screen (180) | The 192-pixel file, scaled by the device |
| Web app manifest with 192 and 512 icons | None, so Android's Add To Home Screen falls back to the page's own icon and title |
| `/favicon.ico` | None; a request is answered like any unknown file outside `/app-assets/` (an anonymous caller gets the `401` problem) |

The release layout puts only `index.html` at the web root and everything else under `/app-assets/`. Content-hashed files directly under `/app-assets/assets/` are cached forever; `release.mjs` refuses to stage a file there that Vite's manifest did not emit, and the shell test (`src/frontend/e2e/shell.e2e.ts`) requires every `<link href>` and `<script src>` in the shell to point there.

## Goals / Non-Goals

**Goals:** a sharp tab icon, a proper Apple touch icon, a web app manifest with 192 and 512 icons, all made from the owner's art and all content-hashed.

**Non-Goals:**

- Installing Grimoire as a standalone app (Decision 3).
- A `.ico` file or anything else at the web root (Decision 4).
- Changing the header mark or home image, which already show the emblem.
- The future native mobile app and the separate recognition lab repository and its capture app.
- Committing the 1024-pixel source.

## Decisions

### Decision 1: Three new sizes beside the existing two

New files in `src/frontend/src/assets/brand/`, following the existing `grimoire-emblem` naming:

| File | Size | Use |
| --- | --- | --- |
| `grimoire-emblem-32.png` (new) | 32 | Tab icon |
| `grimoire-emblem-180.png` (new) | 180 | `apple-touch-icon` |
| `grimoire-emblem.png` (kept) | 192 | 192 icon in the shell and the manifest; header mark |
| `grimoire-emblem-320.png` (kept) | 320 | Signed-out home image |
| `grimoire-emblem-512.png` (new) | 512 | Manifest icon |

The 192-pixel file is reused rather than regenerated, so the header mark and the existing files keep their bytes and nothing visible changes outside the new icons. The new files are made from the source with ImageMagick 7 and pngquant:

```bash
magick <source> -filter Lanczos -resize 32x32 -strip -define png:compression-level=9 -define png:color-type=2 grimoire-emblem-32.png
magick <source> -filter Lanczos -resize <n>x<n> -strip -define png:compression-level=9 -define png:color-type=2 full-<n>.png   # n = 180, 512
pngquant --quality 85-98 --speed 1 --output grimoire-emblem-<n>.png -- full-<n>.png
```

pngquant takes the 180 file from about 53 KB to 21 KB and the 512 file from about 379 KB to 137 KB, at an RMSE of 1.4% against the full-colour resample, with no visible banding. The 32 file is about 2 KB unquantized. The source is not committed (the owner's brief), so regenerating needs the owner's copy, which the owner supplies on request; this change's builder has it. At 32 pixels the runes blur; the owner accepted that.

### Decision 2: The manifest is a Vite-emitted, content-hashed asset

A `webManifest()` plugin in `src/frontend/vite.config.ts`, beside `themeBoot()`, does what `themeBoot()` does for the theme script:

- **Build.** It emits the 192 and 512 PNGs as assets, then, in `generateBundle`, emits `grimoire.webmanifest` whose icon `src` values are those assets' final URLs (`/app-assets/assets/<name>-<hash>.png`). Its `transformIndexHtml` hook (order `post`) finds the emitted manifest in the bundle and adds `<link rel="manifest" href="/app-assets/assets/grimoire-<hash>.webmanifest">` to the head. Rolldown (the bundler under Vite 8) deduplicates assets by content, so the 192 PNG that `index.html` also links ships once. The plugin emits it under its own name, `grimoire-emblem.png`, and since `buildStart` runs first that name wins, so the shell's icon and the header mark keep that file name. The plugin does not read the manifest back in `generateBundle`, where Rolldown does not show it; `transformIndexHtml` runs later and does. Each emitted asset carries `originalFileName`, so it is listed in Vite's manifest and `release.mjs` stages it.
- **Development.** The dev server answers a fixed `/grimoire.webmanifest` with `no-cache` and the source paths (`/src/assets/brand/...`) as icon URLs, and the link points there.

The manifest's content:

```json
{
  "name": "Grimoire",
  "short_name": "Grimoire",
  "description": "A personal Magic collection manager with a local MTG catalog.",
  "start_url": "/",
  "display": "browser",
  "icons": [
    { "src": "<192 URL>", "sizes": "192x192", "type": "image/png" },
    { "src": "<512 URL>", "sizes": "512x512", "type": "image/png" }
  ]
}
```

The description repeats the shell's meta description. ASP.NET Core's default content type map already sends `.webmanifest` as `application/manifest+json`, and the existing immutable rule covers the hashed file, so `SpaHosting` does not change.

**Alternative:** a `public/` folder holding a hand-written manifest and fixed-name icons. Simpler, but those files would sit at `/app-assets/<name>` with `no-cache`, and the shell test's rule that every shell reference is content-hashed would need an exception. The plugin keeps that rule whole for about 40 lines.

### Decision 3: `display: browser`, no colours, no maskable icon

- **Display.** `browser` asks for no app window: the home-screen icon is a shortcut that opens Grimoire in the browser, as a bookmark does. It is the value that changes least, and a standalone mode is the future mobile app's question. It may not decide what iOS does. Since iOS 26, Add To Home Screen offers an "Open as Web App" switch that starts on for every site, with or without a manifest, and the published notes do not say whether `display: browser` turns it off. A home-screen web app keeps its own cookie store; since iOS 17.2 Safari's cookies are copied in when it is added, so a signed-in owner starts signed in, but a sign-in started inside it by emailed link finishes in Safari. Task 4.1 records, in the iOS Simulator, the switch's default with this manifest and where the icon opens, and the owner gets that result. Android Chrome treats a `browser` manifest's Add To Home Screen as a shortcut, not an install.
- **Colours.** `theme_color` and `background_color` only style an installed app's window and splash screen, which `browser` mode never shows; the shell's `theme-color` meta tags already set the light and dark toolbar colours. Both are left out.
- **Purpose.** The icons are `any` only. The ring and its gems reach about 90% of the canvas, so a `maskable` crop to the inner 80% circle would cut the gems off.

### Decision 4: No `/favicon.ico`

Every current browser uses the shell's `<link rel="icon">` tags. A root `favicon.ico` would be the only file beside the shell outside `/app-assets/`, which the release layout and its tests do not allow, for a request only non-browser clients make. A bare `/favicon.ico` request keeps today's answer, the same as any unknown file outside `/app-assets/`: an anonymous caller gets the `401` problem. The API documentation page keeps Swagger UI's own favicons.

### Decision 5: Tests

One new test in the `release shell` group of `src/frontend/e2e/shell.e2e.ts`, which runs against the release build and in external mode. It reads the shell's head and checks:

- a `link[rel=icon]` with `sizes="32x32"` and one with `sizes="192x192"`, a `link[rel=apple-touch-icon]`, and one `link[rel=manifest]`;
- each icon URL answers `200`, `image/png`, and the immutable `Cache-Control`, and its IHDR header gives the stated width and height (32, 192, 180);
- the manifest answers `200`, `application/manifest+json`, and immutable, and its JSON has the name, start URL, display mode, and two icons, whose URLs answer `200` PNGs of 192 and 512 pixels with immutable caching.

The existing check that every shell `<link href>` is under `/app-assets/assets/` then covers the new links. The cache test's page-response pattern (`js|css|png`) gains `webmanifest`, so it holds whether or not Chromium fetches the manifest while the page loads.

| Scenario | Test |
| --- | --- |
| The browser tab shows the emblem | New shell test: the two `icon` links |
| A phone adds Grimoire to its home screen | New shell test: the touch icon and the manifest |

### Decision 6: The spec home is `vue-frontend-application`

It owns the release shell and its fingerprinted assets ("Same-Origin Release and Fast Development Loop"). The new requirement, "Application Icons", is added rather than widening that one.

### Plan Approval (12/8/2026)

The Repository Owner set the scope in their request: the emblem as the icon everywhere the app needs one, sizes made from the source, the resized files committed and the source not. The display mode (Decision 3) is the one choice the request did not make; `browser` is the value that changes least, and what it does on iOS is checked in task 4.1 and reported to the owner. Review tier T1.

## Risks / Trade-offs

- **The source lives outside the repository.** A later size needs the owner's copy. The commands above make that a one-line job.
- **Older Android launchers** may put the non-maskable icon on a white plate. Accepted with Decision 3.
- **The plugin depends on Rolldown's asset deduplication** for the 192 PNG. If it ever ships twice, it costs one 60 KB file, and the shell test still passes.

## Evidence

| Run | Result |
| --- | --- |
| The new shell test on the unchanged code (12/8/2026) | Failed in both projects: no `icon` link with `sizes="32x32"` (the shell had one 192 `icon` and an unsized `apple-touch-icon`) |
| The `release shell` group after the change (12/8/2026) | 16 of 16 passed, both projects |
| Development server (12/8/2026) | `/grimoire.webmanifest` answers `200`, `application/manifest+json`, `no-cache`, with `/src/assets/brand/...` icon URLs; the shell links it and the three icons |
| `pnpm validate` on the branch at `d71a2471` plus the uncommitted slice, load 6.6 on 14 CPUs (12/8/2026) | Passed in 9m36s, every lane: backend 7,234 run, 7,222 passed, 12 not run (explicit), 0 failed; browser 967 passed, 13 skipped, 0 failed. `pnpm check:naming` no hits |
| `grimoire-validate` stack built from `cc73a42e` (12/8/2026) | The shell links `grimoire-emblem-32-DEzm6leU.png` (32), `grimoire-emblem-B6RkuntT.png` (192), `grimoire-emblem-180-DlRO5Y1P.png` (180 touch icon), and `grimoire-DvFIUY3o.webmanifest`. Each answers `200` with `image/png` or `application/manifest+json` and `public, max-age=31536000, immutable`; the manifest lists the 192 and 512 files, and the 512 answers `200` `image/png`, 136,704 bytes. In Chromium the three linked icons decode at 32, 192, and 180 pixels and the header mark is the same 192 file. `/favicon.ico` answers like `/robots.txt` and `/nope.txt`: `401` problem for an anonymous caller, as on `main` |
| Branch checks at `a4d08b23`, after merging `main` (12/8/2026) | `pnpm check:write-set`: 10 committed paths, all inside the declared set; `openspec validate add-app-icons --strict`, `check:openspec`, `check:docs`, and `check:naming` pass. The merge brought only `deck-builder-loop` OpenSpec files, so `pnpm validate` was not rerun |
| iOS 27.2 Simulator (iPhone 18 Pro), Safari on `http://localhost:4110/` (12/8/2026) | The share sheet shows the emblem as the page icon. Add To Home Screen offers the emblem and the name "Grimoire" (the manifest's name; the page title is "Home · Grimoire"), with **Open as Web App switched on by default** despite `display: browser`. Added with the default, the home screen shows the emblem labelled Grimoire, and the icon opens Grimoire in a web app window without Safari's toolbar. So on current iOS the manifest's display mode does not keep the icon in Safari; the owner can switch it off when adding, and choosing a mode for the installed app is left to the owner and the future mobile app |

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/8/2026) | Independent general-purpose subagent | 2: Decision 3 claimed `browser` keeps today's iOS behaviour, but since iOS 26 every Add To Home Screen offers "Open as Web App", on by default, and whether `browser` turns it off is unpublished; the design guide's Known Gaps still says there is no web manifest. Minor (6): the bundler is Rolldown, not Rollup; name the deduplicated 192 file; do not read the manifest back in `generateBundle`; widen the cache test's pattern now; say who supplies the source; Android treats a `browser` manifest as a shortcut, so the proposal overstated the gap. Decision 2 proved feasible with a throwaway build | Decision 3's Display bullet states the iOS 26 and 17.2 facts and task 4.1 records the switch's default and where the icon opens, for the owner; task 3.2 drops the manifest from Known Gaps; Rolldown wording, the 192 name, the read-back note, the pattern change (task 2.1), the source's supplier, and the proposal's Android sentence fixed |
| Plan 2 (12/8/2026) | Same reviewer | None. Minor (2): the second scenario said the manifest "displays in the browser", which iOS may override; if iOS opens a web app window anyway, the report to the owner should say so plainly | The scenario and requirement say the manifest declares the `browser` display mode; the owner report states the iOS result either way. No further material findings |
| Implementation (12/8/2026) | Fresh general-purpose subagent, tier T1 | None. It rebuilt the three PNGs from the source with Decision 1's commands and got byte-identical files, and confirmed one shipped 192 file, the hashed manifest in Vite's manifest, and the IHDR offsets. Minor (3): the design guide points at the archived change before it is archived; the icons are not registered as watch files for `vite build --watch`, which the repository does not use; the development middleware answers any method and sub-path, as `themeBoot()` does | None needed: the archive lands with this change (task 5.2), and the other two match the existing plugin and affect no workflow the repository runs. No further material findings |
| Implementation confirmation (12/8/2026) | Same reviewer | None. It corrected its first review: `/favicon.ico` gets the deny-all fallback policy's `401` problem for an anonymous caller, not a plain `404`, so the reworded docs are right. Minor (1): the Evidence lacked the `check:write-set` result task 4.3 names | Evidence row added. No further material findings |
