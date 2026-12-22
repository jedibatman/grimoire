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
When the network is available at answer time and the card's cluster needs a printing decision, the recognizer SHALL fetch the scans its printing stage needs from the pinned image addresses in the pack's gallery rows, with at most 4 requests at once, the app's `User-Agent` (`Grimoire-iOS/` and the app version) and a fixed `Accept` header, no cookies, a 3-second timeout per request, a 4-second limit per answer, and at most 40 scans per answer. Fetched scans SHALL be cached on disk up to 200 MB, least-recently-used first out, and a cached scan SHALL be used without a request. A fetched scan whose SHA-256 differs from the gallery row's SHALL still be used and SHALL be counted. When the fetch times out, fails, needs more than 40 scans, or the phone is offline, the answer SHALL take the offline printing instead. The scan SHALL enter the list once, with the final printing.

#### Scenario: A repeated card needs no request
- **WHEN** a card whose candidate scans were fetched earlier is scanned again online
- **THEN** the printing is decided from the cache and `printing_fetch_done` reports the cache hits

#### Scenario: The fetch is too slow
- **WHEN** the candidate scans are not all fetched within 4 seconds
- **THEN** the answer takes the offline printing, the scanner asks "Which printing?", and `printing_fetch_done` reports `timeout`

### Requirement: Offline Printing Pick List
Offline, the recognizer SHALL run the pack's offline run path exactly: the card stages, then printing with no refit, no templates, no number read and no printing calibration, the attribute reader alone at retrieval's best orientation, then the text check. When the printing is decided offline for a cluster that holds several printings, the recognizer SHALL rank the cluster's candidates first by whether the text check read their printed set and number, then by the attribute reader's printing score, then by the card decision's order, and SHALL return at most 6 as the pick list, as front faces, with the first as the answer's printing; the answer's printing confidence and unsure flag SHALL then be empty. An answer whose cluster holds one printing SHALL need no pick. An offline pick list SHALL lead to the question of "Asking Which Printing".

#### Scenario: Offline scan of a card with several printings
- **WHEN** a card whose cluster has 9 printings is scanned offline and the text check reads one printing's set and number
- **THEN** the scanner asks "Which printing?", with up to 6 ranked printings first, that one leading unless its regular printing goes before it, and the card's other printings after them

#### Scenario: Offline scan of a single-printing card
- **WHEN** a card whose cluster has one printing is scanned offline
- **THEN** the card enters the scan list with that printing and nothing is asked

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
- **THEN** the answer is shown and enters the scan list

#### Scenario: An answer under the cut-off
- **WHEN** the recognizer answers with a card score of 0.77
- **THEN** nothing is shown or added, no feedback plays, `answer_held_low_score` is recorded, and no new segment starts until the object leaves the frame

### Requirement: Scanner Screen
The Scan tab SHALL fill the screen with the camera preview and float everything else on it: an icon for Scan Defaults, an icon for the flashlight, "Offline" whenever the network is unavailable, the printing question, and the bin. The scanner SHALL always use the dark appearance. It SHALL show a card-shaped guide and the hint "Hold one card flat, about 15 cm away." while searching; a box on the card's corners while tracking, filled one third for each ready frame in a row; a "Reading" pill with the box hidden while an answer is worked out; "Couldn't read that card" for 2 seconds after a failed answer; "Move back a little" or "Move closer" by the box's size until a frame is ready; and "Camera Access Is Off" with Open Settings when camera access is denied. Answers SHALL appear with no shutter tap. The scanner SHALL ask the owner something only as "Asking Which Printing" says.

#### Scenario: Progress toward an answer
- **WHEN** a card is in view and two frames in a row are ready
- **THEN** the box is two thirds filled

#### Scenario: Camera access is denied
- **WHEN** the reader has turned camera access off and opens the Scan tab
- **THEN** the panel "Camera Access Is Off" shows with Open Settings, and `scan_unavailable` is recorded with reason `camera_denied`

### Requirement: Regular Printing First
When the recognizer's first choice is a promo print and its Oracle card has a print that is not a promo, a print that is not a promo SHALL go first and the promo second, whatever the printing confidence. Digital prints SHALL be left out of this rule, of the question and of the count of a card's printings. That print SHALL be the promo's twin when it exists: the set code is the promo's without its leading `p`, for a set code of at least 4 characters starting with `p`, and the collector number is the promo's without a trailing `p` or `s`. Without a twin it SHALL be the first of the recognizer's other candidates that is not a promo, or else the card's newest print that is not a promo. Any other first choice SHALL keep its place. The rule SHALL run after the recognizer and MUST NOT change the recognizer's own answer as the scan record and the lab's agreement runs hold it.

