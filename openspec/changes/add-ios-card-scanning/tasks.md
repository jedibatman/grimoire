Status: drafted 12/8/2026 from the Repository Owner's iPhone decisions, the iPhone UX design, and the recognition lab's phone recognizer plan (revision 8, final: its plan review is closed); revised after plan review rounds 1 and 2; plan review closed with no further material findings (design, Review Record); approved by the Repository Owner 12/8/2026 (design, Owner Approval).

Rules for every group:
- **Stop and report** when a path, name, value, string or signature you need isn't in the design's Global Constraints and Interfaces, or when the code, a sibling change, or a lab contract differs from the design's Context.
- **Test first.** In every task that names a test, write the failing test and run it to see it fail.
- **Paths.** Swift paths are under `src/ios/`, package paths under `src/ios/Packages/`, and script paths under `scripts/ios/`, unless they start with another top-level folder.
- **Dependencies.** None besides change 1's GRDB, unless task 9.1 adds OpenCV or a runtime by an approved design revision (design, Decision 17).
- **Test hooks.** Code only tests or the Bench use sits in files wrapped whole in `#if GRIMOIRE_TEST_HOOKS` (design, Decision 2). Never use `#if DEBUG` for it: the owner installs Debug builds.
- **Events** are recorded through `AppModel.record(_:)` only, never `EventLog.record`.
- **Never commit:** a recognizer pack file, a golden file, a staged pack, `recognition-pack-stamp.json`, `Local.xcconfig`, a team id, a personal bundle prefix, or a device id.
- **Never write into Grimoire** a local path to the recognition lab, or a link to it. Name lab files by their lab-relative path only.
- **The lab is read-only from here.** Read its files at the pack's `lab_commit`. Never read, open, list, grep or run its sealed generator files or their tests, and run nothing in the lab. Ask the lab's agent for any value the lab must compute.
- **Copied and translated files** open with the provenance comment of design Decision 7.
- **The owner's real data:** never install a branch build over the owner's Grimoire app. Branch builds go on the phone only as the Bench variant (`pnpm ios:bench`). Never touch the `grimoire-app` Compose project.
- **Before each commit:**
  - run `pnpm check:naming`, `pnpm test:scripts` and `pnpm ios:test`;
  - Swift identifiers and strings avoid the naming guard's banned words; this change says "agreement", "copied" and "from the lab";
  - commit the group's code, evidence and ticked tasks together, unsigned.
- **Parts.** Build in the parts and order of design Decision 21 and Gates. Each group has an independent review at its tier before the next starts.

Review tiers:
- **T3:** migrations, persistent data shape, destructive writes, the recognizer's answers, governance;
- **T2:** exported signatures, file formats, event schemas, build scripts, concurrency;
- **T1:** views, copy, documents, assets.

| Group | Tier | Group | Tier |
| --- | --- | --- | --- |
| 2 | T2 | 11 | T3 |
| 3 | T2 | 12 | T3 |
| 4 | T3 | 13 | T3 |
| 5 | T2 | 14 | T3 |
| 6 | T2 | 15 | T2 |
| 7 | T3 | 16 | T3 |
| 8 | T1 (task 8.3 T3) | 17 | T1 |
| 9 | T2 | 18 (whole change) | T3 |
| 10 | T3 | | |

## 1. Plan Approval And The First Claim (Orchestrator)

