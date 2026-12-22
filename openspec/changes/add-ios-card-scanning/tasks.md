Status: drafted 12/8/2026 from the Repository Owner's iPhone decisions, the iPhone UX design, and the recognition lab's phone recognizer plan (revision 8, final: its plan review is closed); revised after plan review rounds 1 and 2; plan review closed with no further material findings (design, Review Record); approved by the Repository Owner 12/8/2026; amended 12/22/2026 by the owner's approval of the question, the bin, the scan list and the learning rules (design, Owner Approval; plan review in the Review Record).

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
| 6 | T3 | 15 | T2 |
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
- [ ] 1.3 Confirm the sync with the lab plan's revision 9 (its G-device wording, C8's per-pass stream settings and driver, the offline path, C10's shown, owner, added and card blocks and its comparison rule, the quiz rule, Q1a and Q1b), revising the design, spec and tasks where they differ, with a rereview of that revision. Ask the lab the design's lab Open Questions 12 (chroma siting and rounding) and 13 (a trimmed record without `file` keys), and, unless already recorded, Python's output for task 13.1's final-sigma case; record the answers
- [ ] 1.4 The Repository Owner approves the plan and answers the design's Defaults For Owner To Confirm and its owner Open Questions (10, 11, and 14, which is change 1's launch-tab question). Record the date and each answer in the design, and apply any changed answer to the design, the spec, `write-set.json` and these tasks before approval, with a rereview of that revision. Send the design's lab Open Questions 12 and 13 to the lab if task 1.3 left them open, and record the answers. The plan was approved 12/8/2026 and amended 12/22/2026 (design, Owner Approval)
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
  - each `CHECK` refuses its bad value (upper-case id, `count` 0 and 100, a print with no finish, an open question with no print, a `question_json` that isn't an object, `finish` `unknown`, `finish_note` `no_shiny`, `views` 32, a scanned card with both or neither of `line_id` and `copy_ids`, an empty `copy_ids`, `copy_ids` with no `added_at` or `state`, `state` `changed` with no `now_print_id`, `owner_acted` 2, invalid JSON, a `record_bytes` that isn't the JSON's length, a timestamp without milliseconds in `captured_at`);
  - `scan_source` holds one row, and a second is refused; `teaches` 2 is refused;
  - deleting a line deletes the scanned cards still in it, and no others;
  - registering `0001`, `0002`, `0010`–`0012` and `0030` in any merge order migrates;
  - `scans.sqlite`'s migrator is not in `UserDatabaseMigrations`.
  Then `Migrations/Migration0030ScanList.swift`, one line in the migration list file (shared; merge `main` first), and `Scans/ScanRecordsDatabase.swift`
- [ ] 4.2 `GrimoireDataTests/Scans/ScanTrainingTests.swift`, failing first:
  - `ScanTrainingSide.of` gives the lab's side for each id in the lab's shared examples (`sides.json` beside the C10 fixtures; until it exists, for 10 fixed ids worked out with `shasum`), and between 18% and 22% of 10,000 generated ids are `quiz`;
  - `ScanViews.of` gives `straight` for a square-on card, each tilted view for a quad whose edge ratio is just over 0.10 and `straight` just under it, and nothing for a missing quad.
  Then `Scans/ScanTraining.swift`
- [ ] 4.3 `GrimoireDataTests/Scans/ScanRecordBuilderTests.swift`, failing first:
  - `document(...)` writes C10's answer block (front-face entry, mapped `card_score`, `card_score_raw` absent when the map is the identity, null confidences offline, `printing` `online`, `offline_pick` or `none`, candidates in order), the shown block (reasons in order, `order` cut to 20 with `count` whole, empty and 0 when not asked, a null `first` outside the catalog), an owner block with action `none`, a null `added`, and the card block, its views in the order `straight`, `up`, `down`, `left`, `right`;
  - `applying` writes `fixed` or `picked` with `via`, `print_id`, `rank` (-1 for `search`) and `at`, a null `entry` for a print outside the gallery, and `changed` (false for `none`) against the recognizer's own `answer.entry`: tapping a regular printing the app put before a promo gives `changed` true and `rank` 0;
  - `reading` writes `kept`, `changed` with `now`, `gone` with and without `now`, and `unclear`, never touches the owner block, and null puts `added` back to null;
  - a second choice replaces the first;
  - nil values of C10's nullable keys (design, Decision 14) encode as explicit `null` through `encodeNil`, never as absent keys, while `card_score_raw` under the identity map is absent;
  - `GrimoireDataTests/Scans/JSONSemanticEqualityTests.swift`: null differs from absent, `1` equals `1.0`, `"1"` differs from `1`, and key order doesn't matter.
  Then `Scans/ScanRecordDocument.swift` and `Scans/ScanRecordBuilder.swift`, and `JSONSemanticEquality` in the test target
- [ ] 4.4 `GrimoireDataTests/Scans/PrintingOrderTests.swift`, failing first, on design Decision 23:
  - a promo with a twin goes second and the twin first, with set PMKM and MKM, numbers `12s`, `12p` and `12`; a promo with no twin goes behind the recognizer's first other candidate that isn't a promo, or else the card's newest print that isn't; a three-letter set starting with `p` has no twin; a card printed only as promos, and a first choice that isn't a promo, keep the recognizer's order;
  - the four reasons, alone and together, in order; `promo` at any confidence; confidence 0.9 exactly isn't unsure; a card with one paper print, and a print outside the catalog, are never asked about; digital prints are never first, offered or counted;
  - the strip's order for an online answer, a look-alike group and an offline pick list, with no print twice, and the rest newest first;
  - `reopened` gives the same order from a stored question, and newest first without one.
  Then `Scans/PrintingOrder.swift`
- [ ] 4.5 **The lab's C10 fixtures** (once the lab's M5.S1 has written them): copy them from its `app/contract/phone-scans/` into `GrimoireDataTests/Scans/Fixtures/`, with a provenance note (they're synthetic). `GrimoireDataTests/Scans/ScanRecordFixtureTests.swift`, failing first: for each fixture, a small scenario reader maps `scenario.json`'s answer and owner steps onto `ScanRecordBuilder` calls, and the result equals `scan.json` by `JSONSemanticEquality`, naming the first differing path; a step it can't map fails, naming the step. If the fixtures don't exist when part a's review closes, this task stays open and must pass before group 15 and before G-intake-format
- [ ] 4.6 `GrimoireDataTests/Scans/ScanStoreTests.swift`, failing first, with an in-memory user database and `ScanRecordsFolder.temporary()`:
  - `append` writes the line, the scanned card, the record and the frame files; `list()` is newest first;
  - a settled line joins the line below when print, finish, condition and notes match and that line has no open question, up to 99 cards; it doesn't join across another line, onto an open question, or for a print outside the catalog;
  - `appendByHand` writes a line with no scanned card and no record;
  - `choose` closes the question, updates the line, every scan in it and their records, and the last choice holds; from the strip it may join the line below, from the editor or search it never does;
  - `choose` for one scan of a line of three leaves it with two cards and two scans, puts one card with that scan in a new line on top, and changes only that scan's record; `oneCard` moves a card with no scan and sets `teaches` to 0 on the three;
  - on a line of two, `oneCard` leaves one card with two scans marked, a later `choose` for the line works, and a scan that joins that line survives a count change that doesn't go below it;
  - `photos` gives one frame per scan and leaves out a trimmed one;
  - an open question's reasons and leading prints survive a new `ScanStore` on the same database;
  - `update` with a lower count drops the newest scans with their records and frames, and a higher one adds no scan;
  - `remove` then `restore` brings back the line, its place (`seq`), its count and its scans with their views and times; `remove` then `finishRemoval` deletes their records and frames;
  - `clearRecords` deletes records and files, runs `VACUUM`, and leaves lines, scanned cards and copies;
  - `ScanRecordsFolder.open()` marks the folder excluded from backup (read back with `resourceValues`), and `scans.sqlite`, its `-wal` and `-shm`, and `Frames/` all sit inside it;
  - a records file with a migration this build doesn't know throws `newerSchema`, and one that isn't a database throws `unreadable`; in both cases the file is byte-identical afterwards;
  - with records unavailable (the folder path is a regular file), `recordsState` is `.unavailable`, `append` writes the line and scanned card and no frame file, and `choose`, `update`, `remove` and `list()` work;
  - `resetRecords()` deletes only the folder and leaves a ready, empty store with the lines unchanged;
  - `changes()` yields after each write.
  Then `Scans/ScanRecordsFolder.swift`, `Scans/ScanStore.swift`, `Scans/ScanListLine.swift`, `Scans/ScannedCard.swift` and `Scans/ScanRecordRow.swift`
- [ ] 4.7 `GrimoireDataTests/Scans/ScanRecordLimitTests.swift`, failing first:
  - with a limit of 10 MB and three records of 4 MB frames each, appending the third trims the oldest's frames, empties its `file` fields, sets `frames_bytes` to 0, and reports 1 trimmed;
  - with the oldest one picked, the oldest unpicked record is trimmed instead; with every record picked, the oldest is; a record whose `now` is set counts as fixed;
  - record JSON bytes count toward the limit, and when frames are gone and the total is still over, records are deleted in the same order;
  - the 20,001st record deletes the oldest unpicked record;
  - `usage()` sums frame and record bytes.
  Then the limit code in `ScanStore`
- [ ] 4.8 `GrimoireCollectionTests/AlongsideTests.swift`, failing first:
  - `addBatch`'s closure sees the inserted copies and the results in request order, inside the transaction; a throw in it leaves no copy; with nil, the existing tests pass unchanged; an empty batch never calls it;
  - `undoAdd`'s closure gets only the ids removed, and a throw keeps every copy.
  Then the two closures in `GrimoireCollection`'s `AddPath.swift` and `Undo.swift`, and `public` on `Valuation.value` and `Valuation.basePrice` in `Valuation.swift` (shared; merge `main` first), with a test here that calls both without `@testable`
- [ ] 4.9 `GrimoireDataTests/Scans/ScanAddTests.swift`, failing first:
  - `settleAdd` links each scan of a line to all the line's copies, stamps `added_at`, `added_print_id` and `kept`, and deletes the lines, with records unavailable too;
  - it throws `listChanged`, and leaves everything as it was, when a line is missing (a second add) or its count, print, finish, condition, notes, question or scans changed;
  - `restoreAdd` brings back the lines in their old order with their scans, every scan when all copies were removed, also for a line with more scans than cards; when one of a line's three copies was kept, the line returns with 2 cards and its 2 oldest scans; a line with none removed stays gone;
  - `refreshFromCollection`, for one copy: `kept`; `changed` with the new print (and the new card's Oracle id and side); changed then deleted is `gone` with `now` kept; changed then set back is `unclear`, and stays `unclear` once deleted; after `restoreAdd`, `added` is null;
  - for three copies: one changed is `unclear`, still after the other two are deleted, and still after the changed one is; all changed to one print is `changed`, still after one is deleted; one deleted and two unchanged is `kept` but teaches nothing unless picked; all deleted is `gone`; a copy with no print is `unclear`;
  - after a partial Undo, the scan that stays keeps all its `copy_ids`, and reads `unclear` when the kept copy's print had changed, and then the scans that return don't teach;
  - an Undo between the refresh's read and its write leaves the row as the Undo left it, and a scan appended meanwhile keeps its record;
  - with a lookup that throws (no catalog), no row changes, `labels()` throws, and nothing is deleted; `append` still lists the scan and trims nothing; a changed print the catalog lacked gets its label once a catalog holds it; a record whose blocks lag its row is rewritten though the row didn't change;
  - `enforceLimit` reads the collection first, so a scan whose copy was changed a moment before is trimmed last;
  - it deletes a record and its frames when the scan has no `scanned_cards` row (an app closed during a removal's Undo), but not one behind a removal still offered for Undo;
  - `labels()`: the design's five rules in order, no label without an Oracle id, among them picked but not added, picked and `gone`, picked and `unclear`, a line changed while records were unavailable, and a removed scan; the same labels after `clearRecords`; sorted, with one `source` across launches.
  Then the adding, refresh and label code in `ScanStore`, and `Scans/ScanLabels.swift`
- [ ] 4.10 `src/ios/Grimoire/AppModel.swift` (shared; merge `main` first) gains `scans: ScanStore?` and the `init` parameter `scanRecords: ScanRecordsFolder? = nil` (nil: `.temporary()` when `uiTesting`, else `.applicationSupport`), so `GrimoireApp.swift` doesn't change; `scans` is nil only when the user database can't open. Test in `GrimoireTests/Scan/AppModelScansTests.swift`, failing first: a model's `scans` lists the rows its user database holds; a records folder that can't open leaves `scans` present with `recordsState` `.unavailable` and the collection usable; a failing user database gives nil; the store's Oracle id lookup throws when `isCatalogAvailable` is false; sending the scene to the background runs `refreshFromCollection` inside a background task with the Scan tab never opened; with `uiTesting` and no folder given, the store's folder is under the temporary directory
- [ ] 4.11 Evidence: `pnpm ios:test` passes; record the `GrimoireDataTests` counts in the design's Build Record

## 5. Scan Events

Review tier: T2.

- [ ] 5.1 `GrimoireEventsTests/ScanEventsTests.swift`, failing first: each of the fourteen events encodes its name and exactly the Event Table's payload keys and tokens; a `rank` of -1 encodes; no event has a `String` payload. Then `GrimoireEvents/ScanEvents.swift`, each struct with its `// payload:` comment
- [ ] 5.2 Evidence: `node --test scripts/ios/event-contract.test.mjs` passes with this change's spec table, and fails against a temporary copy of the spec with `scan_list_added` removed

## 6. Listing Scans And The Scan Tab, Against The Stub

Review tier: T3 (it writes the list, the scanned cards and the records). Part a.

- [ ] 6.1 `GrimoireTests/Scan/ScanListerTests.swift`, failing first, with a fixture catalog and `PrintingOrder`:
  - a shown answer adds one line with the first choice, the defaults' condition and notes, and the print's default finish, and the collection has no new copy;
  - Foil on a print without foil lists the default with the note `no_foil`;
  - the same print as the previous scan sets `repeat`;
  - a print the catalog lacks gets a line with no print, `answer_failed` `not_in_catalog` and no `answer_shown`; `ScanStore.choose` with a search pick then makes it ready;
  - `answer_shown`'s payload, with the mapped `card_score` and the `question` token, and no `copy_added`;
  - online, `refresh(printIDs:trigger: .view)` is called once.
  Then `Scan/ScanLister.swift`
- [ ] 6.2 `GrimoireTests/Scan/ScanRecordWriterTests.swift`, failing first:
  - the record, built through `ScanRecordBuilder`, holds the segment's frames with measures, the shown block, the card block, and only the chosen frames' JPEGs (at most 3);
  - the JPEGs are 1080 × 1920, orientation 1, quality 0.9, and have no EXIF or GPS dictionary (read back with ImageIO);
  - held, failed and ignored answers write nothing.
  Then `Scan/ScanRecordWriter.swift`
- [ ] 6.3 `GrimoireTests/Scan/ScanModelTests.swift`, failing first, with the stub recognizer, an in-memory user database, records database and usage event log, and change 3's services:
  - state flow Starting, Searching, Tracking (box fill thirds from `readyRun`), Reading, Answer (asked or sure), Failed (2 s), Held (bin unchanged, no feedback, no record);
  - the bin stays after the card leaves, and shows the list's newest card after a relaunch;
  - an answer for another card closes an open question and leaves its line marked; one for the same Oracle card adds no line, record or event, and shows "Same card. Pick its printing first." and asks for its feedback through a `ScanFeedbackPlaying` protocol, defined here with a spy (task 8.2 adds the real one);
  - a tap in the strip records `picked` via `strip` with its `rank`, the first choice included, and `printing_picked`; the open strip doesn't pause frames;
  - the distance hints at 29%, 31%, 84% and 86% of the frame height and for a clipped corner, hidden once ready;
  - the Offline chip reads `appModel.networkStatus`, and each answer job's `AnswerRequest.online` is `networkStatus.isAvailable` read when the job is sent (a `FixedNetworkStatus` flipped between two jobs gives `true` then `false`);
  - `refreshFromCollection` runs when the Scan tab opens (a spy counts it; the background run is task 4.10's);
  - `scan_started` on the first frame, and `scan_unavailable` for `camera_denied`, both through `AppModel.record(_:)`;
  - with `appModel.scans` nil, the collection-unavailable message shows and the camera doesn't start; with `isCatalogAvailable` false, the catalog message shows and the camera doesn't start;
  - with `recordsState` `.unavailable`, a shown answer still enters the list, and writes no record.
  Then `Scan/ScanModel.swift`, structured after the capture app's `TryItModel` with provenance
- [ ] 6.4 `Scan/ScanTab.swift`, `Scan/ScannerView.swift`, `Scan/QuestionStrip.swift`, `Scan/PrintingRow.swift` (the row of pictures the question and the editor share), `Scan/ScanBin.swift`, `Scan/ScanHints.swift` and `Scan/ScanStrings.swift`:
  - the strings of App Strings;
  - the dark appearance;
  - the box in `Color.grimoire.scanBoxTracking` and `Color.grimoire.scanBoxReady`;
  - the full-bleed preview with `PreviewMapping(.fill)`;
  - the flashlight;
  - the Camera Access Is Off panel with Open Settings, and the Camera Unavailable and Scanning Unavailable panels with Details;
  - the layout, a basic land's 60-printing limit with its Search tile and no limit for any other card, the promo magnifier, the offline tiles and the motion of design Decision 24;
  - the row loads pictures only as they scroll into view;
  - the accessibility of the spec's "Scan Tab Accessibility"
- [ ] 6.5 Shared files (merge `main` first):
  - `Shell/RootTabView.swift`: the Scan tab shows `ScanTab`; the camera runs only while it shows and the scene is active;
  - `Collection/CollectionEmptyState.swift`: the filled action "Scan Cards" selects the Scan tab, and the message becomes "Scan cards, add them from Search, or import a backup or a ManaBox export." (after change 4 is on `main`; before that, only the action changes);
  - `GrimoireUITests/ShellTests.swift`: the Scan placeholder assertion becomes one for Scanning Unavailable (UI tests never open a pack, even when one is staged), and the expected event count for selecting the Scan tab rises by the one `scan_unavailable`; the cold-launch count is unchanged
- [ ] 6.6 Test hooks:
  - `Shared.xcconfig` (shared) gains `GRIMOIRE_TEST_HOOKS_CONDITION` and `SWIFT_ACTIVE_COMPILATION_CONDITIONS` from the Configuration table; `scripts/ios/ios-test.mjs` (change 1's, shared) passes `GRIMOIRE_TEST_HOOKS_CONDITION=GRIMOIRE_TEST_HOOKS`, with its test updated;
  - `Scan/Hooks/ScriptedRecognizer.swift` and `Scan/Hooks/ScanScripts.swift`, whole files inside `#if GRIMOIRE_TEST_HOOKS`;
  - `Scan/RecognizerSelection.swift` and `Scan/PackSource.swift`: the scripted recognizer is chosen only inside `#if GRIMOIRE_TEST_HOOKS`, only when `appModel.uiTesting` is true, and only then is `GRIMOIRE_SCAN_SCRIPT` read; when `uiTesting` is true the bundled pack is never opened, and with no script (or no hooks) the choice is Scanning Unavailable with `pack_missing`;
  - any `GrimoireTests` file that names a hook-only type is wrapped whole in `#if GRIMOIRE_TEST_HOOKS`.
  Test in `GrimoireTests/Scan/RecognizerSelectionTests.swift`, failing first, naming no hook-only type: with `uiTesting` false, the choice is the bundled pack and no script is read; with `uiTesting` true and no script, the choice is unavailable with `pack_missing` and a spy `PackSource` is never opened. The scripted case sits in `GrimoireTests/Scan/ScriptedSelectionTests.swift`, wrapped whole
- [ ] 6.7 `GrimoireUITests/Scan/ScanTabTests.swift`, failing first:
  - with no script, the Scan tab shows "Scanning Unavailable";
  - with the script `one-answer`, the bin shows the scripted card and a count of 1, and the Collection tab is unchanged;
  - with the script `unsure-answer`, "Which printing?" shows, the row scrolls to its last printing, and a tap closes it and fills the bin;
  - with `held-answer`, nothing is shown;
  - Scan Cards on the empty Collection selects the Scan tab;
  - the scripted cases decide from the UI test target's own compile condition, and without `GRIMOIRE_TEST_HOOKS` throw `XCTSkip("Run through pnpm ios:test")`
- [ ] 6.8 Evidence: `pnpm ios:test` passes; simulator screenshots of each state, attached to the review (not committed)

## 7. The Scan List, Fixing, And Adding

Review tier: T3 (adds and removes copies).

- [ ] 7.1 `GrimoireTests/Scan/ScanListAdderTests.swift`, failing first, with change 3's `CollectionService`:
  - only ready lines are added, each with its print, finish, condition, notes and count and source `scan`; open questions and prints outside the catalog stay;
  - `copy_added` once per line, and `scan_list_added` with `lines`, `cards` and `waiting`;
  - a second tap while the first is running adds nothing more, and with the running flag bypassed the second add throws `listChanged` and adds nothing;
  - a line whose print the catalog lacks shows "Print not in this catalog", isn't sent, and keeps its print and question; with a catalog that has it again, it's ready; with no catalog, nothing is marked and the button is disabled;
  - a refused add, and a throw in the closure, add nothing, keep every line and show "The cards couldn't be added.";
  - Undo removes exactly the added copies, brings the lines back and records `undo` with source `scan`; with one copy edited meanwhile, it's kept and the toast says so;
  - after an add, a copy changed or deleted through `CollectionService` gives `changed` or `gone` after `refreshFromCollection`, and `labels()` says what the scan teaches.
  Then `Scan/ScanListAdder.swift`
- [ ] 7.2 `GrimoireTests/Scan/ScanChoiceTests.swift`, failing first:
  - in the editor, a tap on an open question records `picked` via `editor`, a tap on another printing of a settled line records `fixed` via `editor`, and a tap on a settled line's current printing records nothing;
  - a search pick records `rank` -1; a different card records `fixed`, on an open question too, and `answer_fixed` with `same_card` false;
  - a pick keeps an offered finish and else takes the default;
  - `entry` comes from `galleryEntry(printID:)`, null when the gallery lacks the print;
  - on a line of three scans, "Which card?" shows three photos and All 3 with nothing chosen and the printings inactive; a photo splits that card off, and All 3 gives every record the choice; with a photo missing, One Card replaces them, and with three scans and four cards it follows them; a line of one scan and three cards doesn't ask;
  - after a relaunch, an open question's row has the same order, `rank`, `list_size` and `offline`;
  - Name and Set And Number search use `CatalogSearch`, leave out digital prints and show at most 40;
  - frames pause while the list, the editor or Scan Defaults is open, and the session re-arms on close.
  Then the editor's choice code in `ScanModel`, `Scan/LineEditor.swift` and `Scan/CardSearchSheet.swift` (shared by the editor and the plus icon)
- [ ] 7.3 `GrimoireTests/Scan/ScanListTests.swift`, failing first:
  - the header equals what the collection shows for the same cards after the add, condition included, and a line with no price adds nothing; a row shows one card's price with no condition applied;
  - the button counts ready cards and its caption the lines that stay; with none ready it's disabled;
  - a line shows its marker in place of set and finish;
  - the trash removes at once, Undo restores, and the records go when the toast ends, is swiped away or is replaced; `scan_card_removed` is recorded;
  - the plus icon adds a line by hand with the defaults and records `scan_card_added_by_hand`;
  - the picture opens change 3's card detail and records `card_viewed` with source `scan`;
  - icons are named with the card; the empty state.
  Then `Scan/ScanListSheet.swift`
- [ ] 7.4 `GrimoireTests/Scan/ScanDefaultsTests.swift`, failing first:
  - the defaults persist in `UserDefaults` and apply only to later lines;
  - the icon's accessibility value;
  - `scan_defaults_changed` only when something changed.
  Then `Scan/ScanDefaultsSheet.swift` and `Scan/ScanDefaults.swift`
- [ ] 7.5 `GrimoireUITests/Scan/ScanListTests.swift`, failing first:
  - the script `three-same` gives one line `×3` and nothing new on the Collection tab; "Add 3 Cards to Collection" puts three copies there and empties the list; Undo reverses both;
  - the list survives a relaunch;
  - the script `offline-decision` asks; scanning on leaves the line marked, the button skips it, and the pencil's first printing clears it;
  - the trash and its Undo
- [ ] 7.6 Evidence: `pnpm ios:test` passes

## 8. Feedback And Settings

Review tier: T1, except task 8.3 at T3 (it deletes records).

- [ ] 8.1 `scripts/ios/make-chimes.test.mjs`, failing first:
  - the two WAVs are 44.1 kHz 16-bit mono, 120 ms long;
  - their peaks are near 880 Hz and 1,320 Hz;
  - a second run writes byte-identical files.
  Then `scripts/ios/make-chimes.mjs`, and commit `src/ios/Grimoire/Resources/Sounds/scan-added.wav` and `scan-repeat.wav`
- [ ] 8.2 `GrimoireTests/Scan/ScanFeedbackTests.swift`, failing first:
  - listed, repeat, the same card while its question is open, added to the collection, and removed or undone map to the design's haptic and sound;
  - the toggles off silence each;
  - the audio session category is `.ambient`.
  Then `Scan/ScanFeedback.swift`, which adopts `ScanFeedbackPlaying`
- [ ] 8.3 `Settings/ScanningSection.swift` (Scan Defaults, Scan Sound, Scan Haptics) and `Settings/ScanRecordsSection.swift` ("{n} scans, {size} of {limit}" with frames and record bytes together, Scan Record Limit, Clear Scan Records with its confirmation, recording `scan_records_cleared`); `Settings/SettingsView.swift` (shared; merge `main` first) lists both. With `recordsState` `.unavailable`, the section shows "Scan records unavailable" with Details and Reset Scan Records with its confirmation (App Strings). Test in `GrimoireTests/Scan/ScanRecordsSectionTests.swift`, failing first: changing the limit trims at once and records `scan_frames_trimmed`; Clear deletes records and frames and compacts `scans.sqlite`; Cancel keeps everything; with records unavailable, the row shows, Cancel keeps the file, and a confirmed reset calls `resetRecords()` and leaves the collection and the scan list
- [ ] 8.4 Evidence: `pnpm ios:test` and `pnpm test:scripts` pass; part a's whole-part review at T2 (T3 for groups 4, 6 and 7 and task 8.3) before group 9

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
- [ ] 14.3 `printing_fetch_done` from `AnswerDetails`. `ms_to_answer` from the segment's first frame's host time to the question's or the bin's appearance. Test in `GrimoireTests/Scan/AnswerTimingTests.swift`, failing first, with an injected clock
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
  - the layout `export.json`, `labels.json` (every label, also for scans whose record was cleared), `scans/<uuid>/scan.json` (the stored bytes), `scans/<uuid>/frames/<seq>.jpg`;
  - `count`;
  - trimmed records export without frames, their frame entries without `file` keys;
  - a sample test builds a small store with one untrimmed and one trimmed record, exports it, and writes the zip to `.tmp/ios/scan-records-sample/grimoire-scans-sample.zip` (found from `#filePath`, ignored by Git) for task 15.4;
  - empty gives `.empty`;
  - too little space gives `.notEnoughSpace`;
  - with the catalog unavailable, `.catalogUnavailable` and no file, also when nothing needs looking up;
  - the export reads the collection first, so a copy fixed a moment before is `changed` in the zip;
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
  - the scan flow from the camera through the scan list to the collection, and that nothing is added before the tap;
  - scan records in `scans.sqlite`, excluded from device backup, and their export; what a pick, an unchanged add and a later fix teach the lab; the quiz cards;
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
  - every card reaches the list; sure ones with no tap, the rest through "Which printing?";
  - the question, bin, list and editor behave as the spec says, and the collection doesn't change before the add;
  - "Add To Collection", its Undo, the trash, a pick, a skipped question answered later, and a fix each work once;
  - record how many cards were asked about, how many questions were answered, and how often the first picture was right;
  - no answer is shown for a hand or an empty playmat;
  - export the Bench app's usage log and run `pnpm ios:events-report <file>`: the median of `answer_shown`'s `ms_to_answer` is at most 3.0 s, or the owner accepts the measured value in the Build Record;
  - record that median, the 90th percentile from the same report, and every wrong answer
- [ ] 18.4 **The offline session**, on the Bench variant in airplane mode, with 10 cards (5 with several printings):
  - every card is named and listed;
  - the multi-printing ones ask "Which printing?", with pictures not on the phone replaced by set, number and price;
  - picking closes the question;
  - Export Scan Records offers the zip and the usage log, and the lab's validator accepts the zip, with one printing changed on the Collection tab after its add reading `changed`
- [ ] 18.5 Independent whole-change review at T3 against the design's Review Focus, until no material findings remain; record it in the Review Record
- [ ] 18.6 Merge the build branch into `main` with `--no-ff`. The owner installs the `main` build over the real app from Xcode and confirms:
  - the collection is intact;
  - one scan waits in the list, and adding it adds one copy;
  - Undo removes the copy and brings the line back.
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