#### Scenario: A prerelease stamp is recognized
- **WHEN** the recognizer's first choice is the promo PMKM #12s and the catalog holds the regular MKM #12 of the same card
- **THEN** MKM #12 is the first choice, PMKM #12s is second, the owner is asked, and the scan record's answer still names PMKM #12s

#### Scenario: A promo with no exact twin
- **WHEN** the recognizer's first choice is a promo with no twin, at a printing confidence of 0.97, and the card has regular prints
- **THEN** a regular print is the first choice and the owner is asked

#### Scenario: A card printed only as promos
- **WHEN** every paper print of the card is a promo
- **THEN** the recognizer's first choice stays first

### Requirement: Asking Which Printing
The scanner SHALL ask "Which printing?" when the answer's card has more than one paper print in the catalog and any of these holds: the printing was decided offline from a pick list; the answer names a group of printings that look alike; the regular printing was put before a promo; or the printing confidence is under the pack's printing flag (0.9 for production today). Otherwise it SHALL ask nothing. The question SHALL show the number of printings and a row of whole-card pictures that scrolls sideways, each with `{SET} #{number}` and its price or "No Price" and without the card's name, in this order and with no print twice: the first choice, outlined; the promo it displaced; the rest of a look-alike group; the recognizer's other candidates; then the card's other paper prints, newest first. The row SHALL reach every printing without a further control, except that a basic land with more than 60 printings SHALL end its row, after 60, with a search of that card's printings. A promo's picture SHALL magnify its stamp or date. A picture not on the phone while offline SHALL be replaced by the printing's set, number and price. One tap SHALL pick a printing and close the question. The question MUST NOT block scanning: an answer for another card SHALL close it and leave its card in the scan list marked "Which printing?". While it is open, a further answer for the same Oracle card SHALL add no line and no record, and the scanner SHALL say "Same card. Pick its printing first." with one light impact.

#### Scenario: An unsure printing
- **WHEN** an online answer has a printing confidence of 0.71 and the card has 5 prints
- **THEN** the scanner asks "Which printing?" with all 5 pictures in one row, the first outlined

#### Scenario: Tap the first choice
- **WHEN** the owner taps the outlined first picture
- **THEN** the question closes, the card moves into the bin, the scan's record says `picked` with `rank` 0, and `printing_picked` is recorded with `via` `strip`

#### Scenario: Skip a question
- **WHEN** a question is open and the next card, a different one, is recognized
- **THEN** the first card waits in the scan list marked "Which printing?", and scanning goes on

#### Scenario: The same card moves while its question is open
- **WHEN** a question is open and the same card is recognized again
- **THEN** the scan list still holds one line for it, the question stays open, and "Same card. Pick its printing first." shows

#### Scenario: One paper printing and one digital
- **WHEN** the answer's card has one paper print and two digital ones, and its printing confidence is 0.6
- **THEN** nothing is asked and the card goes into the bin

#### Scenario: A sure printing
- **WHEN** an online answer has a printing confidence of 0.96 and its first choice is not a promo
- **THEN** nothing is asked and the card goes into the bin

### Requirement: Bin
A bin SHALL float over the bottom of the camera preview, showing the newest listed cards' pictures as a pile with the number of cards in the scan list, and the last card's name, `{SET} #{number}` and price. Its pencil SHALL open the last card's editor, and tapping its pile SHALL open the scan list. A card SHALL move into the bin when its printing is picked, or at once when nothing is asked. The bin SHALL stay after the card leaves the camera and after the app is closed and opened again. Before any scan it SHALL read "Scanned cards wait here." An answer held under the cut-off SHALL leave it unchanged.

#### Scenario: The bin outlives the card
- **WHEN** the card is taken away after its answer is shown
- **THEN** the bin still shows it, with the pencil

#### Scenario: A held answer
- **WHEN** a new answer scores under the cut-off
- **THEN** the bin still shows the previous card and its count

