## ADDED Requirements

### Requirement: Recognizer Pack Staging And Bundling
The repository SHALL provide `pnpm ios:pack`, which reads the recognition lab's recognizer pack from `--pack <dir>` or from `GRIMOIRE_RECOGNITION_ASSETS_DIR` in `src/ios/Config/Local.xcconfig`. It SHALL verify the pack's manifest schema, every listed file's byte size and SHA-256, the manifest's content hash, the gallery's shape, the gallery rows' count, the required settings (including the `stream` group and a monotone card score map), that the pack has no exemplars, and the four models, and SHALL compare the pack's version and content hash with the committed lock file `src/ios/Grimoire/Resources/recognition-pack.lock.json`. It SHALL refuse a pack that fails any check, naming the file and the check, and SHALL refuse a pack that differs from the lock unless it is told to update the lock. It SHALL stage the verified pack, without its golden set, into the Git-ignored `src/ios/Build/RecognitionPack/` with each Core ML model compiled, and SHALL record the staged version in a Git-ignored stamp. The app build SHALL copy the staged folder into the app bundle. A build with no pack folder configured SHALL succeed without a pack; a missing or stale staged pack SHALL be caught by the app's own checks when the Scan tab opens. No file of a recognizer pack, and no golden file, MUST ever be committed.

#### Scenario: Stage a pack that matches the lock
- **WHEN** the owner runs `pnpm ios:pack` with a pack whose version and content hash equal the lock's and whose files all verify
- **THEN** the pack is staged with compiled models, the stamp records its version, and the next app build bundles it

#### Scenario: A file was changed
- **WHEN** one file of the pack no longer matches its SHA-256 in the manifest
- **THEN** `pnpm ios:pack` exits nonzero, names the file, and stages nothing

#### Scenario: A different pack without a lock update
- **WHEN** the configured pack's version differs from the lock's and the update option is not given
- **THEN** `pnpm ios:pack` exits nonzero and says the pack does not match the lock

#### Scenario: A fresh clone with no pack
- **WHEN** a contributor builds the app with no pack folder configured
- **THEN** the build succeeds and the app has no recognizer

### Requirement: Recognizer Pack Refusal On The Phone
When the Scan tab first opens, outside UI tests (see "Test Hooks Stay Out Of The Owner's Builds"), the app SHALL open the bundled pack and SHALL refuse it unless its manifest schema is supported, its version and content hash equal the bundled lock's, every listed file exists with its byte size, the settings and reader files match their hashes, the fingerprint file's size equals rows times 256 times 2 bytes, the gallery table has the manifest's row count, each model loads with the inputs and outputs the app expects, the pack's capture settings equal the camera's, every required setting is present, the `stream` settings group is complete and names a colour conversion the app implements, the card score map is monotone, the pack has no exemplars, the text check's Vision request revision exists on the phone, the OpenCV version the manifest records equals the linked one whenever the stages need OpenCV, and the pack's stages need nothing the app lacks. Naming the card MUST need no network: a pack whose card stages need gallery scans SHALL be refused. With no pack or a refused pack, the Scan tab SHALL show that scanning is unavailable, with the reason behind Details, and MUST NOT start the camera or add any copy.

#### Scenario: No pack in the build
- **WHEN** the reader opens the Scan tab in a build without a pack
- **THEN** it shows "Scanning Unavailable" and records `scan_unavailable` with reason `pack_missing`

#### Scenario: A pack without stream settings
- **WHEN** the bundled pack's settings have no `stream` group
- **THEN** the Scan tab shows "Scanning Unavailable", Details names the missing settings, and no camera starts

#### Scenario: A pack that needs a stage the app lacks
- **WHEN** the bundled pack's settings call for a printing part with no implementation in the app
- **THEN** the Scan tab shows "Scanning Unavailable", Details names the part, and `scan_unavailable` is recorded with reason `pack_refused`

### Requirement: On-Device Recognition Pipeline
`GrimoireRecognition` SHALL recognize a card from camera frames on the phone with the stages the lab's pack contract defines, in its order: corner detection, frame measures and the trigger, frame selection, the warp, the embedding, the fingerprint search, the geometric check when the pack ships its data, the card decision, the printing decision, the text check, and the answer's confidences. Each stage SHALL follow the lab's code at the pack's lab commit and SHALL take every threshold and constant from the pack's settings; the app MUST NOT tune any of them. Image resizes SHALL compute what the lab's library computes: OpenCV's operations to OpenCV's definitions, and the embedding's and reader's resizes as the Pillow filters the pack names. The card score SHALL be the raw score passed through the pack's card score map and rounded to 6 decimals, and the cut-off SHALL apply to that value. Every resize SHALL use the Pillow filter the pack names for it, and candidate scans SHALL be decoded as the pack's named JPEG decoder decodes them. The models SHALL run through Core ML from the pack's compiled models. The fingerprint search SHALL read the pack's fp16 fingerprints memory-mapped and score them with Accelerate in fp32, keeping the top 20 rows by cosine. Naming the card SHALL work with no network. The package SHALL depend only on what "Recognition Dependencies" allows.

