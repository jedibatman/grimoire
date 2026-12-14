# ios-application Specification

## Purpose
The native iPhone app under `src/ios`: its project and packages, the bundled catalog, the on-device collection store and its migrations, the local usage log, the app shell, and the design mapping. Created by archiving `add-ios-app-foundation`.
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
The app's colours SHALL be asset-catalog colour sets, and its spacing, padding, radii, stripe and focus widths, control height, elevation, and motion SHALL be Swift constants, all generated from the palette and foundations blocks of `src/frontend/src/app/styles.css`, with light and dark values from the light and dark palette blocks. A script test run by `pnpm test:scripts` SHALL fail when a committed generated file differs from what the generator writes. Text SHALL use Dynamic Type text styles by a fixed mapping from the web's type tokens, with display headings in the system serif design, as the web's headings use its serif family, and other text in the system font. Labels SHALL follow the web's interface copy conventions: Title Case labels and sentence-case sentences.

#### Scenario: A web palette colour changes
- **WHEN** a palette value in `styles.css` changes and the generated colour sets are not regenerated
- **THEN** `pnpm test:scripts` fails and names the drift

#### Scenario: The reader uses a larger text size
- **WHEN** the reader raises the system text size
- **THEN** every label and heading in the app grows with it

### Requirement: App Icon From The Owner's Emblem
The app's icon SHALL be a single opaque 1024-pixel image made from the Repository Owner's Grimoire emblem art, from which iOS derives every icon size and appearance. The About screen SHALL show the emblem as the brand mark.

#### Scenario: The app is installed
- **WHEN** the app is installed on an iPhone
- **THEN** the home screen and Settings show the Grimoire emblem as its icon

### Requirement: Data And Trademark Notices In The App
The app SHALL have an About Grimoire screen that states: that card data and prices come from Scryfall, that card images load from Scryfall on view, and that Grimoire is not produced by or endorsed by Scryfall; that Magic: The Gathering names, card text, mana symbols, and other game content belong to Wizards of the Coast; Wizards of the Coast's Fan Content Policy notice, verbatim as in the README's `Data And Trademarks` section; and that the MIT license covers only Grimoire's own code and documentation. A script test run by `pnpm test:scripts` SHALL fail when the app's Fan Content Policy notice or Scryfall non-endorsement sentence differs from the README's.

#### Scenario: Read the notices
- **WHEN** the reader opens About Grimoire
- **THEN** the screen shows the Scryfall, Wizards of the Coast, Fan Content Policy, and license notices

#### Scenario: The README notice changes
- **WHEN** the README's Fan Content Policy notice changes and the app's does not
- **THEN** `pnpm test:scripts` fails
