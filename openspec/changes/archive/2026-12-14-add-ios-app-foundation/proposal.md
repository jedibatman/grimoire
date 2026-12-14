## Why

The Repository Owner wants Grimoire on the iPhone: a native app that scans unsleeved cards, keeps the collection with the same per-copy model as the web, and works offline. On 12/8/2026 the owner made nine decisions for it (agent-office page `mobile-app-decisions`): the code lives in this repository under `src/ios`, governed by OpenSpec; the phone ships a full base catalog with no images; installs use free Apple signing from Xcode; a local usage event log exists from the start; and nothing leaves the phone unless the owner exports it.

The repository has no place for that app today. `AGENTS.md` keeps source under `src/backend`, `src/frontend`, and `src/catalog-seed/mtg`; the README's Known Gaps says there are no mobile-native clients; and no command builds, tests, or packages Swift. Every later phone change (catalog and collection, backup import and export, scanning) needs the same base first: the Xcode project, the data stores, the catalog file, the event log, the shell, and the rules that let them live here.

This is change 1 of the iPhone program. Decision record 0009, written by this change, names the program's changes, their order, and the later roadmap.

**Status: drafted 12/8/2026 from the owner's decisions; approved by the Repository Owner 12/8/2026 (design, Owner Approval). Plan review rounds 1 to 6 found 12 material and 27 minor findings, all applied (design, Review Record); round 6 closed with no further material findings.**

## What Changes

- **Decision record 0009, "Native iOS App".** The direction (native SwiftUI, GRDB, two databases, free signing, local-only), the program's five changes and their order, the recognition lab's part, and the later roadmap. Indexed in `docs/decisions/decision-index.md`.
- **Repository rules.** `AGENTS.md`, `README.md`, `docs/README.md`, `docs/architecture.md`, `docs/development/development.md`, `docs/development/parallel-changes.md`, and `docs/design/design-system.md` allow and describe `src/ios`, its stack, and its local-only test command. A new guide, `docs/development/ios.md`, covers prerequisites, signing, the catalog build, and tests.
- **Xcode project.** `src/ios/Grimoire.xcodeproj`, committed and edited in Xcode, with folder-synchronized groups, one app target `Grimoire` (iPhone only, iOS 27, Swift 6 language mode), a shared scheme, and one test plan. Configuration in committed `Shared.xcconfig` plus a git-ignored `Local.xcconfig` for the team id, bundle id prefix, and recognition asset folder.
- **Swift packages.** `GrimoireData` (the read-only catalog store and the writable user database with its migrations) and `GrimoireEvents` (the usage event log), built and tested here; `GrimoireCollection`, `GrimoirePortability`, and `GrimoireRecognition` as empty, tested shells with their dependencies declared, so changes 3 to 5 have homes. GRDB is the only third-party dependency.
- **Catalog build.** `scripts/ios/build-catalog.mjs` (`pnpm ios:catalog`) turns the committed seed bundle into `src/ios/Build/catalog.sqlite` (git-ignored) with an FTS5 search table and a manifest. The same input gives the same bytes; a script test proves it on a small synthetic seed.
- **User database.** `user.sqlite` with the `copies` table mirroring the web's copy fields, an append-only migration list, and the rule that a copy's print link is kept as written even when the phone's catalog cannot resolve it.
- **Usage Log.** `events.sqlite` with a fixed event schema, a typed payload that cannot hold free text, a 50,000-event cap, Clear, and a JSON Lines export; the first events (`app_opened`, `tab_selected`, `export_done`, `usage_log_cleared`, `catalog_updated`); a script test that holds the spec's event tables and the Swift event types together; and `pnpm ios:events-report`, a small Mac report over an export.
- **App shell.** Four tabs (Collection, Search, Scan, Settings) with placeholders where changes 3 and 5 will build; Settings shows catalog facts, the usage log tools, and About. The web's palette and foundation tokens are generated from `src/frontend/src/app/styles.css` into asset-catalog colours (`Color.grimoire.<name>`) and Swift constants, with a drift test; type uses Dynamic Type with the system serif for headings. The app follows the system light or dark setting, with no Appearance control. The app icon comes from the owner's 1024-pixel emblem. About carries the README's Data And Trademarks notices.
- **Validation.** `pnpm ios:test` runs `xcodebuild test` on a simulator, on a Mac only. `pnpm validate` and CI keep their Xcode-free shape; the new Node script tests run in the existing `pnpm test:scripts`. `src/ios` joins the naming scan.

No backend, frontend, route, API, schema, Compose, or CI workflow change.

## Capabilities

### New Capabilities

- `ios-application`: the native iPhone app: its shell, configuration, bundled catalog, user database, usage event log, design mapping, icon, and notices. Changes 3 and 4 extend it.

### Modified Capabilities

- `current-state-documentation`: "Honest Implemented-State And Local-Topology Status" covers the iPhone app beside the web app.
- `delivery-and-operability`: adds "Local-Only iOS Test Command"; "Canonical Naming Guard" scans `src/ios` (except the Xcode-written project and test plan) and allows Xcode build settings and Swift Package Manager manifest names that contain `Target`.
- `openspec-change-governance`: "Topic Branch Integration Flow" also requires `pnpm ios:test` before a branch that changes `src/ios` or `scripts/ios` merges back.

## Impact

- **New:** `src/ios/**`, `scripts/ios/**`, `docs/decisions/0009-native-ios-app.md`, `docs/development/ios.md`.
- **Shared edits:** `AGENTS.md`, `README.md`, `docs/README.md`, `docs/architecture.md`, `docs/development/development.md`, `docs/development/parallel-changes.md`, `docs/design/design-system.md`, `docs/decisions/decision-index.md`, `package.json` (three `ios:` scripts), `scripts/naming/terms.json` (one scan entry, two exclusions for the Xcode-written project and test plan, and allow entries for the Xcode build settings `IPHONEOS_DEPLOYMENT_TARGET` and `TARGET_BUILD_DIR` and the Swift Package Manager manifest name `testTarget`), and `scripts/naming/cases.json` (cases for each).
- **Dependencies:** GRDB 7 (Swift Package Manager, pinned exactly). The catalog script uses Node's built-in `node:sqlite`; no npm dependency is added.
- **Unchanged:** the web app, `pnpm validate`, `.github/workflows/ci.yml`, `compose.yml`, the `grimoire-app` project, the committed seed bundle, and the separate recognition lab repository.
