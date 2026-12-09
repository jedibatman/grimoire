## Why

The owner wants to add cards by holding them up to the phone, the way ManaBox works: no shutter, every confident answer added at once, and a one-tap fix when it's wrong (decisions of 12/8/2026, agent-office page `mobile-app-decisions`). The card is named fully offline on the phone; the printing is decided online from a few Scryfall card scans, and offline the owner picks it from a short list. Each scan keeps its frames, the answer and any fix, so the recognition lab can learn from them later.

Change 1 (`add-ios-app-foundation`) gives the app an empty `GrimoireRecognition` package, a Scan tab placeholder, and the `GRIMOIRE_RECOGNITION_ASSETS_DIR` setting. Change 3 (`add-ios-catalog-and-collection`) gives one add path with a `scan` source and exact Undo. The recognition lab's phone recognizer plan makes production run on the phone and hands over a versioned recognizer pack (its M3) with golden outputs to match (its M4). This change joins them: the on-device recognizer, the camera, and the scan screen.

This is change 5 of the iPhone program that decision record 0009 (written by change 1) names.

**Status: drafted 12/8/2026 from the owner's decisions, the iPhone UX design, and the recognition lab's phone recognizer plan (revision 8, final: its plan review is closed); revised after plan review rounds 1 and 2; plan review closed with no further material findings (design, Review Record); approved by the Repository Owner 12/8/2026 (design, Owner Approval). Claims only after `add-ios-app-foundation` is archived and change 3's add path is on `main`; the recognizer groups wait for the lab's G-pack (design, Gates).**

## What Changes

- **`GrimoireRecognition`, the on-device recognizer.** It reads the lab's recognizer pack (`rec-<YYYYMMDD>-<8 hex>`) from the folder named by `GRIMOIRE_RECOGNITION_ASSETS_DIR`, which `pnpm ios:pack` verifies and stages for the build to copy into the app bundle. It checks the manifest, hashes, schema, model shapes and settings, and refuses a pack that doesn't match. It loads the Core ML models, searches the fp16 fingerprints memory-mapped with Accelerate, and runs the lab's stages as its pack contract defines them, including the camera colour conversion, the Pillow resizes and the card score map. It names the card offline. Online, it fetches the candidates' pinned Scryfall scans (cached) to decide the printing; offline, it runs the pack's offline path and ranks a pick list of up to 6. The text check copies the lab tool's Vision request exactly.
- **Capture code copied from the lab.** The camera, the pacer, the preview mapping, and the try-it segment state machine are copied from the lab's capture app and try-it server, with provenance comments, and take their values from the pack's `stream` settings (today a 100 ms pacing tick, a new segment after a 150 ms gap, re-arm after 5 no-card frames, the 2 s fallback, the 0.9 cut-off). They run on the phone instead of a Mac server.
- **The Scan tab.** The scanner (live box with progress, hints, Reading, offline chip, flashlight), the answer panel that outlives the card, and the continuous scan list. Each shown answer saves one copy at once through change 3's add path with source `scan`, with a haptic and a sound. Undo, Not It? (candidates, then search), Edit Scan, Printing Unsure and Pick Printing markers, look-alikes, repeats, and Scan Defaults, all per the UX design.
- **Scan records for the lab.** Each added scan keeps its answered frames, the answer and any fix, in the lab's scan-record format (C10), in a `scans.sqlite` file of their own, in a folder left out of device backups. Held and failed answers keep none. A records file the app can't open is refused, never erased: scanning goes on without records, and Settings offers a reset that deletes only that folder. A storage limit drops the oldest frames first; Clear Scan Records deletes them; Export Scan Records writes the lab's zip and offers it through `ShareLink`, with the usage log alongside when chosen.
- **Scanning Usage Events.** A new requirement in `ios-card-scanning` with its own event table.
- **On-device agreement with the lab.** An agreement runner replays the lab's golden frames through the Swift recognizer and writes the lab's results file (C9): on the phone from a Bench screen in a separate "Grimoire Bench" install, and in the simulator as a quick check, covering the lab's query, stream, trace, offline and ORB sets. Both are local only. The bar is the lab's G-device: at least 99.5% card and 99% printing agreement, main and fired, the state machine exactly, the stream bar, and the offline lists.
- **Test hooks.** Scripted recognizers and the Bench compile only into builds made by `pnpm ios:test` and `pnpm ios:bench`, never into the Debug builds the owner installs from Xcode.
- **Migrations:** `0030_scan_list` in `user.sqlite`, in this change's block 0030–0039, and `0001_scan_records` in the new `scans.sqlite`, which has its own migrator.
- **Scripts.** `pnpm ios:pack` verifies a pack and stages it for the build; `pnpm ios:bench` installs the Bench variant on a phone; `pnpm ios:agreement` runs the simulator check; `scripts/ios/make-chimes.mjs` makes the two scan sounds.
- **Dependencies.** None besides change 1's GRDB unless the lab's M1 readout says "OpenCV needed: yes" (or a decoder or runtime is shown to be needed). Then OpenCV, pinned to the pack's recorded version, is added to `GrimoireRecognition` only, by a reviewed, owner-approved revision of this design with a MODIFIED delta to change 1's "Native iPhone App Project" requirement.
- **Docs.** README status, `docs/architecture.md`'s iPhone section, and `docs/development/ios.md` (pack setup, the Bench install, agreement runs).

