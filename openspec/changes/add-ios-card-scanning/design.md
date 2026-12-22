## Context

On 12/8/2026 the Repository Owner decided how the iPhone app scans cards (agent-office page `mobile-app-decisions`):

- **Offline.** The card is named fully offline on the phone. The printing is decided online by fetching a few card scans from Scryfall's image servers; offline, the owner picks it from a short list.
- **Learning loop.** Each scan keeps its frames, the answer and any fix, exportable for the lab, under a user-clearable storage cap. The lab's guard decides what's learned.
- **Usage insight.** Named local events, nothing leaves the phone.
- **Standing scan rules.** Every answer is visible with a one-tap fix; answers scoring under 0.9 are never shown; auto-capture with a live box that shows progress; ManaBox is the reference (capture first, a continuous scan list); unsleeved cards only.

On 12/22/2026 the owner changed how answers are asked about, held and learned from (agent-office page `ios-scanning-ask-and-learn`, version 4; Owner Approval). Where the two differ, these win:

- **Ask when unsure.** The scanner asks "Which printing?" with pictures of whole cards. The regular printing goes first; a promo takes a tap.
- **A bin, then the collection.** Scans wait in the scan list until the owner adds them. Until then they're not in the collection or its value.
- **Picks are trusted.** One pick or fix is the truth, with no second check, and it trains the recognizer. An answer added unchanged counts for less, and a later fix throws it out.
- **Track from the first scan.** The app remembers which cards it has seen, from which angles, and whether a card is for training or for the quiz that new models must pass.

What this change builds on:

| Source | What it gives this change |
| --- | --- |
| Change 1 `add-ios-app-foundation` | The empty `GrimoireRecognition` package (system frameworks only); `GrimoireData` (`CatalogStore`, `UserDatabase`, `UserMigration`, `Copy`, `Finish`, `Condition`, `Timestamp`); `GrimoireEvents` (`UsageEvent`, `EventPayload`, `EventToken`, `EventLog`, `ExportDone` with kind `scan_records`); the Scan tab placeholder; `GRIMOIRE_RECOGNITION_ASSETS_DIR` in `Local.xcconfig`, empty by default; migration block `0030`–`0039`; `pnpm ios:test`; the event contract test |
| Change 3 `add-ios-catalog-and-collection` | `CollectionService` (`add` with `CopySource.scan`, `updateCopy`, `deleteCopy`, `undoAdd`, `group(containing:)`), `EffectiveCatalog`, `CatalogSearch`, `CatalogRefresher.refresh(printIDs:trigger:)`, `CardImageCache`, `NetworkStatus`, `ToastCenter`, `CardImageView`, `USDFormat`; the events `copy_added`, `copy_edited`, `copy_deleted`, `undo` and `card_viewed`, each already listing source `scan`; `CollectionEmptyState.swift` yielded to this change |
| Change 4 `add-ios-collection-portability` | The Import And Export screen; `src/ios/Grimoire/Portability/LabExportRows.swift`, shared so this change adds its Export Scan Records row. Change 4 leaves the scan-record export to this change |
| The recognition lab's phone recognizer plan (revision 9: revision 8, approved 12/8/2026, amended 12/22/2026 for the scan records, the quiz and the import) | Milestones M1 measure first, M2 a phone variant only if needed, M3 the handoff contract, M4 on-device agreement, M5 the learning-loop intake. Contracts C7 the recognizer pack (with its `stream` settings group, `card_score_map`, and the camera colour conversion), C8 the golden set (with the `stream`, `stream_trace`, `offline` and `orb_check` sets), C9 the phone's results (`agreement-<pack version>-<app build>.json`), C10 the phone's scan records (Decision 14; with route-labelled fixtures, compared by strict semantic equality). Gates G-measure, G-contract, G-pack, G-device (which writes `lock-entry.json`) and G-intake-format. Open questions Q1a (ORB data for the card step, about 3.6 GB) and Q1b (the template lists for the printing step, at measured bytes), Q3 OpenCV, Q4 an ONNX runtime |
| The lab's capture app | Swift to copy: `app/CaptureCore/Sources/CaptureCore/TryIt.swift` (`FramePacer`, `PreviewMapping`, the C5 answer types), `app/CaptureApp/Sources/Camera.swift` (`Camera`, `FrameSink`, `CameraPreview`), `TryItModel.swift` (panel lifetime, the generation counter, Not it? pausing frames), `TryItStream.swift` (`FrameStreamer`, `JPEGEncoder`), `TryItViews.swift` (panel and Not it? sheet), `CardImages.swift` (request rules), and the `TextRead` rules in `Suggest.swift`. `TriggerMeasure.swift` arrives with the lab's M1.S0.T2 |
| The lab's try-it server, `lab/tryit.py` | `Core`, the segment state machine that moves onto the phone. Its values reach the phone through C7's `stream` group (gap 0.150 s, re-arm after 5, count 3, fallback 2.0 s, frame interval 0.100 s, the cap `round(fallback × 10) + 5`), with `CARD_MIN` 0.9 holding an answer back and `FLAG` 0.9 marking printing unsure |

What the lab has measured, and what it hasn't:

