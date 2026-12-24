## Why

The Repository Owner wants the iPhone app to import a ManaBox CSV export and to export and import one lossless Grimoire backup, the same format the web reads and writes, so a collection can move between phone and web and be restored without losing a copy, a note, a timestamp, or a print link (iPhone app decisions 3 and 4, 12/8/2026, agent-office page `mobile-app-decisions`). Free-signed builds expire after 7 days and deleting the app deletes its data, so a backup the owner can keep outside the app matters from the first version.

This is change 4 of the iPhone program that decision record 0009 records. Change 2 (`add-collection-backup-format`) defines the format, its shared fixtures, and the web half; change 1 (`add-ios-app-foundation`) and change 3 (`add-ios-catalog-and-collection`) give the phone its stores, collection, and add path. This change builds the phone half.

**Status: approved by the Repository Owner 12/8/2026 (design, Owner Approval); revised 12/23/2026 to match changes 1 to 3 as archived, mainly change 2's account marker (design, Review Record, Revision 1); built, reviewed, checked on the owner's iPhone, and merged into `main` 12/24/2026; archived.**

## What Changes

- **`GrimoirePortability`.** A strict JSON reader; a backup format version 1 reader, planner, and writer that write the web writer's exact bytes with `source` `ios`; merge and replace on `user.sqlite`, previewed first and applied only when the collection digest and a rebuilt plan, both checked inside the write transaction, equal the preview's; a verified safety backup in the app's Documents folder before every replace; and a ManaBox CSV importer that ports the web's limits, mapping, codes, order, and messages and adds through change 3's `CollectionService.addBatch(_:)`.
- **One followed account.** Web backups name the account whose copy ids they hold. The phone follows at most one such account, writes it in its own backups, adds another account's copies under new ids in a merge, and says in the preview when an import starts, moves, or stops it ("Phone Backup Account Binding").
- **Exact dates.** `GrimoireData`'s `Timestamp` becomes proleptic Gregorian, as the backup format requires.
- **Print links kept.** A backup row whose print the phone's catalog lacks keeps its `catalog_print_id` exactly as written, shows as not in this catalog, and exports unchanged (the program's binding print-link rule). `print_link_removed` warns when a file would clear a link.
- **The web's text rules on the phone.** The 25-code-point trim set, the web's `OrdinalIgnoreCase` compares, and its `DeckImportKeys` name, set code, and collector number keys, with every case mapping taken from change 3's shared case table and `TextCase`. A .NET test checks that the web's compares and field trimming still match the table and the trim set.
- **Shared ManaBox fixtures.** The web's ManaBox CSV fixtures move from `tests/Fixtures/collection/manabox/` to `src/contracts/manabox-csv/v1/` with `catalog.json`, `messages.json`, `name-keys.json`, and `cases.json` recorded from a real web run, so both platforms check the same outcomes; the .NET tests read their expectations from data, in one PostgreSQL theory over every web case. No web behavior changes.
- **Files.** The exported type `app.grimoire.collection-backup` (`.grimoirebackup`) in a new `src/ios/Config/Grimoire-Info.plist`, Grimoire as the owner of that type, `fileExporter`, `fileImporter`, `ShareLink`, and opening a backup from Files or AirDrop straight into its preview.
- **Screens.** Import And Export (Backup, ManaBox, and For The Recognition Lab sections), Import Backup, and Import ManaBox CSV, reachable from a new Data section in Settings and from the Collection toolbar. Change 5 adds Export Scan Records to the lab section.
- **Open forms.** An import can now change a group while a form for it is open, so Edit Group, Edit Copy, Choose Printing, and Delete Group change only the copies they were shown for, and send only what the owner changed ("Imports And Open Forms").
- **Events.** A new `ios-application` requirement, "Portability Usage Events": `import_previewed`, `import_done`, `import_stale`, `import_cancelled`, and `import_failed`; plus change 1's `export_done` (kind `backup`) and change 3's `copy_added` (source `import`).
- **No migration.** The followed account is one row in change 1's `app_state` table; block `0020`–`0029` stays reserved and unused.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `ios-application`: adds phone backup export, backup import preview, merge and replace, the followed account, the safety backup, kept print links, the ManaBox CSV import, the backup file type and file handling, the Import And Export screen, "Imports And Open Forms", and "Portability Usage Events".
- `collection-portability`: adds "Shared ManaBox CSV Contract Fixtures" and "Shared ManaBox Text Rules".

## Impact

- **New:** six source and seven test folders in `src/ios/Packages/GrimoirePortability/` (change 5 owns `ScanRecords/` beside them), `Overlay/EffectiveCatalog+Transaction.swift` in `GrimoireData` with its test, `src/ios/Grimoire/Portability/**`, `src/ios/GrimoireTests/Portability/**`, `src/ios/GrimoireUITests/PortabilityUITests.swift`, `src/ios/Config/Grimoire-Info.plist`, `src/ios/Packages/GrimoireEvents/Sources/GrimoireEvents/PortabilityEvents.swift`, `src/contracts/manabox-csv/v1/**`, and three .NET test files.
- **Moved:** the ten import files of `tests/Fixtures/collection/manabox/` to `src/contracts/manabox-csv/v1/`; `grimoire-export.csv`, the web export's golden, stays.
- **Shared edits:** the `GrimoirePortability` package's `Package.swift` and shell file, `src/ios/Grimoire.xcodeproj/project.pbxproj` (the app target's `INFOPLIST_FILE`), change 3's `Overlay/EffectiveCatalog.swift` (one internal override function), change 1's `Copy.swift` and `CopyTests.swift` (`Timestamp`), change 3's `Changes.swift` and `Edits.swift` in `GrimoireCollection` and `GroupDetailModel.swift`, `GroupDetailView.swift`, and `EditGroupSheet.swift` in the app, with their tests (Decision 18), `AddCardsScrollTests.swift` (one trait), `src/ios/Grimoire/GrimoireApp.swift` (one modifier), `src/ios/GrimoireUITests/CollectionTests.swift` (the empty Collection's sentence), `src/ios/Grimoire/Settings/SettingsView.swift` (the Data section), `src/ios/Grimoire/Collection/CollectionView.swift` (one menu item), `src/ios/Grimoire/Collection/CollectionEmptyState.swift` (one sentence), three web test files under `tests/Grimoire.Server.IntegrationTests/Collection/Import/`, `docs/development/development.md`, `docs/development/ios.md`, `docs/architecture.md`, and `README.md`.
- **Dependencies:** none new. GRDB stays the only third-party Swift dependency.
- **Unchanged:** the web app's code and behavior, `pnpm validate`, CI, `compose.yml`, the `grimoire-app` project, the bundled catalog, and the recognition lab repository.
