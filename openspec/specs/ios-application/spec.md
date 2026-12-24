# ios-application Specification

## Purpose
The native iPhone app under `src/ios`: its project and packages, the bundled catalog, the on-device collection store and its migrations, the local usage log, the app shell, the design mapping, and Import And Export: the backup export, the backup and ManaBox CSV imports, and the safety backup before a replace. Created by archiving `add-ios-app-foundation`.
## Requirements
### Requirement: Native iPhone App Project
The repository SHALL hold a native iPhone app under `src/ios`: the Xcode project `src/ios/Grimoire.xcodeproj` with one app target `Grimoire`, a shared scheme `Grimoire`, and a test plan `Grimoire` that runs the app's unit and UI tests and every local package's tests. The app MUST support iPhone only, MUST require iOS 27.0 or later, and MUST compile in the Swift 6 language mode with complete strict concurrency checking. Code that is not a SwiftUI view or the app's composition SHALL live in local Swift packages under `src/ios/Packages/`: `GrimoireData`, `GrimoireEvents`, `GrimoireCollection`, `GrimoirePortability`, and `GrimoireRecognition`. GRDB SHALL be the only third-party dependency, pinned to an exact version; adding another MUST be recorded as a decision in an OpenSpec change's design. Only the app target SHALL depend on `GrimoireEvents`.

#### Scenario: Build and test on a simulator
- **WHEN** `pnpm ios:test` runs on a Mac with Xcode and an iOS 27 iPhone simulator
- **THEN** the scheme builds and the test plan runs the app's tests and the tests of all five packages

#### Scenario: A package needs a new dependency
- **WHEN** a change wants a Swift dependency other than GRDB
- **THEN** its design records the decision before the dependency is added

### Requirement: Local Signing Configuration
The project SHALL take its build settings from the committed `src/ios/Config/Shared.xcconfig`, which SHALL optionally include `src/ios/Config/Local.xcconfig`. `Local.xcconfig` SHALL be ignored by Git and SHALL be the only place for the signing team id (`GRIMOIRE_DEVELOPMENT_TEAM`), the bundle identifier prefix (`GRIMOIRE_BUNDLE_ID_PREFIX`), and the recognition asset folder (`GRIMOIRE_RECOGNITION_ASSETS_DIR`); a committed `Local.example.xcconfig` SHALL show those keys with placeholder values. The repository MUST NOT contain a signing team id, an Apple ID, a personal bundle identifier prefix, a device identifier, or a recognition asset. A clone with no `Local.xcconfig` MUST build and test for the simulator.

#### Scenario: A fresh clone runs the tests
- **WHEN** a contributor without `Local.xcconfig` runs `pnpm ios:test`
- **THEN** the build uses the placeholder prefix, needs no signing team, and the tests run

#### Scenario: The owner installs on an iPhone
- **WHEN** the owner copies `Local.example.xcconfig` to `Local.xcconfig`, sets their team id and prefix, and runs the app from Xcode on their iPhone
- **THEN** the app is signed with free Apple signing, and `git status` shows no change

### Requirement: Deterministic Bundled Catalog Build
The repository SHALL provide `pnpm ios:catalog`, which reads the committed seed bundle in `src/catalog-seed/mtg` and writes `catalog.sqlite` and `catalog-manifest.json` to the Git-ignored `src/ios/Build/` folder. It SHALL keep a card row by the row rule of `catalog-management` "Full Default-Cards Dataset Selection", and SHALL fail without writing when its kept print, Oracle card, set, or symbol count differs from the seed manifest. It SHALL create the tables from the one schema file that `GrimoireData` also bundles, with an FTS5 table over Oracle names, type lines, and Oracle text. The catalog SHALL hold every kept print's identity, set, collector number, finishes, rarity, artist, Oracle text, legalities, and all six seed prices as the seed's decimal text, and the card's image URLs; it MUST NOT hold image data, rulings, Comprehensive Rules text, or the rules support manifest. Given the same seed bytes, schema file, builder version, and SQLite version, the command MUST write byte-identical files, and no clock, random value, or locale MAY affect them. The manifest SHALL record the seed date, the source date, the SHA-256 of each seed file, the schema's SHA-256 and version, the builder version, the SQLite version, the counts, and the catalog's SHA-256 and size. The command SHALL skip the build when the existing manifest matches those inputs, unless forced.

#### Scenario: Build twice
- **WHEN** the command builds the catalog twice from the same seed
- **THEN** both builds give the same `catalog.sqlite` bytes and the same manifest

#### Scenario: Build from shuffled rows
- **WHEN** the command builds the catalog from a seed with the same rows in another order
- **THEN** the build gives the same `catalog.sqlite` bytes, and the same manifest apart from `seed.cards_sha256`

#### Scenario: A reversible print's faces share an Oracle id
- **WHEN** a `reversible_card` row has no top-level `oracle_id` and all its faces carry the same one
- **THEN** the print is kept under that Oracle card

#### Scenario: The seed manifest disagrees
- **WHEN** the number of kept prints differs from the seed manifest's `print_count`
- **THEN** the command exits nonzero, names the count, and leaves any existing catalog unchanged

#### Scenario: Nothing changed
- **WHEN** the command runs again and the seed, schema, builder, and SQLite version match the manifest
- **THEN** it reports that the catalog is up to date and writes nothing

### Requirement: Read-Only Bundled Catalog
The app SHALL ship `catalog.sqlite` and `catalog-manifest.json` in its bundle, copied at build time by a build phase that MUST fail the build when either file is missing or was built from a different seed manifest. The app SHALL open the catalog read-only with SQLite's `immutable=1` parameter and MUST NOT write to it or beside it. On open, the app SHALL check that the catalog's schema version equals the version the app expects and that the manifest's counts match the catalog; when either check fails or the file cannot be opened, the app SHALL show that the card catalog could not be opened and SHALL keep the collection usable. Prices SHALL be read as exact decimals.

#### Scenario: Open the bundled catalog
- **WHEN** the app launches with a valid bundled catalog
- **THEN** it opens the catalog read-only, and no journal, WAL, or shared-memory file appears beside it

#### Scenario: The catalog is stale at build time
- **WHEN** the seed manifest changed after the last `pnpm ios:catalog`
- **THEN** the app build fails and says to run `pnpm ios:catalog`

#### Scenario: The schema version differs
- **WHEN** the bundled catalog's schema version is not the one the app expects
- **THEN** the app reports the catalog as unavailable instead of reading it

### Requirement: On-Device Collection Store
The app SHALL keep the owner's copies in `user.sqlite` in its Application Support folder, one row per physical copy, with the fields `id` (a lower-case UUID), `game`, `name`, `set_code`, `collector_number`, `catalog_print_id`, `finish`, `condition`, `notes`, `inserted_at`, and `updated_at`, and no quantity or owner column. The store SHALL enforce the web's values and limits: `finish` one of `nonfoil`, `foil`, `etched`, or the stored-only `unknown`; `condition` one of the six conditions of `collection-management` "Collection Field Normalization And Validation", defaulting to `near_mint`; `game` one of `mtg`, `pokemon`, `lorcana`, `yugioh`, or `other`, the values the web accepts, defaulting to `mtg`; `name` of 1 to 255 characters; `notes` absent or 1 to 255 characters; `set_code` upper case; timestamps as UTC text in whole seconds; and no text value holding a NUL character. Values SHALL be normalized by the same rules as that requirement before they are stored, and every write through the app's copy record SHALL store normalized values.

#### Scenario: Store a copy
- **WHEN** a copy with a lower-case set code, a trimmed name, and blank notes is normalized and saved
- **THEN** the row holds the upper-case set code, the trimmed name, no notes, and whole-second UTC timestamps

#### Scenario: Reject an invalid value
- **WHEN** any code writes a copy row with an unsupported game, finish, or condition, notes longer than 255 characters, or a lower-case set code
- **THEN** the database refuses the write

### Requirement: Append-Only User Database Migrations
The user database SHALL be created and changed only by migrations registered in one ordered list, each identified as `NNNN_name`. A migration SHALL create only tables, indexes, and rows its own change owns and MUST NOT alter or drop another change's table, and a shipped migration MUST NOT change. Identifier blocks of ten SHALL be reserved per change in its design, so changes built in parallel never reuse an identifier; a migration registered before migrations already applied SHALL still be applied. The app MUST NOT erase or recreate the database on a schema change in any build configuration. Each migration SHALL apply atomically. When the database has a migration the build does not register, or it cannot be opened, or a pending migration fails before the real file is changed, the app SHALL refuse to open it, SHALL leave the file as it found it, and SHALL say so in place of the collection. When a migration fails while the real file is being migrated, the file SHALL be left at a valid earlier state that the next open continues from, and the app SHALL say so in place of the collection.

#### Scenario: Changes merge in a different order than their numbers
- **WHEN** a database has migrations `0001` and `0030` applied and a later build also registers `0010`
- **THEN** opening the database applies `0010` and leaves the others and their data unchanged

#### Scenario: An older build opens a newer store
- **WHEN** a build opens a user database that carries a migration the build does not register, or that cannot be opened, or whose pending migration fails before the file is changed
- **THEN** the app refuses to open the store, shows on the Collection tab that the collection could not be opened and was not changed, keeps the other tabs working, and leaves the file exactly as it was

#### Scenario: A migration fails partway through the real file
- **WHEN** a migration fails while the real file is being migrated, as on a full disk
- **THEN** every migration applied before it stays committed, the file is a valid earlier state, the app shows that the collection could not be opened, and the next open applies what is still pending

#### Scenario: A Debug build never erases
- **WHEN** a Debug build finds a schema it does not expect
- **THEN** it refuses the store as above and never deletes or recreates the database

### Requirement: Print Links Kept As Written
The phone MUST NOT clear or change a copy's `catalog_print_id` because its own bundled catalog lacks that print: the id may name a print newer than the phone's catalog, from a web backup, or one a newer catalog dropped. A copy whose print id the bundled catalog cannot resolve SHALL keep the id exactly as written. This differs from the web's `collection-management` "Catalog Replacement Keeps Collection Copies", which clears the link, because the phone's catalog may be older than the data it holds. On the first launch whose bundled catalog hash differs from the hash recorded in the user database, the app SHALL count the copies whose print ids the catalog cannot resolve, SHALL change no copy, and SHALL record the new hash.

#### Scenario: A new build lacks a print a copy references
- **WHEN** the app launches with a catalog that lacks the print a copy references
- **THEN** the copy keeps every field, including its `catalog_print_id`, and the launch's `catalog_updated` event counts it as unresolved

#### Scenario: A copy names a print the catalog never held
- **WHEN** reconcile runs with a copy whose `catalog_print_id` the bundled catalog never held
- **THEN** the copy is kept byte-for-byte and counted in `unresolved_copies`

#### Scenario: The catalog did not change
- **WHEN** the bundled catalog's hash equals the recorded one
- **THEN** no copy is read for reconciliation and none is changed