- [ ] 1.1 Run `pnpm exec openspec validate add-ios-card-scanning --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [ ] 1.2 Independent plan review until no material feedback remains, recorded in the design's Review Record. The reviewer checks:
  - the Interfaces Consumed against changes 1, 3 and 4's designs;
  - the Global Constraints, Pack Checks, the stream rules, the offline path and C10 against the lab's phone recognizer plan at its final revision, `lab/tryit.py`, and the capture app's sources, never the lab's sealed files;
  - the migrations and `scans.sqlite` against change 1's rules;
  - the event table against change 1's payload limits;
  - the spec against the naming guard;
  - the write set against every path these tasks name and against changes 1, 3 and 4's write sets
- [ ] 1.3 Confirm the sync with the lab plan's final revision 8 (its G-device wording, C8's per-pass stream settings and driver, the offline path, C10's comparison rule, Q1a and Q1b), revising the design, spec and tasks where they differ, with a rereview of that revision. Ask the lab the design's lab Open Questions 12 (chroma siting and rounding) and 13 (a trimmed record without `file` keys), and, unless already recorded, Python's output for task 13.1's final-sigma case; record the answers
- [ ] 1.4 The Repository Owner approves the plan and answers the design's Defaults For Owner To Confirm and its owner Open Questions (10, 11, and 14, which is change 1's launch-tab question). Record the date and each answer in the design, and apply any changed answer to the design, the spec, `write-set.json` and these tasks before approval, with a rereview of that revision. Send the design's lab Open Question 7 to the lab (with 12 and 13 if task 1.3 left them open), and record the answers
- [ ] 1.5 Land the change on `main` with `write-set.json` in `planned`
- [ ] 1.6 When change 1 is archived and change 3 is merged into `main` (design, Gates step 2):
  - set `write-set.json` to `building`, with `owned` narrowed to part a: `GrimoireRecognition`'s `Package.swift`, `Sources/GrimoireRecognition/Capture/**`, `Tests/GrimoireRecognitionTests/Capture/**` and `Tests/GrimoireRecognitionTests/Support/**`, plus every other owned path outside `GrimoireRecognition`, including the `GrimoirePortability` `ScanRecords/` paths (change 4 owns only its own folders there);
  - claim with `pnpm change:claim add-ios-card-scanning`;
  - cut `change/add-ios-card-scanning/a` in its own worktree

## 2. Capture Copies

Review tier: T2. Part a.

- [ ] 2.1 `GrimoireRecognitionTests/Capture/FramePacerTests.swift`, copied from the capture app's pacer tests in `app/CaptureCore/Tests/CaptureCoreTests/TryItTests.swift` with a provenance comment; failing first against an empty type. Then copy `FramePacer` into `Sources/GrimoireRecognition/Capture/FramePacer.swift` unchanged
- [ ] 2.2 `GrimoireRecognitionTests/Capture/PreviewMappingTests.swift`, failing first:
  - the copied `.fit` cases;
  - `.fill` on a 393 × 560 view, where frame point (0, 960) maps to x 0 and the frame's top rows fall above the view;
  - a quad maps corner by corner.
  Then `Capture/PreviewMapping.swift`, copied with the `Gravity` addition, and `Capture/ScanTypes.swift` (`Quad`, `Lens`, `FrameMeasure`)
- [ ] 2.3 `GrimoireTests/Scan/CaptureSettingsTests.swift`, failing first: `CaptureSettings.standard` equals the design's Numbers From The Lab (size, format, frame rate, colour space, device order, zoom rule, focus, exposure, stabilization, HDR, 90° rotation). Then `src/ios/Grimoire/Scan/Camera/CaptureSettings.swift`, and `Camera.swift`, `FrameSink.swift` and `CameraPreview.swift`:
  - copied from the capture app's `Camera.swift` with provenance;
  - without the recorder, `LiveCheck` or smoke paths;
  - with the torch toggle and `resizeAspectFill`;
  - with the simulator stub kept for UI tests
- [ ] 2.4 `GrimoireTests/Scan/FramePoolTests.swift`, failing first:
  - a pool of 26 `420v` buffers;
  - copying a buffer gives equal planes;
  - the 27th copy while 26 are held fails without blocking;
  - releasing a segment returns its buffers.
  Then `Scan/Camera/FramePool.swift`
- [ ] 2.5 Evidence: `pnpm ios:test` passes; the simulator's stub camera shows in a hook build of the Scan tab

## 3. Segment Rules And The Recognizer Seam

Review tier: T2. Part a.

- [ ] 3.1 `GrimoireRecognitionTests/Support/ScriptedTrigger.swift` (a `FrameTrigger` driven by a per-frame script) and `Support/StubRecognizer.swift` (a `CardRecognizer` that answers from a script, for tests only)
- [ ] 3.2 `GrimoireRecognitionTests/Capture/ScanSessionTests.swift`, failing first, with each case named after the `lab/tryit.py` `Core` behaviour it pins, under rules gap 0.150, re-arm 5, count 3, fallback 2.0, card minimum 0.9:
  - a segment starts at the first card frame only;
  - `t` values parsed with `Double(_:)` from "1.000000" and "1.150000" don't split a segment (exactly 0.150), and "1.150001" does;
  - C8's pair: "0.85" then "1.0" splits, because the difference is 0.15000000000000002 as a double;
  - 5 no-card frames inside a segment end it with `rearm`, and 4 don't;
  - the trigger firing on frame k answers with `fired_selection`'s frames;
  - with no fire, the frame whose `t` reaches start + 2.0 (within 1e-9) answers with `select`, and so does the 25th frame when frames are 0.05 s apart;
  - while answering, frames return `.none` and are not measured, but still set the session's last `t`, as `Core.frame` does before its answering check (read through the snapshot's `lastT`);
  - delivered scores 0.8999 and 0.77 give `.held` (no record step); 0.9 and 0.9001 give `.shown`; the session compares the answer's already-rounded `cardScore`;
  - while held, the snapshot reports `searching`, no segment starts until 5 no-card frames, and then a card frame starts one;
  - a delivered failure gives `.failed`;
  - a delivery several frames late drops those frames unmeasured;
  - `rearm()` while answering drops the late delivery;
  - with `fire` false the trigger never fires; with `autoRearm` false no-card frames inside a segment never end it; with `fallbackSeconds` infinite and no `capOverride` nothing answers until `forceAnswer()`; with `capOverride` 12 the 12th frame answers;
  - `forceAnswer()` while tracking answers with `select`, and does nothing otherwise;
  - `readyRun` counts consecutive ready frames.
  Then `Capture/ScanSession.swift`, `Capture/SegmentRules.swift`, `Capture/FrameTrigger.swift` and `Capture/Recognizer.swift` (`CardRecognizer`, `AnswerRequest`, `RecognitionAnswer` with `cardScore` and `cardScoreRaw`, `RecognitionFailure`, `GalleryEntry`, `ScoredEntry`, `PrintingSource`, `AnswerDetails`, `FrameImage`, `RGBImage`), with provenance to `lab/tryit.py` `Core`
- [ ] 3.3 `GrimoireRecognitionTests/Capture/SegmentRulesTests.swift`, failing first: the cap is 25 for a fallback of 2.0, 7 for a fallback of 0.25 (2.5 rounds half to even, as Python's `round`), nil for an infinite fallback, and `capOverride` when set; the defaults leave `fire` and `autoRearm` on. (Building rules from a pack's `stream` group is task 9.6)
- [ ] 3.4 `GrimoireTests/Scan/ScanPipelineTests.swift`, failing first, with the stub recognizer and synthetic buffers at 30 a second:
  - about 10 measures a second with `frameInterval` 0.1;
  - one measure in flight;
  - while the session is answering, picks still reach it for their `t`, unmeasured and uncopied;
  - a newer pick replaces a waiting one;
  - a segment's frames are released on `segmentEnded`, on an answer's end, and on pause;
  - results from before a pause are dropped by generation.
  Then `src/ios/Grimoire/Scan/ScanPipeline.swift`, structured after the capture app's `FrameStreamer` with provenance
- [ ] 3.5 Evidence: `pnpm ios:test` passes

## 4. Scan Data

Review tier: T3 (migrations and persistent data shape).

- [ ] 4.1 `GrimoireDataTests/Scans/ScanMigrationTests.swift`, failing first:
  - `0030_scan_list` creates exactly the design's `user.sqlite` DDL, and `ScanRecordsDatabase`'s `0001_scan_records` creates exactly the `scans.sqlite` DDL (compare `sqlite_master`);
  - each `CHECK` refuses its bad value (upper-case id, `owner_action` `checked`, invalid JSON, a `record_bytes` that isn't the JSON's length, a timestamp without milliseconds in `captured_at`, `printing` `guess`, `finish_note` `no_shiny`, `look_alikes` 0);
  - registering `0001`, `0002`, `0010`–`0012` and `0030` in any merge order migrates;
  - `scans.sqlite`'s migrator is not in `UserDatabaseMigrations`.
  Then `Migrations/Migration0030ScanList.swift`, one line in the migration list file (shared; merge `main` first), and `Scans/ScanRecordsDatabase.swift`
- [ ] 4.2 `GrimoireDataTests/Scans/ScanStoreTests.swift`, failing first, with an in-memory user database and `ScanRecordsFolder.temporary()`:
  - `append` writes the list row, the record and the frame files;
  - `list()` is newest first and merges consecutive rows with equal print, finish and condition, not across a different row;
  - a row whose copy was deleted shows its snapshot;
  - a row whose record is gone reads as having none;
  - `setUndoResult`, `recordOwnerAction` (rewrites the owner block; the last change holds) and `clearPickPending`;
  - `startNewList` deletes rows only;
  - `clearRecords` deletes records and files, runs `VACUUM`, nulls the rows' `scan_id`, and leaves rows and copies;
  - `ScanRecordsFolder.open()` marks the folder excluded from backup (read back with `resourceValues`), and `scans.sqlite`, its `-wal` and `-shm`, and `Frames/` all sit inside it;
  - a records file with a migration this build doesn't know throws `newerSchema`, and one that isn't a database throws `unreadable`; in both cases the file is byte-identical afterwards;
  - with records unavailable (the folder path is a regular file), `recordsState` is `.unavailable`, `append` writes the list row with a null `scan_id` and no frame file, `recordOwnerAction` does nothing, and `list()` works;
  - `resetRecords()` deletes only the folder, nulls the list's `scan_id`s, and leaves a ready, empty store;
  - `changes()` yields after each write.
  Then `Scans/ScanRecordsFolder.swift`, `Scans/ScanStore.swift`, `Scans/ScanListRow.swift` and `Scans/ScanRecordRow.swift`
- [ ] 4.3 `GrimoireDataTests/Scans/ScanRecordLimitTests.swift`, failing first:
  - with a limit of 10 MB and three records of 4 MB frames each, appending the third trims the oldest's frames, empties its `file` fields, sets `frames_bytes` to 0, and reports 1 trimmed;
  - record JSON bytes count toward the limit, and when frames are gone and the total is still over, the oldest records are deleted;
  - the 20,001st record deletes the oldest record;
  - `usage()` sums frame and record bytes.
  Then the limit code in `ScanStore`
- [ ] 4.4 `GrimoireDataTests/Scans/ScanRecordBuilderTests.swift`, failing first:
  - `document(...)` writes C10's answer block (front-face entry, mapped `card_score`, `card_score_raw` absent when the map is the identity, null confidences offline, `printing` `online`, `offline_pick` or `none`, candidates in order) and an owner block with action `none`;
  - `applying` writes `fixed` or `picked` with `via`, `changed`, `print_id`, `rank` (the position in the card's full printing list for `other_printings`, -1 for `search` and `offline_list`) and `at`, and a null `entry` for a print outside the gallery; action `none` leaves `rank` null;
  - a different card chosen on an `offline_pick` scan is `fixed`; the answer's own printing chosen from the offline list is `picked` with `changed` false;
  - a second change replaces the first;
  - nil values of C10's nullable keys (`printing_confidence`, `printing_unsure`, `fire_frame`, and the owner block's `entry`, `via`, `rank` and `at`) encode as explicit `null` through `encodeNil`, never as absent keys, while `card_score_raw` under the identity map is absent;
  - `GrimoireDataTests/Scans/JSONSemanticEqualityTests.swift`: null differs from absent, `1` equals `1.0`, `"1"` differs from `1`, and key order doesn't matter.
  Then `Scans/ScanRecordDocument.swift` and `Scans/ScanRecordBuilder.swift`, and `JSONSemanticEquality` in the test target
- [ ] 4.5 **The lab's C10 fixtures** (once the lab's M5.S1 has written them): copy them from its `app/contract/phone-scans/` into `GrimoireDataTests/Scans/Fixtures/`, with a provenance note (they're synthetic). `GrimoireDataTests/Scans/ScanRecordFixtureTests.swift`, failing first: for each fixture, a small scenario reader maps `scenario.json`'s answer and owner steps onto `ScanRecordBuilder` calls, and the result equals `scan.json` by `JSONSemanticEquality`, naming the first differing path; a step it can't map fails, naming the step. If the fixtures don't exist when part a's review closes, this task stays open and must pass before group 15 and before G-intake-format
- [ ] 4.6 `src/ios/Grimoire/AppModel.swift` (shared; merge `main` first) gains `scans: ScanStore?` and the `init` parameter `scanRecords: ScanRecordsFolder? = nil` (nil: `.temporary()` when `uiTesting`, else `.applicationSupport`), so `GrimoireApp.swift` doesn't change; `scans` is nil only when the user database can't open. Test in `GrimoireTests/Scan/AppModelScansTests.swift`, failing first: a model's `scans` lists the rows its user database holds; a records folder that can't open leaves `scans` present with `recordsState` `.unavailable` and the collection usable; a failing user database gives nil; with `uiTesting` and no folder given, the store's folder is under the temporary directory
- [ ] 4.7 Evidence: `pnpm ios:test` passes; record the `GrimoireDataTests` counts in the design's Build Record

## 5. Scan Events

Review tier: T2.

- [ ] 5.1 `GrimoireEventsTests/ScanEventsTests.swift`, failing first: each of the twelve events encodes its name and exactly the Event Table's payload keys and tokens; a `rank` of -1 encodes; no event has a `String` payload. Then `GrimoireEvents/ScanEvents.swift`, each struct with its `// payload:` comment
- [ ] 5.2 Evidence: `node --test scripts/ios/event-contract.test.mjs` passes with this change's spec table, and fails against a temporary copy of the spec with `scan_list_cleared` removed

## 6. The Scan Tab Against The Stub

Review tier: T2. Part a.

- [ ] 6.1 `GrimoireTests/Scan/ScanModelTests.swift`, failing first, with the stub recognizer, an in-memory user database, records database and usage event log, and change 3's services:
  - state flow Starting, Searching, Tracking (box fill thirds from `readyRun`), Reading, Answer, Failed (2 s), Held (panel unchanged, no feedback, no record);
  - Not It? and Edit Scan disabled while reading;
  - the panel stays after the card leaves;
  - Undo shows the next newest scan;
  - the distance hints at 29%, 31%, 84% and 86% of the frame height and for a clipped corner, hidden once ready;
  - the Offline chip reads `appModel.networkStatus`, and each answer job's `AnswerRequest.online` is `networkStatus.isAvailable` read when the job is sent (a `FixedNetworkStatus` flipped between two jobs gives `true` then `false`);
  - `scan_started` on the first frame, and `scan_unavailable` for `camera_denied`, both through `AppModel.record(_:)`;
  - with `appModel.scans` nil, the collection-unavailable message shows and the camera doesn't start;
  - with `recordsState` `.unavailable`, a shown answer still saves its copy and list row, and writes no record.
  Then `Scan/ScanModel.swift`, structured after the capture app's `TryItModel` with provenance
- [ ] 6.2 `Scan/ScanTab.swift`, `Scan/ScannerView.swift`, `Scan/AnswerPanel.swift`, `Scan/ScanChips.swift`, `Scan/ScanHints.swift` and `Scan/ScanStrings.swift`:
  - the strings of App Strings;
  - the dark appearance;
  - the box in `Color.grimoire.scanBoxTracking` and `Color.grimoire.scanBoxReady`;
  - the full-bleed preview with `PreviewMapping(.fill)`;
  - the flashlight;
  - the Camera Access Is Off panel with Open Settings, and the Camera Unavailable and Scanning Unavailable panels with Details;
  - the panel's and rows' thumbnails open change 3's card detail and record `card_viewed` with source `scan`;
  - the accessibility of the spec's "Scan Tab Accessibility"
- [ ] 6.3 Shared files (merge `main` first):
  - `Shell/RootTabView.swift`: the Scan tab shows `ScanTab`; the camera runs only while it shows and the scene is active;
  - `Collection/CollectionEmptyState.swift`: the filled action "Scan Cards" selects the Scan tab, and the message becomes "Scan cards, add them from Search, or import a backup or a ManaBox export." (after change 4 is on `main`; before that, only the action changes);
  - `GrimoireUITests/ShellTests.swift`: the Scan placeholder assertion becomes one for Scanning Unavailable (UI tests never open a pack, even when one is staged), and the expected event count for selecting the Scan tab rises by the one `scan_unavailable`; the cold-launch count is unchanged
- [ ] 6.4 Test hooks:
  - `Shared.xcconfig` (shared) gains `GRIMOIRE_TEST_HOOKS_CONDITION` and `SWIFT_ACTIVE_COMPILATION_CONDITIONS` from the Configuration table; `scripts/ios/ios-test.mjs` (change 1's, shared) passes `GRIMOIRE_TEST_HOOKS_CONDITION=GRIMOIRE_TEST_HOOKS`, with its test updated;
  - `Scan/Hooks/ScriptedRecognizer.swift` and `Scan/Hooks/ScanScripts.swift`, whole files inside `#if GRIMOIRE_TEST_HOOKS`;
  - `Scan/RecognizerSelection.swift` and `Scan/PackSource.swift`: the scripted recognizer is chosen only inside `#if GRIMOIRE_TEST_HOOKS`, only when `appModel.uiTesting` is true, and only then is `GRIMOIRE_SCAN_SCRIPT` read; when `uiTesting` is true the bundled pack is never opened, and with no script (or no hooks) the choice is Scanning Unavailable with `pack_missing`;
  - any `GrimoireTests` file that names a hook-only type is wrapped whole in `#if GRIMOIRE_TEST_HOOKS`.
  Test in `GrimoireTests/Scan/RecognizerSelectionTests.swift`, failing first, naming no hook-only type: with `uiTesting` false, the choice is the bundled pack and no script is read; with `uiTesting` true and no script, the choice is unavailable with `pack_missing` and a spy `PackSource` is never opened. The scripted case sits in `GrimoireTests/Scan/ScriptedSelectionTests.swift`, wrapped whole
- [ ] 6.5 `GrimoireUITests/Scan/ScanTabTests.swift`, failing first:
  - with no script, the Scan tab shows "Scanning Unavailable";
  - with the script `one-answer`, the panel shows the scripted card and the handle reads `Scan List · 1 Cards · {total}`;
  - with `held-answer`, nothing is shown;
  - Scan Cards on the empty Collection selects the Scan tab;
  - the scripted cases decide from the UI test target's own compile condition, and without `GRIMOIRE_TEST_HOOKS` throw `XCTSkip("Run through pnpm ios:test")`
- [ ] 6.6 Evidence: `pnpm ios:test` passes; simulator screenshots of each state, attached to the review (not committed)

## 7. Saving, Fixing, And The Scan List

Review tier: T3 (writes and deletes copies).

- [ ] 7.1 `GrimoireTests/Scan/ScanSaverTests.swift`, failing first, with a fixture catalog and change 3's `CollectionService`:
  - a shown answer adds one copy with source `scan`, the defaults' condition and notes, and `.printDefault`;
  - Foil on a print without foil saves the default and the note `no_foil`;
  - the same print as the previous saved scan sets `repeat`;
  - a look-alike answer saves `entries[0]` with `look_alikes` n;
  - an `offline_pick` answer sets `pick_pending`;
  - `printing_unsure` follows the answer;
  - `copy_added` and `answer_shown` payloads, with the mapped `card_score`;
  - online, `refresh(printIDs:trigger: .view)` is called once;
  - a list-write failure after the add keeps the copy and the panel.
  Then `Scan/ScanSaver.swift`
- [ ] 7.2 `GrimoireTests/Scan/NotInCatalogTests.swift`, failing first: an answer whose print the catalog lacks adds nothing, shows "Print not in this catalog", records `answer_failed` `not_in_catalog` and no `answer_shown`, and holds the chosen JPEGs in memory; a Not It? pick then adds the copy, a list row, and a record with `fixed`, `changed` true and the picked `print_id`, and records `answer_fixed`; a new shown answer first drops the pending one with no record. Then the pending-answer code in `ScanModel`
- [ ] 7.3 `GrimoireTests/Scan/ScanRecordWriterTests.swift`, failing first:
  - the record, built through `ScanRecordBuilder`, holds the segment's frames with measures and only the chosen frames' JPEGs (at most 3);
  - the JPEGs are 1080 × 1920, orientation 1, quality 0.9, and have no EXIF or GPS dictionary (read back with ImageIO);
  - held and failed answers write nothing.
  Then `Scan/ScanRecordWriter.swift`
- [ ] 7.4 `GrimoireTests/Scan/ScanUndoTests.swift`, failing first:
  - panel Undo and row Undo call `undoAdd` with the row's newest copy;
  - the three results show "Removed", "Kept: changed since it was added" and "Already removed";
  - change 3's `undo` event is recorded with source `scan`;
  - the panel moves to the next newest scan;
  - the record's owner block is unchanged;
  - a copy deleted by change 4's replace import shows "Already removed".
  Then the Undo code in `ScanModel`
- [ ] 7.5 `GrimoireTests/Scan/ScanFixTests.swift`, failing first:
  - Not It? lists up to 3 candidates (none already shown), or a group's others under "The Others That Look Alike";
  - Name and Set And Number search use `CatalogSearch` and show at most 40;
  - a pick keeps an offered finish and else takes the default;
  - on a decided answer, a pick from the card's printings (Not It?'s lists or Edit Scan's full list) records `fixed` via `other_printings`, and a search pick `fixed` via `search`, each with `changed`, `print_id`, the gallery `entry` or null, and `rank` (the position in Edit Scan's full list, or -1); `answer_fixed` is recorded with `same_card` and `via` `other_printings` for Not It?'s Other Printings or look-alike list, `search` for Not It?'s search, and `edit_scan` for Edit Scan's printing list (whose record still says `other_printings`);
  - on an `offline_pick` scan, Edit Scan shows "Pick From These" (at most 6) first; a pick from it records `picked` via `offline_list` (the top gives `changed` false), and a same-card pick from the full list or search records `picked` via `other_printings` or `search`; `printing_picked_offline` records `from_short_list` and `rank`, and the badge clears;
  - on an `offline_pick` scan, choosing a different card records `fixed`;
  - Edit Scan's printing list is newest first with the current one marked;
  - Save changes that copy only, through `updateCopy`;
  - Remove Copy confirms, then calls `deleteCopy`;
  - frames pause while a sheet is open and the session re-arms on close.
  Then `Scan/NotItSheet.swift` and `Scan/EditScanSheet.swift` (structured after the capture app's `TryItViews` Not it? sheet, with provenance)
- [ ] 7.6 `GrimoireTests/Scan/ScanListTests.swift`, failing first:
  - totals sum change 3's valuations;
  - `×n` merging;
  - swipe actions named with the card;
  - Start New List keeps copies and records and records `scan_list_cleared`;
  - the empty state.
  Then `Scan/ScanListSheet.swift`
- [ ] 7.7 `GrimoireTests/Scan/ScanDefaultsTests.swift`, failing first:
  - the defaults persist in `UserDefaults` and apply only to later scans;
  - the chips' text;
  - `scan_defaults_changed` only when something changed.
  Then `Scan/ScanDefaultsSheet.swift` and `Scan/ScanDefaults.swift`
- [ ] 7.8 `GrimoireUITests/Scan/ScanListTests.swift`, failing first:
  - the script `three-same` gives one row `×3` and three copies on the Collection tab;
  - swipe Undo shows "Removed";
  - Not It? with a search pick changes the row;
  - the script `offline-decision` shows Pick Printing, and Edit Scan's first short-list pick clears it
- [ ] 7.9 Evidence: `pnpm ios:test` passes

## 8. Feedback And Settings

Review tier: T1, except task 8.3 at T3 (it deletes records).

- [ ] 8.1 `scripts/ios/make-chimes.test.mjs`, failing first:
  - the two WAVs are 44.1 kHz 16-bit mono, 120 ms long;
  - their peaks are near 880 Hz and 1,320 Hz;
  - a second run writes byte-identical files.
  Then `scripts/ios/make-chimes.mjs`, and commit `src/ios/Grimoire/Resources/Sounds/scan-added.wav` and `scan-repeat.wav`
- [ ] 8.2 `GrimoireTests/Scan/ScanFeedbackTests.swift`, failing first:
  - added, repeat and undo map to the design's haptic and sound;
  - the toggles off silence each;
  - the audio session category is `.ambient`.
  Then `Scan/ScanFeedback.swift`
- [ ] 8.3 `Settings/ScanningSection.swift` (Scan Defaults, Scan Sound, Scan Haptics) and `Settings/ScanRecordsSection.swift` ("{n} scans, {size} of {limit}" with frames and record bytes together, Scan Record Limit, Clear Scan Records with its confirmation, recording `scan_records_cleared`); `Settings/SettingsView.swift` (shared; merge `main` first) lists both. With `recordsState` `.unavailable`, the section shows "Scan records unavailable" with Details and Reset Scan Records with its confirmation (App Strings). Test in `GrimoireTests/Scan/ScanRecordsSectionTests.swift`, failing first: changing the limit trims at once and records `scan_frames_trimmed`; Clear deletes records and frames and compacts `scans.sqlite`; Cancel keeps everything; with records unavailable, the row shows, Cancel keeps the file, and a confirmed reset calls `resetRecords()` and leaves the collection and the list's rows
- [ ] 8.4 Evidence: `pnpm ios:test` and `pnpm test:scripts` pass; part a's whole-part review at T2 (T3 for groups 4 and 7 and task 8.3) before group 9

## 9. Lab Gates, Pack Checks And Staging

Review tier: T2. Part b. Nothing in groups 9 to 14 starts before 9.1 and 9.2.

- [ ] 9.1 **The lab's G-measure** has passed. Read its readout:
  - record in the design the parts table, the "OpenCV needed" line, the pack's size estimate, and the phone timing estimate;
  - update Global Constraints by revision where values changed;
  - apply Decision 17: with "OpenCV needed: yes" (or an ONNX need), stop, write the design revision (the pinned version, build source, checksum, licence and size, the MODIFIED delta to change 1's "Native iPhone App Project", and the "Recognition Dependencies" yes branch), and get the T3 review and the owner's approval before going on
- [ ] 9.2 **The lab's G-contract and G-pack** have passed for a named pack version:
  - check Decision 4, the `stream` group, the offline path and C10 against the lab's final contracts and schemas, and revise the design where they differ;
  - widen `owned` to part b's paths with `pnpm change:claim add-ios-card-scanning`;
  - cut `change/add-ios-card-scanning/b` from a
- [ ] 9.3 `scripts/ios/fixtures/recognition-pack/` holds a builder for a synthetic pack: 8 gallery rows of random unit fp16 fingerprints, a `rows.sqlite` with invented ids and names, a settings file with every required key (including `stream` and an identity `card_score_map`), model folders with placeholder files, and a manifest with real hashes, `exemplars` false and `pillow` 13.0.0, all in a temporary folder. `scripts/ios/recognition-pack.test.mjs`, failing first:
  - a good pack stages and writes the stamp;
  - a second run prints "Recognition pack is up to date.";
  - each staging row of Pack Checks fails with its message and exit 1 when broken, including a missing `stream` key, an unknown `colour`, a non-monotone map, `exemplars` true, an unknown filter, and an `opencv` that differs from the lock's;
  - a lock mismatch exits 3, and `--update-lock` writes the lock;
  - `golden/` is never staged;
  - no pack configured exits 2;
  - `Local.xcconfig` parsing reads `GRIMOIRE_RECOGNITION_ASSETS_DIR`;
  - `--no-compile` skips `coremlcompiler`.
  Then `scripts/ios/recognition-pack.mjs`, and `package.json` gains `ios:pack` (shared; merge `main` first)
- [ ] 9.4 `src/ios/Build/.gitignore` (shared) and `src/ios/Build/RecognitionPack/README.md` ("Staged by pnpm ios:pack. Never commit pack files."). `git check-ignore` shows a staged model and the stamp ignored, and the README tracked
- [ ] 9.5 `src/ios/Grimoire.xcodeproj` (shared): the folder reference `Build/RecognitionPack` in Copy Bundle Resources, and no Run Script for the pack (design, Decision 3). `src/ios/Config/Shared.xcconfig` (shared): the camera usage description and bundle id keys of the Configuration table. `GrimoireTests/Scan/BundledPackTests.swift` asserts only the state the bundled stamp reports: with `RecognitionPack/recognition-pack-stamp.json` in the bundle, `manifest.json` is there with the stamp's version; with no stamp, `RecognitionPack/` holds only `README.md`. It passes with a pack staged and without one
- [ ] 9.6 `GrimoireRecognitionTests/Support/SyntheticPack.swift` (the same synthetic pack, in Swift) and `GrimoireRecognitionTests/Pack/RecognitionPackTests.swift`, failing first:
  - a good synthetic pack opens with the matching lock;
  - each launch-time check of Pack Checks throws its `PackError` (including `streamSettings`, `unsupportedColour`, `scoreMapNotMonotone`, `exemplarsPresent`, `unsupportedFilter`, `visionRevisionUnavailable` and `opencvMismatch`);
  - a stale bundled pack (lock mismatch) throws `lockMismatch`, whose Details end "Run pnpm ios:pack, then rebuild.";
  - a pack with A3 on and no `orb/` throws `needsNetworkToNameCard`;
  - an unknown printing part throws `unsupportedStage` naming it;
  - `SegmentRules(stream:cardMin:)` takes every value from the group;
  - `CardScoreMap`: identity returns its input; a two-segment map interpolates and clamps at both ends.
  Then `Pack/PackManifest.swift`, `Pack/PackSettings.swift` (with `StreamSettings` and `CardScoreMap`), `Pack/PackLock.swift`, `Pack/RecognitionPack.swift` and `Pack/GalleryRows.swift` (SQLite3, `immutable=1`)
- [ ] 9.7 `pnpm ios:pack --update-lock` on the handed-over pack; commit `src/ios/Grimoire/Resources/recognition-pack.lock.json` with `agreement` `pending`. Record in the Build Record:
  - the pack version, the lab commit, and the staging time;
  - the bundle size;
  - the count of gallery prints missing from the catalog
- [ ] 9.8 `GrimoireRecognition`'s `Package.swift` gains the `GrimoireRecognitionAgreementTests` target (outside `Grimoire.xctestplan`) and `-O` for `GrimoireRecognition` in its debug configuration (`.unsafeFlags(["-O"], .when(configuration: .debug))`). The target starts with `GrimoireRecognitionAgreementTests/Support/GoldenEnvironment.swift`, which reads `GRIMOIRE_GOLDEN_DIR`, `GRIMOIRE_PACK_DIR` and `GRIMOIRE_AGREEMENT_OUT` and skips each test when they're unset. `pnpm ios:test` still runs none of it
- [ ] 9.9 `scripts/ios/ios-bench.test.mjs`, failing first, with `devicectl` output samples inlined in the test file:
  - refuses on non-macOS;
  - the build passes `GRIMOIRE_TEST_HOOKS_CONDITION=GRIMOIRE_TEST_HOOKS`, `GRIMOIRE_BUNDLE_ID_SUFFIX=.bench`, `GRIMOIRE_DISPLAY_NAME_SUFFIX= Bench`, `INFOPLIST_FILE=` (empty), `INFOPLIST_KEY_UIFileSharingEnabled=YES`, `INFOPLIST_KEY_LSSupportsOpeningDocumentsInPlace=YES` and `-allowProvisioningUpdates`, with derived data in `.tmp/ios/DerivedData-bench`; the test asserts the exact argument array, so the display-name argument is the single element `GRIMOIRE_DISPLAY_NAME_SUFFIX= Bench` (a leading space, no quote marks), passed without a shell;
  - device choice from a `devicectl` list sample;
  - the preflight, from a `devicectl device info apps` sample, stops with exit 2 and names the apps when installing would make a fourth free-signed app, and passes when the Bench is already installed;
  - `--launch bench` passes `-bench YES`, and `--launch scan` launches with no `-bench` argument;
  - no device exits 2.
  Then `scripts/ios/ios-bench.mjs` and `package.json`'s `ios:bench` (shared; merge `main` first)
- [ ] 9.10 Evidence: `pnpm test:scripts` and `pnpm ios:test` pass; a hook build with a pack staged before a lock update shows Scanning Unavailable with Details naming the lock mismatch (through `ScanTabPackTests`' injected bundle once task 14.2 lands; until then, by opening the staged folder with `RecognitionPack` in a package test)

## 10. Colour, Image Operations, Detection, And Trigger

Review tier: T3 (the recognizer's answers).

- [ ] 10.1 Ask the lab's agent for reference values on committed synthetic arrays, recorded with the lab commit in the Build Record:
  - the `420v` to RGB conversion of C7's conventions, on synthetic Y and CbCr planes;
  - `INTER_AREA` resizing;
  - the Gaussian kernel and blur at sigma 1;
  - `warpPerspective` (bilinear, the lab's border rule);
  - the 3 × 3 Laplacian variance;
  - every Pillow filter C7 names (at least `pillow_bilinear_antialias` to 224 × 308 and `pillow_bicubic_antialias` to 488 × 680), at Pillow 13.0.0;
  - the decoded pixels of a few committed synthetic JPEGs, through the decoder C7 names (if ImageIO misses them by more than 1 level, stop: Decision 17's gate decides the decoder);
  - `trigger_sharpness`.
  Store them as Swift constants in `GrimoireRecognitionTests/Fixtures/LabImageValues.swift`. Copy the capture app's `TriggerMeasure` fixtures if M1.S0.T2 committed them
- [ ] 10.2 `GrimoireRecognitionTests/Image/` (`PixelConvertTests.swift`, `ResizeAreaTests.swift`, `PillowResizeTests.swift`, `BlurTests.swift`, `WarpTests.swift`, `LaplacianTests.swift`), failing first: each within the tolerance `tolerances.json` gives its consumer, else 1 level (8-bit) or 1e-4 (float), against task 10.1's values only. Then `Image/PixelConvert.swift`, `Image/Resize.swift`, `Image/PillowResize.swift`, `Image/Blur.swift`, `Image/Warp.swift` and `Image/Laplacian.swift`
- [ ] 10.3 `GrimoireRecognitionTests/Detect/TriggerMeasureTests.swift`, failing first: the lab's `trigger_sharpness` values within 0.1%. Then `Detect/TriggerMeasure.swift`, copied from the capture app's `TriggerMeasure.swift` with provenance (or translated from `lab/select.py` if M1.S0 did not land it)
- [ ] 10.4 `GrimoireRecognitionTests/Detect/LabTriggerTests.swift`, failing first: on committed synthetic measure sequences with the lab's computed answers, `ready`, `fire`, `select` and `fired_selection` equal `lab/select.py`'s. Then `Detect/LabTrigger.swift`
- [ ] 10.5 `GrimoireRecognitionTests/Detect/CornerDetectorTests.swift`, failing first:
  - input preparation (size, layout, normalization) from a synthetic frame matches the manifest's model input;
  - decoding a fixed model output gives the lab's quad in corner order;
  - the threshold and fallback order follow the settings.
  Then `Detect/CornerDetector.swift`, `Detect/ContourFallback.swift` (only the fallbacks the pack's settings use) and `Recognizer/ModelRunner.swift`
- [ ] 10.6 Local-only, in `GrimoireRecognitionAgreementTests/StageDetectTests.swift`: on the first 50 `tune800` queries of the golden set, quads within `tolerances.json` and measures within 1%. The target exists from task 9.8. Run with `pnpm ios:agreement` once group 16's script exists; until then, by `xcodebuild` in the package folder with the `TEST_RUNNER_` variables of Decision 18
- [ ] 10.7 Evidence: `pnpm ios:test` passes; the stage check's numbers in the Build Record

## 11. Embedding And Search

Review tier: T3.

- [ ] 11.1 `GrimoireRecognitionTests/Search/FingerprintIndexTests.swift`, failing first, on synthetic fp16 files of 8,191, 8,192, 8,193 and 20,000 rows:
  - the top 20 equal a brute-force Double computation;
  - ties go to the lower row;
  - a file of the wrong size throws;
  - the file is mapped, not read.
  Then `Search/FingerprintIndex.swift`
- [ ] 11.2 `GrimoireRecognitionTests/Embed/EmbedderTests.swift`, failing first: the 224 × 308 inputs (through `pillow_bilinear_antialias`) and two orientations built from a synthetic warp match the manifest's input description; the head's output is normalized. Then `Embed/Embedder.swift` and `Card/Retrieve.swift`, translated from `lab/embed.py`, `lab/head.py` and `lab/recognize.py` `retrieve` with provenance
- [ ] 11.3 Local-only `GrimoireRecognitionAgreementTests/StageRetrieveTests.swift`: on 50 golden queries, the top 20 and cosines within tolerance, and A2's entry equal
- [ ] 11.4 Local-only `GrimoireRecognitionAgreementTests/SearchTimingTests.swift`: the search's median and 90th percentile over 200 synthetic queries on a 112,250-row file in the simulator, recorded in the Build Record as information only. The 30 ms gate is measured on the iPhone in task 16.5

## 12. Card Stages

Review tier: T3 (the recognizer's answers).

- [ ] 12.1 When the pack ships `orb/` (so OpenCV is linked, by task 9.1's revision): `GrimoireRecognitionTests/Card/GeometricCheckTests.swift`, failing first:
  - on lab-computed synthetic keypoint sets, matches and inliers equal the lab's within ±2 (the golden tolerance);
  - score = cosine + 0.004 × inliers;
  - the linked OpenCV's version string equals the lock's.
  Then `Card/GeometricCheck.swift`. When it doesn't ship, `RecognitionPackTests` keeps the refusal of A3 without `orb/`
- [ ] 12.2 `GrimoireRecognitionTests/Card/CardDecisionTests.swift` and `Card/ConfidenceTests.swift`, failing first, on synthetic inputs with the lab's computed outputs:
  - the cluster, candidates and decision flag;
  - the raw card score, then `card_score_map` applied and the result rounded to 6 decimals as Python's `round(x, 6)` does: `cardScore` that value, `cardScoreRaw` nil under the identity and set otherwise;
  - back faces map to `:0`, with repeats dropped keeping the first;
  - `candidates` (up to 3, by `printing_scores`, ties in `cands` order, skipping every entry in `entries`, as `c5_answer` does);
  - `printing_unsure` when `printing_confidence` is under the pack's `FLAG`.
  Then `Card/CardDecision.swift` and `Card/Confidence.swift`, translated with provenance
- [ ] 12.3 Local-only `GrimoireRecognitionAgreementTests/StageCardTests.swift`: on 100 golden queries, A4's cluster equals the golden's on every query, or each difference is traced in the Build Record

## 13. Printing And Text Check

Review tier: T3.

- [ ] 13.1 `GrimoireRecognitionTests/Text/TextReadTests.swift`, copied from the capture app's `SuggestTests.swift` token and printing-read cases with provenance; failing first. Then `Text/TextRead.swift` (with `Printed`), copied from `Suggest.swift`; any upper- or lower-casing uses `Text/LabCase.swift` (design, Decision 7), never change 3's `TextCase` or Foundation's locale-aware functions. `GrimoireRecognitionTests/Text/LabCaseTests.swift`, failing first: the lab's token cases from `SuggestTests.swift` and `lab/textread.py`'s set-code and number inputs give the Python results the lab computes, `ß` upper-cases to `SS`, and a final-sigma case (`ΟΔΟΣ` lower-cased) is pinned to the lab's computed Python output: `LabCase` must match it, or, if it can't, the test asserts and names the difference, which Decision 7 accepts for OCR tokens. Every comparison is on `unicodeScalars`, not `String` `==`
- [ ] 13.2 `GrimoireRecognitionTests/Text/TextCheckRequestTests.swift`, failing first:
  - the request is accurate, with `["en-US"]` and no language correction;
  - `minimumTextHeight` equals a new request's default;
  - the revision is the pack's;
  - a pack naming a revision the OS lacks is refused;
  - a source scan of `GrimoireRecognition` finds no `0.004`.
  Then `Text/TextCheck.swift` (bands cut as `lab/textread.py` does), with provenance to `tools/vision_text.swift`
- [ ] 13.3 `GrimoireRecognitionTests/Printing/ScryfallScanFetcherTests.swift`, failing first, with a `URLProtocol` stub:
  - at most 4 requests at once;
  - `User-Agent: Grimoire-iOS/<appVersion>` and `Accept: image/jpeg`, and no cookie;
  - a 3 s request timeout and a 4 s overall deadline, giving outcome `timeout`;
  - a cache hit makes no request;
  - least-recently-used eviction at 200 MB, with a small injected cap;
  - a SHA-256 mismatch is counted and the bytes used;
  - a 41-scan plan gives `too_many` without a request;
  - only the row's `scan_url` is ever requested.
  Then `Printing/ScanSource.swift`, `Printing/ScryfallScanFetcher.swift` and `Printing/ScanCache.swift`, with provenance to the capture app's `CardImages.swift` request rules
- [ ] 13.4 `GrimoireRecognitionTests/Printing/PrintingStageTests.swift`, failing first, on synthetic inputs with lab-computed outputs for each online part the pack's settings enable (refit, templates, number read when kept, the attribute reader, through `pillow_bicubic_antialias` crops). Then `Printing/PrintingStage.swift` and one file per part, translated with provenance
- [ ] 13.5 `GrimoireRecognitionTests/Printing/OfflinePathTests.swift`, failing first, on synthetic inputs with lab-computed outputs: C7's offline run path (the refit off, `printing_parts` `reader` and `printing_calibration` null: no refit, no templates, no number read, no calibration call, checked with a spy; the orientation from retrieval's best; then the text check, `a5_text`) gives the lab's reader scores and text read; then the pick list ranks by the printed set and number read, then the reader's score, then A4's order, cut to 6, as front faces; a single-printing cluster gives `printing` `none` and no list; a decision cluster gives `offline_pick`, the list's first as `entries[0]`, and nil confidences. Then `Printing/OfflinePath.swift` and `Printing/OfflinePickList.swift`, synced to the lab's final offline path (task 1.3)
- [ ] 13.6 Local-only `GrimoireRecognitionAgreementTests/StagePrintingTests.swift`: on 100 golden decision queries with golden scans, `printing_scores` within tolerance and the printing equal; on 100 `offline` queries, the pick list equal in order. Trace each difference in the Build Record

## 14. The Production Recognizer In The Scan Tab

Review tier: T3.

- [ ] 14.1 `GrimoireRecognitionTests/Recognizer/ProductionRecognizerTests.swift`, failing first, with the synthetic pack and model fakes behind `ModelRunner`:
  - `measure` converts `420v` through `PixelConvert` and `answer` runs the stage plan in order;
  - `online` false runs the offline path and never calls the scan source;
  - stage times fill `AnswerDetails`;
  - a stage error gives `RecognitionFailure` naming the stage.
  Then `Recognizer/ProductionRecognizer.swift`
- [ ] 14.2 When `RecognizerSelection` chooses the bundled pack, `ScanTab` opens it and the lock through `PackSource` at first show, off the main actor, builds `SegmentRules(stream:cardMin:)`, sets the pacer's interval from `stream.frame_interval`, and builds `ProductionRecognizer` with `ScryfallScanFetcher`. `ScanTab` shows Scanning Unavailable on `PackError`. `GrimoireTests/Scan/ScanTabPackTests.swift`, failing first, with a `PackSource` over a test bundle the test writes (never the app bundle): the synthetic pack opens and the scanner starts; no pack records `pack_missing`; a lock mismatch and a pack without `stream` record `pack_refused`, each with Details naming the error; with `uiTesting` no `ScryfallScanFetcher` is built; with change 3's `FixedNetworkStatus(available: false)` the answer runs offline and the fetcher's stub sees no request
- [ ] 14.3 `printing_fetch_done` from `AnswerDetails`. `ms_to_answer` from the segment's first frame's host time to the panel's appearance. Test in `GrimoireTests/Scan/AnswerTimingTests.swift`, failing first, with an injected clock
- [ ] 14.4 Evidence: `pnpm ios:test` passes; the Bench variant (`pnpm ios:bench --launch scan`, from task 9.9, Debug with `GrimoireRecognition` optimized by task 9.8) scans 5 cards online and 5 offline. `plutil` on the built Bench's Info.plist finds `UIFileSharingEnabled` and `LSSupportsOpeningDocumentsInPlace` true and no `UTExportedTypeDeclarations` or `CFBundleDocumentTypes`. Record the results and each time to answer in the Build Record

## 15. Scan Record Export

Review tier: T2. Part c: starts after the lab's G-intake-format, task 4.5 passing, and change 4 archived.

- [ ] 15.0 Check that change 4 is archived on `main` (group 15 edits its `LabExportRows.swift`), then merge `main` into the build branch. The `ScanRecords/` paths are already in part a's claim (change 4 owns only its own `GrimoirePortability` folders), and this group edits neither `GrimoirePortability`'s `Package.swift` nor its shell file
- [ ] 15.1 `GrimoirePortabilityTests/ScanRecords/ZipWriterTests.swift`, failing first:
  - entries are stored, with correct CRC-32 and sizes;
  - the archive opens with `/usr/bin/unzip -t` on the simulator host (or a Swift reader in the test);
  - with `zip64Threshold` lowered to 1,000 bytes, the ZIP64 records appear and the archive still lists.
  Then `ScanRecords/ZipWriter.swift`
- [ ] 15.2 `GrimoirePortabilityTests/ScanRecords/ScanRecordExportTests.swift`, failing first:
  - the layout `export.json`, `scans/<uuid>/scan.json` (the stored bytes), `scans/<uuid>/frames/<seq>.jpg`;
  - `count`;
  - trimmed records export without frames, their frame entries without `file` keys;
  - a sample test builds a small store with one untrimmed and one trimmed record, exports it, and writes the zip to `.tmp/ios/scan-records-sample/grimoire-scans-sample.zip` (found from `#filePath`, ignored by Git) for task 15.4;
  - empty gives `.empty`;
  - too little space gives `.notEnoughSpace`;
  - nothing else from the collection is written.
  Then `ScanRecords/ScanRecordExport.swift`
- [ ] 15.3 `Scan/Records/ExportScanRecordsRow.swift`: the caption, the Include Usage Log toggle, the export-then-share pattern of change 1, `export_done` for `scan_records` (and `usage_events` when included), and the failure strings. Embed it in `Settings/ScanRecordsSection.swift` and in `Portability/LabExportRows.swift` (shared). Test in `GrimoireTests/Scan/ExportScanRecordsRowTests.swift`, failing first: both files are offered when the toggle is on; with `recordsState` `.unavailable`, Export Scan Records is disabled and writes nothing
- [ ] 15.4 Evidence: the lab's validator (`lab/phonein.py check`, run by the lab's agent) accepts two zips: an export from the Bench variant (real, untrimmed records), and task 15.2's sample zip with its trimmed record (design, Open Questions 13). Record both verdicts in the Build Record

## 16. Agreement Runner And Bench

Review tier: T3.

- [ ] 16.1 `GrimoireRecognitionTests/Agreement/` (`GoldenSetTests.swift`, `StreamReplayTests.swift`, `TraceReplayTests.swift`, `OfflineReplayTests.swift`, `AgreementResultsTests.swift`), failing first, on small synthetic sets written by the tests:
  - each set kind decodes (queries, `stream` with its per-pass settings, `stream_trace`, `offline`, `orb_check`);
  - a `stream` pass maps its settings onto `SegmentRules` (null fallback and cap as none), feeds the pass's number of frames, frame k+1 at `t` = 1.0 + k/10, stops after the first delivered job (held included), and calls `forceAnswer()` when `finish` is set, in both `golden_inputs` and `own` modes;
  - a trace replay records each frame's `state`, `ready`, `processed_seq` and box, each job's frames, fired or fallback and end state, and the record sequence, in C8's `expected` shape;
  - an offline replay gives the pick list from golden inputs;
  - an `orb_check` replay hashes the query side and the gallery side (the set's shipped lossless RGB canvases at `WARP` size) into C9's `orb_check`;
  - results carry C9's fields (`queries`, `stream`, `stream_trace`, `offline`, `orb_check`), merge across runs, and name the file `agreement-<pack>-<build>.json`;
  - `summary()` counts entry and cluster matches, trace differences and pick-list matches.
  Then `Agreement/GoldenSet.swift`, `Agreement/GoldenScanSource.swift`, `Agreement/AgreementRunner.swift` and `Agreement/AgreementResults.swift`
- [ ] 16.2 `GrimoireRecognitionAgreementTests/AgreementReplayTests.swift`: skips without `GRIMOIRE_GOLDEN_DIR`, `GRIMOIRE_PACK_DIR` and `GRIMOIRE_AGREEMENT_OUT`; otherwise replays the named sets (including `stream_trace`, which needs no model), honouring `GRIMOIRE_AGREEMENT_SET` and `GRIMOIRE_AGREEMENT_LIMIT`, and writes the results file, in the target task 9.8 made
- [ ] 16.3 `scripts/ios/ios-agreement.test.mjs`, failing first:
  - refuses on non-macOS with exit 2;
  - the default golden folder is `<GRIMOIRE_RECOGNITION_ASSETS_DIR>/golden`;
  - the `xcodebuild` arguments run only `GrimoireRecognitionAgreementTests` in the package folder, with the `TEST_RUNNER_` variables and `.tmp/ios/agreement/` as output;
  - a missing staged pack exits 2 naming `pnpm ios:pack`.
  Then `scripts/ios/ios-agreement.mjs` and `package.json`'s `ios:agreement`
- [ ] 16.4 `src/ios/Grimoire/Bench/BenchView.swift` and `BenchModel.swift`, whole files inside `#if GRIMOIRE_TEST_HOOKS`, opened by `-bench YES`, which `Shell/RootTabView.swift` (shared; merge `main` first) reads inside `#if GRIMOIRE_TEST_HOOKS` from `UserDefaults.standard.bool(forKey: "bench")` and answers with a full-screen `BenchView`:
  - lists the sets and queries in `Documents/agreement/in/`;
  - Run, per set kind;
  - progress;
  - the triage summary;
  - Delete Processed Inputs;
  - writes the results file to `Documents/agreement/out/`;
  - records peak memory;
  - times the search and each model.
  Test in `GrimoireTests/Scan/BenchModelTests.swift`, wrapped whole in `#if GRIMOIRE_TEST_HOOKS`, failing first, with synthetic sets and the stub recognizer: a run writes and merges results, and deleting inputs leaves the output
- [ ] 16.5 Bench timing on the iPhone 15 Pro (the Bench variant: Debug with `GrimoireRecognition` optimized): the search's median and 90th percentile over 200 queries, at most 30 ms, else stop and write the design revision that switches to Decision 5's alternative, with group 11's review rerun; each model's median prediction time; peak memory. Record in the Build Record
- [ ] 16.6 Evidence: `pnpm ios:agreement --set tune800 --limit 50` and `--set stream_trace` write a results file. Record the simulator's triage summary in the Build Record (information only; the simulator is not the gate)

## 17. Documentation

Review tier: T1. Every statement is true on the build branch. Merge `main` into the branch first, because these files are shared. Avoid the naming guard's banned words.

- [ ] 17.1 `docs/development/ios.md`:
  - "Recognition Pack": where to get one from the lab (named as the recognition lab's phone recognizer plan, never a path), `GRIMOIRE_RECOGNITION_ASSETS_DIR`, `pnpm ios:pack` and `--update-lock`, the lock file, and that no pack file is ever committed;
  - "Test Hooks": what `GRIMOIRE_TEST_HOOKS` holds, that only `pnpm ios:test` and `pnpm ios:bench` set it, and that scripted UI tests skip from Xcode's Test action;
  - "Bench Variant And Agreement Runs": `pnpm ios:bench` and its free-signing preflight, copying golden chunks with Finder, the results file, and `pnpm ios:agreement`;
  - that a build without a pack shows Scanning Unavailable
- [ ] 17.2 `docs/architecture.md`, iPhone App section:
  - `GrimoireRecognition`'s stages and the pack;
  - the scan flow from the camera to the copy;
  - scan records in `scans.sqlite`, excluded from device backup, and their export;
  - the new network request (pinned scans on `cards.scryfall.io`, candidates only, online only);
  - that nothing else leaves the phone
- [ ] 17.3 `README.md`:
  - the iPhone status row gains scanning;
  - Known Gaps names what scanning lacks (sleeves, several cards per frame, rechecking offline printings);
  - Data And Trademarks gains one sentence: scanning fetches card scans from Scryfall to decide printings
- [ ] 17.4 Evidence: `pnpm run check:docs` and `pnpm check:naming` pass

## 18. Lab Agreement, Acceptance, Review, And Integration

Review tier: T3 for the whole change.

- [ ] 18.1 **The lab's G-device:**
  - the owner installs the Bench variant (`pnpm ios:bench --launch bench`), copies each golden set in chunks with Finder, runs every replay mode, and copies the results file back;
  - the lab's agent scores it with `lab.phonepack score`, which writes `lock-entry.json`;
  - on a pass (the design's Gates step 9: the 800 main and fired; `stream_trace` and golden-input `stream` passes exactly; the stream bar on the 111 pooled answers; offline; `orb_check` when present), set the lock's `agreement` to `passed` and copy the report hash, app build and counts from `lock-entry.json` into the lock and the Build Record;
  - on a failure, triage the first stage outside tolerance, fix it, and rerun; a new pack version returns to 9.7
- [ ] 18.2 Merge `main` into the build branch, then run the Acceptance commands below and record the results in the Build Record
- [ ] 18.3 **The live session**, on the Bench variant, online, with 40 unsleeved cards the owner chooses, including at least 5 with several printings and one look-alike group:
  - every card is added with no tap;
  - the panel and list behave as the spec says;
  - Undo, Not It? and Edit Scan each work once;
  - no answer is shown for a hand or an empty playmat;
  - export the Bench app's usage log and run `pnpm ios:events-report <file>`: the median of `answer_shown`'s `ms_to_answer` is at most 3.0 s, or the owner accepts the measured value in the Build Record;
  - record that median, the 90th percentile from the same report, and every wrong answer
- [ ] 18.4 **The offline session**, on the Bench variant in airplane mode, with 10 cards (5 with several printings):
  - every card is named and added;
  - the multi-printing ones show Pick Printing with a short list of at most 6 and no Printing Unsure badge;
  - picking clears the badge;
  - Export Scan Records offers the zip and the usage log, and the lab's validator accepts the zip
- [ ] 18.5 Independent whole-change review at T3 against the design's Review Focus, until no material findings remain; record it in the Review Record
- [ ] 18.6 Merge the build branch into `main` with `--no-ff`. The owner installs the `main` build over the real app from Xcode and confirms:
  - the collection is intact;
  - one scan adds one copy;
  - Undo removes it.
  Record this in the Build Record (no device id). Archive the change on `main` with spec sync, then run `pnpm exec openspec validate --all --strict`, `pnpm run check:openspec` and `pnpm run check:docs`
- [ ] 18.7 Ask the owner before any upload of `main` or any retirement of the change's branches

## Acceptance

Run on the build branch with `main` merged in, on a Mac with Xcode and a staged pack:

```bash
pnpm exec openspec validate add-ios-card-scanning --strict
pnpm run check:openspec
pnpm run check:docs
pnpm check:naming
pnpm test:naming
pnpm test:scripts
pnpm ios:catalog
pnpm ios:pack
pnpm ios:test
pnpm ios:agreement --set tune800 --limit 50
pnpm stop --profile validate
pnpm validate
pnpm check:write-set
git diff --check main...HEAD

# Xcode's own Test action compiles without the hooks condition
xcodebuild build-for-testing -project src/ios/Grimoire.xcodeproj -scheme Grimoire -testPlan Grimoire \
  -destination 'generic/platform=iOS Simulator' -derivedDataPath .tmp/ios/DerivedData-nohooks

# The owner's configuration, with no hooks condition, for the symbol check
xcodebuild build -project src/ios/Grimoire.xcodeproj -scheme Grimoire -configuration Debug \
  -destination generic/platform=iOS CODE_SIGNING_ALLOWED=NO -derivedDataPath .tmp/ios/DerivedData-symbols
```

Every command exits 0. In addition:

- **The lab's G-device has passed** for the locked pack version, and the lock's `agreement` is `passed` with `lock-entry.json`'s report hash (task 18.1).
- **Nothing licensed is in Git.** `git ls-files src/ios` lists no pack file, golden file, stamp, or `Local.xcconfig`; under `src/ios/Build/RecognitionPack/` only `README.md` is tracked.
- **A fresh clone with no pack** passes `pnpm ios:test`, and its app shows "Scanning Unavailable" on the Scan tab.
- **No test code in the owner's build.** In `Grimoire.app` from the symbol-check build above, list every Mach-O file (`find` each regular file, keep those `file` reports as Mach-O: the app binary, `Grimoire.debug.dylib`, `__preview.dylib` and any framework), and run `nm` on each. The scan must find a `ScanTab` symbol (the positive control); only then does finding no `ScriptedRecognizer`, `ScanScripts`, `BenchView` or `BenchModel` symbol in any file pass. `grep` finds `StubRecognizer` only under `GrimoireRecognitionTests/`.
- **The live session (18.3) and the offline session (18.4)** pass, and their numbers are in the Build Record.
- **The `main` build on the owner's iPhone** keeps the collection and scans one card (18.6).