### Requirement: Shown Answers Wait In The Scan List
Each answer at or above the cut-off SHALL be shown and SHALL enter the scan list at once with the first choice, the Scan Defaults' condition and notes, and the print's default finish, or the default's foil or etched finish when the print offers it and else the print's default with the note "No foil finish. Listed as {Finish}." or "No etched finish. Listed as {Finish}.". It MUST NOT add a copy to the collection or change the collection's value. An answer whose print is not in the phone's catalog SHALL enter the list marked "Print not in this catalog" and SHALL stay there until the owner picks a catalog print. When online, a listed scan's print SHALL be queued for a catalog refresh.

#### Scenario: A confident answer is listed
- **WHEN** an answer scores 3.4 for Lightning Bolt M10 #146 with the defaults Print Default, Near Mint and no notes
- **THEN** the scan list holds one Nonfoil Near Mint card, the collection is unchanged, and `answer_shown` is recorded

#### Scenario: The default finish is not offered
- **WHEN** the Scan Defaults' finish is Foil and the answered print has no foil finish
- **THEN** the card is listed Nonfoil and says "No foil finish. Listed as Nonfoil."

#### Scenario: The answered print is not in the catalog
- **WHEN** the answer names a print the phone's catalog lacks
- **THEN** its line shows "Print not in this catalog", `answer_failed` is recorded with reason `not_in_catalog`, and `answer_shown` is not recorded

#### Scenario: The owner picks a catalog print for it
- **WHEN** the owner picks a catalog print for that line through the editor's search
- **THEN** the line can be added, and the scan's record says `fixed` with `changed` true

### Requirement: Adding The Scan List To The Collection
The scan list SHALL offer "Add {n} Cards to Collection", where n counts the cards of its ready lines: those whose print is in the open catalog and that have no open question. A line whose print the catalog lacks SHALL keep its print, finish and question, and SHALL be ready again once a catalog holds it. When the catalog cannot be opened, no line SHALL be marked, the add SHALL be disabled, and the Scan tab SHALL show the catalog problem in place of the scanner. It SHALL add them through the `ios-application` add path ("Phone Copy Add Path") with source `scan`, each with its line's print, finish, condition, notes and count, under the rules of the `collection-management` requirements "Collection Field Normalization And Validation" and "Per-Copy Persistence And Exact Grouping". The added lines SHALL leave the list in the same transaction that adds their copies, so a failure or a closed app leaves both as they were. If a line has changed since the add began, nothing SHALL be added. Lines that are not ready SHALL stay in the list, and the button's caption SHALL count them. After an add, an Undo SHALL be offered while its notice shows; it SHALL remove exactly the added copies by the rules of "Phone Exact Add Undo" and return their lines to the list, each with as many cards as were removed. No code path SHALL clear a copy's `catalog_print_id`.

#### Scenario: Add the list
- **WHEN** the list holds 8 ready cards in 6 lines and 2 lines marked "Which printing?", and the owner taps "Add 8 Cards to Collection"
- **THEN** the collection gains 8 copies with source `scan`, the 2 marked lines stay, `copy_added` is recorded 6 times, and `scan_list_added` is recorded with `lines` 6, `cards` 8 and `waiting` 2

#### Scenario: The catalog does not open
- **WHEN** the app starts with 5 lines waiting and its catalog cannot be opened, and starts again later with a working catalog
- **THEN** the add is disabled the first time, and the second time all 5 lines have the printings and open questions they had

#### Scenario: The add fails
- **WHEN** the add is refused or the app closes before it finishes
- **THEN** no copy is added and every line is still in the list

#### Scenario: The list changes during the add
- **WHEN** a line's count changes after the owner taps the button and before the copies are added
- **THEN** no copy is added and the list keeps every line

#### Scenario: Undo the add
- **WHEN** the owner taps Undo on "Added 8 Cards"
- **THEN** those 8 copies are gone, their 6 lines are back in the list, and `undo` is recorded with source `scan`