#### Scenario: Name a card offline
- **WHEN** the phone has no network and an unsleeved card is held in view until the trigger fires
- **THEN** the recognizer names the card from the pack's data alone

#### Scenario: The search returns the closest rows
- **WHEN** a query fingerprint is searched against the pack's fingerprints
- **THEN** the 20 rows with the highest cosine are returned in descending order, ties going to the lower row index

### Requirement: Online Printing From Candidate Scans
When the network is available at answer time and the card's cluster needs a printing decision, the recognizer SHALL fetch the scans its printing stage needs from the pinned image addresses in the pack's gallery rows, with at most 4 requests at once, the app's `User-Agent` (`Grimoire-iOS/` and the app version) and a fixed `Accept` header, no cookies, a 3-second timeout per request, a 4-second limit per answer, and at most 40 scans per answer. Fetched scans SHALL be cached on disk up to 200 MB, least-recently-used first out, and a cached scan SHALL be used without a request. A fetched scan whose SHA-256 differs from the gallery row's SHALL still be used and SHALL be counted. When the fetch times out, fails, needs more than 40 scans, or the phone is offline, the answer SHALL take the offline printing instead. The copy SHALL be saved once, with the final printing.

#### Scenario: A repeated card needs no request
- **WHEN** a card whose candidate scans were fetched earlier is scanned again online
- **THEN** the printing is decided from the cache and `printing_fetch_done` reports the cache hits

#### Scenario: The fetch is too slow
- **WHEN** the candidate scans are not all fetched within 4 seconds
- **THEN** the answer takes the offline printing and is marked Pick Printing, and `printing_fetch_done` reports `timeout`

### Requirement: Offline Printing Pick List
Offline, the recognizer SHALL run the pack's offline run path exactly: the card stages, then printing with no refit, no templates, no number read and no printing calibration, the attribute reader alone at retrieval's best orientation, then the text check. When the printing is decided offline for a cluster that holds several printings, the recognizer SHALL rank the cluster's candidates first by whether the text check read their printed set and number, then by the attribute reader's printing score, then by the card decision's order, and SHALL return at most 6 as the pick list, as front faces, with the first as the answer's printing; the answer's printing confidence and unsure flag SHALL then be empty, so no Printing Unsure badge shows. An answer whose cluster holds one printing SHALL need no pick. The saved copy SHALL carry a Pick Printing marker until the owner picks or changes its printing, and picking SHALL be optional and never block scanning.

#### Scenario: Offline scan of a card with several printings
- **WHEN** a card whose cluster has 9 printings is scanned offline and the text check reads one printing's set and number
- **THEN** that printing is saved, the row shows Pick Printing, and Edit Scan lists up to 6 printings with it first

#### Scenario: Offline scan of a single-printing card
- **WHEN** a card whose cluster has one printing is scanned offline
- **THEN** the copy is saved with that printing and no Pick Printing marker

### Requirement: Text Check Request
The text check SHALL read each warped bottom band with a `VNRecognizeTextRequest` set exactly as the lab's text tool sets it: accurate recognition, the language list `en-US`, language correction off, the minimum text height left at its default, and the revision the pack's settings name. It SHALL apply the lab's token and printed-key rules to what it reads. No request in the scan path MAY set a minimum text height of 0.004.

#### Scenario: The request matches the pack
- **WHEN** the recognizer builds its text check request
- **THEN** every option equals the pack's text check settings and the minimum text height equals a new request's default

### Requirement: Capture And Frame Pacing
While the Scan tab shows and the app is active, the camera SHALL capture 1920 × 1080 frames in the `420v` format at 30 frames a second in sRGB from the back virtual triple camera (or else the dual wide, or else the wide camera), at the zoom of its first switch-over factor, with continuous focus and exposure and with stabilization and video HDR off, rotated upright to 1080 × 1920. Each frame SHALL be converted from BT.709 video-range `420v` to 8-bit full-range RGB with the BT.709 matrix, chroma upsampled bilinearly and no gamma or colour-space change, exactly as the pack's colour setting names. A pacer SHALL pass on the frame nearest each tick of the pack's frame interval (100 milliseconds for production today) of capture time, with one frame being measured at a time and a newer pick replacing a waiting one. Frames kept for a segment SHALL be copies, so camera buffers return to the camera at once. The camera SHALL stop when the Scan tab is left or the app goes to the background. The flashlight toggle SHALL switch the camera's torch.