- **Production today:** the corner model, then the trigger, selection, DINOv2-small at 224 × 308 with 2 orientations, a head to 256 numbers, brute-force cosine over 112,250 rows, A3 (ORB and RANSAC against the top 20 entries' gallery scans), A4 (cluster, then on decision clusters the ECC refit, templates, the number read and the attribute reader), A5's Vision text check, and the printing confidence.
- **Core ML conversions** exist (corners 8.67 MB, DINOv2 43.47 MB, head and reader about 2.5 MB each, all fp16). The end-to-end replay hasn't run.
- **Offline-hard parts:** A3 reads 20 gallery scans per query (11 GB of scans in all); the templates are 15 GB and keyed per source list. Dropping A3 changes A4's cluster on 11 of 800 tuning queries, so it's a recognizer change that must pass the lab's guard, not a copy.
- **Times:** a Mac query takes 1.20 s; try-it's median time to answer was 2.95 to 2.99 s from the first frame with a card.
- **The 0.9 cut-off** dropped every no-card answer in both try sessions.

So most of the recognizer's shape is fixed only at the lab's G-measure: whether A3 ships (`orb/`), whether templates ship (`templates/`) or are built from fetched scans, whether the number read stays, and whether OpenCV is linked (the M1 readout's "OpenCV needed" line). This design fixes everything that doesn't wait on those answers, and says exactly what each answer changes.

## Goals / Non-Goals

**Goals:**

- Scanning on the phone with production's answers, held to the lab's phone-ready bar (at least 99.5% card and 99% printing agreement with the golden outputs), and with no Grimoire-side tuning.
- The Scan tab: a full-screen camera, the "Which printing?" question, the bin, the scan list where cards wait, the editor, repeats, feedback.
- Card naming with no network; printing online from a small, cached scan fetch; an offline pick list.
- Scan records in the lab's format, with every pick and later fix, capped, clearable and exportable.
- UI and camera work that can start before the lab hands over a pack, with nothing fake ever reaching the owner's collection.

**Non-Goals:**

- Changing the recognizer. Any change goes through the lab's guard as a new pack.
- Sleeves, several cards per frame, LiDAR, landscape, iPad.
- Rechecking offline printings later from kept frames (UX open question 3).
- Importing scan records into the lab. That is the lab's M5.S2, which ships beside this change's first release, in the lab's repository.
- Guided scans (the app asking for missing angles) and a Card Training screen. They're the next change, once the lab has tested whether extra angles help. This change only records what they need (Decision 22).
- A confidence bar that lets a promo go first. It waits for picks that show where the bar belongs (Decision 23).
- iOS in CI, TestFlight, a pack download, an in-app pack update.
- A recognition pack in any Git repository.

## Decisions

### Decision 1: One recognizer, defined by the lab's pack

The phone runs what the lab's pack says production is: its models, fingerprints, rows, settings and optional data. `GrimoireRecognition` holds no constant that the pack's `settings.json` carries; it reads them and refuses a pack that lacks one. The Swift stages follow the lab's code at the pack's `lab_commit`, stage by stage, and each Swift stage file names the lab function it follows (Decision 7). A Swift stage that disagrees with the golden outputs is fixed in Swift, or the lab ships a new pack version; Grimoire never retunes a threshold.

**Alternatives considered.**
- *A Grimoire-side recognizer tuned on the phone.* Two recognizers to keep in step, and no guard.
- *Calling the try-it server.* Needs the Mac and the network; the owner chose offline naming.

### Decision 2: Where the code goes

| Concern | Home | Why |
| --- | --- | --- |
| Pacer, preview mapping, segment rules, the recognizer seam (`CardRecognizer`), answer types | `GrimoireRecognition/Capture/` | Pure, testable in the package, needed before any pack exists |
| Pack reading and checks, image operations, detection and trigger, embedding, search, card and printing stages, text check, scan fetch and cache, the agreement runner | `GrimoireRecognition/{Pack,Image,Detect,Embed,Search,Card,Printing,Text,Recognizer,Agreement}/` | Camera-independent: frames in, answers out. System frameworks only (Core ML, Vision, Accelerate, CoreVideo, SQLite3, Foundation) |
| The scan list and scanned cards tables, the scan records database, frame files, the C10 document types and the C10 builder | `GrimoireData/Scans/` and migration `0030` | The list lives in `user.sqlite` and the records in `scans.sqlite` (Decision 14); `GrimoireRecognition` has no GRDB |
| C10 zip writer and export | `GrimoirePortability/ScanRecords/` | The brief's home for the scan-record export writer. Change 4 owns only its own `GrimoirePortability` folders and leaves `ScanRecords/` to this change, so these paths are in part a's claim. This change edits neither the package's `Package.swift` nor its shell file: the package already depends on `GrimoireData`. Group 15 still waits for change 4's archive, because it edits change 4's `LabExportRows.swift` (Decision 21) |
| Adding the list to the collection in one transaction | `GrimoireCollection`'s `AddPath.swift` and `Undo.swift` gain one optional closure each (shared; Decision 12) | The copies and the list must commit together |
| Scan events | `GrimoireEvents/ScanEvents.swift` | Change 1's rule: one file per change |
| Camera, scan model, views, saving, feedback, record writing | App target `Scan/` | Views, AVFoundation, and event recording stay in the app (change 1: only the app target records events) |
| Bench screen (hook builds only, Decision 2) | App target `Bench/` | Runs the agreement runner on the phone |

`CardRecognizer` is the seam between the app and the recognizer. `ProductionRecognizer` implements it from a pack. A `StubRecognizer` exists only in test code (`GrimoireRecognitionTests/Support/`).

**Test hooks.** The owner installs Debug builds from Xcode (change 1), so `#if DEBUG` can't keep test code out of the owner's app. Code the UI tests and the Bench need inside the app sits behind a dedicated compilation condition, `GRIMOIRE_TEST_HOOKS`:
- `Shared.xcconfig` sets `SWIFT_ACTIVE_COMPILATION_CONDITIONS = $(inherited) $(GRIMOIRE_TEST_HOOKS_CONDITION)`, with `GRIMOIRE_TEST_HOOKS_CONDITION` empty by default. Only `pnpm ios:test` and `pnpm ios:bench` pass `GRIMOIRE_TEST_HOOKS_CONDITION=GRIMOIRE_TEST_HOOKS` on the `xcodebuild` command line. A build from Xcode's Run button, the one the owner installs, has no hooks.
- `src/ios/Grimoire/Scan/Hooks/ScriptedRecognizer.swift` and `ScanScripts.swift`, and every file in `src/ios/Grimoire/Bench/`, are wrapped whole in `#if GRIMOIRE_TEST_HOOKS`.
- `ScanTab` picks the scripted recognizer only inside `#if GRIMOIRE_TEST_HOOKS`, only when `appModel.uiTesting` is true (change 1's one reading of `GRIMOIRE_UI_TESTING`, itself `DEBUG`-only), and only then reads `GRIMOIRE_SCAN_SCRIPT`. It never reads `GRIMOIRE_UI_TESTING` itself.
- **When `appModel.uiTesting` is true, `ScanTab` never opens the bundled pack,** so a pack staged on the Mac can't change a UI test: with hooks and a script it uses the scripted recognizer; otherwise it shows Scanning Unavailable with reason `pack_missing`. `RecognizerSelection` (in `Scan/`, not a hook) makes this choice, and `ScanTab` opens a pack only through an injected `PackSource` (the app bundle by default), so tests drive pack opening with their own bundle (task 14.2).
- The scan UI tests run with hooks through `pnpm ios:test`. Each scripted UI test decides from its own compile condition: `Shared.xcconfig` is the project's base configuration (change 1, task 5.3), so `GrimoireUITests` gets the same condition, and a scripted case built without it throws `XCTSkip("Run through pnpm ios:test")`.
- Any `GrimoireTests` file that names a hook-only type (`ScriptedRecognizer`, `ScanScripts`, `BenchModel`, `BenchView`) is wrapped whole in `#if GRIMOIRE_TEST_HOOKS`, so Xcode's own Test action, which builds without the condition, still compiles every test target. The Acceptance runs `xcodebuild build-for-testing` without the condition to prove it.

So no build the owner installs contains a scripted recognizer or the Bench, and none can add a copy from a fake answer. The Acceptance builds the configuration the owner installs (`xcodebuild build -scheme Grimoire -configuration Debug -destination generic/platform=iOS CODE_SIGNING_ALLOWED=NO`, with no condition) and runs `nm` on every Mach-O file in the `.app`, `Grimoire.debug.dylib` included (Xcode's `ENABLE_DEBUG_DYLIB` puts a Debug build's code there). The absence of hook symbols counts only when the same scan finds `ScanTab`'s.

**Alternatives considered.** The camera in `GrimoireRecognition`: the package would need AVFoundation and a device to test. The scan tables in a seventh package: a new package reference in the project and test plan for two tables.

### Decision 3: The pack is verified and staged by `pnpm ios:pack`, then copied by the build

The pack is a folder `rec-<YYYYMMDD>-<8 hex>/` (C7). It derives from Scryfall images, so it is never committed (change 1, Local Signing Configuration). The flow mirrors change 1's catalog:

1. **`scripts/ios/recognition-pack.mjs`** (`pnpm ios:pack`) finds the pack from `--pack <dir>`, or else from `GRIMOIRE_RECOGNITION_ASSETS_DIR` read from `src/ios/Config/Local.xcconfig`.
2. **It verifies the pack** (Global Constraints, Pack Checks): the manifest schema; every file's bytes and SHA-256 (an `.mlpackage` by C7's rule over its sorted relative paths and file hashes); `content_sha256`; the gallery's shape; `rows.sqlite`'s row count; the required settings keys; the four models; and the lock file (step 3).
3. **The lock file** `src/ios/Grimoire/Resources/recognition-pack.lock.json` is committed and names the one pack version this code accepts: `pack_version`, `content_sha256`, `golden_sha256`, `lab_commit`, and the agreement status. It holds hashes and names only, no pack content. `--update-lock` writes it for a new pack; otherwise a different pack exits 3.
4. **It stages the pack** into `src/ios/Build/RecognitionPack/`, cloning files where APFS allows (no extra disk), leaving out `golden/`, and compiles each `.mlpackage` to `.mlmodelc` with `xcrun coremlcompiler compile`. It writes `recognition-pack-stamp.json` into the staged folder, so the app bundle carries it and `BundledPackTests` can check the bundle against it, with the version, `content_sha256`, the compiler's version, and the count of gallery print ids missing from the bundled catalog. A second run with nothing changed prints "Recognition pack is up to date." and writes nothing.
5. **The project** copies `Build/RecognitionPack/` into the app bundle as a folder reference (`RecognitionPack/`), so no script reads files outside the sandbox. There is no build-time pack check: a Run Script that declares the stamp as an input would fail every fresh clone with Xcode's "Build input file cannot be found", and one that doesn't declare it can't read it under user script sandboxing. A missing, stale or wrong pack is caught by `pnpm ios:pack` on the Mac and by the launch checks below, which name the problem and the command to run.
6. **`src/ios/Build/.gitignore`** (change 1's) gains the lines that keep `Build/RecognitionPack/README.md` tracked, so a fresh clone has the folder and the folder reference never points at nothing.

**At launch, the Scan tab opens the bundled pack** (`RecognitionPack.bundled(lock:)`, through `PackSource`; never when `appModel.uiTesting` is true, Decision 2) and refuses it (`PackError`, whose Details text ends "Run pnpm ios:pack, then rebuild.") unless all of these hold:
- the manifest schema is 1;
- the version and `content_sha256` equal the bundled lock's;
- every listed file exists with its byte size;
- `settings.json` and `reader.json` match their SHA-256;
- the fingerprint file is rows × 256 × 2 bytes;
- `rows.sqlite` opens read-only and has that many rows;
- each model loads with the input and output names and shapes the manifest and this code expect;
- the capture settings equal the camera's (Decision 8);
- the `stream` group is present and complete, with a `colour` this code implements (Decisions 8 and 9);
- `card_score_map` is monotone (Decision 9);
- `exemplars` is false;
- the Vision request class and revision exist on this iOS (Decision 11);
- when the stage plan needs OpenCV, the manifest's `opencv` equals the linked OpenCV's version (Decision 17);
- the stage plan needs nothing this code lacks (Decision 7), and naming the card needs no network.

A refused or missing pack shows **Scanning Unavailable** (App Strings) with **Details**, and records `scan_unavailable`. Full file hashes run at staging, not at launch, so opening costs milliseconds.

**Alternatives considered.**
- *A Run Script that copies from `GRIMOIRE_RECOGNITION_ASSETS_DIR`.* User script sandboxing (change 1's `ENABLE_USER_SCRIPT_SANDBOXING = YES`) blocks reading an undeclared folder outside the project. Declaring every file needs file lists that a fresh clone lacks.
- *A Run Script that checks the stamp against the lock.* Declaring the stamp fails fresh clones (Xcode's missing-input error, which change 1 accepts only for the always-required catalog); not declaring it fails under the sandbox.
- *Compiling models at runtime* (`MLModel.compileModel`): seconds on the first scan after each install, and a compile failure surfaces on the phone instead of the Mac.
- *No lock:* any pack in the folder would build, including one that never passed G-device.

### Decision 4: Pack contents this code reads

Read as C7 defines them (the lab's `phone/README.md` becomes their source at M3.S1):

- **`manifest.json`:** `schema`, `version`, `lab_commit`, `files`, `content_sha256`, `models`, `gallery`, `optional`, `vision`, `opencv`, `pillow`, `exemplars`, `licence` and `golden`. From `production`, only `settings_sha256` is decoded; the rest is ignored.
- **`models/`:** `corners`, `dinov2`, `head`, `reader`, as compiled `.mlmodelc`, loaded with `MLModelConfiguration.computeUnits = .all`.
- **`gallery/fingerprints.f16`:** N × 256 little-endian fp16, row-major, memory-mapped (Decision 5).
- **`gallery/rows.sqlite`:** tables `entries` and `clusters`, opened through SQLite3 with `immutable=1`; the printed keys are read as precomputed, never re-derived.
- **`reader.json`** and **`settings.json`:** decoded into `PackSettings`, including the `stream` group (`StreamSettings`), `card_score_map` (`CardScoreMap`), the resize filter names, and the text check's Vision request. A missing required key, or a value this code doesn't implement (an unknown filter or colour conversion), refuses the pack (Global Constraints, Pack Checks).
- **`calibration/printing-calibration.json`:** the printing confidence's logistic and shares.
- **`orb/` and `templates/`,** when `optional` lists them.

### Decision 5: The fingerprint search maps fp16 and multiplies in blocks

`FingerprintIndex` maps `fingerprints.f16` with `Data(contentsOf:options: .alwaysMapped)`, so the 57.5 MB never counts as dirty memory. A query converts blocks of 8,192 rows to fp32 with `vImageConvert_Planar16FtoPlanarF` into one reused 8 MB scratch buffer. It scores each block with `cblas_sgemv` against the normalized query and keeps the top 20 by a bounded heap; ties go to the lower row index. The rows are unit-norm as the lab writes them, and the staging check samples 1,000 rows' norms within 1e-3 of 1. The search must take at most 30 ms on the iPhone 15 Pro (Bench `search_time`, recorded in the Build Record).

**Alternatives considered.**
- *A full fp32 copy at load:* 115 MB resident, and the search drops to about 3 ms. Taken instead only if the blocked search misses 30 ms.
- *BNNS fp16 matrix multiply:* fewer conversions, but its fp16 accumulation would differ from the lab's fp32 cosine.
- *int8 fingerprints:* the lab ships fp16 (its decision row); int8 changed one more top entry in R12.

### Decision 6: Core ML runs off the main actor, one model call at a time

Each model is wrapped in an actor (`ModelRunner`) that owns its `MLModel` and serializes predictions, so a frame's corner pass and an answer's DINOv2 passes never contend on one model. Inputs are built as `MLMultiArray` or `CVPixelBuffer` exactly as each model's manifest entry says. Fixed input sizes are those the pack declares; a mismatch refuses the pack (Decision 3). Core AI (WWDC26) is not used: unverified, and the lab's conversions target Core ML.

### Decision 7: The stages follow the lab's code, and the pack picks which run

Each stage below is one Swift file (or folder), translated from the named lab function at the pack's `lab_commit`. Each file opens with a provenance comment:

`// Provenance: the recognition lab, <lab-relative path> <function>, commit <hash>. Differences: <list or "none">.`

| # | Stage | Lab source | Golden fields it must reproduce (C8) | Swift home | Runs |
| --- | --- | --- | --- | --- | --- |
| 1 | Corners | `lab/corners.py` and its fallbacks | per frame `quad`, `source`, `confidence` | `Detect/CornerDetector.swift`, `Detect/ContourFallback.swift` | every measured frame |
| 2 | Measures and trigger | `lab/select.py` (`measure_frame`, `ready`, `fire`); the capture app's `TriggerMeasure.swift` | M3's measures, the fire frame | `Detect/TriggerMeasure.swift`, `Detect/LabTrigger.swift` | every measured frame |
| 3 | Selection | `lab/select.py` (`select`, `fired_selection`) | selection, fallback, fired frames | `Detect/LabTrigger.swift` | each answer |
| 4 | Warp | the warp used by `lab/recognize.py` and `lab/embed.py` | (through stages 5 to 10) | `Image/Warp.swift`, `Image/Resize.swift`, `Image/Blur.swift` | each chosen frame |
| 5 | Embedding | `lab/embed.py`, `lab/head.py` | retrieval's orientation | `Embed/Embedder.swift` | each answer |
| 6 | Search and A2 | `lab/recognize.py` `retrieve` | top 20 entries and cosines, A2 | `Search/FingerprintIndex.swift`, `Card/Retrieve.swift` | each answer |
| 7 | A3 | `lab/recognize.py` `geometric_scores` | inliers and scores | `Card/GeometricCheck.swift` | only when `optional` lists `orb/` |
| 8 | A4 card | `lab/recognize.py` `a4_r3` | cluster, candidates, decision | `Card/CardDecision.swift` | each answer |
| 9 | A4 printing | `lab/marks/refine.py`, `score.py`, `templates.py`, `number.py`; `lab/attrs.py` | refit fits and quads, turn, `tpl`, number read and win, reader logits, `attr`, `printing_scores` | `Printing/` | decision clusters; parts that need scans only online (Decision 10) |
| 10 | A5 text check | `lab/textread.py`; `tools/vision_text.swift` | tokens per band, `read`, `text_read` | `Text/TextCheck.swift`, `Text/TextRead.swift` | each answer, online or offline |
| 11 | Answer and confidence | `lab/recognize.py` `_answers`; `lab/printconf.py`; C7 `card_score_map` | final entry, `card_score` (mapped), `printing_confidence` | `Card/Confidence.swift` | each answer |

- **The stage plan** comes from the manifest's `optional` and the settings:
  - **Card stages (1 to 8 and 11).** Naming the card must need no scan. A pack whose card stages need gallery scans (A3 on with no `orb/`) is refused.
  - **Printing parts (stage 9).** Each part declares whether it needs candidate scans.
  - **An unknown stage, or a part with no Swift implementation** (the number read when the lab keeps it and no runtime is decided, Decision 17), refuses the pack, naming the part.
- **Copied Swift.** `TextRead` and `Printed` come from the capture app's `Suggest.swift`, and `TriggerMeasure` from its `TriggerMeasure.swift`. Both are copied by file, with provenance comments.
- **Not copied.** `Suggester` and the whole-frame `TextReader` are left out: the UX has no text suggestions, and they carry the 0.004 text height (Decision 11).
- **Image operations** match the library the lab's code calls, at the version the manifest records:
  - **OpenCV's** (`cv2` at the manifest's `opencv`): `INTER_AREA` resizing; Gaussian kernels built as `getGaussianKernel` builds them; bilinear `warpPerspective` with its border rule; the 3 × 3 Laplacian. Without OpenCV linked (Decision 17), they're written with Accelerate to OpenCV's definitions.
  - **Pillow's** (at the manifest's `pillow`, 13.0.0 today), which OpenCV can't stand in for. C7 names the Pillow filter of every resize: the DINOv2 input to 224 × 308 (`pillow_bilinear_antialias`), the reader's resize to 488 × 680 (`pillow_bicubic_antialias`), and the resizes of candidate scans, templates and the detection fallbacks. Each is written in Swift as Pillow's separable resampler computes it: the filter's support widens by the shrink factor, the weights are normalized per output pixel, and results are rounded and clamped to 8 bits as Pillow does. A filter name this code doesn't know refuses the pack.
  - **The JPEG decoder C7 names,** for fetched and golden candidate scans. ImageIO is used only if it gives the lab's pixels on task 10.1's committed synthetic JPEGs within 1 level; if it doesn't, the decoder C7 names (Pillow's libjpeg-turbo build and settings) is a dependency under Decision 17's gate, decided at G-measure like OpenCV.

  Each has a unit test against values computed by the lab on committed synthetic arrays. The arrays are small and random, not card images.
- **The card score map.** `Confidence.swift` computes the raw card score as the lab does, applies `card_score_map` (linear between knots, clamped at the ends), then rounds to 6 decimals (half to even on the binary double, as Python's `round(x, 6)` does). `RecognitionAnswer.cardScore` is that rounded mapped value, and the held test compares it with `cardMin`; `cardScoreRaw` holds the raw value, rounded to 6 decimals the same way, when the map isn't the identity, and is nil otherwise.
- **Case folding.** `GrimoireRecognition` stays system frameworks only, so it doesn't use change 3's `TextCase` (in `GrimoireData`). Where a translated stage upper- or lower-cases text as the lab's Python does (`str.upper()`, `str.lower()`), it calls `LabCase.upper` and `LabCase.lower` (`Text/LabCase.swift`): the standard library's locale-free `uppercased()` and `lowercased()`, Unicode's default full case mapping, the call the capture app's `Suggest.swift` already uses. That is Python's rule except Final_Sigma and Unicode version skew, neither of which affects the ASCII set codes and numbers it cases; it also cases OCR tokens, where a test pins the lab's outputs. No stage calls Foundation's locale-aware case functions. Tests compare `unicodeScalars`, not `String` `==` (which treats canonically equivalent strings as equal), wherever agreement with the lab matters. `LabCase` is outside change 3's case-table rule, which change 3 scopes to collection, catalog and import code.

**Alternatives considered.** Converting the whole Python pipeline to Core ML graphs: ORB, RANSAC and ECC aren't networks. Running Python on the phone: no.

### Decision 8: Capture copies the lab's camera, with three changes

`Camera` is copied from the capture app's `Camera.swift`, keeping:
- the virtual device order (triple, dual wide, wide);
- 1920 × 1080 `420v` at 30 frames a second in sRGB;
- zoom at the first switch-over factor;
- continuous autofocus and exposure;
- stabilization and video HDR off;
- 90° rotation to upright 1080 × 1920.

The pack's capture settings must equal these, or the pack is refused. The changes:

1. **The recorder, `LiveCheck` and smoke paths are removed.**
2. **A flashlight toggle** sets `torchMode` on the active device.
3. **The preview fills its area** (`resizeAspectFill`), as the UX's full-bleed preview needs. `PreviewMapping` gains a `.fill` mode beside the copied `.fit`. Fill crops the frame, never the preview, so a card wholly in the preview is wholly in the frame.

`FrameSink` (newest buffer only) and `FramePacer` (the buffer nearest each tick, one in flight, a newer pick replacing a waiting one) are copied unchanged, and the package tests copy the lab's pacer tests. The pacer's interval is the pack's `stream.frame_interval` (0.100 s), and the session's `t` is the paced capture time. The camera runs only while the Scan tab shows and the scene is active.

**Frame retention.** A picked buffer is copied into a private `CVPixelBufferPool` of 26 `420v` buffers: the segment cap plus one. The camera's buffer is then released at once. Copies are held until their segment ends; at about 3.1 MB each, that's about 81 MB at most.

**Frame conversion.** The recognizer converts each `420v` frame exactly as C7's shared conventions define it, and as the pack's `stream.colour` names it:
- input: 8-bit, BT.709, video range (Y 16 to 235, CbCr 16 to 240), 4:2:0;
- output: 8-bit full-range RGB with the BT.709 matrix;
- chroma upsampled bilinearly to full resolution; C7 states neither the chroma siting nor the rounding, so both are asked of the lab at task 1.3 (Open Questions 12) and pinned by task 10.1's lab values;
- no gamma or colour-space change.

It's written in Swift over the planes, with Accelerate where the arithmetic matches exactly. Every stage sees these RGB arrays. The oracle is the lab: values the lab computes on committed synthetic `420v` planes (task 10.1), within 1 level. A `stream.colour` value this code doesn't implement refuses the pack. There is no JPEG frame source: the contract fixes raw buffers, and the lab's M1.S6 measures how far they sit from its JPEG try frames.

**Alternatives considered.** Retaining converted RGB frames: about 6.2 MB each, so 161 MB at the cap. vImage's or Core Image's built-in `420v` conversions: their chroma siting and rounding aren't the contract's, so they'd be checked against the lab anyway and could drift by OS release.

### Decision 9: The try-it segment rules run on the phone

`ScanSession` follows `lab/tryit.py`'s `Core`, minus the HTTP and the record files:

- **States:** `searching`, `tracking`, `answering`, `answered`, `failed`, and the internal `held`, which reports as `searching`, as the server does.
- **Segments and frames:**
  - a segment starts at the first frame with a card;
  - a gap over `gapSeconds` between consecutive frames' `t` ends it;
  - inside a segment, a no-card frame keeps its measure and breaks the trigger window;
  - `rearmAfter` no-card frames in a row end it;
  - while answered, failed or held, frames are measured only for the box and the no-card count, and `rearmAfter` of them re-arm;
  - while answering, frames are neither measured nor kept, but each still moves the last `t`, as `Core.frame` does before its answering check (the snapshot reports it as `lastT`).
- **Answers:**
  - the trigger fires on the last frame;
  - the fallback answers when `t` minus the segment's first `t` reaches `fallbackSeconds` (less 1e-9, as `Core` compares), or at the cap;
  - an answer whose mapped card score is under `cardMin` is held: not shown, saved or announced, with no scan record, and no new segment until `rearmAfter` no-card frames in a row. A score equal to `cardMin` is shown.
- **`t`** is a `Double`, parsed from decimal text with `Double(_:)` wherever a trace supplies text, which rounds as Python's `float()` does, so the gap test agrees on C8's exactly-0.150 s case.
- **The owner's re-arm** is used only when frames resume after the editor or the scan list closes. There is no Again button: a card leaving the frame re-arms by itself.
- **`forceAnswer()`** answers the open segment with the fallback selection, as `Core.force_answer` does; the agreement runner uses it for the lab's end-of-stream pass.

`SegmentRules` is built from the pack's `stream` group and `CARD_MIN` (`SegmentRules(stream:cardMin:)`); a pack without a complete `stream` group is refused. It carries `gapSeconds`, `rearmAfter`, `answerFrames` (`count`), `fallbackSeconds`, `frameInterval`, `cardMin`, and three switches the lab's passes use: `fire` (false: the trigger never fires), `autoRearm` (false: no-card frames inside a segment never end it; after an answer, `Core` still re-arms on them) and `capOverride` (nil: the cap rule `round(fallbackSeconds × 10) + 5`, rounding half to even as Python's `round` does, or none when the fallback is infinite). `fallbackSeconds` may be infinite. The app always uses the pack's values with both switches on and no override; only the agreement runner sets them, to replay C8's `stream` passes. The trigger's `ready`, `fire`, `select` and `fired_selection` sit behind `FrameTrigger`, so the session is tested with scripted measures before any pack exists.

`ScanPipeline` (app target) follows `FrameStreamer`'s structure:
- the sink feeds the pacer on one serial queue;
- a pick is measured (the "request in flight"); while the session is answering, each pick still reaches it for its `t`, unmeasured and uncopied;
- the session decides;
- an answer job runs the recognizer on a task while the session reports `answering`.

A generation counter, as in `TryItModel`, drops results from before a pause.

### Decision 10: Online printing fetches the candidates' pinned scans

When the network is available at answer time, stage 9 asks a `ScanSource` for the scans its parts need: each candidate's own scan, plus template sources when the pack builds templates from fetched scans. `ScryfallScanFetcher`:

- fetches each row's pinned `scan_url` (Scryfall's `border_crop` on `cards.scryfall.io`) and never builds a URL itself;
- runs at most 4 requests at once. The image servers have no rate limit; the capture app's 100 ms spacing was for `api.scryfall.com`, which this change never calls;
- sends change 3's `User-Agent: Grimoire-iOS/<MARKETING_VERSION>` and `Accept: image/jpeg`, over an ephemeral session with no cookies, as `CardImages` does;
- times each request out at 3 s and the whole fetch at 4 s from the job's start;
- caches by the SHA-256 of the URL in `Caches/Grimoire/RecognitionScans/`, up to 200 MB, evicting least-recently-used, so a repeated card fetches nothing;
- compares each fetched file's SHA-256 with the row's `scan_sha256`, counts mismatches (`printing_fetch_done`), and uses the bytes anyway, as the lab's U4 readout will judge.

**Where `online` comes from.** `ScanModel` sets `AnswerRequest.online` from `appModel.networkStatus.isAvailable` (change 3's member) when it sends each answer job, and the Offline chip reads the same member, so the chip and the answer never disagree about the network.

**Why not change 3's `ScryfallTransport`.** `GrimoireRecognition` can't import `GrimoireData`, where the transport lives; the requests go to the image servers, not `api.scryfall.com`, whose rate etiquette the transport carries; and they need 3 s and 4 s limits, not its 30 s. The fetcher still honours change 3's offline switches: it's asked for scans only when `appModel.networkStatus` (change 3's, `FixedNetworkStatus(available: false)` under UI tests) reports the network available, and under `uiTesting` the Scan tab never opens a pack (Decision 2), so no fetcher is built at all.

At most 40 scans are fetched for one answer. A plan that needs more, a timeout, or any failure gives the answer the offline printing (Decision 10a) and records the outcome. One phase: the scan enters the list once, with the final printing.

**Decision 10a: offline printing.** With no network, the card stages run as usual, then exactly C7's offline run path: production with the refit off, `printing_parts` `reader` (no refit, no templates, no number read) and `printing_calibration` null, the orientation (`turn`) taken from retrieval's best, then the text check (`a5_text`). No part that needs scans runs, and the offline path never calls the printing calibration.
- **Not a decision cluster:** the cluster is one printing, so the answer is complete and carries no marker.
- **A decision cluster:** the answer takes the top of the offline pick list, and `printing` is `offline_pick`. The pick list is the cluster's `candidates`, ranked first by whether the text check read their printed set and number (`printed_set` and `printed_number`, as `lab/textread.py` matches them), then by the attribute reader's printing score (`candidate_term`, as `reader.json` describes it), then by A4's order, cut to 6, as front faces. `printingConfidence` and `printingUnsure` are nil, so the question comes from the offline rule, not from a confidence (Decision 23). This is C7's offline rule (the lab took it from this design), and C8's `offline` set checks it exactly.

**Alternatives considered.**
- *Two phases:* list the offline guess, then update the line when the scans arrive. Faster to show, but it rewrites a line the owner may already be fixing. It's revisited only if the time-to-answer gate fails.
- *Live `api.scryfall.com` image URLs:* the image may have changed since the lab pinned it.
- *The capture app's one request per 100 ms:* up to 4 s for 40 scans, with no rate limit to respect.

### Decision 11: The text check copies the lab tool's request

The A5 request copies `tools/vision_text.swift`:
- a `VNRecognizeTextRequest`;
- `recognitionLevel = .accurate`, `recognitionLanguages = ["en-US"]`, `usesLanguageCorrection = false`;
- `minimumTextHeight` left at its default;
- run on each warped bottom band, as `lab/textread.py` cuts it.

The revision is the one the pack's settings name, and a pack naming a revision this iOS lacks is refused.

The capture app's `TextReader` sets `minimumTextHeight` 0.004 because it reads whole frames for suggestions. That request is not copied, so the mismatch can't reach the phone. A test asserts the A5 request's `minimumTextHeight` equals a fresh request's default, and that every option equals the pack's `text_check` request settings.

**Alternative considered.** The Swift `RecognizeTextRequest` API: newer, but the lab measured `VNRecognizeTextRequest`, and the lab's M1.S5 compares that one across macOS and iOS.

### Decision 12: Scans wait in the list, and one tap adds them to the collection

When an answer at or above `cardMin` arrives, the app:

1. maps the answer's top entry (`entries[0]`, `<print id>:0`) to the effective catalog print, puts the regular printing first where Decision 23 says so, and decides whether to ask;
2. adds a line to the scan list (Decision 13) with the first choice, the Scan Defaults' condition and notes, and a finish: the print's default for Print Default, else foil or etched when the print offers it and the print's default when it doesn't;
3. writes the scan record (Decision 14);
4. shows the question strip, or, when it doesn't ask, moves the card into the bin;
5. plays the feedback (Decision 16) and posts the VoiceOver announcement;
6. records `answer_shown` through `AppModel.record(_:)`;
7. when online, asks change 3's refresher for the print (`refresh(printIDs:trigger: .view)`).

Nothing enters the collection here.

**Add To Collection.** The list's button adds every **ready** line: one whose question is closed and whose print is in the catalog. Lines still marked "Which printing?" or "Print not in this catalog" stay in the list, and the button's caption counts them. The app calls `CollectionService.addBatch` with one `AddCopiesRequest` per ready line (`identity: .print(id)`, `finish: .preferred(line's finish)`, its condition, notes and count, `source: .scan`).

**The copies and the list commit together.** Two separate writes could leave the copies added and the lines still waiting, so a second tap would add them twice. Change 3's service therefore gains an optional closure that runs inside its own transaction:
- `addBatch(_:alongside:)` calls it with the database and the results, after the inserts;
- `undoAdd(copyIDs:alongside:)` calls it with the database and the ids it removed.

Both default to nil, so every other caller is unchanged. A throw in the closure rolls the whole transaction back. `ScanStore.settleAdd` runs in the first: it reads each line again and throws `listChanged` when one is missing or differs in print, finish, condition, notes, count, question or scans from what was sent, so a scan that arrives during the add, or a second add, can't lose a card or add one twice. Then it links each scan to its line's new copies and deletes the lines. `ScanStore.restoreAdd` runs in the second: it brings the lines back, with their scans.

**Undo.** After an add, a toast reads "Added {n} Cards" with Undo while it shows. Undo removes exactly those copies by change 3's exact undo, and each line returns with as many cards as were removed; a line none of whose copies was removed doesn't return. A line all of whose copies were removed takes back every scan. One that returns with fewer cards than scans takes back its oldest; the others stay added, with their whole `copy_ids`, so they never teach by guesswork. When a kept copy's print had changed, the scans that return are marked as not teaching, since any of them may be the misread one. `copy_added` is recorded once per line, `scan_list_added` once, and `undo` when Undo is used, all with source `scan`.

- **When a wanted finish isn't offered,** the line says "No foil finish. Listed as {Finish}." or "No etched finish. Listed as {Finish}." until its printing or finish changes.
- **A print missing from the effective catalog** still gets a line, named from the gallery row, with "Print not in this catalog" and no finish. It can't be added until the owner picks a catalog print in the editor. Whether a listed print is in the catalog is worked out each time the list shows, and never stored: a line whose print this build's catalog lacks shows the marker and isn't ready, and keeps its print, finish and question for a build that has it. When the catalog can't open (`isCatalogAvailable` false), nothing is marked and the add is disabled, and the Scan tab shows the app's catalog problem in place of the scanner, as it does when `scans` is nil, so no scan is stored without its print. `answer_failed` records reason `not_in_catalog`, and `answer_shown` isn't recorded.
- **An add that fails** adds nothing, keeps every line, and shows "The cards couldn't be added." with Details.

**Alternatives considered.**
- *Add each answer to the collection at once* (this design until 12/22/2026). A wrong printing changed the collection's value until it was noticed. The owner chose the list.
- *Add unanswered lines with their first choice.* It would put the printings the app is least sure of into the collection unseen.
- *Mark the lines "adding" and repair after a crash.* More states and a repair path, to avoid one optional parameter.

### Decision 13: The scan list owns its cards until they're added

`0030_scan_list` creates two tables in `user.sqlite`:
- `scan_list_lines`, one row per line in the list: the card's identity, print, finish, condition, notes and count, its open question (the reasons, and the printings that lead the strip), and the finish note;
- `scanned_cards`, one row per scan: its card and print, the angles seen (Decision 22), what the owner chose, and the line it waits in or the copies that line became.

It also creates `scan_source`, one row with a random id that marks this phone's exports (Decision 15).

The list survives closing the app and is part of the phone's own backup. Change 4's collection backup doesn't include it, because its cards aren't in the collection yet.

- **Merging.** When a new line's printing settles (it wasn't asked about, or the owner picks in the strip) and the line below has the same print, finish, condition and notes and no open question, the two become one with their counts added and both scans kept. Editing never merges lines. A line holds at most 99 cards; the next scan starts a new line.
- **Count.** The editor's stepper sets 1 to 99. When the count falls below the line's number of scans that teach, the newest of those leave the line, because the app can't tell which card was dropped; they teach nothing. A line can hold more cards than scans.
- **Editing.** The pencil opens the editor (Decision 24). A new printing applies to the whole line and is recorded on every scan in it. When the line holds two or more cards and two or more scans that teach, the editor first asks **"Which card?"** with the scans' own photos in a row, then **All {n}**, and nothing chosen yet; the printings wait for that tap. A photo takes one card and that scan out into a line of their own at the top of the list; All changes the whole line. When any of the photos is gone (trimmed, cleared, or records unavailable), **One Card** stands in for them, and it also follows them when the line has more cards than scans that teach: it splits off one card with no scan, and the scans left in the line are marked as not teaching, because the app can't tell which one was misread. A line none of whose scans teach isn't asked about: a new printing changes the whole line. Otherwise one misread card among three would teach a wrong printing.
- **Remove.** The trash takes the line out at once, with a toast "Removed {name}" and Undo. When the toast ends (the list watches `toasts.current?.id`, since `ToastCenter` has no callback), the scans' records and frames are deleted. If the app closes first, the next `refreshFromCollection` deletes every record whose scan has no `scanned_cards` row, except those behind a toast that still shows. Removed cards therefore never teach.
- **By hand.** The plus icon opens a search of the catalog (Name, or Set And Number). Picking a print adds a line with the Scan Defaults and no scan.
- **Total.** The header sums change 3's `Valuation.value` for each line's print, finish, condition and count, so it matches what the collection will show. Prices on tiles, rows and the bin are one card's price in its finish, with no condition applied; a tile uses the finish a pick would get. A line with no price adds nothing. `Valuation.value` and `basePrice` become public for this.
- **The same card while a question is open.** Reaching for the strip can move the card and start a new segment. An answer for the same Oracle card as the open question adds no line and no record, but it isn't silent: a hint says "Same card. Pick its printing first." with one light impact, so a second copy isn't lost unnoticed. An answer for any other card closes the strip and leaves the first line marked "Which printing?".

**Alternatives considered.**
- *One row per scan, merged when read.* A count the owner sets, or a card added by hand, has no scan to stand for it.
- *Rows that join copies* (this design until 12/22/2026). There are no copies to join until the add.

### Decision 14: Scan records keep the lab's C10 document, in their own database file

Scan records live in their own folder, `Application Support/Grimoire/ScanRecords/`, beside change 1's `user.sqlite` and `events.sqlite` (the catalog stays in the app bundle). The folder holds `scans.sqlite` (with its `-wal` and `-shm`) and `Frames/`, and is marked `isExcludedFromBackup`, which covers everything in it: they're lab material, not the collection. A separate file keeps the owner's `user.sqlite`, and so every backup of it, small: 20,000 records of measures for 25 frames each would otherwise add hundreds of megabytes to it. `ScanRecordsFolder.open()` (in `GrimoireData/Scans/`) creates and marks the folder, then opens `scans.sqlite` as a GRDB `DatabaseQueue` in WAL mode with its own migrator (`0001_scan_records`, Global Constraints), and Clear can compact it without touching the collection. The scan list (Decision 13) stays in `user.sqlite`, where it can commit together with the copies.

**A records file this build can't open is refused, never erased,** as change 1 does for `user.sqlite`. When the migrator `hasBeenSuperseded` (a newer build wrote the file), `open()` throws `ScanRecordsDatabaseError.newerSchema`; when creating the folder, opening or migrating throws, it throws `.unreadable`. Nothing is deleted. Scanning doesn't depend on the records:
- `ScanStore` reports `recordsState` `.unavailable`, and the scanner, the question, the list, adding, Undo and fixes keep working;
- no record or frame file is written. `scanned_cards` still gets its row, and a lookup that finds no record treats it as none;
- Settings' Scan Records section shows "Scan records unavailable" with Details and **Reset Scan Records**, which confirms, then deletes only the `ScanRecords/` folder and opens a new one; the collection, the list and `scanned_cards` don't change;
- Export Scan Records is disabled.

Per scan, `scan_records` keeps:
- the id;
- `captured_at` and the pack version;
- whether the owner picked or fixed it (`owner_acted`, which the storage limit reads);
- the kept frames' bytes and the record's own bytes;
- `record_json`, the C10 `scan.json` document (sorted keys, no whitespace).

The document is stored whole, so a C10 revision changes the encoder, not the table. Kept frames are files at `ScanRecords/Frames/<scan id>/<seq>.jpg`: only the answered frames (up to 3), JPEG quality 0.9, upright, orientation 1, with no EXIF or location data, written off the main actor after the answer shows.

**The builder.** `ScanRecordBuilder` (in `GrimoireData/Scans/`) makes the document from the answer, what was shown and the segment's frames, and applies each owner action and each collection reading to it. The app's `ScanRecordWriter` and `ScanStore` call it; the package tests drive the same builder from the lab's C10 fixtures (task 4.5), so the encoder is tested against the format, not against itself. The comparison is the lab's strict semantic equality, not bytes: the same keys at every level, null distinct from an absent key, the same JSON types, numbers equal as doubles, and strings byte-equal. `JSONSemanticEquality` (test support in `GrimoireDataTests/Scans/`) implements it over `JSONSerialization` output, keeping integers and doubles comparable as doubles and never treating a missing key as null. The encoder is Foundation's `JSONEncoder` with sorted keys; no canonical-JSON encoder is written. Synthesized `Codable` drops nil optionals, so `ScanRecordDocument`'s `encode(to:)` writes C10's nullable keys with an explicit `encodeNil` (`printing_confidence`, `printing_unsure`, `fire_frame`, `shown.first`, the owner block's `print_id`, `entry`, `via`, `rank` and `at`, `added` itself and its `now`, and the card block's `oracle_id` and `side`), and leaves `card_score_raw` absent under the identity map, as C10 asks.

**Which scans are kept:** every answer that enters the scan list, including one whose print isn't in the catalog. Held and failed answers keep no record, since their frames may show whatever wasn't a card; events count them instead. An answer for a card whose question is already open (Decision 13) keeps none either.

**The answer block** is the recognizer's own answer, untouched by the app's order: `entry` (front face; offline, the top of the pick list), `cluster`, `card_score` (mapped), `card_score_raw` (rounded to 6 decimals, only where the map isn't the identity), `printing_confidence` and `printing_unsure` (null offline), `printing` (`online`, `offline_pick`, or `none` for a single-printing cluster), `candidates` (the recognizer's other printings, up to 3; offline, the pick list) and `text_read`.

**The shown block** is what the app did with it:
- `asked`: whether "Which printing?" was asked;
- `reasons`: why, in this order, any of `offline`, `look_alikes`, `promo`, `unsure`; empty when not asked;
- `first`: the print id put first, or null when the catalog lacks the print;
- `order`: the strip's print ids in order, at most the first 20; empty when not asked;
- `count`: how many printings the strip offered; 0 when not asked.

**The owner block** (C10, by purpose) holds what the owner did in the scan list. The last change holds:
- `action` `none`: the owner chose nothing.
- `action` `picked`: the owner answered an open question with a printing of the same card, wherever they answered it. Tapping the first choice counts.
- `action` `fixed`: the owner changed a printing that had no open question, or chose a different card.
- `changed`: true when the chosen print differs from the recognizer's own first choice, `answer.entry`; false for `none`. After regular-first moved a promo back, tapping the regular printing gives `changed` true and `rank` 0.
- `print_id`: the chosen print's Scryfall id; null only for `none`.
- `entry`: the chosen print's front-face gallery entry (`<print id>:0`, from `CardRecognizer.galleryEntry(printID:)`), or null when the gallery lacks the print (the catalog holds prints the gallery doesn't).
- `via`: `strip` (the question on the scanner), `editor` (the editor's printing strip) or `search`; null for `none`.
- `rank`: the chosen print's 0-based position in the strip it was picked from; -1 for `search`; null for `none`.
- `at`: when the action happened, or null.

**The added block** says what became of the card in the collection. It's null until the card is added. Then it holds `at`, `print_id` (as added), `state` and `now`:
- `kept`: the copy still has that print;
- `changed`: the copy's print was changed since; `now` is the new print's id;
- `gone`: no copy is left;
- `unclear`: the app can't tell what the scan showed.

`now` is null until `state` is `changed`, and stays after the copies go.

Identical copies can't be told apart, so a scan is linked to all the copies its line became (`copy_ids`), and that list never shrinks. Each reading takes the first rule that holds:
1. No copy is left: `gone`, or still `unclear` if it was.
2. Every linked copy is there, and all have one print other than the added one: `changed`, and `now` is that print.
3. It was `changed`, and every copy left still shares one print other than the added one: `changed`, and `now` is that print.
4. It wasn't `unclear`, `now` is null, and every copy left has the added print: `kept`.
5. Anything else, a copy with no print included: `unclear`. `now` stays as it was.

So one of three fixed is `unclear` whatever happens to the others later, and so is a changed copy set back to its first print, by hand or by restoring an older backup. An `unclear` line whose copies all come to share one new print reads `changed` by rule 2.

**The card block** holds `oracle_id` (the card as it stands after any pick or fix), `side` and `views` (Decision 22; the names in the order `straight`, `up`, `down`, `left`, `right`).

**What a scan teaches** is worked out from its `scanned_cards` row, never from the record, and exported as its label (Decision 15). The row commits with the list and the copies, and it outlives Clear and trimming. First match wins:
1. Not added, `unclear`, or marked as not teaching (One Card, Decision 13, or a partial Undo after a copy's print changed, Decision 12): nothing.
2. `now` is set: that print, in full (`changed`).
3. The owner picked or fixed it: the added print, in full (`picked` or `fixed`).
4. `kept`, and no linked copy is missing: the added print, for less than a pick (`kept`).
5. Anything else: nothing.

A scan with no Oracle card gets no label.

The record's owner block is written when the owner chooses, and can lag behind the row when records couldn't be written at that moment. The label wins.

**The collection is read, not hooked.** `ScanStore.refreshFromCollection` compares each added scan with its copies (`scanned_cards.copy_ids`), updates the row, and rewrites the record's `added` and `card` blocks. It runs when the Scan tab opens, when the app goes to the background, before the storage limit deletes anything, and before an export. A printing changed and its copy deleted between two readings is seen only as deleted. `AppModel`'s lookup throws when `isCatalogAvailable` is false: stored Oracle ids stay, no row changes, `append` skips trimming without failing, and the export, which checks for itself, is refused rather than written with labels missing. A print is looked up unless the row already has its Oracle id, so one a later catalog adds gets its label then. The refresh rewrites a record's `added` and `card` blocks whenever they differ from the row. `AppModel` starts the background run, inside a UIKit background task, whether or not the Scan tab was ever opened. The catalog lookup is awaited outside the transaction, so each row is updated only while its `copy_ids` and line are what was read, and record ids are read before `scanned_cards` ids, so a scan added meanwhile is never swept away. So every way a copy can change is covered (one copy, a group, or an import) without touching change 3's edit code. A backup restore keeps copy ids (change 4), so the scans stay linked and are read again.

**The storage limit** counts the kept frames' bytes plus each record's `record_json` bytes: Scan Record Limit 1, 2 or 5 GB (decimal), default 2. After each record, while the total is over the limit, records lose their frames, oldest first: **those the owner never picked or fixed go first,** then the rest. A record whose `now` is set counts as fixed. The files are deleted, the record's `file` fields are removed, and `frames_bytes` becomes 0. If the total is still over with no frames left, records are deleted in the same order. Records past 20,000 are deleted in that order too.

**Clear Scan Records** confirms, then deletes every record and frame file, runs `VACUUM` on `scans.sqlite`, and records `scan_records_cleared`. The list, the collection and `scanned_cards` don't change.

**Alternatives considered.**
- *One column per C10 field:* a migration for every C10 revision.
- *Records in `user.sqlite`:* one migrator and one file, but every device backup of the collection would carry the lab's material, and compacting it would mean `VACUUM` on the owner's data.
- *Trimming whole records first:* loses the owner's answers, which are worth more to the lab than frames.
- *Keeping records for held answers:* privacy and storage for little lab value.
- *Erasing an unreadable records file at launch:* simpler, but an older build installed over a newer one would silently lose lab material. The owner decides, through Reset Scan Records.
- *Updating the record from every collection edit:* a hook in each of change 3's and change 4's write paths, and a silent gap wherever one is missed.
- *Overwriting the owner block when the collection changes:* it would lose what the owner picked at the time.
- *Linking each scan to one copy:* a later fix to one of three identical copies would then land on a scan picked at random.

### Decision 15: The export is the lab's zip, offered with `ShareLink`

`ScanRecordExport.write` builds `grimoire-scans-<YYYYMMDD-HHMMSS>.zip` in the temporary folder:
- `export.json` (`schema` 1, `app_build`, `pack_version`, `device` as the model identifier, `ios_build`, `exported_at`, `count`);
- `labels.json`: `schema` 1, `source` (this phone's `scan_source` id) and `labels`, sorted by scan id, one entry for **every** scan that teaches something today, whether or not its record still exists: `scan`, `print_id`, `oracle_id`, `side` and `from` (`changed`, `picked`, `fixed` or `kept`);
- `scans/<uuid>/scan.json`, the stored `record_json` bytes as they are;
- `scans/<uuid>/frames/<seq>.jpg`.

**`labels.json` is the whole truth each time.** A scan missing from it teaches nothing any more, so the lab learns about cards removed, and fixes made, after an earlier export or after Clear Scan Records. An export is refused as empty only when there are no records and no `scanned_cards` rows.

`ZipWriter` stores entries uncompressed (JPEGs don't shrink), writes the CRC-32, and adds ZIP64 records only when an offset or size passes `0xFFFFFFFF` or entries pass 65,535. Its threshold can be lowered in tests. Before writing, the export checks `volumeAvailableCapacityForImportantUsage` against the records' size plus 50 MB. With **Include Usage Log** on (the default), it also writes change 1's usage log export and offers both files through one `ShareLink`. The zip stays exactly C10.

The **Export Scan Records** row ("{n} scans, {size}") appears in Settings, Scan Records, and in change 4's Import And Export screen, through `LabExportRows.swift`. It uses change 1's export-then-share pattern and records `export_done` with kind `scan_records` (and `usage_events` when included).

**Alternatives considered.** `NSFileCoordinator`'s `.forUploading` zip: no control over the layout or ZIP64. The usage log inside the zip: C10 says nothing else is included.

### Decision 16: Feedback

| Event | Haptic | Sound |
| --- | --- | --- |
| A card enters the list | `.success` | `scan-added.wav` |
| Same print as the previous scan | two `.impact(weight: .light)`, 80 ms apart | `scan-repeat.wav` |
| "Same card. Pick its printing first." | one `.impact(weight: .light)` | none |
| The trash, or an Undo | `.impact(flexibility: .soft)` | none |
| Add To Collection succeeds | `.success` | none |

- **Sounds** play through `AVAudioPlayer` under an `.ambient` audio session, so the ring/silent switch mutes them and other audio keeps playing.
- **The two sounds** are 120 ms sine chimes at 880 Hz and 1,320 Hz with a 10 ms fade in and a 60 ms fade out, 44.1 kHz 16-bit mono. `scripts/ios/make-chimes.mjs` writes them deterministically, and they're committed under `src/ios/Grimoire/Resources/Sounds/`.
- **Settings** has the Scan Sound and Scan Haptics toggles, both on by default, kept in `UserDefaults`.

**Alternative considered.** System sound IDs: undocumented and may change.

### Decision 17: OpenCV follows the lab's "OpenCV needed" line; nothing else is added by default

This is the answer to the lab's Q3, keyed to its M1 readout (S8), which states "OpenCV needed: yes" or "no" by the lab's OpenCV rule: if A3 ships, ORB, the cross-checked Hamming matcher and `findHomography` RANSAC must be OpenCV at the lab's `cv2` version; ECC falls under the same rule unless the lab's S3.T3 shows the answers tolerate a native refit.

- **"OpenCV needed: no".** `GrimoireRecognition` uses system frameworks only (Core ML, Vision, Accelerate, CoreVideo, SQLite3, Foundation). The image operations of Decision 7 are written in Swift to OpenCV's and Pillow's definitions. A pack whose stage plan needs ORB, RANSAC or an OpenCV-only refit is refused.
- **"OpenCV needed: yes".** OpenCV is linked, pinned to exactly the version C7's manifest records in `opencv` (5.1.0 today), and only into `GrimoireRecognition`:
  - **What the revision names before it's added:** the build source (the official OpenCV release's iOS framework build at that tag, or a build from the tagged source with the exact build script committed under `scripts/ios/`), the archive's SHA-256, the Apache-2.0 licence (with its notice added to the app's About notices), and the size it adds to the app;
  - **how it's linked:** a binary target in `GrimoireRecognition`'s `Package.swift` with its checksum, wrapped by a small Objective-C++ shim so no C++ type crosses into Swift;
  - **the launch check:** the manifest's `opencv` must equal the linked library's version string, or the pack is refused (Pack Checks);
  - **the byte check:** an iOS OpenCV build's HAL and SIMD paths can differ from the Mac's, so the lab's `orb_check` set runs on the phone (Decision 18) and must match byte for byte at G-device.
- **The native-port exception.** A Swift ORB instead of OpenCV is allowed only if it matches the stored keypoints and descriptors byte for byte, as the lab's rule says. That can only be proven on the phone, so the answer stays provisional until G-device's `orb_check` passes, and reverts to "yes" if it fails. This design doesn't plan a native ORB; choosing one is a design revision.
- **The number read.** If the lab keeps it (its S4.T4 rule), RapidOCR needs an ONNX runtime (the lab's Q4). Default: not added; a pack that needs it is refused until a design revision names the runtime as above for OpenCV.

**The gate.** After the lab's G-measure, the builder reads the S8 readout before claiming part b:
1. With "no", nothing changes.
2. With "yes" (or an ONNX need), the builder stops and writes the design revision: the items above; a MODIFIED delta in this change's `specs/ios-application/spec.md` to change 1's "Native iPhone App Project" requirement, whose dependency sentence becomes "GRDB SHALL be a third-party dependency, pinned to an exact version, and OpenCV <version> SHALL be the only other, pinned by checksum and linked only into `GrimoireRecognition`; adding another MUST be recorded as a decision in an OpenSpec change's design" (change 1 is archived by then, so the delta applies to the main spec); and the "Recognition Dependencies" requirement's yes branch filled in with the version.
3. The revision takes an independent T3 review and the owner's approval. Only then is the dependency added.

**What the owner's Q1a and Q1b answers imply.** If the owner answers the lab's Q1a with "allow about 3.6 GB" so A3 ships unchanged, A3 needs ORB, so the answer is "OpenCV needed: yes", and the app grows to roughly 3.7 GB, which Xcode copies over the cable on every reinstall (at least every 7 days under free signing). Allowing Q1b's exact template lists adds their measured bytes on top. The owner should answer both knowing that (Open Questions).

**Alternatives considered.**
- *Link OpenCV now, before the readout:* about 25 MB, a C++ boundary, and a build step for a need M1 may not show.
- *A native ORB by default:* the lab's rule allows it only with a byte-for-byte match, which can't be shown until the phone runs; a miss would leave the change waiting at G-device.
- *ONNX Runtime for RapidOCR now:* about 20 MB for a read the lab may find decides almost nothing (at most 2 of 800).

### Decision 18: Agreement runs on the phone's Bench screen, and in the simulator as a pre-check

**On the phone** (the authority for the lab's G-device). The Bench screen exists only in hook builds (`GRIMOIRE_TEST_HOOKS`, Decision 2; every file in `Bench/` is wrapped whole) and opens with the launch argument `-bench YES`. `RootTabView` (shared) reads it, inside `#if GRIMOIRE_TEST_HOOKS`, from the launch arguments' `UserDefaults` domain (`UserDefaults.standard.bool(forKey: "bench")`) and then shows `BenchView` full screen, so `GrimoireApp.swift` doesn't change.

- **Input:** C8 set folders the owner copies into `Documents/agreement/in/<set>/`, in chunks, with each set's `index.json`.
- **Replay modes,** one per C8 set kind:
  - **queries** (`tune800`, `r12`, `batch4`): each query's frames through `ProductionRecognizer`, `main` (the whole-query selection) and `fired` (the streamed trigger), with golden scans served from the query's `scans/` folder through `GoldenScanSource`, so no request goes out;
  - **`stream`** (batch 4's three passes: fired; fallback at the 12th frame; end of stream with firing and re-arm off): `ScanSession` with `LabTrigger`, under the pass's own C8 settings (`fire`, `auto_rearm`, `fallback_seconds` and `cap`, where null means none, the number of frames fed, and `finish`), mapped onto `SegmentRules` (`fire`, `autoRearm`, `fallbackSeconds` infinite for null, `capOverride`) with `cardMin` 0.9. The driver is C8's: frame k+1 at `t` = 1.0 + k/10 s, in order, up to the frames fed; stop after the first delivered job, held ones included; then, when `finish` is set and the session is still tracking, `forceAnswer()`. It runs twice: `golden_inputs` (fed C8's measures and answers, by job, in order) and `own` (the phone's own measures and answers);
  - **`stream_trace`:** each scripted trace through `ScanSession` under the trace's `settings`, with scripted measures and answers delivered `deliver_after` frames later, recording per offered frame `state`, `ready`, `processed_seq` and whether a box shows; per job the chosen frames, fired or fallback, and the end state; and the record sequence (answered jobs only);
  - **`offline`:** the pick list from C8's inputs (the text read and the reader's scores per candidate), and end to end with no scans, with `answer.entry` and the null confidences;
  - **`orb_check`** (only when the pack ships `orb/`): the ORB keypoints' and descriptors' SHA-256s for the query side on the 200 warped canvases and for the gallery side on the set's 2,000 shipped lossless RGB canvases at `WARP` size (not scans), and the OpenCV build or native port that made them, into C9's `orb_check` field.
- **Output:** results merge, keyed by set and query (or clip and pass, or trace), into `Documents/agreement/out/agreement-<pack version>-<app build>.json` with C9's fields (`queries[]`, `stream[]`, `stream_trace[]`, `offline[]`, `orb_check[]`). C9 now carries this name.
- **Triage:** a summary of entry and cluster matches, `stream_trace` differences, and pick-list order matches. The lab's `lab.phonepack score` decides, and writes `lock-entry.json`.
- **Clean-up:** **Delete Processed Inputs** frees space between chunks.

Finder moves the files over the cable because the Bench has file sharing on. Only the owner's app handles backups, so the Bench must not declare change 4's `app.grimoire.collection-backup` type or own its documents: `ios:bench` passes `INFOPLIST_FILE=` (empty), `INFOPLIST_KEY_UIFileSharingEnabled=YES` and `INFOPLIST_KEY_LSSupportsOpeningDocumentsInPlace=YES`, so the Bench's Info.plist is generated from build settings alone, with file sharing and no `UTExportedTypeDeclarations` or `CFBundleDocumentTypes`. Task 14.4 reads the built Bench's Info.plist to check it. Change 4's rule that Documents holds only safety backups is about the owner's app; the Bench is its own bundle with its own Documents.

**The Bench variant.** Change 1 allows only `main` builds into the owner's real app container. So `pnpm ios:bench` builds the current branch with hooks, bundle id suffix `.bench` and display name "Grimoire Bench", installs it with `xcrun devicectl`, and launches it. It's a separate app with its own empty container: the owner's collection is never touched by an unmerged migration. The agreement runs, the live acceptance session (task 18.3) and the offline session use this variant.

- **Free signing.** A free account allows 3 apps signed this way on one device. The lab's capture app, Grimoire and Grimoire Bench make 3. `ios:bench` first lists the device's apps (`devicectl device info apps`) and stops with a message naming them when installing would make a fourth; it passes `-allowProvisioningUpdates` so Xcode makes the `.bench` profile.
- **Timing in the owner's configuration.** The Bench is a Debug build like the owner's, and `GrimoireRecognition` is compiled with optimization in Debug too (`swiftSettings: [.unsafeFlags(["-O"], .when(configuration: .debug))]`, allowed for a local package), so the 30 ms search gate and the 3.0 s time-to-answer gate are measured in the configuration the owner runs.

**In the simulator** (a quick check, not the gate; the simulator runs Core ML on the CPU). The test target `GrimoireRecognitionAgreementTests` lives in the package, outside `Grimoire.xctestplan`. `pnpm ios:agreement --golden <dir> [--set <name>] [--limit <n>]` runs it with `xcodebuild test` in the package folder, passing the golden folder, the staged pack and the output folder (`.tmp/ios/agreement/`) through `TEST_RUNNER_` environment variables. The tests skip when those are unset, so `pnpm ios:test` never runs them.

Neither path runs in CI, and no golden file is ever committed.

**Alternatives considered.**
- *Bundling golden frames in a test bundle for an on-device `xcodebuild test`:* about 6,000 lossless frames are too large to bundle or copy each run.
- *Installing a branch build over the owner's app:* breaks change 1's main-only rule.
- *Gating the Bench with `#if DEBUG`:* the owner's own installs are Debug builds.

### Decision 19: Events

The app target records the events of "Scanning Usage Events" (Global Constraints, Event Table) through `ScanEvents.swift`, and change 3's `copy_added`, `undo` and `card_viewed` with source `scan`, all through `AppModel.record(_:)` (change 1: app code never calls `EventLog.record` directly). Payloads hold no name, set code, number, id, note or score text, only numbers, booleans and tokens. `card_score` is the mapped score, a number.

`card_viewed` with source `scan` is recorded when the owner opens change 3's card detail by tapping a line's thumbnail in the scan list. It's not recorded when an answer is shown. Change 3's `copy_edited` and `copy_deleted` are no longer recorded by scanning, because the scanner changes only the list; their `scan` source stays in change 3's table, unused.

### Decision 20: The Scan tab in the shell

`RootTabView` (shared) shows `ScanTab` in place of the placeholder; the tab order stays change 1's, and Collection stays the launch tab, by change 1's default, unless the owner chooses Scan in change 1's Open Question 1 (launch tab; Open Questions 14 here). `CollectionEmptyState.swift` (yielded by change 3, then edited by change 4) changes in two ways, both owned here: its filled action becomes **Scan Cards**, which selects the Scan tab, and its message gains scanning: change 4's "Add cards from Search, or import a backup or a ManaBox export." becomes "Scan cards, add them from Search, or import a backup or a ManaBox export." (change 4 is archived before this change merges; Gates). The scanner forces the dark appearance and draws the box in change 1's `Color.grimoire.scanBoxTracking` and `Color.grimoire.scanBoxReady`. No token is added.

Selecting the Scan tab records an event (`scan_started`, or `scan_unavailable` in UI tests, which have no pack), so `src/ios/GrimoireUITests/ShellTests.swift` (shared) updates its expected count for a tab-selection test, as change 1 asks, and its Scan placeholder assertion becomes one for the scanner or Scanning Unavailable. A cold launch opens on Collection and records nothing new.

### Decision 21: Build in four parts, with claims that follow the gates

| Part | Branch | Groups | Claim | Starts After |
| --- | --- | --- | --- | --- |
| a | `change/add-ios-card-scanning/a` | 2–8: capture copies, segment rules, scan data, events, the Scan tab against the stub, the question, the list and adding, feedback and Settings | First claim: part a's paths | Plan approval; change 1 archived; change 3 merged into `main` |
| b | `change/add-ios-card-scanning/b`, cut from a | 9–14: pack checks and staging, image and detection stages, embedding and search, card stages, printing and text, the production recognizer | Widened to part b's paths | The lab's G-pack for a named pack version, and Decision 17's gate |
| c | on a or b | 15: the C10 export | Part a's claim (it holds the `ScanRecords/` paths; change 4 owns only its own `GrimoirePortability` folders) | The lab's G-intake-format, task 4.5 passing, and change 4 archived (group 15 edits change 4's `LabExportRows.swift`) |
| d | on b | 16: the agreement runner and Bench | Part b's claim | Group 14 |

The whole change merges into `main` once, after the lab's G-device and the acceptance (group 18), so `main` never holds a scan tab without its recognizer. The write set's `owned` is the union; each claim narrows it to the part being built.

### Decision 22: What the app tracks for training

Every scan writes one `scanned_cards` row from the first release on, with its Oracle card, its print and the angles seen. The row survives trimming and Clear Scan Records, so a later Card Training screen can say which cards are done. Only the trash, or a count lowered below the line's scans, deletes it.

- **Angles.** Each answered frame's corners give one of five views, by which side of the card looks longer in the frame. With `v = ln(top / bottom)` and `h = ln(left / right)` of the edge lengths, a frame whose larger of `|v|` and `|h|` is under 0.10 is `straight`; otherwise that larger one names it: `up` (the top edge is longer), `down`, `left` (the left edge is longer) or `right`. At 15 cm, 0.10 is a tilt of about 10° up or down and 14° sideways. Views are named as the frame shows them, not as the card reads. A scan's `views` is the set over its answered frames. The 0.10 is a starting guess; the records keep every frame's corners, so the lab can recount.
- **Training or quiz.** One card in five is kept for the quiz that new models must pass, and is never trained on. A card's side comes from its Oracle id alone: the first 8 bytes of SHA-256 over the ASCII text `grimoire-quiz-v1:<oracle id, lower case>`, read as a big-endian unsigned integer; a remainder of 0 after dividing by 5 is `quiz`, anything else `training`. All printings of a card share a side, no phone or lab can disagree, and it never changes. The lab computes the same rule and refuses a record whose `side` differs.
- **Nothing shows it yet.** The Card Training screen and guided scans are the next change.

**Alternatives considered.** A random draw stored at the first scan: a reinstall or a second phone could draw the other side, and a quiz card would leak into training. A split by scan or by printing: the same card would sit on both sides.

### Decision 23: The regular printing goes first, and the app asks when unsure

This runs in the app, after the recognizer. C7, C8, C9 and the agreement with the lab see only the recognizer's own answer.

**Paper only.** Digital printings (`digital` in the catalog; 9,169 in the 12/2026 seed) are left out of everything below, of the count of a card's printings, and of the editor's and the plus icon's search: the owner can't be holding one.

**Regular first.** When the recognizer's first choice is a promo and the card has a printing that isn't, a regular printing goes first and the promo second. The regular printing is, in this order:
1. its twin: the same Oracle card, not a promo, whose set code is the promo's without its leading `p` (for a set code of 4 or more characters starting with `p`) and whose collector number is the promo's without a trailing `p` or `s`;
2. the first of the recognizer's other candidates that isn't a promo;
3. the card's newest printing that isn't a promo.

In the 12/2026 seed, 6,658 paper promos have a twin (all 6,493 stamped promos that have one, and 165 others) and 2,298 more have only some other regular printing. No confidence lets a promo stay first for now, so a promo always takes a tap. A card printed only as promos keeps the recognizer's order.

**When the app asks.** "Which printing?" is asked when any of these holds:
- `offline`: the printing was decided offline for a card with several (`offline_pick`);
- `look_alikes`: the answer names a group the recognizer can't tell apart (more than one entry);
- `promo`: the recognizer's first choice is a promo, and regular-first moved it back;
- `unsure`: printing confidence is under the pack's `FLAG` (0.9), with the pack's calibration as it is.

Otherwise the card goes straight to the bin. An answer whose card has one paper print in the catalog is never asked about, and neither is one whose print the catalog lacks (the editor handles it). A printing named by its art alone, with no look-alike to choose from (`none`), isn't "decided offline", so it's asked about only for another reason.

**The strip's order:** the first choice; the promo it displaced; the rest of a look-alike group; the recognizer's other candidates (offline, the pick list); then every other print of the card, newest first. No print appears twice. The line keeps the reasons and the leading prints (all but the last group) until its question is answered, so the editor can show the same order after a relaunch. A line with no open question lists the card's prints newest first, with its own marked.

**Alternatives considered.** Reordering inside the recognizer: it would change the golden answers and the lab's bar for a rule about what the owner is likely to hold. Asking only when offline (the plan until 12/22/2026): most uncertain answers would have taught nothing.

### Decision 24: The scanner is the camera; everything else floats on it

- **Layout.** The preview fills the screen. Scan Defaults (sliders) and Flashlight are icons at the top, with the Offline chip between them when there's no network. The bin floats at the bottom. There's no answer panel, chip row or list handle.
- **The question strip** floats above the bin: "Which printing?" and "{n} printings", then a row of whole-card pictures that scrolls sideways through every printing. Each tile shows the picture, `{SET} #{number}` and the price; the first is outlined. A promo's tile has a round magnifier over its stamp or date. The tiles carry no card name. One tap picks.
- **Long rows.** The strip holds every printing, and loads pictures only as they scroll into view. Only a basic land's row (type line starting with `Basic`), which can run to hundreds, ends after 60 with a Search tile that opens the editor's search for that card by set and number.
- **Pictures** come through change 3's `CardImageCache`. Offline, a printing whose picture isn't cached shows its set, number and price on a plain card shape.
- **The bin** shows the newest cards' pictures as a small pile with the count, the last card's name, `{SET} #{number} · {price}`, and a pencil that opens that card's editor. Tapping the pile opens the scan list. Before any scan it reads "Scanned cards wait here."
- **Motion.** A picked or sure card shrinks into the bin. Under Reduce Motion it crossfades.
- **The scan list** has compact rows: thumbnail, name with `×n`, `{SET} #{number} · {Finish}` or "Which printing?", price, a pencil and a trash. The plus icon is in the toolbar. The header reads "{n} Cards · {total}" with "Not in your collection yet", and the filled button "Add {n} Cards to Collection" counts the ready cards.
- **The editor** opens from a pencil: the card's name, a trash, the printing strip (the same view as the question's, with the line's printing marked), Search, a count stepper, Finish, Condition, Notes, and Done. Changes apply as they're made. On a line of two or more scans, "Which card?" sits above the printings, with the scans' photos and All {n} (Decision 13). While a line's question is open, tapping any printing here answers it, the first choice included. Search finds a different card, by Name or by Set And Number, up to 40 results.
- **Frames pause** while the list, the editor or Scan Defaults is open, and scanning resumes from a fresh start. The question strip doesn't pause them: scanning the next card is how the owner skips a question.

**Alternatives considered** (all shown to the owner as pictures). The question inside an answer panel, with three pictures and a More button: smaller pictures and a second screen. Controls on every row of the list: fewer cards on screen, and a count is easy to change by accident.

### Plan Approval

Approved 12/8/2026, and amended by the owner on 12/22/2026 (Owner Approval).

## Global Constraints

### Numbers From The Lab

| What | Value | Source |
| --- | --- | --- |
| Camera | 1920 × 1080 `420v`, 30 frames a second, sRGB, rotated 90° to 1080 × 1920 | capture app `Camera.swift`; C7 capture settings |
| Lens | Virtual triple camera (else dual wide, else wide); zoom at the first switch-over factor; automatic switching | same |
| Focus, exposure | Continuous autofocus, continuous exposure | same |
| Stabilization, HDR | Off, off | same |
| Colour | `420v` BT.709 video range (Y 16–235, CbCr 16–240) to 8-bit full-range RGB, BT.709 matrix, chroma upsampled bilinearly, no gamma or colour-space change | C7 conventions; `stream.colour` |
| Pacing | One buffer per `frame_interval` 0.100 s tick of capture time (10 a second); one in flight; a newer pick replaces a waiting one; `gap` judged on the paced `t` | C7 `stream.frame_interval`; `FramePacer` |
| Trigger | Fires after 3 ready frames in a row | pack settings (the trigger) |
| New segment after a gap | Over 0.150 s between consecutive frames' `t` | C7 `stream.gap` |
| Auto re-arm | 5 no-card frames in a row | C7 `stream.rearm_after` |
| Fallback | 2.0 s after the segment's first frame | C7 `stream.fallback_seconds` |
| Segment cap | 25 frames (`round(2.0 × 10) + 5`) | C7 `stream` cap rule |
| Frames answered on | 3 | C7 `stream.count` |
| Card score | Mapped through `card_score_map` (identity today, `[[0, 0], [1e9, 1e9]]`), then rounded to 6 decimals; the held test compares that value; the raw value, rounded the same way, travels as `card_score_raw` only when the map isn't the identity | C7 `card_score_map` |
| Card cut-off | `CARD_MIN` 0.9 on the mapped score: an answer under it is never shown; equal to it is shown | pack settings; C7 `stream` held rule |
| Printing unsure | `printing_confidence` under `FLAG` 0.9 | pack settings; `lab/printconf.py` |
| Other candidates | Up to 3 by `printing_scores`, descending, ties in candidate order, front faces (back faces mapped to `:0`), skipping every entry already shown (all of `entries`) | C5 `candidates` (`c5_answer`); C7 other-printings rule |
| Corner threshold | 0.8982 | pack settings |
| Trigger measure | Warp to 488 × 680, Gaussian sigma 1, `INTER_AREA` to 244 × 340, 3 × 3 Laplacian variance | `lab/select.py` `trigger_sharpness` |
| Embedding | DINOv2-small at 224 × 308 (`pillow_bilinear_antialias`), 2 orientations per frame, head to 256 | `lab/embed.py`, `lab/head.py`; C7 |
| Reader crops | Card resized to 488 × 680 with `pillow_bicubic_antialias` (Pillow 13.0.0's default), then whole, `ART_CORNER` (0.50, 0.30, 0.95, 0.62) and `BOTTOM` (0.00, 0.86, 1.00, 1.00), averaged over frames | C7; `lab/attrs.py` |
| Gallery | 112,250 rows × 256 fp16 = 57,472,000 bytes; top 20 | C7 `gallery` |
| A3 (when `orb/` ships) | ORB 800 features, Hamming with cross-check, RANSAC 6.0 px, at least 8 matches; score = cosine + 0.004 × inliers; OpenCV at the manifest's `opencv` (5.1.0 today) | C7 settings; the lab's OpenCV rule |
| ECC refit | `MIN_FIT` 0.8, 60 iterations, half canvas | C7 settings |
| Text check | `VNRecognizeTextRequest`, accurate, `["en-US"]`, no language correction, default `minimumTextHeight`, warped bottom bands | `tools/vision_text.swift` |
| Models (fp16) | corners 8.67 MB, DINOv2 43.47 MB, head about 2.5 MB, reader about 2.4 MB | lab M1 discovery |
| Phone-ready bar (G-device) | On the 800: card agreement at least 99.5% and printing agreement at least 99%, for main answers and for fired answers. The state machine exactly: every `stream_trace` and batch 4's `stream` passes on golden inputs. The stream bar end to end: the 111 golden answers pooled across batch 4's three `stream` passes, on the phone's own measures, with no card disagreement (a fire on one side only counts as one) and at most 1 printing disagreement. Offline: the pick list exactly on golden inputs, and `answer.entry` at least 99% end to end. `orb_check` byte for byte when `orb/` ships | lab plan G-device |
| Tuning queries | 400 clips of 12 frames and 400 stills of 3 frames; R12 (39 photos) and batch 4 (48 clips) reported, not gating | lab plan |
| Time to answer | Median at most 3.0 s from the first frame with a card to the answer on screen (try-it measured 2.95 to 2.99 s) | lab decision row: Grimoire gates it |

When the lab's M1 readout or a later pack changes any value above, it reaches the phone only through the pack's settings, and this table is updated by a design revision before part b's claim.

### Grimoire's Own Numbers

| What | Value |
| --- | --- |
| Frame pool | 26 `420v` buffers (cap + 1) |
| Search block | 8,192 rows; search at most 30 ms on the iPhone 15 Pro, in the Debug configuration with `GrimoireRecognition` optimized |
| Scan fetch | 4 at once; 3 s per request; 4 s per answer; at most 40 scans per answer |
| Scan cache | `Caches/Grimoire/RecognitionScans/`, 200 MB, least-recently-used |
| Offline pick list | Up to 6 |
| Search (editor, and adding by hand) | Up to 40 results; Name or Set And Number |
| Question strip | Every printing; a basic land's stops at 60 with a Search tile. The record keeps the first 20 of the order |
| Cards in one line | 1 to 99 |
| Angle views | `straight` under 0.10 (natural log of opposite edges' lengths), else `up`, `down`, `left` or `right` |
| Quiz cards | One Oracle card in five, by SHA-256 (Decision 22) |
| Scan Record Limit | 1, 2 or 5 GB (10^9 bytes); default 2 GB; counts frame files plus `record_json` bytes |
| Scan records kept | Up to 20,000; frames up to the limit. Records with no pick or fix go first, oldest first |
| Kept frames | Answered frames only, up to 3, JPEG quality 0.9, orientation 1, no EXIF |
| Export free space | Records' size plus 50 MB |
| Distance hints | "Move back a little" when the box's height passes 85% of the frame's or a corner is clipped; "Move closer" under 30%; hidden once a frame is ready. The lab's M1 may revise them |
| Feedback | `.success`; two light impacts 80 ms apart; soft impact |
| Chimes | 120 ms, 880 Hz and 1,320 Hz sines, 10 ms in, 60 ms out, 44.1 kHz 16-bit mono WAV |
| Failed pill | 2 s |

### Pack Checks

| Check | At Staging (`pnpm ios:pack`) | At Launch |
| --- | --- | --- |
| `manifest.json` decodes, `schema` 1, `licence` present | yes | yes |
| Every `files` entry exists with its byte size | yes | yes |
| Every file's SHA-256 (C7's `.mlpackage` rule) and `content_sha256` | yes | `settings.json` and `reader.json` only |
| Version and `content_sha256` equal the lock | yes (exit 3 unless `--update-lock`) | yes |
| `fingerprints.f16` is rows × 256 × 2 bytes; 1,000 sampled rows have norm within 1e-3 of 1 | yes | size only |
| `rows.sqlite` `entries` count equals the manifest's rows; `clusters` present | yes | yes |
| Required settings: the trigger, `CARD_MIN`, `FLAG`, the corner threshold, the canvas, `HIRES`, `WARP`, the resize filters, the text check (`BAND`, `MIN_TOTAL`, `EXCLUDED_SETS`, the Vision request), the printing calibration (a, b, c), the capture settings | yes | yes |
| `stream` has `gap`, `rearm_after`, `count`, `fallback_seconds`, `frame_interval` and `colour`, each in range, and `colour` names the contract's conversion | yes | yes |
| `card_score_map` has at least 2 knots, raw values strictly increasing, mapped values non-decreasing | yes | yes |
| `exemplars` is false | yes | yes |
| Every resize's filter is a Pillow filter this code implements, the JPEG decoder is the one this build provides, and the manifest's `pillow` is recorded | yes | yes |
| The Vision request class and revision exist on this iOS | no | yes |
| When the stage plan needs OpenCV: the manifest's `opencv` equals the linked version | yes (against the lock's recorded version) | yes |
| `corners`, `dinov2`, `head`, `reader` listed; inputs and outputs as this code expects | listed | loaded and checked |
| Capture settings equal the camera's | no | yes |
| The stage plan needs nothing missing; naming the card needs no network | yes | yes |
| Gallery print ids missing from the bundled catalog | counted in the stamp | handled per answer (Decision 12) |

### Paths

| Path | Holds | In Git |
| --- | --- | --- |
| `src/ios/Packages/GrimoireRecognition/Sources/GrimoireRecognition/` | `Capture/`, `Pack/`, `Image/`, `Detect/`, `Embed/`, `Search/`, `Card/`, `Printing/`, `Text/`, `Recognizer/`, `Agreement/` | Yes |
| `src/ios/Packages/GrimoireRecognition/Tests/GrimoireRecognitionTests/` | The package tests, `Support/` (stub, synthetic pack builder), `Fixtures/` (lab-computed values on synthetic arrays, as Swift constants) | Yes |
| `src/ios/Packages/GrimoireRecognition/Tests/GrimoireRecognitionAgreementTests/` | The simulator agreement check | Yes |
| `src/ios/Packages/GrimoireData/Sources/GrimoireData/Scans/` | `ScanStore`, `ScanRecordsDatabase` (with its own migrator), `ScanListLine`, `ScannedCard`, `ScanRecordRow`, `ScanTraining` (side and views), `PrintingOrder`, `ScanLabels`, `ScanRecordDocument` (C10), `ScanRecordBuilder`, `ScanRecordsFolder` | Yes |
| `src/ios/Packages/GrimoireData/Tests/GrimoireDataTests/Scans/Fixtures/` | The lab's C10 fixtures (synthetic, route-labelled `scenario.json` and `scan.json`), copied with a provenance note | Yes |
| `src/ios/Packages/GrimoireData/Sources/GrimoireData/Migrations/` | `Migration0030ScanList.swift` (`user.sqlite`) | Yes |
| `Application Support/Grimoire/ScanRecords/` (phone) | `scans.sqlite` (with `-wal` and `-shm`) and `Frames/`; the folder is excluded from device backup | No |
| `src/ios/Packages/GrimoirePortability/Sources/GrimoirePortability/ScanRecords/` | `ZipWriter`, `ScanRecordExport` | Yes |
| `src/ios/Packages/GrimoireEvents/Sources/GrimoireEvents/ScanEvents.swift` | The scanning events | Yes |
| `src/ios/Grimoire/Scan/` | `ScanTab`, `ScanModel`, `ScanPipeline`, `Camera/`, views, `ScanLister`, `ScanListAdder`, `ScanRecordWriter`, `ScanFeedback`, `ScanStrings`, `Records/ExportScanRecordsRow.swift`, `Hooks/` (the UI tests' `ScriptedRecognizer` and `ScanScripts`, whole files inside `#if GRIMOIRE_TEST_HOOKS`) | Yes |
| `src/ios/Grimoire/Bench/` | `BenchView`, `BenchModel` (whole files inside `#if GRIMOIRE_TEST_HOOKS`) | Yes |
| `src/ios/Grimoire/Settings/ScanningSection.swift`, `ScanRecordsSection.swift` | Settings sections | Yes |
| `src/ios/Grimoire/Resources/Sounds/` | `scan-added.wav`, `scan-repeat.wav` | Yes |
| `src/ios/Grimoire/Resources/recognition-pack.lock.json` | The accepted pack's version and hashes | Yes |
| `src/ios/Build/RecognitionPack/` | Tracked `README.md`; the staged pack | Only `README.md` |
| `src/ios/Build/RecognitionPack/recognition-pack-stamp.json` | The staging stamp, bundled with the staged pack | No |
| `scripts/ios/` | `recognition-pack.mjs`, `ios-bench.mjs`, `ios-agreement.mjs`, `make-chimes.mjs`, their tests, `fixtures/recognition-pack/` | Yes |
| `Documents/agreement/` (phone) | Bench input and output | No |

Docs name `src/ios/Build/` and bare file names, never a code-span path to an ignored file (change 1's rule).

### Root Scripts (`package.json`)

| Script | Command | Exit |
| --- | --- | --- |
| `ios:pack` | `node scripts/ios/recognition-pack.mjs` (`--pack <dir>`, `--update-lock`, `--force`, `--no-compile` for tests) | 0 staged or up to date; 1 a check failed (names the file and check); 2 usage or no pack configured; 3 lock mismatch |
| `ios:bench` | `node scripts/ios/ios-bench.mjs` (`--device <udid or name>`, `--launch scan\|bench`) | `xcodebuild` or `devicectl`'s code; 2 when it cannot run |
| `ios:agreement` | `node scripts/ios/ios-agreement.mjs` (`--golden <dir>`, `--set <name>`, `--limit <n>`) | `xcodebuild`'s code; 2 when it cannot run |

All three refuse on anything but macOS, as change 1's `ios:test` does. `node scripts/ios/make-chimes.mjs` (no package script) rewrites the two WAVs, and its test checks they're byte-identical.

### Configuration (`src/ios/Config/Shared.xcconfig`, Shared)

| Key | Value |
| --- | --- |
| `PRODUCT_BUNDLE_IDENTIFIER` | `$(GRIMOIRE_BUNDLE_ID_PREFIX).grimoire$(GRIMOIRE_BUNDLE_ID_SUFFIX)` |
| `GRIMOIRE_BUNDLE_ID_SUFFIX` | empty (`ios:bench` passes `.bench`) |
| `INFOPLIST_KEY_CFBundleDisplayName` | `Grimoire$(GRIMOIRE_DISPLAY_NAME_SUFFIX)` |
| `GRIMOIRE_DISPLAY_NAME_SUFFIX` | empty (`ios:bench` passes ` Bench`) |
| `INFOPLIST_KEY_NSCameraUsageDescription` | `Grimoire uses the camera to recognize the cards you hold up.` |
| `GRIMOIRE_TEST_HOOKS_CONDITION` | empty (`ios:test` and `ios:bench` pass `GRIMOIRE_TEST_HOOKS`) |
| `SWIFT_ACTIVE_COMPILATION_CONDITIONS` | `$(inherited) $(GRIMOIRE_TEST_HOOKS_CONDITION)` |

File sharing (`UIFileSharingEnabled`, `LSSupportsOpeningDocumentsInPlace`) and the backup type are change 4's, in `Grimoire-Info.plist`; this change edits neither. Only the Bench build replaces that file, on `ios:bench`'s command line (Decision 18). `GrimoireRecognition`'s `Package.swift` adds `-O` in its debug configuration (Decision 18). `scripts/ios/ios-test.mjs` (change 1's, shared) gains the one `GRIMOIRE_TEST_HOOKS_CONDITION=GRIMOIRE_TEST_HOOKS` build setting.

### `user.sqlite`, Migration `0030_scan_list`

```sql
CREATE TABLE scan_list_lines (
  seq              INTEGER PRIMARY KEY AUTOINCREMENT,
  id               TEXT NOT NULL UNIQUE CHECK (length(id) = 36 AND id = lower(id)),
  listed_at        TEXT NOT NULL
                   CHECK (listed_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9]Z'),
  name             TEXT NOT NULL CHECK (length(name) BETWEEN 1 AND 255),
  set_code         TEXT,
  collector_number TEXT,
  oracle_id        TEXT CHECK (oracle_id IS NULL OR (length(oracle_id) = 36 AND oracle_id = lower(oracle_id))),
  print_id         TEXT CHECK (print_id IS NULL OR (length(print_id) = 36 AND print_id = lower(print_id))),
  finish           TEXT CHECK (finish IS NULL OR finish IN ('nonfoil', 'foil', 'etched')),
  condition        TEXT NOT NULL
                   CHECK (condition IN ('mint', 'near_mint', 'light_played', 'moderately_played', 'heavily_played', 'damaged')),
  notes            TEXT CHECK (notes IS NULL OR length(notes) BETWEEN 1 AND 255),
  count            INTEGER NOT NULL DEFAULT 1 CHECK (count BETWEEN 1 AND 99),
  question_json    TEXT CHECK (question_json IS NULL OR (json_valid(question_json) AND json_type(question_json) = 'object')),
  finish_note      TEXT CHECK (finish_note IS NULL OR finish_note IN ('no_foil', 'no_etched')),
  CHECK ((print_id IS NULL) = (oracle_id IS NULL)),
  CHECK ((print_id IS NULL) = (finish IS NULL)),
  CHECK (print_id IS NOT NULL OR question_json IS NULL)
) STRICT;

CREATE TABLE scanned_cards (
  scan_id        TEXT PRIMARY KEY NOT NULL CHECK (length(scan_id) = 36 AND scan_id = lower(scan_id)),
  scanned_at     TEXT NOT NULL
                 CHECK (scanned_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9]Z'),
  oracle_id      TEXT CHECK (oracle_id IS NULL OR (length(oracle_id) = 36 AND oracle_id = lower(oracle_id))),
  print_id       TEXT CHECK (print_id IS NULL OR (length(print_id) = 36 AND print_id = lower(print_id))),
  views          INTEGER NOT NULL DEFAULT 0 CHECK (views BETWEEN 0 AND 31),
  teaches        INTEGER NOT NULL DEFAULT 1 CHECK (teaches IN (0, 1)),
  line_id        TEXT REFERENCES scan_list_lines (id) ON DELETE CASCADE,
  owner_action   TEXT NOT NULL DEFAULT 'none' CHECK (owner_action IN ('none', 'picked', 'fixed')),
  copy_ids       TEXT CHECK (copy_ids IS NULL OR (json_valid(copy_ids) AND json_type(copy_ids) = 'array' AND json_array_length(copy_ids) >= 1)),
  added_at       TEXT CHECK (added_at IS NULL OR added_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9]Z'),
  added_print_id TEXT CHECK (added_print_id IS NULL OR (length(added_print_id) = 36 AND added_print_id = lower(added_print_id))),
  state          TEXT CHECK (state IS NULL OR state IN ('kept', 'changed', 'gone', 'unclear')),
  now_print_id   TEXT CHECK (now_print_id IS NULL OR (length(now_print_id) = 36 AND now_print_id = lower(now_print_id))),
  CHECK ((line_id IS NULL) <> (copy_ids IS NULL)),
  CHECK ((copy_ids IS NULL) = (added_at IS NULL)),
  CHECK ((copy_ids IS NULL) = (added_print_id IS NULL)),
  CHECK ((copy_ids IS NULL) = (state IS NULL)),
  CHECK (now_print_id IS NULL OR copy_ids IS NOT NULL),
  CHECK (state IS NOT 'changed' OR now_print_id IS NOT NULL)
) STRICT;

CREATE TABLE scan_source (
  one INTEGER PRIMARY KEY CHECK (one = 1),
  id  TEXT NOT NULL CHECK (length(id) = 36 AND id = lower(id))
) STRICT;

CREATE INDEX scanned_cards_line_id ON scanned_cards (line_id);
CREATE INDEX scanned_cards_oracle_id ON scanned_cards (oracle_id);
```

A line with a null `print_id` is "Print not in this catalog". `views` holds one bit per view: straight 1, up 2, down 4, left 8, right 16. `scan_id` names a record in `scans.sqlite`, and `copy_ids` (a JSON array of every copy the scan's line became) outlives its copies, so neither has a foreign key. `question_json` is null once the question is closed; while it's open it holds `reasons` and `lead`, the print ids at the front of the strip. `print_id` and `oracle_id` are the card as it stands after any pick, fix or later change. The migration writes `scan_source`'s row with a random id. Adding a line first moves its scans from `line_id` to `copy_ids`, with state `kept`, then deletes the line, so the cascade takes only the scans of a line that's removed. The block's other numbers (`0031`–`0039`) stay free.

### `scans.sqlite`, Migration `0001_scan_records`

`ScanRecordsDatabase` registers its own GRDB migrator for this file; it isn't in `UserDatabaseMigrations` and uses none of change 1's `0030`–`0039` numbers. Its identifiers are its own sequence, starting at `0001_scan_records`; a later records migration appends `0002_…`. The rules of change 1's migrations hold: append-only, and a file with a migration this build doesn't know is refused, never erased (Decision 14).

```sql
CREATE TABLE scan_records (
  id           TEXT PRIMARY KEY NOT NULL
               CHECK (length(id) = 36 AND id = lower(id)),
  captured_at  TEXT NOT NULL
               CHECK (captured_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9].[0-9][0-9][0-9]Z'),
  pack_version TEXT NOT NULL CHECK (length(pack_version) BETWEEN 1 AND 64),
  owner_acted  INTEGER NOT NULL DEFAULT 0 CHECK (owner_acted IN (0, 1)),
  frames_bytes INTEGER NOT NULL DEFAULT 0 CHECK (frames_bytes >= 0),
  record_bytes INTEGER NOT NULL CHECK (record_bytes = length(CAST(record_json AS BLOB))),
  record_json  TEXT NOT NULL CHECK (json_valid(record_json) AND json_type(record_json) = 'object')
) STRICT;

CREATE INDEX scan_records_trim_order ON scan_records (owner_acted, captured_at);
```

`owner_acted` is 1 when the owner block's action is `picked` or `fixed`, or `added.now` is set. What a scan teaches comes from `scanned_cards`, not from this file.

### Event Table

The authority is the `ios-card-scanning` requirement "Scanning Usage Events"; repeated here for builders:

| Event | Recorded When | Payload |
| --- | --- | --- |
| `scan_started` | The scanner starts reading frames | `online` bool; `flashlight` bool |
| `scan_unavailable` | The Scan tab shows a problem instead of the scanner | `reason` token: `pack_missing`, `pack_refused`, `camera_denied`, `camera_failed` |
| `answer_shown` | An answer at or above the cut-off is shown and enters the scan list | `ms_to_answer` int; `card_score` number; `fired` bool; `printing` token: `online`, `offline`, `single`; `question` token: `none`, `offline`, `look_alikes`, `promo`, `unsure`; `look_alikes` int; `repeat` bool |
| `answer_held_low_score` | An answer under the cut-off is held back | `ms_to_answer` int; `card_score` number; `fired` bool |
| `answer_failed` | The recognizer fails, or names a print this catalog lacks | `reason` token: `recognizer_error`, `not_in_catalog`; `fired` bool |
| `printing_fetch_done` | An online printing step's scan fetch ends | `outcome` token: `complete`, `timeout`, `offline`, `too_many`, `error`; `requested` int; `fetched` int; `cache_hits` int; `scan_mismatches` int; `duration_ms` int |
| `printing_picked` | The owner answers an open "Which printing?" question | `via` token: `strip`, `editor`, `search`; `rank` int; `list_size` int; `offline` bool |
| `answer_fixed` | The owner changes the printing of a scan with no open question, or chooses a different card | `via` token: `editor`, `search`; `same_card` bool |
| `scan_card_removed` | The owner takes a line out of the scan list | `count` int |
| `scan_card_added_by_hand` | The owner adds a card to the scan list without scanning it | `count` int |
| `scan_list_added` | The owner adds the ready cards to the collection | `lines` int; `cards` int; `waiting` int |
| `scan_defaults_changed` | Scan Defaults closes with a change | `finish` token: `print_default`, `foil`, `etched`; `condition` token: `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, `damaged`; `has_notes` bool |
| `scan_records_cleared` | The owner clears scan records | `removed_count` int; `removed_mb` int |
| `scan_frames_trimmed` | The storage limit deletes old frames | `scans_trimmed` int; `removed_mb` int |

`question` is the first of the shown block's reasons, or `none`. `rank` is the 0-based position in the strip, or -1 for a search. `list_size` is the number of printings offered. `waiting` counts the lines left in the list. Change 1's `export_done` (kind `scan_records`) and change 3's `copy_added`, `undo` and `card_viewed` (source `scan`) are recorded as their tables say.

### App Strings

| Where | String |
| --- | --- |
| Top icons | Accessibility labels "Scan Defaults" (its value reads the defaults) and "Flashlight" (value "On" or "Off") |
| Offline chip | "Offline" |
| Starting | "Starting the camera" |
| Searching hint | "Hold one card flat, about 15 cm away." |
| Distance hints | "Move back a little", "Move closer" |
| Same card while its question is open | "Same card. Pick its printing first." |
| Reading pill | "Reading" |
| Failed pill | "Couldn't read that card" |
| Camera denied | Title "Camera Access Is Off", body "Grimoire needs the camera to scan cards.", filled action "Open Settings" |
| Camera failed | Title "Camera Unavailable", body "The camera couldn't start. Leave this tab and come back.", action "Details" |
| Pack missing | Title "Scanning Unavailable", body "This build of Grimoire has no card recognizer. Rebuild it with the recognition pack.", action "Details" |
| Pack refused | Title "Scanning Unavailable", body "The card recognizer in this build doesn't match the app. Rebuild it with the recognition pack.", action "Details" |
| Question strip | "Which printing?", "{n} printings", Search tile "Search" |
| Tile | `{SET} #{number}` and the `USDFormat` price, or "No Price" |
| Bin before any scan | "Scanned cards wait here." |
| Bin | the last card's name, `{SET} #{number} · {price}`; the count on the pile |
| Line markers | "Which printing?", "Print not in this catalog" |
| Finish note | "No foil finish. Listed as {Finish}.", "No etched finish. Listed as {Finish}." |
| Scan list | Title "Scan List"; header "{n} Cards · {total}" and "Not in your collection yet"; toolbar "Add Card" (plus icon) and "Done" |
| Scan list button | "Add {n} Cards to Collection" ("Add 1 Card to Collection"); caption when lines stay behind: "{m} still need a printing." ("1 still needs a printing.") |
| Scan list row | name with `×{n}` when n is over 1; `{SET} #{number} · {Finish}`, or a line marker; price; icons "Edit {name}" and "Remove {name}" |
| Scan list empty | Title "No Scans Yet", body "Hold a card up to the camera. Cards wait here until you add them to your collection." |
| Toasts | "Added {n} Cards" ("Added 1 Card") with "Undo"; "Removed {name}" with "Undo"; after an Undo that kept some, "{k} kept: changed since they were added" |
| Add failed | "The cards couldn't be added.", action "Details" |
| Editor | Title the card's name; on a line of several scans "Which card?", "All {n}", and "One Card" when photos are gone or the line has more cards than scans that teach; rows "Printing", "Count", "Finish", "Condition", "Notes"; icon "Remove {name}"; buttons "Search" and "Done" |
| Search modes | "Name", "Set And Number" |
| Scan Defaults | Title "Scan Defaults"; rows "Finish", "Condition", "Notes"; "Done" |
| Settings section | "Scanning": "Scan Defaults", "Scan Sound", "Scan Haptics" |
| Settings section | "Scan Records": "{n} scans, {size} of {limit}", "Scan Record Limit" (1 GB, 2 GB, 5 GB), "Clear Scan Records" (destructive) |
| Records unavailable | Row "Scan records unavailable", action "Details"; "Reset Scan Records" (destructive) |
| Reset confirm | Title "Reset Scan Records?", body "Grimoire can't open its scan records. Resetting deletes them and their frames. Your collection doesn't change.", buttons "Reset Scan Records" (destructive) and "Cancel" |
| Clear confirm | Title "Clear All Scan Records?", body "Frames and answers kept for the recognition lab will be deleted. Your collection doesn't change.", buttons "Clear Scan Records" (destructive) and "Cancel" |
| Export row | "Export Scan Records", caption "{n} scans, {size}", toggle "Include Usage Log" |
| Export failures | "There are no scans to export.", "The card catalog can't be opened, so scans can't be exported.", "Not enough free space to export {size} of scan records.", "The scan records could not be exported." |
| Collection empty action | "Scan Cards" |
| VoiceOver answer | "{name}, {set name}, number {number}, {Finish}. In your scan list. {n} owned."; when it asks, "{name}. Which printing? {n} printings." |
| VoiceOver tile | "{set name}, number {number}, {price}{, promo}{, first choice}" |
| VoiceOver bin | "Scan list, {n} cards. Last, {name}, {set name}, number {number}, {price}", with the actions Edit and Open List |
| VoiceOver states | "Card found", "Reading", "Couldn't read that card"; the preview element is "Camera" with the state as its value |

Copy follows decision record 0008: Title Case labels, sentence-case messages, one filled action per screen (the scanner has none), no ellipses on buttons, and operator detail only behind **Details**.

## Interfaces Consumed

### Change 1 (`add-ios-app-foundation`)

Used exactly as its design gives them:
- `GrimoireData`: `Finish`, `Condition`, `Timestamp`, `Copy`, `CatalogStore` (`catalogPrint(id:)`, `catalogPrints(oracleID:)`, `catalogPrints(setCode:collectorNumber:)`), `UserMigration`, `UserDatabaseMigrations.all`, `UserDatabase` (`writer`, `inMemory`).
- `GrimoireEvents`: `EventName`, `EventToken`, `EventPayload`, `UsageEvent`, `EventLog.export(to:)`, `EventLog.inMemory` (tests), `ExportDone` (kinds `scan_records`, `usage_events`).
- The app target: `AppModel` (`record(_:)`, the only way app code records an event; `uiTesting`, the one reading of `GRIMOIRE_UI_TESTING`; `userDatabase`), `RootTabView`, `AppTab` (token `scan`), `SettingsView`, `Color.grimoire.scanBoxTracking` and `scanBoxReady`, and the generated palette, spacing, radius, motion and type identifiers.
- `scripts/ios/ios-test.mjs` (shared after change 1 archives): gains the test hooks build setting (Configuration).
- Configuration: `GRIMOIRE_RECOGNITION_ASSETS_DIR`, `Shared.xcconfig`, `Local.xcconfig`, `src/ios/Build/` and its `.gitignore`.
- The migration block `0030`–`0039` and the append-only rules; the event contract test and the `// payload:` comment convention; `pnpm ios:test`; change 1's naming scan of `src/ios/**`.
- **Assumed, as change 3 assumes:** the migration list file is `src/ios/Packages/GrimoireData/Sources/GrimoireData/Migrations/UserDatabaseMigrations.swift`.

### Change 3 (`add-ios-catalog-and-collection`)

Used exactly as its design's Interfaces Produced give them:
- `GrimoireCollection`: `CollectionService` (`addBatch` and `undoAdd`, each with this change's closure, and `printCount(printID:)`), `AddCopiesRequest`, `AddCopiesResult` (`addedCopyIDs`, `finish`, `finishFellBack`, `printCopyCount`, `group.valuation`), `CopyIdentity.print`, `FinishChoice.preferred`, `CopySource.scan`, `UndoOutcome`, `CollectionError`, `USDFormat`, and `Valuation` (`value` and `basePrice`, made public by this change).
- `GrimoireData`: `EffectiveCatalog` (`print(id:)`, `prints(ids:)`, `prints(oracleID:)`), `EffectivePrint` (`availableFinishes`, `defaultFinish`, `offers`, prices, and on its `base`: `promo`, `digital`, `setCode`, `collectorNumber`, `oracleID`), `CatalogStore`'s card (its type line, to know a basic land), `CatalogSearch` (`search(text:filters:limit:offset:)`, `printsBySetAndNumber`), `CatalogRefresher.refresh(printIDs:trigger:)`, `CardImageCache`, and `NetworkStatus`. Not `TextCase`: `GrimoireRecognition` stays system frameworks only and cases text with its own `LabCase` (Decision 7).
- `GrimoireEvents`: `CopyAdded`, `Undo`, `CardViewed`, each with source `scan`.
- The app target: `ToastCenter`, `CardImageView`, card detail, `AppModel`'s `effectiveCatalog`, `collection`, `catalogSearch`, `refresher`, `images`, `toasts` and `networkStatus` (`any NetworkStatus`); `CollectionEmptyState.swift` (yielded); change 3's extensions of the UI testing switch.

### Change 4 (`add-ios-collection-portability`)

- `src/ios/Grimoire/Portability/LabExportRows.swift` (shared): this change adds one line embedding `ExportScanRecordsRow`, after change 4 is on `main`.
- `src/ios/Config/Grimoire-Info.plist` (change 4's): the owner's app keeps it whole. The Bench build leaves it out and sets only the two file-sharing keys, so the Bench declares no backup type (Decision 18).
- `CollectionEmptyState.swift`'s message as change 4 leaves it (Decision 20).

### The Recognition Lab

- **C7, the recognizer pack** (Decision 4), at the version the lock names, including `stream`, `card_score_map`, the colour conversion, every resize's Pillow filter, the JPEG decoder, the offline run path, `vision`, `opencv`, `pillow` and `exemplars`.
- **C8, the golden set** (`<pack>/golden/<set>/`): the query sets (`tune800`, `r12`, `batch4`: `index.json`, `<query>/frames/<k>.png`, `<query>/scans/`, `<query>/expected.json`), `stream`, `stream_trace/<trace>.json`, `offline`, `orb_check` when `orb/` ships, and `tolerances.json`.
- **C9, the phone's results:** `agreement-<pack version>-<app build>.json`, written by the Bench (Decision 18).
- **`lock-entry.json`,** written by the lab's G-device scoring: the lock file takes `agreement`, the report hash and the counts from it (task 18.1).
- **C10, the phone's scan records,** and its route-labelled fixtures from the lab's `app/contract/phone-scans/` (Decision 14).
- **Copied Swift** at the pack's `lab_commit`: `FramePacer`, `PreviewMapping`, `Camera`, `FrameSink`, `CameraPreview`, `TextRead`, `Printed`, `TriggerMeasure`; structure from `TryItModel`, `FrameStreamer` and `TryItViews`; request rules from `CardImages`.
- **The lab's gates:** G-contract, G-measure, G-pack, G-device, G-intake-format.

## Interfaces Produced

### `GrimoireRecognition`

```swift
// Capture/ (part a)
public struct FramePacer<Item> { /* copied unchanged from the capture app's TryIt.swift */ }
public struct PreviewMapping: Equatable, Sendable {
    public enum Gravity: Sendable { case fit, fill }
    public init(view: CGSize, frame: CGSize = PreviewMapping.frame, gravity: Gravity = .fit)
    public func point(_ p: CGPoint) -> CGPoint
    public func quad(_ q: Quad) -> [CGPoint]
}
public struct Quad: Sendable, Equatable { public let corners: [CGPoint] }      // 4, frame pixels, the lab's corner order
public enum Lens: String, Codable, Sendable { case ultraWide, wide, tele }     // C1's values
public struct FrameMeasure: Sendable, Equatable {
    public let quad: Quad?; public let source: String?; public let confidence: Double?
    public let measures: [String: Double]                                       // the lab's named measures (C8, C10)
    public var detected: Bool { get }
}
public protocol FrameTrigger: Sendable {
    func ready(_ m: FrameMeasure) -> Bool
    func fire(_ measures: [FrameMeasure]) -> Int?
    func firedSelection(_ measures: [FrameMeasure], at index: Int, count: Int) -> [Int]
    func select(_ measures: [FrameMeasure], count: Int) -> [Int]
}
public struct SegmentRules: Sendable, Equatable {
    public var gapSeconds: Double, rearmAfter: Int, answerFrames: Int
    public var fallbackSeconds: Double                       // may be .infinity (no fallback)
    public var frameInterval: Double                         // the pacer's tick
    public var cardMin: Double                               // applies to the mapped card score; -.infinity holds nothing
    public var fire: Bool = true                             // false: the trigger never fires
    public var autoRearm: Bool = true                        // false: no-card frames inside a segment never end it
    public var capOverride: Int? = nil                       // nil: the cap rule
    public var cap: Int? { get }                             // capOverride ?? (fallback finite ? Int((fallbackSeconds * 10).rounded(.toNearestOrEven)) + 5 : nil), as Python's round
    public init(gapSeconds: Double, rearmAfter: Int, answerFrames: Int, fallbackSeconds: Double,
                frameInterval: Double, cardMin: Double, fire: Bool = true, autoRearm: Bool = true, capOverride: Int? = nil)
}
public enum ScanState: String, Sendable { case searching, tracking, answering, answered, failed }
public struct AnswerJob: Sendable, Equatable {
    public let tryNumber: Int, fired: Bool, segmentStartSeq: Int, segmentStartT: Double
    public let segmentSeqs: [Int], chosenSeqs: [Int], measures: [Int: FrameMeasure]
}
public enum ScanStep: Sendable, Equatable {
    case none
    case answer(AnswerJob)                                      // run the recognizer
    case shown(RecognitionAnswer, AnswerJob)
    case held(RecognitionAnswer, AnswerJob)
    case failed(RecognitionFailure, AnswerJob)
    case segmentEnded(seqs: [Int], reason: SegmentEnd)          // the caller frees those frames
}
public enum SegmentEnd: String, Sendable { case gap, rearm }
public struct ScanSnapshot: Sendable, Equatable {
    public let state: ScanState, box: Quad?, ready: Bool, processedSeq: Int?, readyRun: Int   // readyRun drives the box fill
    public let lastT: Double?                                   // the last offered frame's t, answering frames included; nil before the first
}
public struct ScanSession: Sendable {
    public init(rules: SegmentRules, trigger: any FrameTrigger)
    public mutating func frame(seq: Int, t: Double, measure: FrameMeasure?) -> ScanStep   // nil while answering
    public mutating func deliver(_ job: AnswerJob, _ result: Result<RecognitionAnswer, RecognitionFailure>) -> ScanStep
    public mutating func rearm()
    public mutating func forceAnswer() -> ScanStep                     // Core.force_answer: the fallback now, when tracking
    public var snapshot: ScanSnapshot { get }
    public var isAnswering: Bool { get }
}

public enum FrameImage: @unchecked Sendable { case yuv420v(CVPixelBuffer); case rgb(RGBImage) }
public struct RGBImage: @unchecked Sendable { public let width: Int, height: Int, rowBytes: Int, data: Data }
public struct GalleryEntry: Sendable, Hashable {
    public let entry: String                 // "<print id>:0"
    public let printID: UUID, cluster: String, name: String, setCode: String, collectorNumber: String
}
public struct ScoredEntry: Sendable, Hashable { public let entry: GalleryEntry; public let score: Double }
public enum PrintingSource: String, Sendable { case online, offlinePick = "offline_pick", single = "none" }   // C10 answer.printing
public struct RecognitionAnswer: Sendable, Equatable {
    public let entries: [GalleryEntry]       // at least 1; more than 1 is a look-alike group in A4's order
    public let cardScore: Double             // after card_score_map; cardMin applies to it
    public let cardScoreRaw: Double?         // rounded to 6 decimals; nil when the map is the identity
    public let printingConfidence: Double?   // nil offline
    public let printingUnsure: Bool?         // nil offline
    public let candidates: [ScoredEntry]     // up to 3
    public let printing: PrintingSource
    public let offlinePickList: [GalleryEntry]   // up to 6, front faces; only with .offlinePick; entries[0] is its first
    public let textRead: Bool?
    public let details: AnswerDetails        // C9's intermediate subset, stage_ms, fetch counts
}
public struct AnswerDetails: Sendable, Equatable, Codable { /* C9's subset; stage times; fetch outcome and counts */ }
public enum RecognitionFailure: Error, Sendable, Equatable { case stage(String, String) }   // stage name, message
public struct AnswerRequest: Sendable {
    public let frames: [FrameImage], quads: [Quad], fired: Bool, online: Bool
}
public protocol CardRecognizer: Sendable {
    var rules: SegmentRules { get }
    var trigger: any FrameTrigger { get }
    var packVersion: String { get }
    func measure(_ frame: FrameImage) async throws -> FrameMeasure
    func answer(_ request: AnswerRequest) async throws -> RecognitionAnswer
    func galleryEntry(printID: UUID) -> String?              // "<print id>:0", nil when the gallery lacks the print (C10 owner.entry)
}

// Pack/ (part b)
public struct PackLock: Codable, Sendable, Equatable {
    public let packVersion: String?, contentSHA256: String?, goldenSHA256: String?, labCommit: String?
    public let opencvVersion: String?                         // when the stage plan needs OpenCV
    public let agreement: String                             // "pending" or "passed"
    public let agreementReportSHA256: String?, appBuild: String?   // from the lab's lock-entry.json at G-device
    public static func bundled(in bundle: Bundle = .main) throws -> PackLock
}
public enum PackError: Error, Sendable, Equatable {
    case missing, unreadable(String), unsupportedSchema(Int), lockMismatch(expected: String, found: String)
    case missingFile(String), sizeMismatch(String), hashMismatch(String), missingSetting(String)
    case modelMismatch(String), captureSettingsMismatch(String), galleryShapeMismatch
    case unsupportedStage(String), needsNetworkToNameCard
    case streamSettings(String), unsupportedColour(String), scoreMapNotMonotone, exemplarsPresent
    case unsupportedFilter(String), visionRevisionUnavailable(Int), opencvMismatch(expected: String, linked: String)
}
public struct RecognitionPack: Sendable {
    public static func bundled(in bundle: Bundle = .main, lock: PackLock) throws -> RecognitionPack   // throws .missing
    public init(directory: URL, lock: PackLock?) throws
    public let version: String, manifest: PackManifest, settings: PackSettings
}
public struct PackManifest: Codable, Sendable, Equatable { /* C7 fields this code reads (Decision 4) */ }
public struct PackSettings: Sendable, Equatable {        /* C7 settings: CARD_MIN, FLAG, the trigger, text check, capture, calibration, filters */
    public let stream: StreamSettings, cardScoreMap: CardScoreMap
}
public struct StreamSettings: Codable, Sendable, Equatable {
    public let gap: Double, rearmAfter: Int, count: Int, fallbackSeconds: Double, frameInterval: Double, colour: String
}
public struct CardScoreMap: Codable, Sendable, Equatable {
    public let knots: [[Double]]                              // (raw, mapped); linear between, clamped at the ends
    public func callAsFunction(_ raw: Double) -> Double
    public var isIdentity: Bool { get }
}
extension SegmentRules { public init(stream: StreamSettings, cardMin: Double) }

// Search/, Printing/, Recognizer/ (part b)
public struct FingerprintIndex: Sendable {
    public init(url: URL, rows: Int, dimensions: Int) throws
    public func top(_ query: [Float], k: Int) -> [(row: Int, cosine: Float)]
}
public protocol ScanSource: Sendable {
    func scans(for entries: [GalleryEntry], deadline: ContinuousClock.Instant) async -> ScanFetch
}
public struct ScanFetch: Sendable { public let images: [String: CGImage]; public let outcome: String
    public let requested: Int, fetched: Int, cacheHits: Int, mismatches: Int, duration: Duration }
public actor ScryfallScanFetcher: ScanSource {
    public init(cacheDirectory: URL, cacheLimitBytes: Int = 200_000_000, appVersion: String,   // User-Agent Grimoire-iOS/<appVersion>
                session: URLSession? = nil)                                                 // nil: its own ephemeral session (Decision 10)
}
public final class ProductionRecognizer: CardRecognizer {
    public init(pack: RecognitionPack, scans: any ScanSource) throws
}

// Agreement/ (part d)
public struct GoldenSet: Sendable {
    public init(directory: URL) throws                     // one set folder: index.json and query folders
    public let name: String, queries: [GoldenQuery]
}
public enum GoldenSetKind: String, Sendable { case queries, stream, streamTrace = "stream_trace", offline, orbCheck = "orb_check" }
public struct AgreementRunner: Sendable {
    public init(recognizer: ProductionRecognizer, packVersion: String, goldenSHA256: String?, appBuild: String)
    public func run(_ set: GoldenSet, limit: Int?, into results: inout AgreementResults) async   // dispatches on set.kind
    public func replayStream(_ clip: GoldenStreamClip, pass: String, inputs: StreamInputs) async -> StreamResult  // golden_inputs or own
    public func replayTrace(_ trace: StreamTrace) -> StreamTraceResult    // ScanSession under the trace's settings
}
public struct AgreementResults: Codable, Sendable { /* C9's fields */
    public static func fileName(packVersion: String, appBuild: String) -> String   // agreement-<pack>-<build>.json
    public func summary() -> AgreementSummary                // entry and cluster matches, main and fired, for triage
}
```

### `GrimoireData` (`Scans/`)

```swift
public enum ScanOwnerAction: String, Codable, Sendable { case none, fixed, picked }
public enum ScanOwnerVia: String, Codable, Sendable { case strip, editor, search }
public enum ScanQuestion: String, Codable, Sendable, CaseIterable { case offline, lookAlikes = "look_alikes", promo, unsure }   // in reason order
public enum ScanTrainingSide: String, Codable, Sendable {
    case training, quiz
    public static func of(oracleID: UUID) -> ScanTrainingSide       // Decision 22's SHA-256 rule
}
public struct ScanViews: OptionSet, Sendable, Hashable {            // the views bits; C10 names straight, up, down, left, right
    public let rawValue: Int
    public static func of(corners: [CGPoint]) -> ScanViews          // one view; empty unless 4 corners
}
public struct ScanShown: Codable, Sendable, Equatable {             // C10 shown
    public let asked: Bool, reasons: [ScanQuestion], first: UUID?, order: [UUID], count: Int
}
public struct ScanAdded: Codable, Sendable, Equatable {             // C10 added
    public enum State: String, Codable, Sendable { case kept, changed, gone, unclear }
    public let at: Date, printID: UUID, state: State, now: UUID?
}
public struct ScanLabels: Codable, Sendable, Equatable {            // C10 labels.json
    public enum From: String, Codable, Sendable { case changed, picked, fixed, kept }
    public struct Label: Codable, Sendable, Equatable { public let scan: UUID, printID: UUID, oracleID: UUID, side: ScanTrainingSide, from: From }
    public let schema: Int, source: UUID, labels: [Label]           // sorted by scan
}
public struct ScanOpenQuestion: Codable, Sendable, Equatable { public let reasons: [ScanQuestion], lead: [UUID] }
public struct PrintingOrder: Sendable, Equatable {                  // Decision 23, pure
    public let first: UUID, lead: [UUID], all: [UUID], reasons: [ScanQuestion]   // reasons empty: don't ask
    public static func make(entries: [UUID], candidates: [UUID], printing: String, unsure: Bool, prints: [EffectivePrint]) -> PrintingOrder
    public static func reopened(_ question: ScanOpenQuestion?, prints: [EffectivePrint]) -> [UUID]   // the editor's row
}
public struct ScanRecordDocument: Codable, Sendable, Equatable { /* C10 scan.json */ }
public struct ScanRecordBuilder: Sendable {                         // the C10 encoder the fixtures test
    public static func document(scanID: UUID, capturedAt: Date, packVersion: String,
                                frames: [ScanFrameInput], selection: ScanSelectionInput,
                                answer: ScanAnswerInput, shown: ScanShown, oracleID: UUID?) -> ScanRecordDocument   // owner action none, added null
    public static func applying(_ action: ScanOwnerAction, via: ScanOwnerVia, printID: UUID, entry: String?, rank: Int,
                                oracleID: UUID, at: Date, to document: ScanRecordDocument) -> ScanRecordDocument    // works out changed; rank -1 for search
    public static func reading(_ added: ScanAdded?, oracleID: UUID?, into document: ScanRecordDocument) -> ScanRecordDocument
}
public enum ScanRecordsDatabaseError: Error, Sendable, Equatable {
    case newerSchema                                                // DatabaseMigrator.hasBeenSuperseded: a migration this build does not know
    case unreadable(String)                                         // creating the folder, opening or migrating failed
}
public struct ScanRecordsFolder: Sendable, Equatable {            // scans.sqlite (with -wal, -shm) and Frames/
    public static var applicationSupport: ScanRecordsFolder { get } // Application Support/Grimoire/ScanRecords
    public static func temporary() -> ScanRecordsFolder            // a new folder in the temporary directory (UI tests, package tests)
    public let url: URL
    public var framesDirectory: URL { get }                        // url/Frames
    public func open() throws -> ScanRecordsDatabase               // creates the folder, marks it isExcludedFromBackup, migrates; refuses, never erases
    public func remove() throws                                    // Reset Scan Records: deletes this folder only
}
public final class ScanRecordsDatabase: Sendable {               // scans.sqlite, its own migrator (0001_scan_records)
    public static func inMemory() throws -> ScanRecordsDatabase  // migration tests
}
public enum ScanRecordsState: Sendable, Equatable { case ready, unavailable(ScanRecordsDatabaseError) }
public struct ScanExportHeader: Codable, Sendable, Equatable { /* C10 export.json */ }
public struct ScanListLine: Sendable, Equatable, Identifiable {
    public let id: UUID, seq: Int64?, listedAt: Date                  // seq is nil until stored; it orders the list
    public var name: String, setCode: String?, collectorNumber: String?
    public var oracleID: UUID?, printID: UUID?, finish: Finish?       // nil together: not in this catalog
    public var condition: Condition, notes: String?, count: Int
    public var question: ScanOpenQuestion?, finishNote: String?
    public let scanIDs: [UUID]                                        // newest first; empty when added by hand
    public func isReady(inCatalog: Set<UUID>) -> Bool                 // its print is in the open catalog, and no open question
}
public struct NewScan: Sendable {
    public let scanID: UUID, capturedAt: Date, line: ScanListLine, views: ScanViews
    public let document: ScanRecordDocument, frames: [(seq: Int, jpeg: Data)]
}
public struct ScanChoice: Sendable {                                 // one pick or fix
    public let action: ScanOwnerAction, via: ScanOwnerVia, printID: UUID, oracleID: UUID, name: String
    public let setCode: String?, collectorNumber: String?, finish: Finish, finishNote: String?
    public let entry: String?, rank: Int, at: Date
    public let target: Target
    public enum Target: Sendable, Equatable { case line, scan(UUID), oneCard }   // scan and oneCard split a card off first; oneCard marks the line's scans as not teaching
}
public struct ScannedCard: Sendable, Equatable { /* one scanned_cards row */ }
public struct RemovedLine: Sendable { public let line: ScanListLine, scans: [ScannedCard] }   // for Undo
public struct AddedLines: Sendable {                                     // what settleAdd did, for Undo
    public let lines: [ScanListLine], copyIDs: [[UUID]]              // per line
}
public enum ScanListError: Error, Sendable, Equatable { case listChanged }
public struct ScanRecordsUsage: Sendable, Equatable { public let scans: Int, frameBytes: Int64, recordBytes: Int64; public var totalBytes: Int64 { get } }
public final class ScanStore: Sendable {
    public init(user: UserDatabase, folder: ScanRecordsFolder,
                oracleIDs: @escaping @Sendable (Set<UUID>) async throws -> [UUID: UUID],   // print id to Oracle id, from EffectiveCatalog.prints(ids:)
                now: @escaping @Sendable () -> Date = { Date() })   // opens the folder; a throw leaves recordsState .unavailable
    public var recordsState: ScanRecordsState { get }
    public func resetRecords() async throws                            // folder.remove(), then opens a new folder
    // The list
    public func list() async throws -> [ScanListLine]                   // newest first
    public func append(_ scan: NewScan, limitBytes: Int64) async throws -> (trimmed: Int, removedBytes: Int64)   // line, scanned card, record, frames; merges a settled line
    public func appendByHand(_ line: ScanListLine) async throws
    public func choose(_ choice: ScanChoice, lineID: UUID) async throws // closes the question; updates the line, its scans and their records; .strip merges
    public func update(lineID: UUID, count: Int, finish: Finish, condition: Condition, notes: String?) async throws   // a lower count drops the newest scans
    public func photos(lineID: UUID) async throws -> [UUID: URL]        // one kept frame per scan, where it still exists
    public func remove(lineID: UUID) async throws -> RemovedLine        // records stay until finishRemoval
    public func restore(_ removed: RemovedLine) async throws
    public func finishRemoval(_ removed: RemovedLine) async throws      // deletes the scans' records and frames
    // Adding, inside CollectionService's transaction
    public static func settleAdd(_ db: Database, lines: [ScanListLine], copyIDs: [[UUID]], at: Date) throws -> AddedLines   // copyIDs per line, in line order; throws listChanged
    public static func restoreAdd(_ db: Database, _ added: AddedLines, removed: Set<UUID>) throws
    // Records
    public func refreshFromCollection() async throws                   // reads the linked copies; deletes records with no scanned card. append and enforceLimit call it before deleting, records() and labels() before reading
    public func labels() async throws -> ScanLabels                    // for the export
    public func usage() async throws -> ScanRecordsUsage
    public func enforceLimit(_ bytes: Int64) async throws -> (trimmed: Int, removedBytes: Int64)
    public func clearRecords() async throws -> (removed: Int, removedBytes: Int64)
    public func records() async throws -> [(ScanRecordDocument, [URL])] // for the export
    public func changes() -> AsyncStream<Void>
}
```

### `GrimoireCollection` (two optional closures; `Valuation.value` and `Valuation.basePrice` become public)

```swift
extension CollectionService {
    public func addBatch(_ requests: [AddCopiesRequest],
                         alongside: (@Sendable (Database, [AddCopiesResult]) throws -> Void)? = nil) async throws -> [AddCopiesResult]
    public func undoAdd(copyIDs: [UUID],
                        alongside: (@Sendable (Database, _ removed: [UUID]) throws -> Void)? = nil) async throws -> UndoOutcome
}
```

Each runs last, inside the method's own transaction; a throw rolls everything back. An empty `addBatch` still returns early and calls nothing.

### `GrimoirePortability` (`ScanRecords/`)

```swift
public struct ZipWriter {
    public init(url: URL, zip64Threshold: UInt64 = 0xFFFF_FFFF) throws
    public mutating func add(path: String, data: Data) throws
    public mutating func add(path: String, file: URL) throws
    public mutating func finish() throws
}
public struct ScanRecordExportResult: Sendable, Equatable { public let fileURL: URL, count: Int, bytes: Int64 }
public enum ScanRecordExportError: Error, Equatable { case empty, catalogUnavailable, notEnoughSpace(needed: Int64), failed(String) }
public enum ScanRecordExport {
    public static func write(store: ScanStore, header: ScanExportHeader, to directory: URL,
                             availableBytes: () -> Int64, now: Date) async throws -> ScanRecordExportResult
}
```

### `GrimoireEvents`

`ScanEvents.swift`: `ScanStarted`, `ScanUnavailable`, `AnswerShown`, `AnswerHeldLowScore`, `AnswerFailed`, `PrintingFetchDone`, `PrintingPicked`, `AnswerFixed`, `ScanCardRemoved`, `ScanCardAddedByHand`, `ScanListAdded`, `ScanDefaultsChanged`, `ScanRecordsCleared`, `ScanFramesTrimmed`, each a `UsageEvent` with the Event Table's name and payload, a `// payload:` comment, and its token enums nested.

### App Target

`ScanTab` (the Scan tab's root), `ExportScanRecordsRow` (for change 4's `LabExportRows.swift`), and in `Scan/`, `RecognizerSelection` (scripted, bundled pack, or unavailable, from `uiTesting`, the hooks and the script) and `PackSource` (where the pack is opened from: the app bundle, or a test's bundle). `AppModel` (shared with changes 1 and 3) gains one member, `scans: ScanStore?`, and one `init` parameter with a default, `scanRecords: ScanRecordsFolder? = nil` (nil means `ScanRecordsFolder.temporary()` when `uiTesting`, else `.applicationSupport`), so `GrimoireApp.swift` doesn't change. `init` builds the store from its `UserDatabase` and that folder. `scans` is nil only when the user database can't open; the Scan tab then shows change 1's collection-unavailable message in place of the scanner and adds nothing, and the Settings sections and export row hide their counts. When only the records can't open, `scans` exists with `recordsState` `.unavailable`, and scanning goes on without records (Decision 14). The Scan tab, both Settings sections and the export row read this one store.

### Files For The Lab

- `agreement-<pack version>-<app build>.json` (C9's fields), from the Bench screen or `pnpm ios:agreement`.
- `grimoire-scans-<YYYYMMDD-HHMMSS>.zip` (C10), from Export Scan Records.

## Gates

This change runs beside the lab's plan. Its order:

1. **Plan approval** (task 1.4, after the lab sync of task 1.3). Needs nothing from the lab.
2. **Foundation ready.** Change 1 is archived, so its `src/ios/**` claim is gone. Change 3 is merged into `main`, so `CollectionService`, `EffectiveCatalog`, `CardImageCache`, `ToastCenter`, `NetworkStatus` and the collection events exist. Then `write-set.json` goes to `building`, narrowed to part a, and `pnpm change:claim add-ios-card-scanning` runs on `main`. This change never asks change 1 to narrow (change 3's Decision 1 gives the reasons).
3. **Part a** (groups 2–8) builds against `StubRecognizer`, while the lab runs M1 to M3. The Scan tab, camera, pacer, segment rules, scan data, the question, the list, adding, feedback and Settings all exist on the branch. No answer in the app comes from the stub outside tests.
4. **The lab's G-measure.** The builder reads the M1 readout and:
   - updates Global Constraints by revision where values changed;
   - applies Decision 17 to the readout's "OpenCV needed" line, adding a dependency only by a reviewed, owner-approved revision;
   - confirms the stage plan (Decision 7) needs only parts this design provides.
5. **The lab's G-contract** (C7 to C10 final in the lab's READMEs, with their JSON Schemas). The builder checks Decision 4, the `stream` group and the C10 builder against them. A difference is a design revision.
   - **The lab's M5.S1 fixtures,** whenever they exist (before or after G-contract): task 4.5's fixture test (strict semantic equality) runs in part a, and the lab's G-intake-format uses its output.
6. **The lab's G-pack** for a named pack version. Now the recognizer groups may be claimed and built:
   - widen `owned` to part b's paths with `pnpm change:claim`;
   - cut `change/add-ios-card-scanning/b` from a;
   - `pnpm ios:pack --update-lock` writes the lock;
   - build groups 9–14. Nothing in part b is claimed or built earlier.
7. **The lab's G-intake-format, and change 4 archived.** Group 15 (the C10 zip and export) may build, on a or b, once the lab's G-intake-format has passed, task 4.5 passes, and change 4 is archived; task 15.4 then has the lab's validator check an export. Its `ScanRecords/` paths are in part a's claim (change 4 owns only its own `GrimoirePortability` folders); it waits for change 4's archive because it edits change 4's shared `LabExportRows.swift` (change 4's Decision 12).
8. **Part d** (group 16) builds once group 14 passes.
9. **The lab's G-device.** The owner copies golden chunks to the Bench variant, runs every replay mode, and copies the results back; the lab's `lab.phonepack score` scores them and writes `lock-entry.json`. A pass needs all of (the lab's G-device as its final revision 8 states it):
   - **the 800:** card agreement at least 99.5% and printing agreement at least 99%, for main answers and, over the queries where golden or the phone fired, for fired answers;
   - **the state machine, exactly:** every `stream_trace`, and batch 4's three `stream` passes on golden inputs;
   - **the stream bar, end to end:** the 111 golden answers pooled across batch 4's three `stream` passes, on the phone's own measures and answers, with no card disagreement and at most 1 printing disagreement; a fire on one side only, or a held state on one side only, counts as a card disagreement (fire-frame changes and `ready` flips are listed, not gating);
   - **offline:** the pick list equal to golden's in order on golden inputs, and `answer.entry` agreeing on at least 99% end to end, with null confidences;
   - **`orb_check`** byte for byte, when the pack ships `orb/`;
   - the pack version and golden hash matching.

   The lock's `agreement` becomes `passed`, with the report's hash and counts from `lock-entry.json` (task 18.1). **A failure** goes to triage: a Swift fix reruns the agreement; a new pack version returns to step 6 for its lock.
10. **Acceptance** (group 18): the live and offline sessions on the Bench variant, the time-to-answer gate, and the whole-change T3 review.
11. **Merge** into `main`, the owner's smoke check on the main build, then archive.

If G-pack is late, part a waits on its branch; it is never merged alone (Decision 21).

## Risks / Trade-offs

- **The Swift stages may not match the golden outputs without OpenCV** (the lab's U9). Unit tests against lab-computed values on synthetic arrays catch most drift early; Decision 17's gate decides the rest with evidence.
- **Time to answer.** The fetch adds latency the try-it measure didn't have. The cache helps repeats only. If the median misses 3.0 s, the owner decides between accepting it and a follow-up two-phase answer (Decision 10's alternative).
- **Memory.** The frame pool (81 MB), mapped fingerprints (57.5 MB, clean), and four models. The Bench records peak memory; the iPhone 15 Pro has 8 GB.
- **App size and install time.** Models and fingerprints are about 115 MB, plus `orb/` (about 3.6 GB, if the owner allows it under the lab's Q1a, which has no default) and `templates/` at their measured bytes (if the owner allows them under Q1b). Each Xcode install copies the bundle over the cable, so a 3.7 GB app makes every reinstall slow.
- **Scryfall image URLs may change** (the lab's U4). Mismatches are counted, the bytes are used, and offline still works.
- **Change 4 is late.** Group 15 waits for change 4's archive (it edits change 4's `LabExportRows.swift`), and the change merges only whole, so a late change 4 holds the merge. If that happens after G-device, the owner may approve a revision that offers Export Scan Records in Settings only and leaves the `LabExportRows.swift` line to a follow-up; the default is to wait.
- **A records file that won't open.** After an older build is installed over a newer one, scanning goes on without records until the owner resets them; the lab loses the records made meanwhile, and the collection loses nothing.
- **Cards forgotten in the list.** A card the owner never adds isn't in the collection. The bin's count stays on the scanner across launches, and the list says "Not in your collection yet".
- **A wrong pick trains the recognizer.** The owner chose to trust picks. The quiz is the guard: a new model ships only if it does at least as well on cards it never saw.
- **An asked question is easy to skip.** If too many are skipped, few picks reach the lab. `answer_shown`'s `question` against `printing_picked` in the usage log shows the rate.
- **Restoring an older backup** can put a fixed copy back to its first printing. The scan then reads `unclear` and teaches nothing (Decision 14).
- **One of several identical copies fixed later** makes all of that line's scans `unclear`, picks included. Some good labels are lost, but no wrong one is taught.
- **Strict fixtures.** Semantic equality still fails on a key written as null where the lab omits it, or an integer field written as a string; the fixture test names the first differing path.
- **Free signing limits.** A free account allows 3 apps signed this way on one device and 10 new app ids per 7 days. The lab's capture app, Grimoire and Grimoire Bench use all 3; `ios:bench`'s preflight stops before a fourth (Decision 18).
- **Shared files** with changes 1, 3 and 4: `AppModel.swift`, `RootTabView.swift`, `SettingsView.swift`, the migration list, `CollectionEmptyState.swift`, `LabExportRows.swift`, `ShellTests.swift`, `project.pbxproj`, `Shared.xcconfig`, `src/ios/Build/.gitignore`, `scripts/ios/ios-test.mjs` and its test. Each edit is additive; whoever merges second merges `main` first.

## Review Focus

- **Nothing fake reaches the collection.** `StubRecognizer` is reachable only from test code, and `ScriptedRecognizer` and the Bench only in `GRIMOIRE_TEST_HOOKS` builds, which the owner never installs; UI tests never open the bundled pack; a missing or refused pack shows Scanning Unavailable and adds nothing; the symbol check has a positive control and covers every Mach-O file.
- **The pack is never committed.** `.gitignore` rules, the lock's contents (hashes only), the folder reference, and the scripts' output paths. `git ls-files src/ios` lists no pack file.
- **The pack checks refuse what they should,** at staging and at launch (Pack Checks table), and name the failing check.
- **The segment rules equal `lab/tryit.py`'s `Core`,** built from the pack's `stream` group: gap, re-arm, fallback (with `Core`'s 1e-9), cap, held answers on the mapped score (equal is shown), answering frames ignored, the fire frame being the last, and `forceAnswer`.
- **The colour conversion, the Pillow resizes and the JPEG decoding** match the contract and the lab's values, with no Core Image or vImage shortcut; the card score is mapped then rounded to 6 decimals before the held test.
- **The text check request** equals the lab tool's, and nothing sets 0.004.
- **Answers under the cut-off are never shown**, by test at the session and at the view.
- **Nothing enters the collection before the tap.** No code under `Scan/` adds a copy except Add To Collection. The add and the list commit in one transaction, and a failure leaves both as they were; Undo uses exact undo; open questions and prints outside the catalog are never added; no code clears a `catalog_print_id`.
- **The question** follows Decision 23 exactly: the regular printing's three steps, the four reasons, the order, and the recognizer's own answer left untouched in the record.
- **Scan records:** C10's fields by purpose (`shown`, `owner`, `added`, `card`, nullable `entry`), strict semantic equality with the lab's fixtures, frames without EXIF, only listed scans, later collection changes read in before every trim and export, `labels.json` complete and drawn from `scanned_cards` alone, picked and fixed records trimmed last, the `ScanRecords/` folder excluded from backup, a records file refused and never erased, scanning working without records, Reset deleting only that folder, the limit counting record bytes, Clear deleting records and files only and compacting `scans.sqlite`.
- **The quiz side** equals the lab's rule on shared examples, and depends on nothing but the Oracle id.
- **Migrations** create only this change's tables, match the DDL here, and never touch `copies` or `app_state`; `scans.sqlite`'s migrator is separate from `user.sqlite`'s.
- **Events** carry no free text; the contract test passes.
- **Provenance comments** on every copied or translated file, naming the lab-relative file and the commit, with no local path.
- **The write set** names every path the tasks touch, owns nothing another change owns, and shares only the files listed.

## Open Questions

Each has a default this design uses. The owner confirms or changes the product ones at approval (task 1.4); the lab ones go to the lab's plan review.

1. **Offline printing** (UX open question 1). Closed 12/22/2026: the app asks, and the card waits in the list until it's answered.
2. **Accidental re-reads** (UX 2). Default: a re-read joins the line below as `×2` with the repeat feedback, except while that card's question is open, when the app says to pick first (Decision 13).
3. **Rechecking offline printings** (UX 3). Default: not in this change.
4. **Finish defaults** (UX 4). Default: Print Default, Foil, Etched.
5. **Scan record limit** (UX 5). Default: 2 GB, with 1 and 5 GB choices.
6. **Distance hints** (UX 7). Default: 15 cm, 30% and 85%, revised by the lab's M1 readout.
7. **Undone and removed scans in C10** (lab). Closed 12/22/2026: an undone add sets `added` back to null, and a removed line's records are deleted.
8. **Time to answer.** Default: a median over 3.0 s in acceptance blocks the merge unless the owner accepts it in the Build Record.
9. **The Bench variant on the owner's phone.** Default: allowed, as a separate app (Decision 18).
10. **The lab's Q1a and Q1b, with what they imply here** (owner). Q1a: allowing about 3.6 GB of ORB data so A3 ships unchanged means "OpenCV needed: yes" (Decision 17) and an app of roughly 3.7 GB, copied over the cable on every reinstall (at least weekly under free signing). Q1b: allowing the exact template lists adds their measured bytes (fp16) on top; otherwise the smaller template arm goes through the lab's guard. Neither has a default; this design works either way.
11. **A fourth free-signed app** (owner). If another free-signed app is on the phone, the Bench can't install. Default: `ios:bench` stops and names the apps; the owner chooses which to remove, never the agent.
12. **Chroma siting and rounding** (lab). C7 names the `420v` conversion's matrix and ranges but not where the chroma samples sit or how values round to 8 bits. Default: centred siting (the usual 4:2:0 for video) and round half up, replaced by the lab's answer at task 1.3; task 10.1's lab values pin it either way.
13. **A trimmed record** (lab). When the storage limit trims a record's frames, the record keeps its frame entries without `file` keys. Default: that shape, if the lab's validator (`lab/phonein.py check`) accepts it; asked at task 1.3, and checked at task 15.4 on the sample zip task 15.2's test writes (trimming on a phone needs at least 1 GB of records, so the Bench export covers only real, untrimmed records).
14. **The launch tab** (owner; change 1's Open Question 1). Default: Collection opens first, as change 1 decided. If the owner chooses Scan, a revision of this change sets it in `RootTabView` and updates `ShellTests.swift`'s cold-launch case.

15. **Emptying the list without adding it.** Default: not in this change; the trash removes one line at a time.
16. **When a promo may go first** (owner). Default: never, until picks show how high the bar must be (Decision 23).

Closed in round 1: the cut-off on a changed score scale (C7's `card_score_map`, with `CARD_MIN` applied to the mapped score); the segment constants (C7's `stream` group); C9's file name (the lab renamed C9 to `agreement-<pack version>-<app build>.json`); C10's `via` for Edit Scan (`other_printings`, replaced on 12/22/2026) and `printing` for one-printing answers (`none`); held answers' records (none, by the coordinator's decision).

## Defaults For Owner To Confirm

1. Offline scans save at once with a Pick Printing badge (Open Questions 1). *Replaced 12/22/2026: the app asks, and the card waits in the list.*
2. A re-read of the same print is saved again (Open Questions 2). *Amended 12/22/2026: not while its question is open.*
3. Scan Defaults offer Print Default, Foil and Etched (Open Questions 4).
4. The Scan Record Limit defaults to 2 GB (Open Questions 5).
5. Answers held under the 0.9 cut-off, and failed answers, keep no scan record: their frames may show something that wasn't a card. Only answers that enter the list keep a record with frames (Decision 14; the coordinator's decision, and the lab's rule).
6. The Bench variant ("Grimoire Bench") is installed from branches for agreement runs and acceptance (Decision 18).
7. Export Scan Records includes the usage log by default, as a second file (Decision 15).
8. A median time to answer over 3.0 s blocks the merge unless you accept it (Open Questions 8).
9. The two scan sounds are plain generated chimes (Decision 16).
10. Scan records live in their own file, `scans.sqlite`, left out of the phone's own backups with their frames, so your collection's file stays small. If that file can't be opened, scanning still works and Settings offers a reset that deletes only the records (Decision 14).

## Owner Approval

The Repository Owner approved the plan on 12/8/2026 on the plan approval page (version 2), with no changes.

- **Open Question 10, the lab's Q1a and Q1b:** decide at the lab's G-measure, with the measured sizes and accuracy. Decision 17's "OpenCV needed" line therefore stays open until then.
- **Open Question 11, a fourth free-signed app:** the default stands: `ios:bench` stops and names the apps; the owner chooses which to remove.
- **Open Question 14, launch tab:** Collection, as change 1 decided. This change leaves `RootTabView`'s launch tab alone.
- **Defaults For Owner To Confirm 1 to 10:** confirmed as written.
- Still open for task 1.4: lab Open Questions 12 and 13, if task 1.3 leaves them open (7 closed on 12/22/2026).

### Amendment, 12/22/2026

The Repository Owner approved version 4 of the agent-office page `ios-scanning-ask-and-learn`. It amends this plan as follows, and the sections above already carry it:

- **The question:** asked on the scanner, with whole-card pictures, every printing by swiping, regular first and no confidence bar for promos (Decisions 23 and 24).
- **The bin and the list:** scans wait in the list until "Add {n} Cards to Collection". This replaces the 12/8/2026 rule that every shown answer is added at once, and the answer panel that stayed on screen (Decisions 12, 13 and 24).
- **Rows:** a pencil and a trash on each line; the pencil opens everything else.
- **Learning:** picks and fixes count in full, unchanged answers count for less once added, and a later fix throws the old answer out (Decision 14).
- **Tracking and the quiz** start with the first scan (Decision 22). The lab imports records with the first release.
- **Guided scans** come right after the first release, as their own change.

The builder of this amendment settled these details, which the page didn't spell out:
- a line whose question is still open stays in the list when the rest are added;
- the app also asks when the recognizer can't tell several printings apart;
- the same card seen again while its question is open isn't listed, and the app says "Same card. Pick its printing first.";
- when a promo has no exact regular twin, the recognizer's best regular printing goes first, or else the newest;
- on a line of several scans, the editor asks which card a new printing is for, with their photos;
- when identical copies stop matching after a fix, none of their scans teach;
- a printing picked in the list still teaches after its card is deleted from the collection;
- offline, a card whose art alone names its printing isn't asked about;
- digital-only printings are never offered;
- a count lowered below a line's scans drops the newest scans, which then teach nothing;
- the quiz side is worked out from the card's id, so it can't differ between phones.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/8/2026) | Independent plan reviewer, via the coordinator | 9 material, 14 minor. Material: (1) the pack contract predated the lab plan's revision 3 to 4: no `stream` group, no `card_score_map`, missing pack checks; (2) the agreement runner couldn't replay the `stream`, `stream_trace` or `offline` sets, and the bar didn't match the lab's G-device; (3) the C10 encoder lacked `print_id`, a nullable `entry`, `changed` and `card_score_raw`, and kept `checked`; (4) held-answer records and (5) the offline rule, settled by the coordinator; (6) OpenCV wasn't the conditional answer to the lab's Q3, and change 1's dependency requirement had no planned delta; (7) the colour conversion wasn't the contract's, and `frame_source` and a Core Image oracle were used; (8) `#if DEBUG` doesn't keep test code out of the owner's Debug installs, and timing gates weren't measured in the owner's configuration; (9) the C10 fixture test came too late and only decoded. Minor: change 1's scan box colours; `scans` optional on `AppModel`; `ShellTests.swift` with no task; the stamp as a build input; record bytes, `VACUUM` and backup exclusion; tiers of groups 10, 11 and 14 and task 8.3; free signing's 3-app limit; Info.plist keys; the Q1 default and C9's name; not-in-catalog records; candidate skipping and "the pack's FLAG"; the time-to-answer source; the empty Collection's sentence; when `card_viewed` is recorded; events through `AppModel.record(_:)` | Revised against the lab plan's revision 4: Decisions 2, 3, 4, 7, 8, 9, 10a, 12, 13, 14 (records in `scans.sqlite`, by-purpose owner block, canonical JSON, `ScanRecordBuilder`), 17 (conditional OpenCV, the planned MODIFIED delta), 18 (replay modes, hooks, signing preflight, optimized Debug timing), 19 and 20; Global Constraints, Pack Checks, Paths, Configuration, DDL; Interfaces; Gates (G-device restated); Risks; Open Questions (5 closed, 2 added); Defaults 5 and 10; the spec, tasks and write set to match. Then synced to the lab plan's revisions 5 and 6 (coordinator messages): the offline path's `printing_calibration` null; `rank` -1 for `search` and `offline_list`, null for `none`; `orb_check`'s gallery side as shipped canvases; strict semantic equality for C10 fixtures (no canonical-JSON encoder); `owner.rank`; C7's offline run path; the card score rounded to 6 decimals before the held test; Pillow filters for every resize and the named JPEG decoder; C8's per-pass stream settings and driver; the stream bar on 111 pooled answers; `orb_check`'s gallery part. Rereview pending |
| Plan 2 (12/8/2026) | Same reviewer, via the coordinator | All nine round-1 fixes hold; `scans.sqlite` and dropping the pack Run Script judged sound. 5 material: (1) a sequencing cycle: tasks 11.4 and 14.4 needed `ios:bench`, the Bench screen and `-O`, and tasks 10.6, 11.3, 12.3 and 13.6 used `GrimoireRecognitionAgreementTests`, all created only in group 16; (2) a pack staged on the Mac changed hook-build UI tests and `BundledPackTests`; (3) Xcode's Test action couldn't compile `GrimoireTests` files that name hook-only types; (4) the symbol check could pass with nothing checked, since Debug code sits in `Grimoire.debug.dylib`; (5) a broken `scans.sqlite` took scanning down, with no refuse-not-erase rule and no reset. 13 minor: `card_score_raw`'s rounding; task 3.2's 0.85 to 1.0 split and answering frames moving the last `t`; explicit `encodeNil`; C7's unstated chroma siting and rounding; the "three files" sentence; `CanonicalJSON` in Paths; change 4's real `GrimoirePortability` ownership; status lines and Q1a/Q1b at the lab's final revision 8; the cap's half-to-even rounding; where `-bench YES` is read; a default for the `AppModel` records parameter; a lab question on trimmed records; where `ios:bench`'s `devicectl` samples live | (1) `Package.swift`'s agreement test target and `-O`, and `ios:bench` with its test, move to group 9 (tasks 9.8, 9.9); the iPhone search timing moves to task 16.5, after the Bench screen; task 11.4 is a simulator timing note. (2) With `uiTesting`, `ScanTab` never opens the bundled pack (`RecognizerSelection`, `PackSource`); task 14.2 opens an injected bundle; the stamp is staged inside `RecognitionPack/`, and `BundledPackTests` checks the bundle against it. (3) Test files naming hook-only types are wrapped whole; UI tests skip from their own compile condition; the Acceptance adds `xcodebuild build-for-testing` without the condition. (4) The Acceptance's exact Debug build command, `nm` over every Mach-O file, and `ScanTab` as the positive control. (5) Records in one backup-excluded `ScanRecords/` folder; `ScanRecordsFolder.open()` refuses a newer or unreadable file and never erases it; `ScanStore` runs without records; Settings' Reset Scan Records deletes only that folder; the migration is `0001_scan_records`; `AppModel` takes `scanRecords: ScanRecordsFolder? = nil`. Minors all applied: Decisions 2, 7, 8, 9, 14, 17, 18 and 21, Paths, DDL, Interfaces, Gates 7 and 9, Risks, Review Focus, Open Questions 10, 12 and 13, Default 10, the spec, tasks and write set. Change 4's Open Question 5 is answered: this change edits neither `GrimoirePortability`'s `Package.swift` nor its shell file. Rereview pending |
| Plan 3 (12/8/2026) | Same reviewer, via the coordinator | All five round-2 fixes verified. 2 material: (1) Gates step 7 still waited on the lab's validator accepting an export, which exists only after group 15; (2) task 15.4's trimmed-record evidence was unreachable, since trimming needs at least 1 GB of records. 5 minor: `ScanSnapshot` lacked the `lastT` that task 3.2 reads; task 9.9 had no `--launch scan` case; task 9.9 didn't pin the display-name suffix's exact argument; task 15.3 didn't test the export disabled without records; task 7.5 didn't say when `answer_fixed`'s `via` is `edit_scan` | (1) Gates step 7 starts group 15 after G-intake-format, task 4.5 and change 4's archive, with task 15.4 then checking an export. (2) The coordinator's decision, option (a): task 15.2's test writes a sample zip with a trimmed record to `.tmp/ios/`, which goes to the lab's validator at task 15.4; the Bench export covers only real, untrimmed records; no new test-hook override; Open Question 13 says so. Minors: `ScanSnapshot.lastT`; task 9.9's `--launch scan` case and the exact ` Bench` argument; task 15.3's disabled-export test; the `via` rule in task 7.5, the Event Table note and the spec. Closed: the coordinator verified the round-3 fixes directly (Gates step 7, the sample zip, `lastT`); no further material findings from round 3 |
| Plan 4 (12/8/2026) | Program zoom-out review of all five changes and the lab plan, via the coordinator | 2 material: (1) `card_score` was typed `double`, which change 1's event grammar (int, number, bool, token) and its contract test reject; (2) the recognizer's text stages used change 3's `TextCase`, which breaks `GrimoireRecognition`'s system-frameworks-only rule and the package graph test. 5 minor: the Scryfall `User-Agent` differed from change 3's; `ScryfallScanFetcher` skipped change 3's transport and the UI-test offline switch with no reason given; the Bench variant also declared the backup document type; the launch tab was decided silently though change 1 left it to the owner; `GrimoirePortability`'s graph now declares GRDB (no reference here needed changing) | (1) `card_score` is `number` in the design's and the spec's event tables. (2) The coordinator's option (a): `Text/LabCase.swift`, the standard library's locale-free case mapping (Python's rule, as the capture app's `Suggest.swift` does), with a test on the lab's token cases; `TextCase` dropped from Decision 7, Interfaces Consumed and task 13.1. Minors: `Grimoire-iOS/<MARKETING_VERSION>`; Decision 10 states why the fetcher keeps its own session and how it honours `NetworkStatus` and `uiTesting`, with a task 14.2 test; `ios:bench` builds without `Grimoire-Info.plist` and sets only the file-sharing keys, checked at task 14.4; Decision 20, the spec and Open Question 14 leave the launch tab to change 1's question, default Collection. Confirmation (coordinator): all fixes hold; two follow-ups from change 3's revisions, applied: Interfaces Consumed lists change 3's new `AppModel.networkStatus`, and Decision 10 and task 6.1 set `AnswerRequest.online` from it per job, with the Offline chip reading the same member; Decision 7 words `LabCase` as Python's rule except Final_Sigma and Unicode version skew, task 13.1 adds a final-sigma case pinned to the lab's computed output (asked at task 1.3 if not yet recorded) and compares `unicodeScalars`, and `LabCase` sits outside change 3's case-table rule by that rule's scope. Closed: no further material findings |
| Plan 5 (12/22/2026, amendment) | Fresh independent reviewer (T3), with the lab plan's revision 9 | 17 material, 12 minor. Material: (1) an add didn't check that the list still matched; (2) Undo's types couldn't restore a line; (3) deleting a fixed copy brought the old answer back; (4) a picked card that was removed still taught; (5) the lab never heard of removals, or of fixes after Clear; (6) fixing one card relabelled a merged line; (7) a fix to one of several identical copies could land on the wrong scan; (8) an old pick could outrank the print added; (9) quiz cards already in the lab's store were still trained on; (10) unchanged answers counted in full in `recalibrate`; (11) a model could ship without the quiz; (12) promos with no exact twin went unasked; (13) a second copy was dropped silently; (14) `refreshFromCollection` needed a synchronous lookup; (15) the list couldn't price its cards; (16) a skipped question couldn't be rebuilt; (17) group 6 needed group 7. All 29 addressed: `labels.json`, `copy_ids` with the `unclear` state, `settleAdd`'s check, the Newest Card switch, three steps for regular-first, the stored question, and groups 4, 6 and 7 reordered. | Rereview of the fixes |
| Plan 6 (12/22/2026, amendment) | Same reviewer | 15 of round 5's 17 closed. 4 material: (1) the copy states overlapped, so three scans could teach one card's fix; (2) Newest Card labelled the wrong scan when an older one was misread; (3) the lab's check could refuse an export whose owner block lagged; (4) digital printings were offered. 11 minor. All addressed: ordered state rules, "Which card?" with the scans' photos, labels winning over the record, paper printings only. | Rereview of the fixes |
| Plan 7 (12/22/2026, amendment) | Same reviewer | Rounds 5 and 6 closed but for one. 1 material: `markMissing` could wipe the waiting list when the catalog can't open. 7 minor. All addressed: the marker is worked out, never stored; an export is refused without a catalog; One Card's and Undo's leftovers; both refresh triggers have tasks. | Rereview of the fixes |
| Plan 8 (12/22/2026, amendment) | Same reviewer | None. 6 minor, all applied as written: the refused export's error, string and tests; no scanning without a catalog; comparisons with scans that teach; the background refresh in `AppModel`; a later lookup for a print the catalog lacked; the Undo rule named everywhere. | Closed: no further material findings |

## Build Record

Empty until the build. The builder records here:
- the lab commit copied from;
- the pack version and its lab gates;
- the dependency decision after G-measure;
- the search time, peak memory, app size and install time;
- the agreement results per set;
- the acceptance session's time to answer (median and 90th percentile);
- each acceptance result.