### Requirement: Scan List
The scan list SHALL keep its lines in `user.sqlite`, newest first, so they survive closing the app, and SHALL show "{n} Cards · {value}", valued as the collection values the same print, finish, condition and count, with "Not in your collection yet". Each line SHALL show its picture, the card's name with `×{n}` when it holds more than one, `{SET} #{number} · {Finish}` or "Which printing?" or "Print not in this catalog", its price, a pencil and a trash. A line whose printing has settled SHALL join the line below it when print, finish, condition and notes are the same and that line has no open question, up to 99 cards. The trash SHALL remove its line at once and offer Undo while its notice shows. A plus icon SHALL add a card by hand from a search of the phone's catalog by Name or by Set And Number. Cards in the list MUST NOT count toward the collection, its value or owned counts. An empty list SHALL show "No Scans Yet".

#### Scenario: Three scans of the same print in a row
- **WHEN** the same print is scanned three times in a row with the same defaults and nothing is asked
- **THEN** the list shows one line with `×3` and the collection is unchanged

#### Scenario: Close and open the app
- **WHEN** the list holds 12 cards and the owner closes and reopens the app
- **THEN** the bin and the list still hold the 12 cards

#### Scenario: Remove a line
- **WHEN** the owner taps a line's trash and then Undo
- **THEN** the line leaves the list and comes back with its count and printing

#### Scenario: Add a card by hand
- **WHEN** the owner taps the plus icon and picks a print from the search
- **THEN** the list gains one line for it with the Scan Defaults, no scan record is written, and `scan_card_added_by_hand` is recorded

### Requirement: Editing A Listed Card
A line's pencil SHALL open an editor with the card's printings in the same row of pictures as the question, the current one marked; a search of the phone's catalog by Name or by Set And Number showing up to 40 results, paper prints only; a count from 1 to 99; the finishes the print offers; the six conditions; notes up to 255 characters; a trash; and Done. For an open question the row SHALL keep the question's order, after a relaunch too. A new printing SHALL keep the finish when it offers it and else take the print's default, and SHALL apply to the whole line. On a line of two or more cards and two or more scans that teach, the editor SHALL first ask "Which card?" with those scans' photos and "All {n}", nothing chosen beforehand: a photo SHALL move one card and that scan to a line of their own at the top of the list, and All SHALL change the whole line. When a photo no longer exists, "One Card" SHALL replace the photos, and when the line has more cards than scans that teach it SHALL follow them. One Card SHALL move one card without a scan and leave the line's scans teaching nothing. Tapping any printing of a line marked "Which printing?", the first choice included, SHALL answer its question. A count lowered below the line's number of scans that teach SHALL drop the newest of those. While the scan list, an editor or Scan Defaults is open the scanner SHALL stop taking frames, and on close it SHALL resume from a fresh start. Each printing choice SHALL be kept in the record of every scan it applies to.

#### Scenario: One misread card in a line of three
- **WHEN** a line holds 3 scans and the owner taps the first scan's photo and then another printing
- **THEN** that line holds 2 cards, a new line holds 1 with the new printing, and only the first scan's record says `fixed`

#### Scenario: The photos are gone
- **WHEN** scan records were cleared and the owner changes One Card of a line of 3 scans
- **THEN** one card moves to a new line with the new printing, and none of the 3 scans teaches anything after the add

#### Scenario: Fix a sure answer
- **WHEN** the owner opens the pencil on a Foil line with no open question and taps another printing that offers foil
- **THEN** the line takes that printing and stays Foil, its scans' records say `fixed` with `via` `editor`, and `answer_fixed` is recorded

#### Scenario: Answer a skipped question
- **WHEN** the owner opens the pencil on a line marked "Which printing?" and taps its third printing
- **THEN** the line takes it, the mark clears, the record says `picked` with `rank` 2, and `printing_picked` is recorded with `via` `editor`

#### Scenario: Lower the count
- **WHEN** a line holds 3 scans and the owner sets its count to 2
- **THEN** the newest scan leaves the line and its record is deleted

### Requirement: Scan Defaults
Scan Defaults SHALL offer Finish (Print Default, Foil, Etched; default Print Default), Condition (the six conditions; default Near Mint), and Notes (up to 255 characters; default none). The choices SHALL persist across launches and SHALL apply only to cards listed later. The Scan Defaults icon's accessibility value SHALL read the current defaults.

#### Scenario: Change the defaults
- **WHEN** the owner sets Condition to Light Played and Notes to "Binder 3" and closes Scan Defaults
- **THEN** later scans are listed Light Played with that note, earlier lines are unchanged, and `scan_defaults_changed` is recorded with `has_notes` true