#### Scenario: Frames arrive faster than they are measured
- **WHEN** the camera delivers 30 frames a second and a measurement takes longer than 100 milliseconds
- **THEN** at most one frame waits, a newer pick replaces it, and the dropped count rises

#### Scenario: Leave the Scan tab
- **WHEN** the reader switches from the Scan tab to Collection
- **THEN** the camera stops

### Requirement: Scan Segments, Trigger And Cut-Off
The scanner SHALL follow the lab's try-it segment state machine with the pack's stream settings (0.150 s, 5, 2.0 s and 25 for production today), and SHALL refuse a pack without them. A segment SHALL start at the first frame with a card and SHALL end at an answer, at a gap of more than the pack's gap between consecutive frames, or after the pack's re-arm count of frames in a row with no card. The trigger SHALL answer from the pack's number of frames when it fires, after 3 ready frames in a row, and the fallback SHALL answer from the best frames once the pack's fallback time has passed since the segment's first frame, or when the segment holds the cap of frames (the fallback time × 10, rounded, plus 5). While an answer is being worked out, frames SHALL be neither measured nor kept. After an answer, no new segment SHALL start until the re-arm count of frames in a row show no card. An answer whose mapped card score is under the pack's cut-off, 0.9 for production today, MUST NOT be shown, saved, or announced, and SHALL keep no scan record; it SHALL be held, and the card SHALL be read again only after it leaves the frame and returns. A score equal to the cut-off SHALL be shown.

#### Scenario: A steady card fires
- **WHEN** a card is held steady and sharp for 3 ready frames in a row
- **THEN** the answer is worked out from the selected frames of that segment

#### Scenario: A card that never steadies
- **WHEN** a card stays in view for 2 seconds without 3 ready frames in a row
- **THEN** the fallback answers from the segment's best frames

#### Scenario: A score exactly at the cut-off
- **WHEN** the recognizer answers with a mapped card score of 0.9
- **THEN** the answer is shown and its copy saved

#### Scenario: An answer under the cut-off
- **WHEN** the recognizer answers with a card score of 0.77
- **THEN** nothing is shown or added, no feedback plays, `answer_held_low_score` is recorded, and no new segment starts until the object leaves the frame

### Requirement: Scanner Screen
The Scan tab SHALL show a row of chips (the scan defaults, the flashlight, and "Offline" whenever the network is unavailable), the camera preview filling its area, the answer panel, and the scan list handle with the list's card count and total value. The scanner SHALL always use the dark appearance. It SHALL show a card-shaped guide and the hint "Hold one card flat, about 15 cm away." while searching; a box on the card's corners while tracking, filled one third for each ready frame in a row; a "Reading" pill with the box hidden while an answer is worked out; "Couldn't read that card" for 2 seconds after a failed answer; "Move back a little" or "Move closer" by the box's size until a frame is ready; and "Camera Access Is Off" with Open Settings when camera access is denied. Answers SHALL appear with no shutter tap and no confirmation prompt.

#### Scenario: Progress toward an answer
- **WHEN** a card is in view and two frames in a row are ready
- **THEN** the box is two thirds filled

#### Scenario: Camera access is denied
- **WHEN** the reader has turned camera access off and opens the Scan tab
- **THEN** the panel "Camera Access Is Off" shows with Open Settings, and `scan_unavailable` is recorded with reason `camera_denied`

### Requirement: Automatic Add Of Shown Answers
Each answer at or above the cut-off SHALL be shown and SHALL add one copy at once through the `ios-application` add path ("Phone Copy Add Path") with source `scan`: the answer's first entry, with the Scan Defaults' condition and notes, and with the print's default finish, or the default's foil or etched finish when the print offers it and else the print's default with the note "No foil finish. Saved as {Finish}." or "No etched finish. Saved as {Finish}.". The add SHALL apply the same rules as the `collection-management` requirements "Collection Field Normalization And Validation" and "Per-Copy Persistence And Exact Grouping". An answer whose print is not in the phone's catalog SHALL be shown with "Print not in this catalog" and SHALL NOT be added until the owner picks a catalog print through Not It?. No code path SHALL clear a copy's `catalog_print_id`. When online, a saved scan's print SHALL be queued for a catalog refresh.

#### Scenario: A confident answer is added
- **WHEN** an answer scores 3.4 for Lightning Bolt M10 #146 with the defaults Print Default, Near Mint and no notes
- **THEN** one Nonfoil Near Mint copy is added, `copy_added` is recorded with source `scan`, and `answer_shown` is recorded