### Requirement: Local Usage Log
The app SHALL record named usage events in its Usage Log, so named in the interface, in `events.sqlite` in its Application Support folder, separate from the user database. Each event SHALL carry an identifier, a name, its UTC time in milliseconds, the app version, a session identifier, the event's schema version, and a payload that is a JSON object of at most 8 keys and at most 512 bytes. Payload values MUST be integers, finite numbers, booleans, or tokens from a fixed list declared with the event; payloads MUST NOT contain card names, search text, notes, file names, or any other free text, and the event types SHALL make free text impossible to record. A session SHALL start on a cold launch and when the app becomes active after at least 30 minutes in the background. Recording MUST NOT block the interface or report an error to the reader. When more than 50,000 events are stored, the oldest SHALL be deleted until 45,000 remain. Nothing in the log SHALL leave the phone except through an export the reader starts.

#### Scenario: Record an event
- **WHEN** the reader selects the Search tab
- **THEN** one `tab_selected` event with payload `{"tab":"search"}` is stored with its time, app version, session, and schema version

#### Scenario: Reach the cap
- **WHEN** an event is recorded while 50,000 are stored
- **THEN** the oldest events are deleted until 45,000 remain, and the user database is untouched

#### Scenario: A write fails
- **WHEN** the event store cannot write an event
- **THEN** the event is dropped, a failure count rises, and the reader sees nothing

### Requirement: Usage Event Contract
Each change that adds events SHALL add its own requirement holding its own event table in the `ios-application` or `ios-card-scanning` capability, and SHALL NOT modify another change's event table. An event table's header SHALL be `| Event | Recorded When | Payload |`; its Payload cell SHALL be `none` or items separated by `;`, each `` `key` int ``, `` `key` number ``, `` `key` bool ``, or `` `key` token: `a`, `b` ``. Each event type in code SHALL declare its payload in the same grammar. A script test run by `pnpm test:scripts` SHALL read the event tables of the main specs and of every active change and the event types in `GrimoireEvents`, and SHALL fail when an event in code appears in no main spec and no active change, when an event in a main spec is missing from code, or when an event on both sides differs in payload keys, kinds, or token values. An event that appears only in an active change MAY be missing from code. An event's meaning or payload SHALL change only with a new schema version for that event.

#### Scenario: Code adds an unlisted event
- **WHEN** an event type is added to `GrimoireEvents` and no main spec or active change lists it
- **THEN** the contract test fails and names the event

#### Scenario: A main spec lists an event the code lacks
- **WHEN** a main spec event table lists an event that no event type declares
- **THEN** the contract test fails and names it

#### Scenario: A planned change lists events not yet built
- **WHEN** a change lands on the trunk as `planned` with an event table whose events have no code yet
- **THEN** the contract test passes

#### Scenario: A token value differs
- **WHEN** a spec row lists token values that differ from the event type's declared tokens
- **THEN** the contract test fails and names the event and the key

### Requirement: App Usage Events
The app SHALL record these events:

| Event | Recorded When | Payload |
| --- | --- | --- |
| `app_opened` | The app becomes active | `cold_start` bool; `new_session` bool |
| `tab_selected` | The reader selects a tab; not the tab restored at launch | `tab` token: `collection`, `search`, `scan`, `settings` |
| `export_done` | An export file is written and offered to the reader | `kind` token: `usage_events`, `backup`, `scan_records`; `item_count` int |
| `usage_log_cleared` | The reader clears the usage log | `removed_count` int |
| `catalog_updated` | A launch opens a catalog whose hash differs from the recorded one | `print_count` int; `unresolved_copies` int; `first_install` bool |

#### Scenario: First launch after install
- **WHEN** the app launches for the first time
- **THEN** it records `catalog_updated` with `first_install` true and `unresolved_copies` 0, and `app_opened` with `cold_start` and `new_session` true

#### Scenario: Return within a session
- **WHEN** the app returns to the foreground 10 minutes after it was backgrounded
- **THEN** it records `app_opened` with `cold_start` false and `new_session` false

### Requirement: Usage Log Export And Clear
Settings SHALL let the reader export the usage log as a JSON Lines file named `grimoire-usage-events-<UTC time>.jsonl` and offer it through the share sheet. The file's first line SHALL be a header with `format` `grimoire-usage-events`, `version` 1, `exported_at`, `app_version`, and `event_count`; each following line SHALL be one event in storage order with sorted keys. Settings SHALL let the reader clear the log after a confirmation that states how many events it deletes. The repository SHALL provide `pnpm ios:events-report <file>`, which reads only that file and reports its date range, session count, count per event, events per day, and the median and 90th percentile of each numeric payload field, as text or with `--json`.

#### Scenario: Export the log
- **WHEN** the reader chooses Export Usage Log with 2 events stored
- **THEN** a file with a header and 2 event lines is offered, and `export_done` is recorded with kind `usage_events` and `item_count` 2

#### Scenario: Clear the log
- **WHEN** the reader chooses Clear Usage Log and confirms
- **THEN** every stored event is deleted, the copies are untouched, and `usage_log_cleared` is recorded with the number removed

#### Scenario: Cancel the clear
- **WHEN** the reader chooses Clear Usage Log and cancels
- **THEN** no event is deleted

#### Scenario: Read an export on the Mac
- **WHEN** the owner runs `pnpm ios:events-report` on an exported file
- **THEN** it prints the report, and a file that is not a usage events export is refused with a nonzero exit

### Requirement: App Shell
The app SHALL open to a tab bar with Collection, Search, Scan, and Settings, in that order, and SHALL restore the last selected tab, opening Collection on first launch. A tab whose tool is not built SHALL show its title and a sentence saying so. Settings SHALL show the bundled catalog's card data date, price date, and Oracle card, print, and set counts; the usage log's event count with Export Usage Log and Clear Usage Log; and About Grimoire with the app version. The app SHALL follow the system's light or dark appearance, SHALL offer no in-app appearance control, and SHALL support Dynamic Type. The interface SHALL call the event log the Usage Log.

#### Scenario: Open the app
- **WHEN** the reader opens the app for the first time
- **THEN** the Collection tab is selected and the four tabs show in order

#### Scenario: Read the catalog facts
- **WHEN** the reader opens Settings
- **THEN** it shows the bundled catalog's data date and its counts from the catalog manifest

### Requirement: Design System On The Phone
The app's colours SHALL be asset-catalog colour sets, and its spacing, padding, radii, stripe and focus widths, control height, elevation, and motion SHALL be Swift constants, all generated from the palette and foundations blocks of `src/frontend/src/app/styles.css`, with light and dark values from the light and dark palette blocks. A script test run by `pnpm test:scripts` SHALL fail when a committed generated file differs from what the generator writes. Text SHALL use Dynamic Type text styles by a fixed mapping from the web's type tokens. Display headings, card names set as headings, and the navigation bar's large and inline screen titles SHALL use the system font at semibold weight, and other text SHALL use the system font; the app MUST NOT use the system serif design, although the web's headings keep its serif family. Labels SHALL follow the web's interface copy conventions: Title Case labels and sentence-case sentences.

#### Scenario: A web palette colour changes
- **WHEN** a palette value in `styles.css` changes and the generated colour sets are not regenerated
- **THEN** `pnpm test:scripts` fails and names the drift

#### Scenario: The reader uses a larger text size
- **WHEN** the reader raises the system text size
- **THEN** every label and heading in the app grows with it

#### Scenario: Headings use the system font
- **WHEN** the reader opens Lightning Bolt's card detail from Search
- **THEN** the screen title, the card name, and the Prints heading are set in the system font at semibold weight, not in the system serif

### Requirement: App Icon From The Owner's Emblem
The app's icon SHALL be a single opaque 1024-pixel image made from the Repository Owner's Grimoire emblem art, from which iOS derives every icon size and appearance. The About screen SHALL show the emblem as the brand mark.

#### Scenario: The app is installed
- **WHEN** the app is installed on an iPhone
- **THEN** the home screen and Settings show the Grimoire emblem as its icon

### Requirement: Data And Trademark Notices In The App
The app SHALL have an About Grimoire screen that states: that card data and prices, and the mana and set symbol images bundled in the app, come from Scryfall, that card images load from Scryfall on view, and that Grimoire is not produced by or endorsed by Scryfall; that Magic: The Gathering names, card text, mana symbols, set symbols, and other game content belong to Wizards of the Coast; Wizards of the Coast's Fan Content Policy notice, verbatim as in the README's `Data And Trademarks` section; and that the MIT license covers only Grimoire's own code and documentation. A script test run by `pnpm test:scripts` SHALL fail when the app's Fan Content Policy notice or Scryfall non-endorsement sentence differs from the README's.

#### Scenario: Read the notices
- **WHEN** the reader opens About Grimoire
- **THEN** the screen shows the Scryfall, Wizards of the Coast, Fan Content Policy, and license notices, and says the symbol images come from Scryfall

#### Scenario: The README notice changes
- **WHEN** the README's Fan Content Policy notice changes and the app's does not
- **THEN** `pnpm test:scripts` fails

### Requirement: Offline Catalog Search
The Search tab SHALL search the bundled catalog with no network, by card and face names only, as `catalog-management` "Readiness-Gated Concept Search And Browse" limits the web: type lines, Oracle text, and flavor text MUST NOT match. Search SHALL start at 2 code points of text, MUST accept at most 200, and SHALL match every word of the text as a word prefix, and, when the text has at least 3 code points, SHALL also match names containing the text as a contiguous substring, ignoring case for ASCII letters only, as the web's search does. It SHALL rank an exact name first, then names that start with the text, then other word-prefix matches by full-text rank, then names matched only as a substring, each tier in name order. Results SHALL hold one row per Oracle card, in pages of 50, each with its name, mana cost, type line, print count, and the owner's copies of the card. The search SHALL apply the set, rarity, colour identity, and card type filters of `catalog-management` "Print-Aware Catalog Filtering": set and rarity satisfied by the same print, every selected colour in the colour identity with `C` alone meaning an empty identity, and card types matched as case-insensitive substrings of the type line with the web's top-level type options. A card whose only prints are special prints, by the rule of `catalog-management` "Catalog Card Presentation Semantics", MUST NOT appear in results.

#### Scenario: Search by word prefixes
- **WHEN** the reader types `light bol`
- **THEN** Lightning Bolt appears once, however many prints it has, and its row shows its print count and the owner's copies

#### Scenario: Find a name by a substring inside a word
- **WHEN** the reader types `bolt`
- **THEN** cards with a word starting with `bolt` come first, followed by cards whose names contain `bolt` only inside a word, such as Thunderbolt

#### Scenario: Rules text does not match
- **WHEN** the reader types a word that occurs only in Oracle text
- **THEN** no card is found and the screen says nothing matches

#### Scenario: Combine set and rarity
- **WHEN** a card has a print in the selected set and a print at the selected rarity but no print with both
- **THEN** the card is not a result

#### Scenario: Colorless alone
- **WHEN** the only selected colour is `C`
- **THEN** only cards with an empty colour identity are results, and selecting `C` with `R` gives no results

#### Scenario: Search offline
- **WHEN** the phone has no network
- **THEN** search returns the same results as online