No backend, frontend, route, API, server schema, Compose, or CI change. Nothing from the recognizer pack is ever committed.

## Capabilities

### New Capabilities

- `ios-card-scanning`: recognition on the phone, the recognizer pack, capture, the Scan tab and scan list, saving and fixing scans, scan records and their export, scanning events, and on-device agreement with the lab.

### Modified Capabilities

None as drafted. Change 1's and change 3's `ios-application` requirements are consumed as they are. If the lab's readout says OpenCV is needed, the revision that adds it also modifies `ios-application`'s "Native iPhone App Project" (design, Decision 17).

## Impact

- **New, owned:** `src/ios/Packages/GrimoireRecognition/**` (filling change 1's shell); `Scans/` and migration `0030` in `GrimoireData`; `ScanRecords/` in `GrimoirePortability` (change 4 owns only its own folders there; the export waits for change 4's archive because it edits change 4's `LabExportRows.swift`); `ScanEvents.swift` in `GrimoireEvents`; the app's `Scan/` and `Bench/` folders, two Settings section files, two sound files, and their tests; `src/ios/Grimoire/Resources/recognition-pack.lock.json` and `src/ios/Build/RecognitionPack/README.md`; four scripts under `scripts/ios/`.
- **Shared edits:** `src/ios/Grimoire.xcodeproj/project.pbxproj` (one folder reference), `src/ios/Config/Shared.xcconfig` (camera text, bundle id suffixes, the test hooks condition), `scripts/ios/ios-test.mjs` and its test (the test hooks setting), `src/ios/Build/.gitignore`, the migration list file in `GrimoireData`, `src/ios/Grimoire/AppModel.swift` (one optional `scans` member and one defaulted `init` parameter), `src/ios/GrimoireUITests/ShellTests.swift`, `src/ios/Grimoire/Shell/RootTabView.swift` (the Scan tab, and the Bench's launch argument in hook builds), `src/ios/Grimoire/Settings/SettingsView.swift`, `src/ios/Grimoire/Collection/CollectionEmptyState.swift`, `src/ios/Grimoire/Portability/LabExportRows.swift`, `package.json`, `README.md`, `docs/architecture.md`, and `docs/development/ios.md`.
- **Network:** adds requests for pinned card scans on `cards.scryfall.io`, only for a scan's candidates and only online. No cookie, account, or personal value is sent.
- **New on the phone:** a `ScanRecords/` folder in Application Support, holding `scans.sqlite` and the kept frames, excluded from device backups.
- **Unchanged:** the web app, `pnpm validate`, CI, `compose.yml`, the `grimoire-app` project, the seed bundle, `catalog.sqlite`, change 1's and change 3's tables and events, and the recognition lab (this change writes nothing there).