#### Scenario: The default finish is not offered
- **WHEN** the Scan Defaults' finish is Foil and the answered print has no foil finish
- **THEN** the copy is saved Nonfoil and the row says "No foil finish. Saved as Nonfoil."

#### Scenario: The answered print is not in the catalog
- **WHEN** the answer names a print the phone's catalog lacks
- **THEN** no copy is added, the panel shows "Print not in this catalog" with Not It?, `answer_failed` is recorded with reason `not_in_catalog`, and `answer_shown` is not recorded

#### Scenario: The owner picks a catalog print for it
- **WHEN** the owner picks a catalog print through Not It? for that answer
- **THEN** one copy is added with source `scan`, and the scan's record is kept with action `fixed` and `changed` true

### Requirement: Answer Panel
The answer panel SHALL show the newest saved scan: a thumbnail loaded on view with a set-code tile until it arrives, the card name, `{SET} #{number} · {Finish} · {Condition}`, and the copy's value or "No Price" by the phone's valuation rules. It SHALL show the badge "Printing Unsure" when the answer's printing confidence is under the pack's printing flag (0.9 for production today), "Pick Printing" when the printing was decided offline and not yet picked, and "One Of {n} Look-Alikes" when the answer names a group of printings that look alike. Its actions SHALL be Not It? and Undo, and tapping the panel SHALL open Edit Scan; Not It? and Edit Scan SHALL be disabled while a new answer is being read. The panel SHALL stay after the card leaves, until the next shown answer, an Undo (after which it shows the next newest scan), or Start New List. It MUST NOT show a check mark.

#### Scenario: The panel outlives the card
- **WHEN** the card is taken away after its answer is shown
- **THEN** the panel keeps showing that scan with Not It? and Undo

#### Scenario: A held answer leaves the panel alone
- **WHEN** a new answer scores under the cut-off
- **THEN** the panel still shows the previous saved scan and its actions apply to that scan

### Requirement: Continuous Scan List
The scan list SHALL keep every saved scan in `user.sqlite`, newest first, so it survives a relaunch, and SHALL show the totals `{n} Cards · {value}`. Consecutive scans with the same print, finish and condition SHALL show as one row with `×{n}`, each still its own copy. A row SHALL show the copy's current values while the copy exists and its saved values when it does not. Swiping a row left SHALL offer Undo, which removes the row's newest copy by the rules of "Phone Exact Add Undo", only if it is unchanged since it was added, and SHALL show "Removed", "Kept: changed since it was added" or "Already removed". Swiping right SHALL offer Not It?, and tapping SHALL open Edit Scan. Start New List SHALL clear the list's rows only, keeping copies and scan records, with no confirmation. An empty list SHALL show "No Scans Yet".

#### Scenario: Three scans of the same print in a row
- **WHEN** the same print is scanned three times in a row with the same defaults
- **THEN** the list shows one row with `×3` and the collection holds three copies

#### Scenario: Undo a copy the owner edited
- **WHEN** the owner changes a scanned copy's condition and then swipes its row to Undo
- **THEN** the copy is kept and the row shows "Kept: changed since it was added"

#### Scenario: Start a new list
- **WHEN** the owner chooses Start New List
- **THEN** the list is empty, every scanned copy is still in the collection, and `scan_list_cleared` is recorded

### Requirement: Fixing A Scan
Not It? SHALL list the answer's other printings, up to 3 by printing score, skipping every entry the answer already shows (or, for a look-alike group, the others in the group, under "The Others That Look Alike"), then a search of the phone's catalog by Name or by Set And Number showing up to 40 results, and Remove Copy at the bottom. Picking a result SHALL change that copy's print, keeping its finish when the new print offers it and else taking the print's default, and SHALL close the sheet. Edit Scan SHALL offer every print of the card, newest first, with a check mark on the current one, preceded for an offline scan by the pick list; the finishes the print offers; the six conditions; notes up to 255 characters; Save; Remove Copy, after the confirmation "Remove This Copy?"; and Cancel. Saving SHALL change that copy only. While Not It? or Edit Scan is open, the scanner SHALL stop taking frames, and on close it SHALL resume from a fresh start. Each printing change SHALL be kept in the scan's record.

#### Scenario: Pick another printing
- **WHEN** the owner opens Not It? on a Foil scan and picks another printing that offers foil
- **THEN** the copy takes that printing and stays Foil, the record shows the action `fixed`, and `answer_fixed` is recorded