### Requirement: Card Detail On The Phone
Card detail SHALL show the card's name, mana cost, type line, Oracle text of every face, and the shown print's artist, with mana symbols drawn from the bundled symbol list and no network request. The card's name SHALL start a row that ends with its mana cost, aligned to the trailing edge; a multi-face card SHALL show its full name as the heading and then one such row per face, each face's name with that face's mana cost. When a name and its mana cost do not fit side by side on one line at the reader's text size, the mana cost SHALL move below the name, aligned to the leading edge. The type line, the Oracle text, and the artist SHALL be aligned to the leading edge below. Each face's Oracle text SHALL sit in a bordered panel on the app's surface color, set apart from the screen's background. Words in text with symbols SHALL be spaced as the same words in plain text, with no extra gap between two words, so the text never looks justified; a hair of space SHALL separate a symbol from a neighboring word or symbol on its line, and no space SHALL be added at a line's start or end. Text SHALL never draw outside the space laid out for it, so Oracle text never overlaps the artist or anything else below it, at any screen width or text size. It SHALL list every print of the card, newest release first, each with its set code, collector number, set name, release date, prices, and the owner's copies of that print. Prices SHALL follow the `en-US` rules of `catalog-management` "Catalog Card Presentation Semantics": the USD prices when any exists, otherwise the EUR prices, rounded half up to two decimals. The screen SHALL state one price date, the oldest price date among the prints it shows, and SHALL add that the prices may be out of date when that date is more than 7 days ago. A print Scryfall no longer lists SHALL say so. It MUST NOT show rulings or Comprehensive Rules text.

#### Scenario: Open a card offline
- **WHEN** the reader opens Lightning Bolt with no network
- **THEN** its text and every print with prices show, the price date is the bundled catalog's, and the image shows a placeholder saying it is not downloaded

#### Scenario: Card detail without the user database
- **WHEN** the user database failed to open and the reader opens Lightning Bolt
- **THEN** every print shows its bundled prices, and the screen shows no owned count and offers nothing to add

#### Scenario: Old prices
- **WHEN** the oldest price date among the prints shown is 8 days ago
- **THEN** the screen shows that date and says the prices may be out of date, and at exactly 7 days it shows no warning

#### Scenario: Only EUR prices
- **WHEN** a print has EUR prices and no USD price
- **THEN** its row shows the EUR prices with a `€` prefix

#### Scenario: Name and mana cost on one row
- **WHEN** the reader opens Lightning Bolt at the default text size
- **THEN** the name is on the leading side and the `{R}` cost on the trailing side of the same row, and the type line, the Oracle text panel, and the artist are below, aligned to the leading edge

#### Scenario: A multi-face card
- **WHEN** the reader opens Fire // Ice
- **THEN** the heading reads "Fire // Ice", and a row for Fire ends with `{1}{R}` and a row for Ice ends with `{1}{U}`, each followed by its type line and its Oracle text panel

#### Scenario: An accessibility text size
- **WHEN** the reader opens Prodigal Pyromancer at the largest accessibility text size
- **THEN** the mana cost sits below the name, aligned to the leading edge, and no text is cut off or overlapped

#### Scenario: Words are spaced as plain text
- **WHEN** a line of Oracle text holds no symbol
- **THEN** it is as wide as the same line drawn as plain text, to within one pixel per word

#### Scenario: Long Oracle text at any width
- **WHEN** the app draws the Oracle text of Greater Morphling at any width from 300 to 400 points
- **THEN** nothing is drawn below the space laid out for the text, and the artist below it is never covered

### Requirement: Card Image Cache
The app SHALL load a card image from the image link the catalog or a refresh gives only when a screen shows it, and SHALL keep downloaded images on disk in its caches folder. When the cache exceeds 300 MB it SHALL delete the least recently used images until at most 240 MB remain. At most 4 images SHALL download at once. A missing or failed image SHALL show a placeholder and MUST NOT show an error; the placeholder SHALL show the card's name, and when the phone is offline SHALL say the image is not downloaded, except a print thumbnail in a print list, whose placeholder is blank. Images MUST be shown whole, never cropped, so the artist and copyright line stay visible. Settings SHALL show the cache's size and SHALL let the reader clear it after a confirmation.

#### Scenario: View a card twice
- **WHEN** the reader views a card online and later views it again offline
- **THEN** the second view shows the image from the cache with no request

#### Scenario: The cache passes its cap
- **WHEN** a download brings the cache above 300 MB
- **THEN** the least recently used images are deleted until the cache holds at most 240 MB, and the image just downloaded is kept

#### Scenario: Clear the cache
- **WHEN** the reader clears the image cache and confirms
- **THEN** every cached image is deleted and the collection is unchanged

#### Scenario: A missing image
- **WHEN** card detail shows a card whose image is not cached while the phone is offline
- **THEN** the card's image shows a placeholder with its name and "Image not downloaded.", and each print thumbnail shows a blank placeholder

### Requirement: Progressive Catalog Refresh
When online, the app SHALL refresh print prices, finishes, and image links from Scryfall's `/cards/collection` endpoint with at most 75 print identifiers per request, one request at a time, each starting at least 600 ms after the previous one, with a `User-Agent` naming the app and its version and an `Accept` header of `application/json`. Requests MUST carry only print identifiers and MUST NOT carry any account, contact, or device value. Only prints the bundled catalog holds SHALL be requested. A print SHALL be successfully fetched at most once in 24 hours, or once in 7 days after Scryfall reported it not found. The app SHALL refresh the collection's due prints each time it becomes active, unless the system's Low Data Mode is on, and SHALL refresh a card's due prints when the reader opens that card. On a `429` answer it SHALL wait the `Retry-After` time, or 60 seconds, and retry once; on a server error, timeout, or connection error it SHALL retry after 2, 4, and 8 seconds; after a run stops on either, no run of any kind, including one for an opened card or Refresh Now, SHALL start for 1 hour, and Settings SHALL say when refresh will try again and SHALL disable Refresh Now until then. A run SHALL stop when the app leaves the foreground or the network is lost, and SHALL keep every batch already received. Refresh MUST NOT block any screen, and MUST NOT change any copy. Settings SHALL show the refresh status and offer Refresh Now when a collection print is due and no back-off is pending.

#### Scenario: Refresh a collection
- **WHEN** the app becomes active online with 150 collection prints never refreshed
- **THEN** it sends 2 requests of 75 and 75 identifiers at least 600 ms apart and records the refreshed values for each print

#### Scenario: Refresh at most daily
- **WHEN** the app becomes active again 3 hours after every collection print was refreshed
- **THEN** it sends no request

#### Scenario: Scryfall asks the app to slow down
- **WHEN** a request is answered `429` with `Retry-After: 5`, and the retry is answered `429` again
- **THEN** the app waits 5 seconds before the retry, ends the run, keeps the batches already received, and starts no automatic run for 1 hour

#### Scenario: Back-off covers opened cards and Refresh Now
- **WHEN** a run ended on a second `429` 10 minutes ago and the reader opens a card or looks at Settings
- **THEN** no request is sent for the card, and Refresh Now is disabled with the time refresh will try again

#### Scenario: A copy names a print the catalog lacks
- **WHEN** a collection copy's `catalog_print_id` names no print in the bundled catalog
- **THEN** that id is never sent to Scryfall

#### Scenario: Open a card that is not in the collection
- **WHEN** the reader opens a card online whose prints were never refreshed
- **THEN** the app requests that card's prints ahead of any other due prints

#### Scenario: Leave the app mid-run
- **WHEN** the app leaves the foreground during a run
- **THEN** the run stops, and the next activation requests only the prints still due

### Requirement: Refreshed Print Values
The app SHALL keep refreshed print values in its own database table, never in the bundled catalog. A refreshed value SHALL apply only when it was fetched after the bundled catalog's source date; then the print's six prices, its finishes, and its image links SHALL be the refreshed ones, including a refreshed absent price, and the print's price date SHALL be the fetch date. Otherwise every value SHALL be the bundled catalog's. A print's name, set code, collector number, and Oracle card SHALL always come from the bundled catalog. When Scryfall reports a print not found, the app SHALL keep the print's bundled values, SHALL say that Scryfall no longer lists it, and MUST NOT change any copy's print reference. The app MUST NOT clear a copy's `catalog_print_id` because its catalog lacks that print; such a copy SHALL keep the identifier, SHALL be valued `missing_price`, and SHALL show that its print is not in this catalog, with an optional way to choose a printing.

#### Scenario: A refreshed price overrides the build price
- **WHEN** the bundled catalog prices a print at `$1.00` and a refresh after the catalog's source date returns `$1.40`
- **THEN** the print, the copies' groups, and the collection's value use `$1.40`, dated the refresh day

#### Scenario: A newer build retires an older refresh
- **WHEN** a new build's catalog has a source date later than a print's last refresh
- **THEN** the print uses the new catalog's values until it is refreshed again

#### Scenario: Scryfall no longer lists a print
- **WHEN** a refresh reports a collection print not found
- **THEN** its copies keep their print reference and value from the bundled catalog, and the print says Scryfall no longer lists it

#### Scenario: A copy's print is not in this catalog
- **WHEN** a copy's `catalog_print_id` names no print in the bundled catalog
- **THEN** the copy keeps that identifier, its group is valued `missing_price`, and the group offers to choose a printing

### Requirement: Phone Collection Grouping And Order
The phone SHALL group copies by the rule of `collection-management` "Per-Copy Persistence And Exact Grouping": copies group only when `game`, `name`, `set_code`, `collector_number`, `catalog_print_id`, `finish`, `condition`, and `notes` are all equal. A group SHALL be identified by its lowest copy identifier in lower-case text order, as `collection-management` "Deterministic Representative Copy And Group Resizing" requires. The Name order and the Highest Value order SHALL be those of `collection-management` "Collection Aggregates And Ordering". The phone SHALL also offer Recently Added, which orders groups by their newest copy's `inserted_at`, newest first, with ties in the Name order.

#### Scenario: Copies that differ only in notes
- **WHEN** two copies of one print differ only in notes
- **THEN** the collection shows two groups

#### Scenario: Sort by value
- **WHEN** the reader sorts by Highest Value
- **THEN** priced groups come first by estimated value, highest first, then unpriced groups, with ties ordered by the web's name-and-identity key: the lower-cased name, set code, collector number, finish, and condition, then notes, present before absent and lower-cased, with strings compared by UTF-8 bytes and a missing set code or collector number compared as empty

#### Scenario: Sort by Recently Added
- **WHEN** the reader adds a copy to an existing three-copy group and sorts by Recently Added
- **THEN** that group is first

### Requirement: Phone Collection Valuation And Totals
The phone SHALL value groups by the rule of `collection-management` "Finish-Aware And Condition-Aware Valuation", using the refreshed print values when they apply: `nonfoil` uses the USD price; `foil` the foil price, else the USD price; `etched` the etched price, else the foil price, else the USD price; and the estimate SHALL be the unit price times the copy count times the condition multiplier: `mint` 1.10, `near_mint` 1.00, `light_played` 0.85, `moderately_played` 0.70, `heavily_played` 0.50, and `damaged` 0.30, computed in exact decimals and rounded half up to cents only for display. A group SHALL be `missing_finish` when its finish is `unknown` and it has a print, and `missing_price` when it has no print in this catalog or no price after fallback. The Collection screen SHALL show the total value of priced groups only, the copy count, and the group count for the whole collection whatever the search or filters, with the number of groups that have no price and the oldest price date among priced groups.