### Requirement: Scan Feedback
A card entering the scan list SHALL play a success haptic and a short chime; a scan of the same print as the previous scan SHALL play two light impacts and a higher chime; adding the list to the collection SHALL play a success haptic and no sound; the trash and an Undo SHALL play a soft impact and no sound; the same card seen while its question is open SHALL play one light impact and no sound. Sounds SHALL play as ambient audio, so the ring/silent switch mutes them. Settings SHALL offer Scan Sound and Scan Haptics, both on by default. VoiceOver SHALL announce each listed card with its name, set, number, finish and owned count, or, when the app asks, its name, "Which printing?" and the number of printings.

#### Scenario: The phone is on silent
- **WHEN** a card enters the scan list with the ring/silent switch on silent
- **THEN** the haptic plays and no sound plays

### Requirement: Scan Records For The Lab
Each scan that enters the scan list SHALL keep a record in the recognition lab's scan-record format, in its own database file `scans.sqlite`, in a scan records folder beside the user database, never in `user.sqlite`: the scan id, its capture time, the pack version, every frame of the segment with its time, lens, corners, detection source, confidence and measures, the selected, fired and fallback frames, and these blocks:

- the recognizer's own answer: its front-face entry, cluster, mapped card score, the raw score rounded the same way when the map is not the identity, printing confidence, printing unsure flag, printing source `online`, `offline_pick` or `none`, its other candidates, and the text read;
- what was shown: whether the app asked and why, the print it put first, the first 20 prints of the question's order, and the number of printings offered;
- what the owner chose: `none`, `picked` when the owner answered an open question with a printing of the same card, or `fixed` when the owner changed a printing with no open question or chose a different card; whether the choice differs from the recognizer's first choice; the chosen print's Scryfall id; its front-face gallery entry, or null when the gallery lacks it; the route `strip`, `editor` or `search`; its position in the row it was picked from, or -1 for a search; and the time;
- what became of the card in the collection, as "Learning From Later Collection Changes" says;
- the card's Oracle id, its side and the angles seen, as "Scanned Cards For Training" says.

A later choice SHALL replace an earlier one. The record SHALL keep only the answered frames, at most 3, as upright JPEG files at quality 0.9 with no location or other metadata. Answers that were held, failed or ignored MUST NOT keep a record. Removing a line, or lowering its count below its scans, SHALL delete those scans' records and frames, for a removed line once its Undo has passed or, if the app closed first, before the next export. The scan records folder, holding the records file and the frames, SHALL be excluded from the device's backups. No record SHALL contain any other collection data. A records file this build cannot open, including one written by a newer build, SHALL be refused and MUST NOT be erased by the app on its own; scanning, the question, the scan list, adding, Undo and fixes SHALL keep working without records, no record SHALL be written meanwhile, and Settings SHALL show that scan records are unavailable and offer Reset Scan Records, which after confirmation deletes only the scan records folder. The record encoder SHALL reproduce each of the lab's route-labelled scan-record fixtures from its scenario, by the lab's strict semantic equality.

#### Scenario: A scan is listed
- **WHEN** an answer is shown and enters the scan list
- **THEN** a record holds the answer and up to 3 JPEG frames without metadata, with the owner's action `none` and nothing about the collection

#### Scenario: A held answer
- **WHEN** an answer scores under the cut-off
- **THEN** no record or frame file is kept

#### Scenario: Pick the row's third printing
- **WHEN** the owner is asked and taps the third picture
- **THEN** the record's owner block reads action `picked`, via `strip`, rank 2, and that print's id and gallery entry, and the answer block still names the recognizer's own first choice

#### Scenario: Fix to a print outside the gallery
- **WHEN** the owner fixes a line through search to a print the pack's gallery lacks
- **THEN** the owner block reads action `fixed`, via `search`, the print's id, and a null entry

#### Scenario: A records file from a newer build
- **WHEN** the app finds a scan records file with a migration it does not know
- **THEN** the file is left unchanged, a shown answer still enters the scan list with no record, and Settings shows "Scan records unavailable" with Reset Scan Records

#### Scenario: Reset scan records
- **WHEN** the owner confirms Reset Scan Records
- **THEN** only the scan records folder is deleted, the collection and the scan list remain, and new scans keep records again

#### Scenario: Match the lab's fixtures
- **WHEN** the encoder test builds each fixture's record from its scenario
- **THEN** every record equals the fixture's expected record by the lab's strict semantic equality