#### Scenario: Pick the printing of an offline scan
- **WHEN** the owner opens Edit Scan on a Pick Printing scan and picks the second printing of the short list
- **THEN** the copy takes it, the badge clears, and `printing_picked_offline` is recorded with `from_short_list` true and `rank` 1

### Requirement: Scan Defaults
Scan Defaults SHALL offer Finish (Print Default, Foil, Etched; default Print Default), Condition (the six conditions; default Near Mint), and Notes (up to 255 characters; default none). The choices SHALL persist across launches and SHALL apply only to later scans. The chips SHALL read the current defaults.

#### Scenario: Change the defaults
- **WHEN** the owner sets Condition to Light Played and Notes to "Binder 3" and closes Scan Defaults
- **THEN** later scans are saved Light Played with that note, earlier copies are unchanged, and `scan_defaults_changed` is recorded with `has_notes` true

### Requirement: Scan Feedback
A newly added card SHALL play a success haptic and a short chime; a scan of the same print as the previous saved scan SHALL play two light impacts and a higher chime; Undo and Remove Copy SHALL play a soft impact and no sound. Sounds SHALL play as ambient audio, so the ring/silent switch mutes them. Settings SHALL offer Scan Sound and Scan Haptics, both on by default. VoiceOver SHALL announce each added card with its name, set, number, finish, condition and owned count.

#### Scenario: The phone is on silent
- **WHEN** a card is added with the ring/silent switch on silent
- **THEN** the haptic plays and no sound plays

### Requirement: Scan Records For The Lab
Each saved scan SHALL keep a record in the recognition lab's scan-record format, in its own database file `scans.sqlite`, in a scan records folder beside the user database, never in `user.sqlite`: the scan id, its capture time, the pack version, every frame of the segment with its time, lens, corners, detection source, confidence and measures, the selected, fired and fallback frames, the answer (its front-face entry, cluster, mapped card score, the raw score rounded the same way when the map is not the identity, printing confidence, printing unsure flag, printing source `online`, `offline_pick` or `none`, the candidates offered and the text read), and the owner block. The owner block SHALL hold the action by purpose: `none`; `fixed` when the owner corrects a decided answer through Not It? or Edit Scan, or chooses a different card on an `offline_pick` scan; or `picked` when the owner resolves an `offline_pick` scan's printing with a print of the same card. It SHALL also hold `via` (`other_printings` for a pick from the card's printings, `search`, or `offline_list` for `picked` only), `changed` (whether the final print differs from the answer's), the chosen print's Scryfall id whenever the action is not `none`, the chosen print's front-face gallery entry or null when the gallery lacks it, its position in the full list of the card's printings for a pick from that list, -1 for a search or offline-list pick, or null when there is no action, and the time. A later change SHALL replace an earlier one. The record SHALL keep only the answered frames, at most 3, as upright JPEG files at quality 0.9 with no location or other metadata. Answers that were held or failed MUST NOT keep a record. The scan records folder, holding the records file and the frames, SHALL be excluded from the device's backups. No record SHALL contain any other collection data. A records file this build cannot open, including one written by a newer build, SHALL be refused and MUST NOT be erased by the app on its own; scanning, saving, the scan list, Undo and fixes SHALL keep working without records, no record SHALL be written meanwhile, and Settings SHALL show that scan records are unavailable and offer Reset Scan Records, which after confirmation deletes only the scan records folder. The record encoder SHALL reproduce each of the lab's route-labelled scan-record fixtures from its scenario, by the lab's strict semantic equality.

#### Scenario: A scan is saved
- **WHEN** an answer is shown and its copy saved
- **THEN** a record holds the answer and up to 3 JPEG frames without metadata, with the owner's action `none`

#### Scenario: A held answer
- **WHEN** an answer scores under the cut-off
- **THEN** no record or frame file is kept

#### Scenario: Pick the offline list's third printing
- **WHEN** the owner picks the third printing of an `offline_pick` scan's pick list
- **THEN** the record's owner block reads action `picked`, via `offline_list`, `changed` true, and that print's id and gallery entry

#### Scenario: Fix to a print outside the gallery
- **WHEN** the owner fixes a scan through search to a print the pack's gallery lacks
- **THEN** the owner block reads action `fixed`, via `search`, the print's id, and a null entry

#### Scenario: A records file from a newer build
- **WHEN** the app finds a scan records file with a migration it does not know
- **THEN** the file is left unchanged, a shown answer still adds its copy and list row with no record, and Settings shows "Scan records unavailable" with Reset Scan Records

#### Scenario: Reset scan records
- **WHEN** the owner confirms Reset Scan Records
- **THEN** only the scan records folder is deleted, the collection and the scan list's rows remain, and new scans keep records again