#### Scenario: Value a foil group with a fallback
- **WHEN** a three-copy Light Played foil group's print has no foil price and a USD price of `$1.20`
- **THEN** the group's unit price is `$1.20` and its estimate is `$3.06`

#### Scenario: Value a group with an unknown finish
- **WHEN** a group stored with finish `unknown` has a print
- **THEN** it is `missing_finish`, shows no price, and adds nothing to the total

#### Scenario: Totals ignore the search
- **WHEN** the reader searches the collection
- **THEN** the value, copy, and group tiles still describe the whole collection

### Requirement: Phone Collection Search And Filters
The Collection screen SHALL search groups by card name, set code, or notes, ignoring case, as `collection-management` "Collection Search" does on the web, with the text trimmed and then cut to at most 200 code points, and SHALL say how many groups of the whole collection match. It SHALL filter groups by finish, condition, and price (all, priced, or no price), show each active filter as a removable chip, and show a no-match state with Clear Search when groups exist but none match.

#### Scenario: Search by set code
- **WHEN** the reader types `m10`
- **THEN** every group whose set code contains `M10` shows, and the status says how many of all groups match

#### Scenario: Filter to unpriced groups
- **WHEN** the reader chooses No Price
- **THEN** only `missing_price` and `missing_finish` groups show

### Requirement: Phone Collection Changes
The phone SHALL let the reader edit a group, edit one copy, delete a group, and delete one copy, each in one transaction that leaves every copy unchanged when it fails. A group edit SHALL apply `collection-management` "Atomic Partial Group Mutation" and "Deterministic Representative Copy And Group Resizing": the changed fields apply to every copy of the group, and a new copy count keeps the addressed copy and the oldest other copies, deletes the rest, and adds copies for an increase. A copy edit SHALL change that copy alone. Every change SHALL apply `collection-management` "Catalog-Backed MTG Identity", "Collection Field Normalization And Validation", "Catalog Finish Availability And Unknown Finish", and "Collection Input Bounds", with the finishes of the print's refreshed values when they apply. An MTG group with no print MUST be given a valid print before an edit saves, as the web requires, except while the catalog is unavailable. A group whose print id is not in this catalog SHALL allow changes to condition, notes, and copies that keep its print id and finish as written, SHALL refuse a finish change that does not come with a new valid print, and SHALL allow choosing a valid print. While the catalog is unavailable, every group, including an MTG group with no print, SHALL allow changes to condition, notes, and copies that keep its print id (or its absence) and finish as written, and SHALL refuse a print or finish change. A new print SHALL keep the finish when the print offers it and otherwise take the print's default finish. Every write that changes a copy SHALL set its `updated_at` to the later of now and its `inserted_at` plus one second. Deleting a group or a copy SHALL ask for a confirmation that names the number of copies.

#### Scenario: Reduce a group
- **WHEN** the reader lowers a five-copy group to two copies from its detail
- **THEN** the addressed copy and the oldest other copy remain and three copies are deleted

#### Scenario: Edit a group whose print is not in this catalog
- **WHEN** the reader changes the condition of a group whose print id the catalog lacks
- **THEN** the change saves and every copy keeps its print id and finish, while a finish change on that group is refused unless it comes with a new valid print

#### Scenario: Edit while the catalog is unavailable
- **WHEN** the catalog failed to open and the reader changes the notes of an MTG group with no print
- **THEN** the change saves, while choosing a print for any group is refused

#### Scenario: Edit one copy
- **WHEN** the reader changes one copy of a three-copy group to Light Played
- **THEN** that copy forms its own group and the other two keep their group

#### Scenario: Refuse a finish the print does not offer
- **WHEN** the reader sets Foil on a print that offers only nonfoil
- **THEN** the edit is refused and no copy changes

#### Scenario: Edit in the same second as the add
- **WHEN** a copy is edited in the same second it was added
- **THEN** its `updated_at` is one second after its `inserted_at`

#### Scenario: Cancel a delete
- **WHEN** the reader deletes a three-copy group and cancels the confirmation
- **THEN** every copy stays

### Requirement: Phone Copy Add Path
Every surface of the app that adds copies (search, quick add, the collection, scanning, and ManaBox import) SHALL add them through one collection service that applies `collection-management` "Catalog-Backed MTG Identity", "Collection Field Normalization And Validation", "Catalog Finish Availability And Unknown Finish", and "Collection Input Bounds", stores each copy with `inserted_at` equal to `updated_at` in whole seconds, and returns the identifiers it inserted. An add SHALL take 1 to 5,000 copies of one identity; a batch SHALL take at most 25,000 copies in one transaction, adding all or none. A finish SHALL be the print's default finish (the first it offers of nonfoil, foil, and etched, or nonfoil when it declares none), an exact finish that MUST be refused when the print does not offer it, or a preferred finish that falls back to the print's default and reports the fallback. An add of the same identity as an existing copy SHALL copy all eight grouping fields of that copy and MUST be refused when that copy's finish is `unknown` or its MTG print is absent or not in this catalog. Every add MUST be refused while the catalog is unavailable. Each add SHALL carry its source, one of `search`, `quick_add`, `collection`, `scan`, or `import` (ManaBox import). Restoring a backup is not an add: it keeps copy identifiers and timestamps from the file and SHALL follow the phone's backup requirements instead.

#### Scenario: Add with a preferred finish the print lacks
- **WHEN** a scan adds a copy with preferred finish Foil of a print that offers only nonfoil
- **THEN** one nonfoil copy is saved and the result reports the fallback

#### Scenario: A batch with one bad identity
- **WHEN** a ManaBox import batch holds one print identifier the catalog lacks
- **THEN** the batch is refused and no copy is added

### Requirement: Phone Owned Counts And Add One
The phone SHALL show the owner's copies of each Oracle card on search results and the Add Cards screen's options, and of each print on card detail, as "Owned: {n}" or "Not Owned", counting only copies whose print is in this catalog, as `collection-management` "Owned Count Lookup" counts on the web. While a count is not yet known it MUST show nothing. Each print row of card detail SHALL offer an Add button, whose accessible name is "Add {SET} #{number}", which adds one copy of that print in its default finish, Near Mint, with no notes, and SHALL show "Added 1 {name} ({SET} #{number}). You now own {n}." with Undo, replacing any earlier notice from a print row's Add. Group detail SHALL offer Add One More, which adds one copy with the group's exact identity and offers Undo the same way.

#### Scenario: Add one copy from card detail
- **WHEN** the reader holding 4 copies of Lightning Bolt M10 #146 presses its Add
- **THEN** the notice reads "Added 1 Lightning Bolt (M10 #146). You now own 5." and the row shows "Owned: 5"

#### Scenario: Only the last print row add can be undone from a notice
- **WHEN** the reader presses Add on two print rows in turn
- **THEN** one notice shows, and its Undo removes the second print's copy

#### Scenario: The row's button
- **WHEN** the reader looks at Lightning Bolt's M10 #146 print row with VoiceOver on
- **THEN** its button shows "Add" and VoiceOver reads it as "Add M10 #146"

### Requirement: Phone Quick Add
The phone SHALL offer an Add Cards screen, titled "Add Cards" and opened by the Collection toolbar's Add button, mirroring the web's "Quick Add Page": Finish (Print Default or Foil), Condition (Near Mint by default), and Set (Any Set) settings that stay until changed; a Card Name field that from 2 code points lists up to 8 cards limited to the set, each with a print, its print count, and the owner's copies; Return or the screen's Add button adds one copy of the option's print with the settings and keeps the field focused with its text selected; Other Prints lists the card's prints in the set, each with an Add button, whose accessible name is "Add {SET} #{number}", that adds one copy of that print with the settings; and Full Form opens the full add form for the print. Return while results for the current text are pending SHALL wait for them and add their first option, and MUST NEVER add an option from earlier text. A Foil setting on a print without a foil finish MUST add nothing and SHALL say "{SET} #{number} has no foil finish. Choose another print, or set Finish to Print Default." Each add SHALL appear at the top of an Added This Visit list with Undo, and a successful add MUST NOT raise a notice. Undo MUST NOT scroll the list to the Card Name field, whether or not the on-screen keyboard shows.

#### Scenario: Add cards in a loop
- **WHEN** the reader types `counter` and presses Return, then types `bolt` and presses Return
- **THEN** one copy of each card's shown print is saved in Near Mint with its default finish, and the list shows the Lightning Bolt add above the Counterspell add

#### Scenario: Return before results arrive
- **WHEN** the reader types `bolt` after `counter` and presses Return while the `bolt` results are pending
- **THEN** the first `bolt` option is added and no Counterspell copy is added

#### Scenario: Refuse foil
- **WHEN** Finish is Foil and the reader adds a print with only a nonfoil finish
- **THEN** nothing is saved and the screen says the print has no foil finish

#### Scenario: Open the Add Cards screen
- **WHEN** the collection and the catalog are open and the reader taps Add in the Collection toolbar
- **THEN** a screen titled "Add Cards" opens with its Card Name field, and its main action reads "Add"

#### Scenario: Undo keeps the list's place
- **WHEN** the reader adds cards by typing, scrolls down to Added This Visit, and taps Undo on a row, with the on-screen keyboard shown or hidden
- **THEN** the row reads "Removed", the list stays where it was, and the Card Name field keeps its focus

### Requirement: Phone Exact Add Undo
Undo after a print row's Add, Add One More, or an add on the Add Cards screen SHALL remove exactly the copies that add inserted, as `collection-management` "Exact Add Undo" does on the web: in one transaction it SHALL delete each listed copy whose `updated_at` equals its `inserted_at`, keep and count as changed each listed copy edited since, and count as missing each listed identifier that names no copy. It MUST NOT remove any other copy. A copy whose print is not in this catalog SHALL still be removed when untouched. The app SHALL report the outcome as "Removed", "Kept: changed since it was added", or "Already removed" on the Add Cards screen, and with the web's notice sentences elsewhere. The full Add To Collection form SHALL NOT offer Undo.

#### Scenario: Undo an add
- **WHEN** the reader adds one copy to a three-copy group with Add One More and presses Undo
- **THEN** only the added copy is removed and the group holds three copies

#### Scenario: Keep a copy edited after the add
- **WHEN** the reader adds a copy, changes its condition, and presses Undo on the add
- **THEN** the copy stays with the new condition and the app says it was changed after it was added, so it was kept

#### Scenario: Undo twice
- **WHEN** the reader presses Undo on an Added This Visit row whose copy was already deleted
- **THEN** nothing is deleted and the row reads "Already removed"