### Requirement: Learning From Later Collection Changes
When a line is added to the collection, the app SHALL link each of its scans to all the copies the line became. A scan's record SHALL say when it was added, with which print, and one state, the first that holds:

1. `gone`: no copy is left, unless the state was `unclear`, which stays;
2. `changed`: every linked copy exists and all share one print other than the added one;
3. `changed`: the state was `changed`, and every copy left still shares one print other than the added one;
4. `kept`: no change was ever seen, the state was not `unclear`, and every copy left has the added print;
5. `unclear`: anything else.

The new print's id SHALL be kept once the state is `changed`, also after the copy is deleted.

From this the app SHALL work out what each scan teaches, the first that applies: nothing when it was not added, is `unclear`, was left in a line that One Card split, or came back from an Undo that kept a copy whose print had changed; the changed print; the added print, when the owner picked or fixed it; the added print marked `kept`, when every linked copy is left; otherwise nothing. The app SHALL bring these up to date from the collection when the Scan tab opens, when it goes to the background, before the storage limit deletes anything, and before an export, whichever way the copy was changed. It MUST NOT overwrite what the owner chose in the scan list. An undone add SHALL leave the record as if the card had not been added.

#### Scenario: Added unchanged
- **WHEN** a card nothing was asked about is added and its copy is not edited
- **THEN** an export's record reads action `none` and state `kept`

#### Scenario: Fixed later in the collection
- **WHEN** the owner changes that copy's printing on the Collection tab and then exports scan records
- **THEN** the record reads state `changed` with the new print's id

#### Scenario: Deleted later
- **WHEN** the owner deletes that copy and then exports scan records
- **THEN** the record reads state `gone`, and the scan teaches nothing unless the owner had picked, fixed or changed its printing

#### Scenario: Fixed, then deleted
- **WHEN** the owner changes the copy's printing, the Scan tab opens, and the copy is later deleted
- **THEN** the scan still teaches the changed print

#### Scenario: One of three identical copies is fixed
- **WHEN** a line of 3 scans was added and the owner changes the printing of one of its copies
- **THEN** all 3 records read `unclear` and none of the scans teaches anything, also after any of the copies is deleted

#### Scenario: Picked, then taken out of the list
- **WHEN** the owner picks a printing and then removes the line
- **THEN** the scan teaches nothing

### Requirement: Scanned Cards For Training
From the first scan on, the app SHALL remember for each listed scan its Oracle card, its print and which of five angles its answered frames were seen from: straight, up, down, left and right. A pick, a fix or a later collection change SHALL update the card and print. This memory SHALL survive Clear Scan Records and the storage limit, and removing a scan's line SHALL delete it. Each Oracle card SHALL be on one side, training or quiz, worked out from its Oracle id alone by the lab's rule, so that about one card in five is a quiz card, all its printings share that side, and it never changes. The app SHALL write the side and the angles into the scan's record, and SHALL show neither.

#### Scenario: The same card on another day
- **WHEN** a second printing of a quiz card is scanned a month later, or after the app is reinstalled
- **THEN** its record's side is `quiz` again

#### Scenario: Clear the records
- **WHEN** the owner clears scan records
- **THEN** the app still knows which cards it has seen and from which angles

### Requirement: Scan Record Storage Limit And Clear
Settings SHALL show the number of scan records and their size, frames and record text together, against the Scan Record Limit, which SHALL offer 1, 2 and 5 GB and default to 2 GB. When the records exceed the limit, frames SHALL be deleted until they fit, keeping the records' answers: first those of scans the owner never picked or fixed, in the list or later in the collection, oldest first, and only then those of picked and fixed scans, oldest first. If the records still do not fit, whole records SHALL be deleted in the same order. `scan_frames_trimmed` SHALL be recorded. Records beyond 20,000 SHALL be deleted in that order too. Clear Scan Records SHALL ask "Clear All Scan Records?" and, on confirmation, delete every record and frame file and compact the scan records file, without changing any copy or the scan list.

#### Scenario: Pass the limit
- **WHEN** a new record takes the records over the limit, and an old scan was picked while a newer one was not
- **THEN** the newer, unpicked scan loses its frames first, and both answers remain