#### Scenario: Match the lab's fixtures
- **WHEN** the encoder test builds each fixture's record from its scenario
- **THEN** every record equals the fixture's expected record by the lab's strict semantic equality

### Requirement: Scan Record Storage Limit And Clear
Settings SHALL show the number of scan records and their size, frames and record text together, against the Scan Record Limit, which SHALL offer 1, 2 and 5 GB and default to 2 GB. When the records exceed the limit, the oldest records' frames SHALL be deleted first until they fit, keeping those records' answers, and then the oldest records themselves if they still do not fit, and `scan_frames_trimmed` SHALL be recorded. Records beyond 20,000 SHALL be deleted oldest first. Clear Scan Records SHALL ask "Clear All Scan Records?" and, on confirmation, delete every record and frame file and compact the scan records file, without changing any copy or the scan list's rows other than their link to a record.

#### Scenario: Pass the limit
- **WHEN** a new record takes the records over the limit
- **THEN** the oldest records lose their frames until the total fits, and their answers remain

#### Scenario: Clear scan records
- **WHEN** the owner confirms Clear Scan Records
- **THEN** every record and frame file is deleted, the collection and the scan list's rows remain, and `scan_records_cleared` is recorded

### Requirement: Scan Record Export
Export Scan Records SHALL write the lab's zip, `grimoire-scans-<YYYYMMDD-HHMMSS>.zip`, holding `export.json` with the schema, app build, pack version, device model, iOS build, export time and record count, and for each record `scans/<id>/scan.json` and its kept frames. It SHALL offer the file through the share sheet and record `export_done` with kind `scan_records`. With Include Usage Log on, its default, it SHALL also write the usage log export as a second file, offered with the zip, and record `export_done` with kind `usage_events`. It SHALL refuse with a message when there are no records or when free space is less than the records' size plus 50 MB. The export row SHALL appear in Settings and on the Import And Export screen.

#### Scenario: Export with the usage log
- **WHEN** the owner exports 12 scan records with Include Usage Log on
- **THEN** the share sheet offers the zip and the usage log file, and `export_done` is recorded for `scan_records` with `item_count` 12 and for `usage_events`

#### Scenario: Not enough space
- **WHEN** the records take 1.8 GB and the phone has 1 GB free
- **THEN** the export says there is not enough free space and writes nothing

### Requirement: Scanning Usage Events
The app SHALL record these events, under the rules of the `ios-application` requirements "Local Usage Event Log" and "Usage Event Contract":