### Requirement: Web Text Case Table For The Phone
The repository SHALL keep, in `src/contracts/text/case-v1.json`, every Unicode scalar value whose full or simple lower case (the web's `TextCaseMapping.Downcase` and `Rune.ToLowerInvariant`) or full or simple upper case (`TextCaseMapping.Upcase` and `Rune.ToUpperInvariant`) differs from itself, with those mappings. The table SHALL be written by the web's code in .NET's invariant globalization mode, as production runs, since production loads no ICU. A .NET test SHALL fail, on any host, when a scalar that both the file and the host map has a different mapping, or when any of `TextCaseMapping`'s own overrides (U+0130's lower case, its SpecialCasing upper-case entries, and U+0131's upper case) differs; a scalar that only one side maps SHALL be tolerated when it is at or above U+0250, or when it is U+017F's upper case, or U+019B's upper case in the table alone, because a host that loads ICU can map letters that invariant mode does not, and an ICU older than the runtime's Unicode data can miss letters that invariant mode maps (U+019B gained its upper case, U+A7DC, in Unicode 16); any other one-sided scalar below U+0250 SHALL fail the test. The phone's collection, catalog, and import code (name order, search, set codes, ManaBox keys) SHALL lower-case and upper-case text from this table, generated into its Swift source with a drift check that runs without Xcode, and MUST NOT use its system's Unicode case data. Code that mirrors the recognition lab's own casing is outside this rule.

#### Scenario: The web's mapping changes
- **WHEN** a change alters `TextCaseMapping.Downcase` for U+0130, or the mapping of a code point that both the table and the host map, without rewriting the table
- **THEN** the .NET table test fails

#### Scenario: A newer host ICU
- **WHEN** the test runs on a host whose ICU maps a letter, such as U+A7CE (added in Unicode 17), or upper-cases U+017F to `S`, that the table, written in invariant mode, does not
- **THEN** the test passes and reports the tolerated code points, while a one-sided entry for any other code point below U+0250, apart from U+019B's upper case in the table alone, fails it

#### Scenario: A host ICU older than the runtime's Unicode data
- **WHEN** the test runs on a host whose ICU predates Unicode 16, so it does not upper-case U+019B, while the table, written in invariant mode, does
- **THEN** the test passes and reports U+019B's upper case as tolerated, while a host that upper-cases U+019B when the table does not still fails it

#### Scenario: The generated Swift drifts
- **WHEN** the table changes and the generated Swift table is not regenerated
- **THEN** the script check in `pnpm test:scripts` fails

#### Scenario: Name order lower-cases as the web does
- **WHEN** the phone orders a group whose name holds `İ` (U+0130)
- **THEN** it compares `i̇`, as the web's `Downcase` gives, whatever Unicode version the phone's system has

### Requirement: Collection And Search Tabs
The Collection tab SHALL replace its placeholder with the collection: value, copy, and unique-card tiles, search, sort, filters, one row per group with no image, group detail, edit and delete, the Add Cards screen, and loading, empty, no-match, and error states. In the Collection toolbar, Add SHALL be a plus icon whose accessible name is "Add", and SHALL be drawn as its own button, apart from Filters, never merged with it into one control. The Search tab SHALL replace its placeholder with catalog search, recently viewed cards when idle, card detail, the full Add To Collection form, and an enlarged image viewer. When the catalog cannot be opened, the Collection tab SHALL keep listing, editing, deleting, and undoing with every group unpriced and SHALL say the catalog could not be opened, and the Search tab SHALL say the same; when the collection store cannot be opened, the Collection tab SHALL say so and the Search tab SHALL keep searching. Both SHALL work with no network, support Dynamic Type and VoiceOver, keep touch targets of at least 44 points, name the card in each swipe action's accessible name, and offer one filled action per screen. An action notice SHALL appear above the tab bar with at most one action; a notice with Undo SHALL stay until dismissed, replaced, or its screen is left, and others SHALL leave after 5 seconds.

#### Scenario: Open an empty collection
- **WHEN** the reader with no copies opens the Collection tab
- **THEN** it says there are no cards yet and offers a way to add them

#### Scenario: The catalog cannot be opened
- **WHEN** the bundled catalog fails to open
- **THEN** the Collection tab lists every group with no price and says the catalog could not be opened, and adds are refused

#### Scenario: Use the app without a network
- **WHEN** the phone has no network
- **THEN** the collection, search, card detail, adds, edits, deletes, and Undo all work, and only images not yet cached and refresh wait

#### Scenario: Filters and Add stand apart
- **WHEN** the reader with copies opens the Collection tab
- **THEN** the toolbar shows Filters and Add as two separately drawn buttons, and VoiceOver reads the plus icon as "Add"

### Requirement: Collection Usage Events
The app SHALL record these events, with no card name, search text, set code, note, or identifier in any payload:

| Event | Recorded When | Payload |
| --- | --- | --- |
| `catalog_search` | Results for a settled search text or filter change are shown | `surface` token: `search`, `quick_add`; `result_count` int; `query_length` int; `filter_count` int; `substring_matches` int; `duration_ms` int |
| `card_viewed` | Card detail opens | `source` token: `search`, `collection`, `quick_add`, `scan`; `print_count` int; `online` bool |
| `copy_added` | An add commits | `source` token: `search`, `quick_add`, `collection`, `scan`, `import`; `count` int; `finish` token: `nonfoil`, `foil`, `etched`; `condition` token: `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, `damaged`; `finish_fell_back` bool |
| `copy_edited` | A group or copy edit commits | `scope` token: `group`, `copy`; `source` token: `collection`, `scan`; `copy_count` int; `quantity_delta` int; `print_changed` bool; `finish_changed` bool; `condition_changed` bool; `notes_changed` bool |
| `copy_deleted` | A group or copy delete commits | `scope` token: `group`, `copy`; `source` token: `collection`, `scan`; `copy_count` int |
| `undo` | An Undo answers | `source` token: `search`, `quick_add`, `collection`, `scan`; `removed` int; `changed` int; `missing` int |
| `collection_view_changed` | The collection's sort or filters change, or its search settles | `sort` token: `name`, `value`, `recent`; `filter_count` int; `searching` bool; `group_count` int |
| `refresh_done` | A refresh run ends | `trigger` token: `schedule`, `manual`, `view`; `outcome` token: `completed`, `offline`, `rate_limited`, `failed`, `interrupted`; `requested` int; `updated` int; `not_found` int; `batches` int; `duration_ms` int |
| `image_cache_cleared` | The reader clears the image cache | `removed_mb` int |

Search and collection events SHALL be recorded once per settled result, never per keystroke.

#### Scenario: Add one copy from card detail
- **WHEN** the reader presses Add on a print row
- **THEN** one `copy_added` event is stored with `source` `search`, `count` 1, the print's default finish, `condition` `near_mint`, and `finish_fell_back` false

#### Scenario: Type a search
- **WHEN** the reader types `bolt` one letter at a time and the results settle
- **THEN** one `catalog_search` event is stored with `query_length` 4 and no search text

#### Scenario: A refresh run ends
- **WHEN** a schedule run requests 150 prints in 2 batches and completes
- **THEN** one `refresh_done` event is stored with `trigger` `schedule`, `outcome` `completed`, `requested` 150, and `batches` 2

### Requirement: Card And Set Symbols On The Phone
The app SHALL draw every card symbol of the bundled catalog's symbol list, and every set's symbol, from vector images bundled in the app, and MUST NOT request a symbol image over the network. The bundled images SHALL be Scryfall's SVGs named by the seed bundle's symbol and set files, each with a natural size added to its root element, committed to the repository with a lock file that records each image's source link, the SHA-256 of the file as served, and the SHA-256 of the committed file; a script test run by `pnpm test:scripts` SHALL fail when an image the seed names is missing, an image the seed does not name is present, or an image's bytes differ from the lock. One symbol layer SHALL decide how a symbol is drawn and read aloud, and every screen that shows a symbol SHALL use it: the mana cost in search results, the mana cost and Oracle text on card detail, the colour choices of the search filters, and the set symbols of card detail's print list and the Choose Printing sheet. In text, a symbol SHALL be as tall as the text's point size at the reader's text size and keep its own proportions, and the text SHALL keep its line breaks and wrap between words. Every symbol SHALL stay legible in light and dark mode: a symbol drawn only in dark colours SHALL be tinted with the app's strong text colour. A symbol in text SHALL be read by VoiceOver as its English text from the symbol list; a colour choice keeps its colour name. Text in braces that is not in the symbol list SHALL stay as written; a listed symbol whose image the app lacks SHALL show as its text in a capsule. A set symbol SHALL be decorative, beside the set code that names it, on the set badge colour, which is the same in light and dark mode. A set symbol SHALL be drawn in its print's rarity tint, with case ignored: an uncommon print's in the palette's uncommon tint (silver), a rare print's in the rare tint (gold), and a mythic print's in the mythic tint (orange-red); a common, special, or bonus print's, and that of a print with any other rarity or none, SHALL be drawn in the set badge text colour. Each rarity tint SHALL reach at least 3:1 against the set badge colour. A set without an image SHALL show its code instead, in the set badge text colour whatever the rarity.

#### Scenario: Mana cost and rules text
- **WHEN** the reader opens a card whose mana cost is `{2}{R}` and whose Oracle text holds `{T}`
- **THEN** the cost shows the generic 2 and red mana symbols and the text shows the tap symbol, VoiceOver reads "two generic mana, one red mana" for the cost, and no request is made

#### Scenario: Every symbol has an image
- **WHEN** the app's tests draw every symbol in the bundled catalog's symbol list and every set's symbol
- **THEN** each one draws a non-empty image from the app bundle

#### Scenario: A black symbol in dark mode
- **WHEN** the phone is in dark mode and the app draws `{CHAOS}`, which Scryfall draws only in black
- **THEN** `{CHAOS}` shows in the app's strong text colour and stands out from the dark background

#### Scenario: Text that is not a symbol
- **WHEN** Oracle text holds `{w}`, which is not in the symbol list
- **THEN** it shows as `{w}`

#### Scenario: The seed adds a symbol
- **WHEN** the seed bundle's symbol file names a symbol whose image is not committed
- **THEN** `pnpm test:scripts` fails until `pnpm ios:symbols` adds it

#### Scenario: Set symbols show rarity
- **WHEN** the reader opens, in light or dark mode, the card detail of a card whose print list holds a mythic, a rare, an uncommon, and a common print
- **THEN** each of those rows' set symbol sits on the light set badge, the mythic one in the mythic tint, the rare one in the rare tint, the uncommon one in the uncommon tint, and the common one in the set badge text colour, and VoiceOver reads none of them

#### Scenario: Choose Printing shows rarity too
- **WHEN** the reader opens Choose Printing for a group and a listed print is rare
- **THEN** that row's set symbol is drawn in the rare tint

### Requirement: Print Images In Print Lists
Each print row on card detail and in the Choose Printing sheet SHALL show the print's front-face image at Scryfall's `small` size, aspect-fit and never cropped, and its set symbol. The image SHALL load through the card image cache only when the row is shown, under that cache's rules. Tapping the image SHALL open that print's `large` image in the enlarged viewer; tapping elsewhere in a Choose Printing row SHALL still choose the print, and a card detail row's Add SHALL still add one copy. A print with no image, or whose image is not cached while the phone is offline, SHALL show a blank card-shaped placeholder in the row and MUST NOT show an error.

#### Scenario: Compare prints
- **WHEN** the reader opens Lightning Bolt online and scrolls its prints
- **THEN** each row on screen displays its print's small image and set symbol, and rows far below the screen download nothing

#### Scenario: Enlarge one print
- **WHEN** the reader taps the image of one print row
- **THEN** the enlarged viewer opens with that print's large image

#### Scenario: Choose a print by its image
- **WHEN** the reader opens Choose Printing for a group and taps a row outside its image
- **THEN** the row's print is chosen, as before this change

#### Scenario: Offline without cached images
- **WHEN** the reader opens a card's prints with no network and nothing cached
- **THEN** each row shows a blank placeholder and its text, prices, and Add

### Requirement: Enlarged Image Viewer On The Phone
The enlarged image viewer, opened from card detail's image, a print row's image on card detail or in Choose Printing, and group detail's image, SHALL cover the whole screen with a shaded backdrop in the app's `backdrop` color, with the screen that opened it showing through the shade, and SHALL show the `large` card image centered over it, as large as fits within a margin, with rounded corners, shown whole and never cropped, loaded through the card image cache with the same placeholder as card detail's image. The viewer MUST NOT draw a panel, a title bar, or a caption with the card's name; the image's own placeholder still names the card. A small close control named "Close Enlarged Image" SHALL sit in a top corner over the shade, inside the safe area, with a touch target of at least 44 points. A tap anywhere outside the image's frame, other than on the close control or in the status bar, whose touches iOS keeps, SHALL close the viewer, whether or not the image is zoomed; a tap on the image MUST NOT close it. Pinching the image SHALL zoom it between 100% and 400% around the pinch, dragging a zoomed image SHALL pan it, and a double tap SHALL zoom to 250% around the tapped point, or back to 100% when zoomed. A zoomed image SHALL stay clipped to the image's frame, so the backdrop around it stays visible. The close control, the VoiceOver escape gesture, and a hardware keyboard's Escape key SHALL each close the viewer. VoiceOver SHALL start on the image, read it by the viewer's title, and read the zoom while the image is zoomed. Opening and closing SHALL fade; under Reduce Motion, a zoom change that does not follow the reader's fingers SHALL take effect at once. Closing SHALL return to the screen that opened it as it was, keeping that screen's action notice.

#### Scenario: Close by tapping outside the image
- **WHEN** the reader taps Lightning Bolt's image on card detail and then taps the shade below the card
- **THEN** the viewer closes and card detail shows as before

#### Scenario: A tap on the image keeps it open
- **WHEN** the viewer is open and the reader taps the image once, at its center or near its edge
- **THEN** the viewer stays open

#### Scenario: Pinch to zoom
- **WHEN** the reader pinches outward on the image
- **THEN** the image grows around the pinch, up to 400%, stays inside its frame, can be dragged to see its other parts, and VoiceOver reads its zoom, such as "Zoomed to 250%"

#### Scenario: Close while zoomed
- **WHEN** the image is zoomed and the reader taps the shade outside the image
- **THEN** the viewer closes

#### Scenario: Double tap
- **WHEN** the reader double taps the unzoomed image, then double taps it again
- **THEN** the image zooms to 250% around the tapped point, then returns to 100%

#### Scenario: Close without tapping outside
- **WHEN** a VoiceOver user opens the viewer
- **THEN** VoiceOver starts on the image and reads its title, and the Close Enlarged Image button or the two-finger escape gesture closes the viewer

#### Scenario: The undo notice survives the viewer
- **WHEN** the reader adds a copy on card detail, which shows an Undo notice, then opens and closes the viewer
- **THEN** the Undo notice is still shown

#### Scenario: Over Choose Printing
- **WHEN** the reader taps a print's image in Choose Printing and then taps the shade
- **THEN** the viewer covers the whole screen while open, and after it closes the Choose Printing sheet is still open with nothing chosen

#### Scenario: An image not downloaded
- **WHEN** the phone is offline and the viewer opens on an image that is not cached
- **THEN** the image's frame shows the placeholder with the title and "Image not downloaded.", which can still be zoomed, and the viewer closes as usual

### Requirement: Show A Print On Card Detail
Tapping a print row's text on card detail (its set symbol, title, set name, release date, and prices, across the width between its image and its owned count) SHALL show that print on the same screen: the top image, the enlarged image it opens, the artist, and the print the filled Add To Collection adds SHALL become the tapped print's, and the tapped row SHALL stay where it is on the screen at every text size, so the reader stays where they are in the print list; VoiceOver focus SHALL stay on the tapped row, and VoiceOver SHALL announce the print shown. When card detail opens, the shown print SHALL be the one it opens with. The shown print's row SHALL look activated, set apart from the other rows by a background and border, and SHALL carry a "Shown" tag beside its title, or below it where there is no room; VoiceOver SHALL read that row's tag and report it as selected. A row's image SHALL still open the enlarged viewer, its add button SHALL still add, and a long press SHALL still offer Add To Collection for that row's print, none of them changing the shown print. Showing a print MUST NOT record `card_viewed` or any other usage event, MUST NOT queue a refresh, and MUST NOT change the collection.

#### Scenario: Show another print
- **WHEN** the reader opens Lightning Bolt and taps the text of a print row other than the shown one
- **THEN** the tapped row stays where it is on the screen, looks activated, is tagged Shown, and is read as selected, the row shown before is not, and above, the top image and artist are the tapped print's and Add To Collection opens for the tapped print

#### Scenario: Showing a print records nothing
- **WHEN** the reader opens a card and shows three of its prints in turn
- **THEN** the visit stores exactly one `card_viewed` event, and showing the prints stores no event

#### Scenario: The row's own controls keep their actions
- **WHEN** the reader taps a print row's image, then its add button
- **THEN** the image opens the enlarged viewer, the add button adds one copy of that print, and the shown print does not change

### Requirement: Card Legality On The Phone
Card detail SHALL show a Legality section above the print list, listing these thirteen formats in this order and with these labels: Standard, Alchemy, Pioneer, Historic, Modern, Brawl, Legacy, Timeless, Vintage, Pauper, Commander, Penny, Oathbreaker, as `catalog-management` "Catalog Card Presentation Semantics" lists them on the web. Each format SHALL show the card's status from the bundled catalog as Legal, Not legal, Restricted, or Banned; a format the catalog does not list for the card SHALL read Not legal. Legal SHALL use the success text color, Banned the danger text color, Restricted the warning text color, and Not legal the muted color, and VoiceOver SHALL read each format and its status as one element. Under the list the section SHALL say "Catalog data as of {date}." with the UTC date of the bundled catalog's source time; when that time cannot be read, the list SHALL show with no date line and no notice. The section SHALL be hidden when none of the card's prints that are not special prints, by the rule of "Catalog Card Presentation Semantics", has a release date on or before today. When the UTC date of the catalog's source time is on or before the earliest release date among those released prints, the section SHALL show, in place of the list and its date line, that legality isn't shown because the catalog data, from that date, may predate the card's release on that release date, and that an app update with newer catalog data will show it. The section MUST NOT make a network request; a price refresh does not change legality.

#### Scenario: Read a card's legality
- **WHEN** the reader opens Lightning Bolt
- **THEN** the Legality section lists the thirteen formats in order, Modern reads Legal in the success text color, Standard reads Not legal in the muted color, and the section says the catalog data date

#### Scenario: Restricted and banned
- **WHEN** the reader opens Ancestral Recall
- **THEN** Vintage reads Restricted in the warning text color and Legacy reads Banned in the danger text color

#### Scenario: A format the catalog does not list
- **WHEN** a card's legalities in the bundled catalog lack Oathbreaker
- **THEN** the list still holds Oathbreaker, reading Not legal

#### Scenario: Not yet released
- **WHEN** every print of a card that is not a special print is released after today, or has no release date
- **THEN** card detail shows no Legality section

#### Scenario: The catalog may predate the card
- **WHEN** the catalog's source time is `2026-11-27T10:06:22Z` and the earliest released print of a card that is not special was released on `2026-11-27`
- **THEN** the Legality section shows the sentence naming Nov 27, 2026 as both the catalog data date and the release date, and no list

#### Scenario: An unknown catalog data date
- **WHEN** the bundled catalog's source time cannot be read as a date and the card has a released print that is not special
- **THEN** the Legality section shows the thirteen-format list with no date line and no notice

#### Scenario: A special print does not count
- **WHEN** a card's only released prints are special prints
- **THEN** card detail shows no Legality section

### Requirement: Phone Backup Export

The iPhone app SHALL export the whole collection as one Grimoire collection backup that meets the `collection-portability` requirements "Grimoire Collection Backup Format Version 1" and "Backup File Identity", with `source` `ios` and `account` the marker the phone follows ("Phone Backup Account Binding"), or null while it follows none. It SHALL read that marker and every copy from one snapshot of the user database, write every id as lowercase text, write the copies sorted by ordinal comparison of that text with every member and explicit nulls, and write every stored value unchanged, including a `catalog_print_id` the bundled catalog cannot resolve. Its bytes SHALL equal the web writer's layout and escaping, except that a code point below U+10000 that the web's .NET Unicode data leaves unassigned, noncharacters aside, is written as itself, which is the same JSON text, so that rewriting the copies of a shared `states/` fixture with that fixture's `exported_at` and `account` gives the fixture's bytes with `"source":"web"` replaced by `"source":"ios"`, and rewriting a phone state fixture (`states/<case>.ios.grimoirebackup`) the same way gives its bytes unchanged. The file SHALL be named `grimoire-YYYY-MM-DD.grimoirebackup` from `exported_at` in UTC and offered through the system's file exporter and a share link. A failed export SHALL leave no partial file. The export SHALL NOT cap the number of copies it writes, as the web's does not, so a collection past the format's import limits exports a file that every import refuses.

#### Scenario: Export a collection

- **WHEN** the owner exports a backup of 1,204 copies
- **THEN** the app writes one version 1 backup with 1,204 copies sorted by id and `source` `ios`, offers it to save or share, and shows "Exported 1,204 copies."

#### Scenario: Match the web's bytes

- **WHEN** the phone writes the copies of a shared `states/` fixture with that fixture's `exported_at` and `account`
- **THEN** the bytes equal the fixture's with only the `source` value changed to `ios`

#### Scenario: Export an unresolved print link

- **WHEN** a copy's `catalog_print_id` names a print the bundled catalog lacks
- **THEN** the exported Copy carries that id unchanged

### Requirement: Phone Backup Import Preview

The iPhone app SHALL read a chosen backup by its content, never its file name, and SHALL apply the `collection-portability` requirements "Backup Format Versioning And Forward Compatibility", "Backup Import Limits", and "Backup Import Validation And Issue Codes", except that it SHALL NOT report `catalog_not_synced`, and it SHALL classify the file's account by "Phone Backup Account Binding". It SHALL check the file's size before reading it into memory. It SHALL show a preview before any change: the backup's source, export date, and copy count; the counts new, updated, unchanged, kept, skipped, and, for replace, will delete; and every row issue as "Copy {n}: {message}". Changing the mode SHALL re-plan at once. A file-level problem SHALL show a problem panel with one action, "Choose Another File", and SHALL NOT be applyable; `row_errors_block_replace` alone SHALL instead show its message above the counts, because a merge of the same file can still be applied. Every case in `src/contracts/collection-backup/v1/cases.json` whose `platforms` include `ios` SHALL produce exactly its expected completeness, file-level issue and details, row actions, restored copy ids, row issues, totals, and followed account on the phone, with any `expect.ios` members replacing the shared ones.

#### Scenario: Refuse a backup from a newer version

- **WHEN** the owner chooses a backup whose `version` is `2`
- **THEN** the app shows "Backup From A Newer Version" with change 2's message, and nothing can be imported

#### Scenario: Read a renamed backup

- **WHEN** the owner chooses a valid backup renamed `collection.json`
- **THEN** the app previews it as a backup

#### Scenario: Refuse an oversized file without loading it

- **WHEN** the owner chooses a file of 67,108,865 bytes
- **THEN** the app reports `file_too_large` from the file's size without reading its contents

#### Scenario: Run the shared cases

- **WHEN** the package tests run
- **THEN** every `ios` case of the shared backup fixtures previews and applies on the phone with exactly its expected outcome and resulting collection

### Requirement: Phone Backup Merge And Replace

The iPhone app SHALL apply a backup in merge or replace mode by the `collection-portability` requirements "Backup Import Restore Rules", "Backup Import Merge Mode", and "Backup Import Replace Mode", looking up each row by its own copy id only, except that a merge of another account's file matches no stored copy ("Phone Backup Account Binding") and that a print its catalog lacks is kept, as "Phone Backup Keeps Unresolved Print Links" says. It SHALL write restored copies with the file's timestamps exactly. The preview SHALL hold a digest of every copy (every member, ordered by lowercase id text), computed as the web computes the collection digest inside its preview fingerprint, over the copies it was planned against. An apply SHALL run in one user-database write transaction that re-reads the collection, the followed account, and the catalog refresh overlay through that transaction, recomputes the digest, rebuilds the plan from the same file, mode, catalog facts, and preview clock reading, and compares both with the preview before any write; a different digest or a different plan MUST write nothing and show the new plan as a fresh preview with "Your collection or its card details changed since the preview. Check the new preview, then import again." Replace MUST NOT be applyable while any row has an error, and MUST delete exactly the copies whose ids no row names. Replace SHALL always ask "Replace Your Collection?", naming the copies it deletes and changes, before it applies.

#### Scenario: Merge a newer copy

- **WHEN** a backup row's `updated_at` is later than the phone's copy with the same id and its condition differs
- **THEN** the preview counts it as updated, and the apply writes the row's condition and both of its timestamps

#### Scenario: The collection changes before apply

- **WHEN** a copy changes between the preview and the apply
- **THEN** the apply writes nothing and shows a fresh preview with the changed-collection notice

#### Scenario: A change that leaves the plan equal

- **WHEN** a merge is previewed and, before the apply, the owner edits the notes of a copy the backup does not name
- **THEN** the digest differs, so the apply writes nothing and shows a fresh preview

#### Scenario: Replace a collection

- **WHEN** the phone holds copies A, B, and C, and the owner confirms a replace with a backup holding a changed A and a new D
- **THEN** the phone holds exactly A and D, equal to the backup

### Requirement: Phone Backup Account Binding

The iPhone app has no account, so it SHALL follow at most one account marker ("Backup Account Marker And Copy Ids" in `collection-portability`), kept in its user database, and SHALL write it as `account` in every backup, or null while it follows none. It SHALL classify a file as `same` when the file's marker is the followed one, or when the phone follows none and the file has a marker; `none` when the file has no marker; and `other` when the file has a marker and the phone follows a different one. A merge of a `same` or `none` file SHALL match copies by id. A merge of an `other` file SHALL use none of the file's ids: every valid row SHALL be created under a fresh random version 4 id, matching no stored copy, and the followed account SHALL NOT change. A replace SHALL match by id whatever the marker.

A committed merge that creates or updates a copy from a file with a marker, on a phone that follows none, SHALL make the phone follow that marker. A committed replace SHALL make the phone follow the file's marker, or none when the file has none, even when no copy changes. Nothing else SHALL change the followed account. It SHALL be written in the apply's own transaction, after the safety backup is verified, so a stale or failed apply changes nothing, unless the database's commit itself failed, and an apply SHALL be stale when the followed account changed since the preview.

Before anything is written, the preview SHALL say when the import will make the phone start following an account, follow a different one, or stop following one, and when a merge will add every copy as new. The replace confirmation SHALL say again that the phone will follow a different account or none. A merge of an `other` file SHALL ask "Add Copies From Another Account?" before it applies, and Cancel SHALL write nothing. The phone SHALL NOT offer the web's choice for a file naming no account.

#### Scenario: Export the followed account

- **WHEN** a phone that follows an account exports a backup, and a phone that follows none exports one
- **THEN** the first file's `account` is that marker and the second's is null

#### Scenario: The first web backup

- **WHEN** a phone that follows no account previews a merge of a web backup and imports it
- **THEN** the preview said the phone will start following that account, its copies keep the file's ids, and the phone's next export carries the marker

#### Scenario: Merge another account's backup

- **WHEN** a phone that follows one account merges a backup from another whose first copy has the id of a copy on the phone
- **THEN** the app asks first, every copy in the file is added under a new id, no copy on the phone changes, and the phone follows the same account as before

#### Scenario: Replace with another account's backup

- **WHEN** a phone that follows one account replaces its collection with another account's backup
- **THEN** the preview and the confirmation said the phone will follow the backup's account, the collection equals the file, ids included, and the phone follows that account

#### Scenario: Replace with a backup naming no account

- **WHEN** a phone that follows an account replaces its collection with a backup whose `account` is null
- **THEN** the preview and the confirmation said it will stop following its account, and afterwards it follows none

#### Scenario: Return with the safety backup

- **WHEN** a replace moved the phone to another account, and the owner then replaces with that replace's safety backup
- **THEN** the collection and the followed account are those from before the first replace

#### Scenario: The account changes before apply

- **WHEN** the followed account changes between a preview and its apply
- **THEN** the apply writes nothing and shows a fresh preview

### Requirement: Phone Backup Keeps Unresolved Print Links

The iPhone app MUST NOT clear a `catalog_print_id` because its own catalog lacks that print. When a backup row names a print id that neither the bundled catalog nor the refresh overlay resolves, the import SHALL carry the warning `print_not_in_catalog` and SHALL write the copy with that id exactly as read (lowercase) and the row's own name, set code, and collector number. Such a copy SHALL be valued as missing a price and shown as not in this catalog, and a later export SHALL write the id unchanged. A row that has no print and would update a stored copy that has one SHALL carry the warning `print_link_removed` naming the stored print id, and SHALL be written as the row says.

#### Scenario: Import a print newer than the phone's catalog

- **WHEN** a web backup row names a print released after the phone's catalog was built
- **THEN** the preview shows `print_not_in_catalog`, the stored copy keeps that print id, and the copy shows "Print Not In This Catalog" with no price

#### Scenario: Round-trip the link

- **WHEN** the owner imports that backup and then exports a backup from the phone
- **THEN** the exported Copy carries the same print id

#### Scenario: Warn before a file clears a link

- **WHEN** a merge row with a later `updated_at` and no print matches a phone copy that has a print
- **THEN** the preview shows `print_link_removed` for that row before anything is written

### Requirement: Safety Backup Before Replace

Before a replace writes anything, the iPhone app SHALL save the current collection as a version 1 backup with `source` `ios`, and `account` the marker the phone follows before the replace, in the app's Documents folder under `Safety Backups/`, named `grimoire-safety-<UTC yyyyMMddTHHmmssZ>.grimoirebackup`, inside the replace's write transaction. It SHALL create the file without overwriting an existing one, adding a numeric suffix when the name is taken. It SHALL read the saved file back and confirm that it has no file-level issue, no row error, the same `account`, and copies equal, member for member, to the current copies before any copy changes. If the save or the check fails, the replace MUST write nothing and SHALL show "Nothing Was Replaced". After a committed replace the app SHALL keep the newest 5 safety backups and delete older ones. The Documents folder SHALL be visible in the Files app.

#### Scenario: Replace saves the old collection first

- **WHEN** the owner confirms a replace of a 300-copy collection
- **THEN** a safety backup with those 300 copies exists in Files › On My iPhone › Grimoire › Safety Backups before any copy changes

#### Scenario: The safety backup cannot be written

- **WHEN** the phone cannot write the safety backup
- **THEN** no copy changes and the app shows "Nothing Was Replaced"

### Requirement: Phone ManaBox CSV Import

The iPhone app SHALL import a ManaBox CSV export by the `collection-management` requirements "Scanner Export Collection Import" and "Collection Import Resolution And Field Mapping" and the `collection-portability` requirement "ManaBox CSV Import Rules For Every Client": the same limits, header matching, file-level codes, row errors, and warnings in the same order, the same print resolution and field mapping, the text rules of the `collection-portability` requirement "Shared ManaBox Text Rules", and the web's messages, except that it SHALL NOT report `catalog_not_synced`. It SHALL show a preview with rows read, rows to import, rows skipped, copies to add, and groups, and every issue as "Line {n}: {message}" followed by the issue's details, such as the missing columns, filterable to all, skipped, or warning rows. The apply SHALL rebuild the preview and compare it before adding, and SHALL add every importable row's copies in one transaction through the collection's add path, with no notes and both timestamps set to the import's instant. The import SHALL only add copies. Every case in `src/contracts/manabox-csv/v1/cases.json` whose `platforms` include `ios` SHALL produce exactly its expected outcome on the phone.

#### Scenario: Map a Cardmarket grade

- **WHEN** a row has `Condition` `excellent` and `Foil` `foil` for a print that offers foil
- **THEN** the preview maps it to condition Light Played and finish Foil, as the web does

#### Scenario: Skip a row with a wrong finish

- **WHEN** a row has `Foil` `etched` for a print that offers only nonfoil and foil
- **THEN** the row is skipped with "Line {n}: This printing does not come in this finish."

#### Scenario: Import adds only

- **WHEN** the owner imports the same ManaBox file twice
- **THEN** the collection holds its copies twice, and no existing copy changed

### Requirement: Backup File Type And File Handling

The iPhone app SHALL export the type `app.grimoire.collection-backup`, conforming to `public.json`, with the file extension `grimoirebackup` and the media type `application/vnd.grimoire.collection-backup+json`, and SHALL declare itself the owner of that type. It SHALL choose backup files with `.grimoirebackup` or `.json` and ManaBox files with `.csv` or plain text through the system file importer, reading each inside its security scope. A backup opened with Grimoire from Files, AirDrop, or the share sheet SHALL open its import preview over the current tab, reading the file in place inside its security scope when the system grants one, and SHALL never change or delete the opened file, with one exception: the app keeps only its newest five safety backups, and opening one of them SHALL NOT protect it, so a later replace may delete an opened safety backup whether or not it was imported. A chosen or opened file that is not on the iPhone yet SHALL be downloaded first, and closing the preview SHALL stop the download. A backup opened while an import is being saved SHALL wait until that import's sheet has closed.

#### Scenario: Open a backup sent by AirDrop

- **WHEN** the owner AirDrops `grimoire-2026-12-08.grimoirebackup` from a Mac and opens it with Grimoire
- **THEN** the app shows the Import Backup preview for that file, with nothing imported yet

#### Scenario: Open a backup that is still in iCloud

- **WHEN** the owner opens a backup in iCloud Drive that the iPhone has not downloaded
- **THEN** the app shows "Downloading the file…" and then the file's preview, or "This File Couldn't Be Downloaded" with Try Again when the download fails

#### Scenario: The type is declared

- **WHEN** the system looks up `app.grimoire.collection-backup`
- **THEN** it conforms to `public.json` and its preferred file extension is `grimoirebackup`

### Requirement: Import And Export Screen

The iPhone app SHALL offer one Import And Export screen, reached from a Data section in Settings, from the Collection toolbar's menu, and, while the collection is empty, from its Import Cards button, with three sections: Backup (Export Backup, Import Backup, and, after an export, Share Backup), ManaBox (Import ManaBox CSV), and For The Recognition Lab (Export Usage Log, and the exports other changes add there). While a task runs, its row SHALL keep its label and a status line SHALL say what it is doing. For a backup's export, preview, and import, the status line SHALL count the copies done out of the total, except that a replace with no copy to write SHALL say only that it is saving. For a ManaBox file it SHALL hold no progress count. When the catalog cannot be opened, the import rows SHALL be disabled. While an export runs, every other row that opens something SHALL be disabled. An export that could not be saved SHALL be shown as a failure, never as a success. Every import SHALL show its preview before anything changes, and SHALL show the result as a toast, which the toast of a form that the import closed ("Imports And Open Forms") MAY replace.

#### Scenario: Reach the screen

- **WHEN** the owner opens Settings and taps Import And Export, chooses Import And Export from the Collection toolbar's menu, or taps Import Cards on an empty collection
- **THEN** the Import And Export screen shows its three sections

#### Scenario: Progress on a large import

- **WHEN** a 10,000-row backup is being read
- **THEN** the Import Backup row keeps its label and the status line reads "Reading 3,500 of 10,000 copies" as it advances

#### Scenario: Status of a ManaBox import

- **WHEN** a ManaBox file is being read, and then its 8 copies are being saved
- **THEN** the Import ManaBox CSV row keeps its label and the status line reads "Reading the file…", then "Saving 8 copies…"

### Requirement: Imports And Open Forms

An import that commits while an Edit Group form, an Edit Copy form, a Choose Printing sheet, or a Delete Group confirmation is open SHALL NOT be undone by it, and none of them SHALL change or delete a copy it was not shown for. Saving a form SHALL send only the fields the owner changed since it opened. Saving a form, choosing a printing, or confirming a delete when the copies it would change, or their print, are no longer exactly those it was shown for SHALL change and delete nothing, and the app SHALL say so. After a refused save the form SHALL stay open, SHALL show the group's current copy count and the current values of the fields the owner did not change, and SHALL keep the values the owner changed, except a finish its printing does not offer. When the group, or the copy being edited, is no longer in the collection, the form, sheet, or confirmation SHALL close and the app SHALL say why.

#### Scenario: A merge adds copies under an open form

- **WHEN** Edit Group is open on a group of 4 copies with a typed note, a merge adds 10 copies to that group, and the owner saves
- **THEN** the group keeps its 14 copies, nothing is saved, and the form stays open with the note and shows 14 copies

#### Scenario: Save again after checking

- **WHEN** the owner then saves that form again without changing Copies
- **THEN** all 14 copies have the note

#### Scenario: An untouched field

- **WHEN** an import changes the note of a group whose Edit Group form is open, its copies stay the same, and the owner changes only the condition and saves
- **THEN** the condition is saved and the imported note stays

#### Scenario: A printing chosen after the copy moved

- **WHEN** Choose Printing is open on a copy with no print, a merge gives that copy a print whose group already holds 10 copies, and the owner chooses another printing
- **THEN** no copy changes, and the app says that the group changed

#### Scenario: The group is gone

- **WHEN** a replace deletes every copy of a group whose Edit Group form is open
- **THEN** the form and the group screen close, and the app says that the card is no longer in the collection

#### Scenario: A delete confirmed for fewer copies

- **WHEN** the confirmation names 4 copies, an import adds 10 to the group, and the owner confirms
- **THEN** no copy is deleted, and the app says that the group changed

### Requirement: Portability Usage Events

The app SHALL record these events:

| Event | Recorded When | Payload |
| --- | --- | --- |
| `import_previewed` | A backup or ManaBox preview is shown, including after a mode change or a stale apply | `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `complete` bool; `item_count` int; `file_issue` token: `none`, `file_too_large`, `invalid_encoding`, `malformed_json`, `unsupported_format`, `newer_version`, `unsupported_version`, `invalid_document`, `too_many_copies`, `duplicate_copy_id`, `no_importable_copies`, `row_errors_block_replace`, `malformed_csv`, `unsupported_csv_header`, `too_many_rows`, `empty_import`, `import_too_large`, `no_importable_rows` |
| `import_done` | An import's apply commits | `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `created_count` int; `updated_count` int; `deleted_count` int; `skipped_count` int; `safety_backup` bool; `elapsed_ms` int |
| `import_stale` | An apply finds the collection, the followed account, or the catalog changed since its preview and writes nothing | `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add` |
| `import_cancelled` | The reader closes a preview without importing | `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `complete` bool |
| `import_failed` | An apply's safety backup or write fails and nothing is written, unless the database's commit itself failed | `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `stage` token: `safety_backup`, `write` |

`item_count` SHALL be the copies read for a backup and the rows read for a ManaBox file, and a ManaBox import SHALL use `mode` `add`. `skipped_count` SHALL be the number the preview shows as skipped: copies for a backup, rows for a ManaBox file. `elapsed_ms` SHALL run from the start of the apply until it answers. `stage` SHALL be `safety_backup` when the safety backup could not be saved and `write` for every other failure of an apply, a failed read included. A backup export SHALL record `export_done` with `kind` `backup` and `item_count` the copies written. A committed ManaBox import SHALL record one `copy_added` with `source` `import`. A backup import SHALL NOT record `copy_added`, `copy_edited`, or `copy_deleted`. No payload SHALL hold a card name, note, file name, or copy or print id.

#### Scenario: Replace a collection

- **WHEN** the owner previews a replace, confirms it, and it commits with 2 copies created and 40 deleted
- **THEN** the log holds `import_previewed` with `kind` `backup`, `mode` `replace`, and `file_issue` `none`, then `import_done` with `created_count` 2, `deleted_count` 40, and `safety_backup` true

#### Scenario: Close a refused preview

- **WHEN** the owner chooses a JSON file that is not a backup and closes the panel
- **THEN** the log holds `import_previewed` with `complete` false and `file_issue` `unsupported_format`, then `import_cancelled`

### Requirement: iPhone Tests Pass On A Busy Simulator And A Small Phone
The shared wait of the app's unit tests SHALL limit how often it looks at its condition, not how many seconds pass. A wait whose condition never holds SHALL still end and fail its test. A UI test that needs several rows on screen together, where one scroll can move further than they have room to, SHALL steer by where the rows are once they are built. A UI test that scrolls a list while a keyboard shows SHALL start its drag on the list, above the keyboard. A unit test that measures how a list moves SHALL keep the on-screen keyboard down.

#### Scenario: A full run crowds the main actor
- **WHEN** the whole unit test target runs at once and each look at a condition waits for other tests' work
- **THEN** a wait whose condition comes true within its looks passes, however many seconds they took

#### Scenario: The awaited change never comes
- **WHEN** the app no longer makes the change a test waits for
- **THEN** the wait ends after its last look and the test fails

#### Scenario: Two rows that nearly fill the screen
- **WHEN** a card detail test needs the shown print's row and the one below it on screen together, and a scroll leaves one of them out
- **THEN** the next scroll moves toward the place where both show, up or down

#### Scenario: A list measured beside other tests
- **WHEN** a unit test focuses a field in a hosted list and measures how far the list moves
- **THEN** no on-screen keyboard comes up, and only what the test does moves the list

#### Scenario: Add Cards on a small phone
- **WHEN** the Add Cards UI tests run on an iPhone 17e with the on-screen keyboard up
- **THEN** each drag moves the list, and the tests reach the rows below the options

### Requirement: Catalog Search Speed Gate
The app's unit tests SHALL hold each of these catalog searches, over the bundled catalog on a simulator, to under 500 ms of processor time: the first page of the first two-word prefix search after the catalog opens, the first page of a two-word prefix search that matches more cards than one page holds, and the first page and a later page of browsing by one rarity with no text. The time SHALL count the search's transactional reads on the catalog's connection and the work of the search's own task outside them, and MUST NOT count time spent waiting. A test that measures none of its search's reads, or none of its task's work, SHALL fail.

#### Scenario: The Mac is busy
- **WHEN** the whole unit test target runs on several simulators at once and a search waits for its turn
- **THEN** the wait does not count, and the search passes on the work it did

#### Scenario: Search does more work
- **WHEN** a change makes one of these searches use 500 ms of processor time or more, in its reads or in its own task
- **THEN** its test fails

#### Scenario: The measurement stops seeing the search
- **WHEN** search changes so that the test measures none of its reads
- **THEN** the test fails rather than passing on zero

### Requirement: Readable Filled Buttons On The Phone
Every filled button in the app SHALL use one shared button style. In light and dark, an enabled filled button SHALL show its text in the palette's `onAccent` colour on its `accent` colour, and a pressed one SHALL keep that text colour and change its fill. The text of an enabled, pressed, or disabled filled button SHALL have a contrast of at least 4.5:1 against its fill. A script test run by `pnpm test:scripts` SHALL fail when the app's source uses a system prominent button style.

#### Scenario: A filled button in dark
- **WHEN** the phone is in dark appearance and the reader opens a card's Add To Collection sheet
- **THEN** Save shows dark text on the light gold fill

#### Scenario: A filled button is held down
- **WHEN** the reader holds down Edit Group on a group's detail, in light or dark
- **THEN** the button's fill changes and its text stays readable at 4.5:1 or more

#### Scenario: A filled button is disabled
- **WHEN** Add Cards opens with an empty Card Name
- **THEN** its Add button is gray, and its text is readable at 4.5:1 or more

#### Scenario: A screen uses the system's style
- **WHEN** a Swift file of the app sets `.buttonStyle(.borderedProminent)`
- **THEN** `pnpm test:scripts` fails and names the file and line