#### Scenario: Clear scan records
- **WHEN** the owner confirms Clear Scan Records
- **THEN** every record and frame file is deleted, the collection and the scan list remain, and `scan_records_cleared` is recorded

### Requirement: Scan Record Export
Export Scan Records SHALL write the lab's zip, `grimoire-scans-<YYYYMMDD-HHMMSS>.zip`, holding `export.json` with the schema, app build, pack version, device model, iOS build, export time and record count, `labels.json` with what every scan teaches today, whether or not its record still exists, and for each record `scans/<id>/scan.json` and its kept frames. It SHALL offer the file through the share sheet and record `export_done` with kind `scan_records`. With Include Usage Log on, its default, it SHALL also write the usage log export as a second file, offered with the zip, and record `export_done` with kind `usage_events`. `labels.json` SHALL be complete in every export, so that a scan missing from it teaches nothing any more, and SHALL carry an id that marks this phone's scans. It SHALL refuse with a message when the app has no records and remembers no scans, when the catalog cannot be opened, or when free space is less than the records' size plus 50 MB. The export row SHALL appear in Settings and on the Import And Export screen.

#### Scenario: Export with the usage log
- **WHEN** the owner exports 12 scan records with Include Usage Log on
- **THEN** the share sheet offers the zip and the usage log file, and `export_done` is recorded for `scan_records` with `item_count` 12 and for `usage_events`

#### Scenario: A fix after the records are cleared
- **WHEN** the owner exports, clears scan records, changes an added copy's printing and exports again
- **THEN** the second zip holds no record of that scan, and its `labels.json` names the new printing

#### Scenario: Not enough space
- **WHEN** the records take 1.8 GB and the phone has 1 GB free
- **THEN** the export says there is not enough free space and writes nothing

### Requirement: Scanning Usage Events
The app SHALL record these events, under the rules of the `ios-application` requirements "Local Usage Event Log" and "Usage Event Contract":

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

`question` SHALL be the first that applies of `offline`, `look_alikes`, `promo` and `unsure`, or `none` when nothing was asked. `waiting` SHALL count the lines left in the list. `ms_to_answer` SHALL be measured from the segment's first frame to the answer on screen. `card_score` SHALL be the mapped card score. `card_viewed` with source `scan` SHALL be recorded when the owner opens card detail from a scan list line's picture, and not when an answer is shown. `rank` SHALL be the 0-based position in the row of printings, or -1 for a search, and `list_size` the number of printings offered. Scans SHALL also record `export_done` from "App Usage Events" and, from "Collection Usage Events", the events `copy_added`, once for each line added, `undo` and `card_viewed` with source `scan`. No payload MAY hold a card name, set code, collector number, identifier, note or other free text.

#### Scenario: A shown answer
- **WHEN** an online answer fired 2,800 milliseconds after the card appeared is shown and nothing is asked
- **THEN** `answer_shown` is recorded with `ms_to_answer` 2800, `fired` true, `printing` `online` and `question` `none`, and `copy_added` is not recorded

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
The scanner's preview SHALL be one accessibility element named "Camera" whose value is the scanner's state. Each picture in the question SHALL be one button that reads its set, number, price, whether it is a promo and whether it is the first choice. The bin SHALL be one element that reads the number of cards and the last card's name, set, number and price, with the actions Edit and Open List. Icon buttons SHALL be named, a line's with the card's name. At accessibility text sizes the question's pictures SHALL keep their width and their text SHALL wrap, and the preview SHALL never cover the question or the bin. Under Reduce Motion a card SHALL enter the bin by crossfade. Under Reduce Motion the box SHALL fill by crossfade. Touch targets SHALL be at least 44 points.

#### Scenario: VoiceOver on the question
- **WHEN** VoiceOver focuses the first picture of a question
- **THEN** it reads the set, number and price, ending with "first choice", and a double tap picks it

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
- **THEN** the Scan tab answers from that script and lists the scripted cards

#### Scenario: A UI test with a pack staged
- **WHEN** `pnpm ios:test` runs the UI tests on a build that bundles a staged pack, and a test names no scan script
- **THEN** the Scan tab shows "Scanning Unavailable" and records `scan_unavailable` with reason `pack_missing`

#### Scenario: Xcode's own Test action
- **WHEN** the owner runs the tests from Xcode, without the test-hook condition
- **THEN** every test target compiles and the scripted UI tests skip