| Event | Recorded When | Payload |
| --- | --- | --- |
| `scan_started` | The scanner starts reading frames | `online` bool; `flashlight` bool |
| `scan_unavailable` | The Scan tab shows a problem instead of the scanner | `reason` token: `pack_missing`, `pack_refused`, `camera_denied`, `camera_failed` |
| `answer_shown` | An answer at or above the cut-off is shown and its copy saved | `ms_to_answer` int; `card_score` number; `fired` bool; `printing` token: `online`, `offline`, `single`; `printing_unsure` bool; `look_alikes` int; `repeat` bool |
| `answer_held_low_score` | An answer under the cut-off is held back | `ms_to_answer` int; `card_score` number; `fired` bool |
| `answer_failed` | The recognizer fails, or names a print this catalog lacks | `reason` token: `recognizer_error`, `not_in_catalog`; `fired` bool |
| `printing_fetch_done` | An online printing step's scan fetch ends | `outcome` token: `complete`, `timeout`, `offline`, `too_many`, `error`; `requested` int; `fetched` int; `cache_hits` int; `scan_mismatches` int; `duration_ms` int |
| `answer_fixed` | The owner replaces a scan's printing or card through Not It? or Edit Scan | `via` token: `other_printings`, `search`, `edit_scan`; `same_card` bool |
| `printing_picked_offline` | The owner picks the printing of an offline scan | `from_short_list` bool; `rank` int; `list_size` int |
| `scan_list_cleared` | The owner starts a new list | `row_count` int |
| `scan_defaults_changed` | Scan Defaults closes with a change | `finish` token: `print_default`, `foil`, `etched`; `condition` token: `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, `damaged`; `has_notes` bool |
| `scan_records_cleared` | The owner clears scan records | `removed_count` int; `removed_mb` int |
| `scan_frames_trimmed` | The storage limit deletes old frames | `scans_trimmed` int; `removed_mb` int |

`answer_fixed`'s `via` SHALL name the route the owner took: `other_printings` for a pick from Not It?'s Other Printings or look-alike list, `search` for a pick from Not It?'s search, and `edit_scan` for a pick from Edit Scan's printing list, which the scan record's owner block still names `other_printings`. `ms_to_answer` SHALL be measured from the segment's first frame to the answer on screen. `card_score` SHALL be the mapped card score. `card_viewed` with source `scan` SHALL be recorded when the owner opens card detail from the answer panel's or a scan list row's thumbnail, and not when an answer is shown. `rank` SHALL be the 0-based position in the short list, or -1 for a pick from the full list. Scans SHALL also record `export_done` from "App Usage Events" and, from "Collection Usage Events", the events `copy_added`, `copy_edited`, `copy_deleted`, `undo` and `card_viewed` with source `scan`. No payload MAY hold a card name, set code, collector number, identifier, note or other free text.

#### Scenario: A shown answer
- **WHEN** an online answer fired 2,800 milliseconds after the card appeared is shown and saved
- **THEN** `answer_shown` is recorded with `ms_to_answer` 2800, `fired` true and `printing` `online`, and `copy_added` is recorded with source `scan`

#### Scenario: The contract holds
- **WHEN** the event contract test reads this table and `GrimoireEvents`
- **THEN** every event and payload key here exists in code and every scanning event in code is listed here

### Requirement: On-Device Agreement With The Lab
The app SHALL provide a Bench screen, compiled only into test-hook builds, that reads the lab's golden sets copied into its `Documents/agreement/in/` folder and replays each kind: query sets through the production recognizer in the whole-query and streamed-trigger modes, with candidate scans served from the golden set and no network request; the stream passes through the scanner's segment state machine under each pass's own settings, driven as the lab's golden set states, once on the golden measures and answers and once on the phone's own; the scripted state-machine traces; the offline set's pick lists, from golden inputs and end to end; and, when the pack ships ORB data, the ORB byte check on the query side and on the gallery part. It SHALL write the lab's results fields to `Documents/agreement/out/agreement-<pack version>-<app build>.json`, merging results across chunks of input. The repository SHALL provide `pnpm ios:bench`, which installs the current branch's test-hook build as a separate app with its own container after checking that the phone's free-signing app limit allows it, and `pnpm ios:agreement`, which runs the replay as a simulator test outside the default test plan. Neither SHALL run in CI or in `pnpm validate`, and both SHALL read golden files only from local folders.

#### Scenario: Replay a chunk on the phone
- **WHEN** the owner copies 100 golden queries into the Bench variant and runs them
- **THEN** the results file gains 100 queries with their main and fired answers and stage times, and the screen shows how many matched the golden entries

#### Scenario: Replay a scripted trace
- **WHEN** the Bench replays a trace whose frames hold a gap written as exactly 0.150 seconds
- **THEN** the segment does not split, and the results hold each frame's state, ready flag, processed frame and box, each job's frames and end state, and the record sequence

#### Scenario: The default tests run
- **WHEN** `pnpm ios:test` runs
- **THEN** no agreement replay runs and no golden file is needed

### Requirement: Phone-Ready Bar Before Release
The scanning feature SHALL reach the `main` branch only after the recognition lab has scored the phone's results for the locked pack version as passing its on-device gate, and the lock file records that pass from the lab's lock entry. The gate SHALL require: on the lab's 800 tuning queries, at least 99.5% card agreement and 99% printing agreement with the golden outputs, for the main answers and for the fired answers; the scripted state-machine traces and the stream passes on golden inputs matched exactly; the stream passes end to end on the phone's own measures within the lab's stream bar, where a fire or a held state on one side only counts as a card disagreement; the offline pick lists matched exactly on golden inputs and the offline printing in at least 99% end to end; and the ORB byte check when the pack ships ORB data. A Swift stage that disagrees SHALL be fixed in Swift or replaced by a new pack version, which needs its own pass. Before that pass, scanning SHALL be built and tried only on branches and in the separate Bench app.

#### Scenario: The lab's score passes
- **WHEN** the lab scores 99.7% card and 99.2% printing agreement on the 800 for the locked pack, main and fired, with every trace and golden-input stream pass matched, the stream bar met, and the offline lists matched
- **THEN** the lock records the pass and the change may proceed to acceptance

#### Scenario: A trace differs
- **WHEN** every agreement percentage passes but one scripted trace's state differs on one frame
- **THEN** the change does not merge until the state machine is fixed and the run repeats

#### Scenario: The lab's score fails
- **WHEN** printing agreement is 98.6%
- **THEN** the change does not merge, and the first stage outside the golden tolerances is fixed before the run repeats

### Requirement: Recognition Dependencies
`GrimoireRecognition` SHALL use only Apple system frameworks unless the recognition lab's measurement readout states that OpenCV is needed. Then, and only through a reviewed, owner-approved revision of this change's design, OpenCV SHALL be linked into `GrimoireRecognition` alone, pinned to exactly the version the pack's manifest records, with its build source, checksum, Apache-2.0 licence notice and size named, and a pack whose recorded OpenCV version differs from the linked one SHALL be refused. A native replacement for OpenCV's feature matching SHALL be allowed only if it matches the lab's stored keypoints and descriptors byte for byte on the phone. An ONNX runtime or any other library MAY be added only by the same kind of revision. Without such a revision, a pack whose stages need a missing library SHALL be refused.

#### Scenario: The readout says OpenCV is not needed
- **WHEN** the lab's readout says "OpenCV needed: no"
- **THEN** the package links no third-party library and refuses any pack whose stages need OpenCV

#### Scenario: The readout says OpenCV is needed
- **WHEN** the lab's readout says "OpenCV needed: yes"
- **THEN** the build stops until a reviewed and approved design revision pins OpenCV to the manifest's version, and meanwhile the app refuses that pack

### Requirement: Copied Capture Code Provenance
Code copied from the recognition lab's capture app, and stages translated from the lab's code, SHALL each open with a comment naming the lab-relative source file, the function or type, the lab commit, and any differences. Grimoire MUST NOT depend on the lab's repository at build or run time, and no Grimoire file SHALL contain a local path to it.

#### Scenario: A copied file
- **WHEN** a reviewer opens the scanner's frame pacer source
- **THEN** its first comment names the lab-relative file it came from, the commit, and that it is unchanged

### Requirement: Scan Tab Accessibility
The scanner's preview SHALL be one accessibility element named "Camera" whose value is the scanner's state. The answer panel SHALL be one element that reads the card's name, set, number, finish, condition, price and markers, with the actions Undo, Not It? and Edit. Merged rows SHALL read "{n} copies", and swipe actions SHALL include the card's name. At accessibility text sizes the panel SHALL drop its thumbnail, the chips SHALL wrap, and the preview SHALL shrink rather than cover the panel. Under Reduce Motion the box SHALL fill by crossfade. Touch targets SHALL be at least 44 points.

#### Scenario: VoiceOver on the panel
- **WHEN** VoiceOver focuses the answer panel for an unsure scan
- **THEN** it reads the card's details ending with "printing unsure" and offers Undo, Not It? and Edit as actions

### Requirement: Scan Tab In The App
The Scan tab SHALL show the scanner in place of the placeholder, keeping the app's tab order and its opening tab, Collection, unless the owner chooses Scan in answer to the foundation's launch-tab question. The Bench variant SHALL NOT declare the collection backup file type or claim its documents. The empty collection's filled action SHALL be Scan Cards, which selects the Scan tab, and its message SHALL read "Scan cards, add them from Search, or import a backup or a ManaBox export.". Settings SHALL gain a Scanning section with Scan Defaults, Scan Sound and Scan Haptics, and a Scan Records section with the records' size, the Scan Record Limit, Export Scan Records and Clear Scan Records.

#### Scenario: Scan from an empty collection
- **WHEN** the reader taps Scan Cards on the empty Collection tab
- **THEN** the Scan tab is selected

### Requirement: Test Hooks Stay Out Of The Owner's Builds
Code that lets tests or the Bench drive the scanner, a scripted recognizer and the Bench screen, SHALL be compiled only into builds made with the test-hook compilation condition, which only `pnpm ios:test` and `pnpm ios:bench` set. A build the owner installs from Xcode, Debug or Release, MUST NOT contain them in any of the app's binaries. The scripted recognizer SHALL be selected only when the app's UI testing switch is on and a scan script is named. While the UI testing switch is on, the Scan tab MUST NOT open the bundled pack: with no script, or in a build without the test hooks, it SHALL show that scanning is unavailable. Every test target SHALL compile without the test-hook condition, with the scripted tests skipping.

#### Scenario: The owner's build
- **WHEN** the owner builds and installs the app from Xcode's Run action
- **THEN** no binary in the app holds a scripted recognizer or Bench screen symbol, while the same check finds the Scan tab's symbols

#### Scenario: A UI test names a script
- **WHEN** `pnpm ios:test` launches the app with the UI testing switch on and a scan script named
- **THEN** the Scan tab answers from that script and adds the scripted cards

#### Scenario: A UI test with a pack staged
- **WHEN** `pnpm ios:test` runs the UI tests on a build that bundles a staged pack, and a test names no scan script
- **THEN** the Scan tab shows "Scanning Unavailable" and records `scan_unavailable` with reason `pack_missing`

#### Scenario: Xcode's own Test action
- **WHEN** the owner runs the tests from Xcode, without the test-hook condition
- **THEN** every test target compiles and the scripted UI tests skip
