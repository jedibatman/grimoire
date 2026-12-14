## Context

On 12/8/2026 the Repository Owner decided to build a native iPhone app for Grimoire (agent-office page `mobile-app-decisions`). The decisions this change acts on:

- **Code home.** This repository, under `src/ios`, governed by OpenSpec.
- **Offline.** The phone ships a full base catalog: every printing's details and build-day prices, no images. Images load on view and are cached; online refresh comes later (change 3).
- **Install.** Free Apple signing from Xcode; builds expire after 7 days. No TestFlight, iCloud, or Apple-hosted asset packs.
- **Copy fields.** The web's: game, name, set code, collector number, print id, finish, condition, notes, timestamps; quantity is always 1.
- **Usage insight.** A local event log from the start: named events in the app's own storage, nothing leaves the phone, exportable, read by a small Mac report, and a contract that later sync or telemetry reuses.

What the repository has today:

| Area | Today |
| --- | --- |
| Layout rules | `AGENTS.md` keeps .NET under `src/backend`, Vue under `src/frontend`, the seed under `src/catalog-seed/mtg`, and .NET tests under `tests/`. Nothing allows Swift |
| Seed bundle | `src/catalog-seed/mtg/default_cards_seed.json.gz` (62 MB; one 658 MB JSON array on a single line), `sets_seed.json`, `symbology_seed.json`, and `default_cards_seed_manifest.json` (generated 2026-12-04 from Scryfall `default_cards` dated 2026-11-27: 120,276 prints, 39,412 Oracle cards, 1,070 sets, 84 symbols) |
| Copy model | `public.cards` (`CollectionShapeDdl.cs`): one row per copy; `finish` is `nonfoil`, `foil`, `etched`, or the stored-only `unknown`; six conditions, default `near_mint`; `notes` at most 255; `quantity` always 1; whole-second timestamps |
| Valuation, grouping, field rules | `collection-management`: "Per-Copy Persistence And Exact Grouping", "Collection Field Normalization And Validation", "Finish-Aware And Condition-Aware Valuation", "Catalog Replacement Keeps Collection Copies" |
| Design tokens | Three palette blocks and one `/* foundations */` block in `src/frontend/src/app/styles.css`, held by `palette.test.ts`, `foundations.test.ts`, and `designSystemGuide.test.ts` |
| Brand art | `src/frontend/src/assets/brand/` holds 32, 180, 192, 320, and 512 pixel emblems; the owner's 1024-pixel source is kept outside the repository (archived `add-app-icons` change) |
| Notices | README "Data And Trademarks": the MIT scope, the Scryfall source and non-endorsement, Wizards' ownership, and the Fan Content Policy notice verbatim |
| Script tests | `pnpm test:scripts` runs `node --test "scripts/*/**/*.test.mjs"` in `pnpm validate` (stack lane) and in the CI `frontend` job |
| Naming scan | `scripts/naming/terms.json` `scan.include` lists `src/backend/**`, `src/frontend/**`, `tests/**`, `scripts/**`, and the root files and `docs/**`; not `src/ios` |
| Node | 24.11 or later (`docs/development/development.md`); CI uses Node 24. Node 24 bundles SQLite 3.53 as `node:sqlite`, with FTS5; a trial build of the same rows twice gave byte-identical files |

The program (decision record 0009 records it):

| # | Change | Depends On |
| --- | --- | --- |
| 1 | `add-ios-app-foundation` (this change) | none |
| 2 | `add-collection-backup-format` | none |
| 3 | `add-ios-catalog-and-collection` | 1 |
| 4 | `add-ios-collection-portability` | 2, 3 |
| 5 | `add-ios-card-scanning` | 1, 3, 4 (for its export group), and the recognition lab's G-pack, G-device, and G-intake-format gates |

## Goals / Non-Goals

**Goals:**

- A buildable, testable iPhone app in `src/ios` that the owner installs from Xcode with free signing, and that opens to four tabs.
- Every interface changes 3 to 5 build on, fixed here: package names and dependencies, the catalog file and its schema, the user database and its migration rules, the event schema and its contract, the configuration keys, and the test command.
- The repository's rules, docs, and checks know about `src/ios`.

**Non-Goals:**

- Catalog search, card detail, image caching, refresh, and any collection screen (change 3).
- Backup format, import, and export of the collection (changes 2 and 4).
- Scanning, recognition, camera, and scan records (change 5).
- iOS in CI, TestFlight, the Apple Developer Program, iCloud, sync, or any network call. This change's app makes no network request.
- Decks, non-MTG entry, value history, a theme control, localization beyond English.

## Decisions

### Decision 1: A native SwiftUI app in this repository

The owner chose the repository and OpenSpec governance. The app is SwiftUI, Swift 6 language mode (strict concurrency), iOS 27 minimum, iPhone only.

**Alternatives considered.**
- *A separate repository.* The owner chose this one: one governance, one backup format, shared fixtures between the .NET and Swift tests.
- *A web wrapper (Capacitor) or the existing web app installed to the home screen.* Neither gives offline recognition with Core ML and Vision, a camera pipeline at 10 frames a second, or a 120,000-print offline catalog. The archived `add-app-icons` evidence shows iOS already opens the web app in a web app window; that stays as is.
- *React Native or Flutter.* A second UI stack to learn and govern for one platform, with the recognizer still in Swift.

### Decision 2: A committed Xcode project with folder-synchronized groups; no XcodeGen

`src/ios/Grimoire.xcodeproj` is committed and edited in Xcode (or by hand). Its app, unit test, and UI test targets use folder-synchronized groups, so adding, renaming, or deleting a Swift file never changes `project.pbxproj`. Everything that is not a view lives in local Swift packages (Decision 3), whose `Package.swift` files are plain text. `project.pbxproj` changes only when a target, build phase, build setting, or package reference changes, which later changes rarely need.

**Alternatives considered.**
- *XcodeGen (`project.yml`).* Removes the pbxproj from Git, but adds a tool every contributor installs, a generate step before every open, and a second source of truth for settings Xcode edits. With synchronized folders the merge problem it solves is mostly gone.
- *Tuist.* The same trade, with more tool.
- *A Swift package only (no project).* An iOS app bundle with an icon, entitlements, a UI test target, and build phases still needs a project.

### Decision 3: A thin app target and five local packages

```text
Grimoire (app target: SwiftUI views, app model, design mapping, assets)
├── GrimoireData         → GRDB
├── GrimoireEvents       → GRDB
├── GrimoireCollection   → GrimoireData, GRDB
├── GrimoirePortability  → GrimoireData, GrimoireCollection, GRDB
└── GrimoireRecognition  → (system frameworks only)
```

- Each package lives in `src/ios/Packages/<Name>/` with its own `Package.swift` (`swift-tools-version: 6.2`, platforms `.iOS("27.0")` and `.macOS("27.0")`, `swiftLanguageModes: [.v6]`), one library product of the same name, and one Swift Testing test target `<Name>Tests`. The macOS platform only lets a contributor run `swift test` in a package folder for a fast loop; `pnpm ios:test` is the gate.
- `GrimoireCollection`, `GrimoirePortability`, and `GrimoireRecognition` ship in this change as shells: the manifest with the dependencies above, one source file declaring `public enum <Name> { public static let moduleVersion = 1 }`, and one test that reads it. Changes 3, 4, and 5 fill them.
- **Only the app target records usage events.** Packages return results; the app target turns them into events. No package depends on `GrimoireEvents`, so the domain packages stay pure and their tests need no log. `scripts/ios/package-graph.test.mjs` (in `pnpm test:scripts`) reads every `src/ios/Packages/*/Package.swift` and fails when any package other than `GrimoireEvents` itself names `GrimoireEvents`, or when a package names a dependency outside the graph above.
- GRDB is the one third-party dependency, declared by `GrimoireData`, `GrimoireEvents`, `GrimoireCollection`, and `GrimoirePortability` (the last two run GRDB transactions and observations directly, so they import it explicitly rather than through `GrimoireData`) with `.package(url: "https://github.com/groue/GRDB.swift", exact: "<latest 7.x release at build time>")`; the builder records the exact version in the Build Record and commits `Package.resolved`. Anything else needs a decision in a later change's design.

**Alternatives considered.** One package with several modules: fewer manifests, but a change to any module's dependencies edits one shared file. Logging events inside packages: simpler call sites, but every package then depends on the log and its tests must stub it.

### Decision 4: Three SQLite files under GRDB

| File | Where | Opened | Holds |
| --- | --- | --- | --- |
| `catalog.sqlite` | App bundle root | Read-only, `immutable=1`, one `DatabaseQueue` | The base catalog (Decision 6) |
| `user.sqlite` | `Application Support/Grimoire/` | `DatabasePool`, WAL | Copies and app state (Decision 8) |
| `events.sqlite` | `Application Support/Grimoire/` | `DatabaseQueue`, WAL | The usage event log (Decision 9) |

- The catalog is opened through the URI `file:<bundle path>/catalog.sqlite?immutable=1` with `Configuration.readonly = true`. A test proves the open writes nothing beside the file (no `-wal`, `-shm`, or `-journal`).
- The two writable files keep the default file protection and stay in the device's own backups (no iCloud; the owner's decision rules iCloud out, not local backups).
- Search queries run FTS5 `MATCH` in raw SQL; no GRDB FTS5 Swift API is needed, so no GRDB build option is either. A data test runs a `MATCH` against a fixture catalog on the simulator, proving the system SQLite has FTS5 and reads a file Node's SQLite 3.53 wrote.

**Alternatives considered.**
- *SwiftData or Core Data.* No FTS, weak at a 120,000-row read-only bulk store, and migrations the repository's "create only, never alter" habit cannot inspect.
- *Events inside `user.sqlite`.* One file fewer, but the cap's deletes, Clear, and export then share a write lock and a backup with the collection, and `GrimoireEvents` would depend on `GrimoireData`. A failed event write must never touch a collection write.
- *The SQLite C API without GRDB.* More code for migrations, observation, and concurrency.

### Decision 5: The catalog is built by a Node script with no new dependency

`scripts/ios/build-catalog.mjs` (`pnpm ios:catalog`) reads the seed bundle and writes `src/ios/Build/catalog.sqlite` and `src/ios/Build/catalog-manifest.json`.

- **Reading.** The cards file is one 658 MB JSON array on one line, larger than V8's longest string, so the script cannot `JSON.parse` it whole. It gunzips as a stream and splits top-level array elements with a byte scanner that tracks string, escape, and brace depth (`{`, `}`, `"`, and `\` are ASCII and never occur inside a UTF-8 multibyte sequence), then `JSON.parse`s each element. About 60 lines, tested on its own.
- **Selection.** A row is kept by the same rule as `catalog-management` "Full Default-Cards Dataset Selection": it needs a print id, an Oracle id (top-level, or for a `reversible_card` the one every face shares), a name, a set code, and a collector number. The script fails when its kept print, Oracle, set, or symbol count differs from the seed manifest's `print_count`, `oracle_count`, `set_count`, or `symbol_count`.
- **Writing.** `node:sqlite` (`DatabaseSync`). The script executes the schema file `src/ios/Packages/GrimoireData/Sources/GrimoireData/Resources/catalog-schema.sql`, the same file `GrimoireData` bundles and its tests use, so the schema has one source. It inserts in a fixed order (sets by code, Oracle cards by key, faces by key and index, prints by id, symbols by symbol), inside one transaction, builds the FTS index, runs `INSERT INTO oracle_search(oracle_search) VALUES ('optimize')`, writes the `catalog_info` rows (including `oracle_count`, `print_count`, `set_count`, and `symbol_count`, counted from the rows it inserted), sets `PRAGMA user_version`, and finishes with `VACUUM`, with `page_size = 4096` and `journal_mode = DELETE`. It writes to `catalog.sqlite.tmp` and renames.
- **Determinism.** No timestamp, random value, map iteration order, or locale enters the file or the manifest. Same seed bytes, same schema file, same builder version, and the same SQLite version give the same bytes. The manifest records the SQLite version, because a different Node may bundle a different SQLite and so write different bytes from the same rows.
- **Up to date.** When the existing manifest's seed hashes, schema hash, builder version, and SQLite version all match, and the SHA-256 of the existing `catalog.sqlite` equals the manifest's `catalog_sha256`, the script prints "Catalog is up to date." and exits 0 without writing. `--force` rebuilds.
- **Builder version.** Any change to the script that can change the catalog's or the manifest's bytes bumps `BUILDER_VERSION` in the same commit, so a checkout's older catalog is rebuilt rather than passed as up to date (added 12/14/2026, from the whole-change review). `build-catalog.test.mjs` pins the script's SHA-256 next to its `BUILDER_VERSION` and fails on any edit to the script until its author bumps the version where the output can change and pins the new pair.
- **Options.** `--seed <dir>` (default `src/catalog-seed/mtg`), `--out <dir>` (default `src/ios/Build`), `--force`. Exit codes: 0 built or up to date; 1 a seed or count error, which leaves any existing catalog and manifest unchanged; 2 bad arguments.

**Alternatives considered.**
- *better-sqlite3 or sql.js.* A native or WebAssembly dependency for what Node already ships.
- *A Swift command-line tool.* Runs only on a Mac with Xcode, so its determinism test could not run in `pnpm test:scripts` on CI's Linux runners.
- *A new host command in the .NET server, like `catalog-seed-refresh`.* Couples the phone's file to the server's build and its 11-mode host.
- *Running the script from an Xcode build phase.* Xcode's script sandbox and `PATH` do not reliably find Node, and a 658 MB parse inside every clean build is slow. A shell phase checks and copies instead (Decision 7).

### Decision 6: What the catalog holds

The schema is in Interfaces ("`catalog.sqlite`"). The choices behind it:

- **Three levels.** `oracle_cards` (one row per Oracle id, integer `key` used as the FTS row id), `oracle_faces` (faces of multi-face cards), and `prints` (one row per Scryfall card id). Oracle-level text is stored once instead of on each of about three prints.
- **Which print supplies Oracle fields.** The print with the smallest id among that Oracle id's prints that are not `reversible_card`, falling back to the smallest id overall when every print is one (12/14/2026, from the group 4 review: a reversible print has no top-level type line, mana cost, or Oracle text and a doubled name, so it would leave 13 real Oracle cards with those holes; the web's `CatalogFinalizePlanner.Facts` ranks reversible prints last for the same reason). Oracle text is the same on every other print by definition, so the choice only needs to be fixed.
- **Prices** are stored as the seed's decimal text (`"0.25"`), `NULL` when absent, and parsed into `Decimal` in Swift, so no binary float ever rounds a price. All six seed prices are kept: USD, USD foil, USD etched, EUR, EUR foil, TIX.
- **Colours** (12/14/2026, from the build): `oracle_cards.colors` is the top-level `colors`, or when the card has none, all faces' colours combined in WUBRG order. The seed gives two-sided cards their colours only on their faces.
- **Finish availability** is three 0/1 columns, as the web's `is_nonfoil_available`, `is_foil_available`, and `is_etched_available`.
- **Legalities** are one letter per format (`L` legal, `N` not legal, `R` restricted, `B` banned), in the format order stored in `catalog_info` under `legality_formats` (format names sorted by code point). The script fails on any other status. This takes about 23 bytes instead of about 500 per card.
- **Images.** No image bytes. Each print keeps its first face's (or the card's) `normal` image URL in `image_front` and, when the faces have their own images, the second face's in `image_back`. Other sizes are the same URL with the `/normal/` path segment replaced (`small`, `large`), as Scryfall publishes them; a data test pins that rule.
- **Search.** `oracle_search` is a contentless FTS5 table (`content=''`) over the Oracle name, type line, and Oracle text (faces joined with a newline when the card has no top-level value), tokenizer `unicode61 remove_diacritics 2`, prefix indexes `2 3`. Its row id is `oracle_cards.key`. Search ranking and query syntax are change 3's.
- **Not included.** Rulings, the Comprehensive Rules (decision record 0006 keeps rule text out of anything redistributed), the rules support manifest, purchase and related links, `scryfall_uri` (it carries tracking parameters), multiverse ids, and non-`normal` image URLs.
- **Fields the build requires beyond selection** (recorded 12/14/2026, from the whole-change review). A row kept by the five-field rule must also have a `lang`, a `layout`, a `name` on every face it lists, and a set code present in `sets_seed.json`; the schema holds those columns `NOT NULL` or as a foreign key, and the builder does not relax them. A kept row that lacks one stops the build with exit 1 and the current message, `The seed could not be written to the catalog: <SQLite error>` (for example `NOT NULL constraint failed: prints.lang`, or `FOREIGN KEY constraint failed` for an unknown set), leaving any existing catalog and manifest unchanged. The committed seed has no such row.
- **Set codes** stay as Scryfall writes them (lower case) in the catalog. Copies store set codes upper case, as the web does; the comparison is case-insensitive.

The expected file size is 70 to 120 MB. The builder records the real size and build time in the Build Record; above 200 MB, the builder stops and reports before the app bundles it.

### Decision 7: The app bundles the catalog through a checking copy phase

The app target has one shell Run Script phase, "Bundle Catalog", before Copy Bundle Resources, with user script sandboxing on and these declared files:

- Inputs: `$(SRCROOT)/Build/catalog.sqlite`, `$(SRCROOT)/Build/catalog-manifest.json`, `$(SRCROOT)/../catalog-seed/mtg/default_cards_seed_manifest.json`, `$(SRCROOT)/Packages/GrimoireData/Sources/GrimoireData/Resources/catalog-schema.sql`.
- Outputs: `$(TARGET_BUILD_DIR)/$(UNLOCALIZED_RESOURCES_FOLDER_PATH)/catalog.sqlite` and `.../catalog-manifest.json`.

When an input is missing, the script fails the build before anything else with `error: Grimoire catalog input not found: <path>. Run pnpm ios:catalog.`, naming the path (12/14/2026, from the build: Xcode 27.2 runs the phase even when a declared input is missing, rather than failing with its own "Build input file cannot be found" error as the plan assumed, so the script checks each declared input itself); docs/development/ios.md says what to run. The script fails the build with `error: Grimoire catalog is stale. Run pnpm ios:catalog.` when `shasum -a 256` of the seed manifest differs from `seed.manifest_sha256`, that of the schema file differs from `schema_sha256`, or that of `catalog.sqlite` differs from `catalog_sha256`, in `catalog-manifest.json` (each read with `plutil -extract <key> raw`). It hashes each file from standard input (`shasum -a 256 < <file>`), so a file name never enters the hash output (the `catalog_sha256` comparison and standard-input hashing added 12/14/2026, from the group 5 review). Otherwise it copies both files. It uses only `/bin/sh`, `/usr/bin/shasum`, `/usr/bin/plutil`, and `/bin/cp`.

At launch the app opens the bundled catalog, checks that `PRAGMA user_version` equals `CatalogStore.schemaVersion`, that the manifest's `schema_version` equals `catalog_info.schema_version`, and that the manifest's four counts equal `catalog_info`'s `oracle_count`, `print_count`, `set_count`, and `symbol_count`, and otherwise shows the catalog problem state (Global Constraints, App Strings).

**Alternative considered.** A folder reference to `src/ios/Build/` in Copy Bundle Resources: no script, but a missing or stale file builds silently.

### Decision 8: The user database mirrors the web's copy, with append-only migrations

- **`copies`** has the web's fields with the web's limits and values (DDL in Interfaces), enforced by `CHECK` constraints so a bad row cannot be written by any package. It drops two web columns: `user_id` (one owner per phone) and `quantity` (always 1, so a row is a copy). Timestamps are UTC text `YYYY-MM-DDTHH:MM:SSZ`, whole seconds, as the web stores them. Identifiers are lower-case UUID text.
- **`app_state`** is a key-value table; this change uses one key, `catalog_sha256`.
- **Print links are never cleared by the phone's catalog** (coordinator's binding decision A, from change 2's review). A copy's `catalog_print_id` may name a print newer than the phone's catalog (from a web backup) or one a newer catalog dropped. The phone keeps the id exactly as written and never sets it to `NULL` because its own catalog lacks it. A copy whose id the bundled catalog cannot resolve is *unresolved*: it is derived at read time (`CatalogStore.existingPrintIDs(among:)`) and never stored. How an unresolved copy is shown is change 3's, and exporting its id unchanged is change 4's; this change only keeps the id and counts it. This deliberately differs from the web, whose `ON DELETE SET NULL` clears the link: the web's catalog is the newest one the owner has, the phone's may be older.
- **New catalog.** At launch, when the bundled manifest's `catalog_sha256` differs from `app_state.catalog_sha256`, `UserDatabase.reconcile(with:)` counts the copies whose print id the new catalog cannot resolve, changes no copy, and records the new hash. The app then records `catalog_updated` with that count.
- **Record mapping.** `Copy` uses GRDB's `databaseColumnEncodingStrategy = .convertToSnakeCase` and `databaseColumnDecodingStrategy = .convertFromSnakeCase`, `databaseUUIDEncodingStrategy = .lowercaseString`, and a `.custom` date strategy through `Timestamp` (text `YYYY-MM-DDTHH:MM:SSZ`). `normalized()` also turns a blank or whitespace-only set code or collector number into nil. `Copy`'s `encode(to:)` encodes `normalized()`, so every write through the record (insert, update, save, upsert) stores normalized values whatever the caller passed (12/14/2026, from the whole-change review); a raw SQL write is held only by the `CHECK` constraints.
- **A store this build cannot read is refused, never erased.** When `DatabaseMigrator.hasBeenSuperseded(_:)` is true (the file has a migration this build does not know, as after installing an older build) or opening or migrating throws, `UserDatabase` throws `UserDatabaseError.newerSchema` or `.unreadable`, closes the file without writing, and the app shows the collection-unavailable string (Global Constraints) in place of the collection while the other tabs keep working. A store refused as newer, or found unreadable or failing a migration in the in-memory rehearsal, is left exactly as found. Each migration is atomic, so a failure while migrating the real file after a successful rehearsal (a full disk, say) can leave earlier pending migrations committed: the file is still a valid earlier state, which the next open continues from.
- **Migrations.**
  - Each migration is one Swift file `src/ios/Packages/GrimoireData/Sources/GrimoireData/Migrations/Migration<NNNN><Name>.swift` with identifier `"<NNNN>_<snake_name>"`, and one line in the ordered list `UserDatabaseMigrations.all`. That list lives alone in `src/ios/Packages/GrimoireData/Sources/GrimoireData/Migrations/UserDatabaseMigrations.swift`, one entry per line in identifier order. It is the one file later changes share to register a migration (changes 3 and 5 list it as shared); each appends only its own lines.
  - Identifier blocks are reserved per change so parallel changes never collide: this change `0001`–`0009`, change 3 `0010`–`0019`, change 4 `0020`–`0029`, change 5 `0030`–`0039`; a later change takes the next free block of ten in its design.
  - A migration only creates tables, indexes, and rows its own change owns. It never alters or drops another change's table, so the order in which changes merge does not matter.
  - A shipped migration never changes; a fix is a new migration.
  - `eraseDatabaseOnSchemaChange` is never set, in any configuration: the owner runs Debug builds from Xcode on a phone that holds real data.
  - A test registers `0001` and `0030`, migrates, then registers `0010` before them and migrates again, and proves GRDB applies `0010` without error and without touching the others. If GRDB refuses, the builder stops and reports; the fallback is a single sequence assigned at merge time.
- **Only `main` builds go on the owner's phone**, so a migration from an unmerged branch never reaches the real data (docs/development/ios.md says so).

**Alternatives considered.** Keeping `quantity` and `user_id` for a byte-identical table: they carry no information on a phone and invite a quantity-greater-than-one bug the web forbids. Integer timestamps: faster, but every backup, test, and debug read would need converting, and the web and the backup format use text.

### Decision 9: The usage log

The interface calls it the Usage Log (coordinator's binding decision B); the code calls its store `EventLog`.

- **Storage.** `events.sqlite`, its own migrator inside `GrimoireEvents` (identifiers `0001_events` onward; only `GrimoireEvents` adds to it). Schema in Interfaces. When the file cannot be opened, the app runs without a log: events are dropped and Settings shows the usage-log-unavailable string.
- **Schema of an event.** `id` (UUID), `name`, `occurred_at` (UTC, milliseconds), `app_version` (`"<CFBundleShortVersionString> (<CFBundleVersion>)"`), `session_id`, `schema_version` (the event type's, starting at 1), and `payload`, a JSON object.
- **No free text, by type.** An event is a Swift struct conforming to `UsageEvent`; its payload is built through `EventPayload`, whose setters take only `Int`, finite `Double`, `Bool`, and an `EventToken` (a `String`-backed `CaseIterable` enum). There is no setter for an arbitrary `String`, so a card name, query, or note cannot be logged without changing the package. A token must also be one of its type's `allCases`, and `event-contract.test.mjs` fails any conformance to `UsageEvent` or `EventToken` (directly, through a typealias, or through a refining protocol, with any attributes or modifiers, comments and strings ignored) under `src/ios/` outside `GrimoireEvents`; the remaining gap, a token type inside `GrimoireEvents` whose `allCases` is deliberately computed from free text, is closed by review. Keys and tokens match `^[a-z][a-z0-9_]{0,31}$`; a payload has at most 8 keys and encodes to at most 512 bytes.
- **Sessions.** A session starts on a cold launch and when the app becomes active after at least 30 minutes in the background.
- **Cap.** After each insert, when more than 50,000 events are stored, the oldest are deleted until 45,000 remain. At about 300 bytes an event, that is about 15 MB at most.
- **Order and failure.** `record(_:)` is `nonisolated`: it yields the event, stamped with its time, into one `AsyncStream` that a single task drains, so events are written in call order. Recording never throws to the caller and never blocks the main actor. A failed write increments `EventLog.writeFailures` and is otherwise dropped.
- **Export.** A JSON Lines file (format in Interfaces) written to the temporary directory and then handed to the share sheet: Export Usage Log removes earlier `grimoire-usage-events-*.jsonl` files there, writes the file, records `export_done`, and only then opens the share sheet on the written file; a failed write shows the export-failure string and opens nothing (12/14/2026, from the whole-change review). The owner sends it to the Mac; nothing is sent automatically.
- **Clear.** Settings deletes every event after a confirmation, then records `usage_log_cleared` and removes the export files from the temporary directory.
- **Event tables, one per change.** Each change that adds events adds its own requirement holding its own event table, and never modifies another change's: this change's "App Usage Events"; change 3's "Collection Usage Events" and change 4's "Portability Usage Events" in `ios-application`; change 5's "Scanning Usage Events" in `ios-card-scanning`. So two changes building at once never touch the same requirement.
- **Table grammar.** An event table's header is exactly `| Event | Recorded When | Payload |`. The Event cell is one code span holding the name. The Payload cell is a list of items separated by `;`, each either `` `key` int ``, `` `key` number ``, `` `key` bool ``, or `` `key` token: `a`, `b` `` (the token values, comma-separated code spans), or the single word `none`. `number` is a finite `Double`.
- **The contract.** Each event type carries one comment line `// payload: <cell>` written in the same grammar, and an app-side Swift test checks that comment against this change's structs' encoded payload keys, value kinds, and `EventToken.allCases`. `scripts/ios/event-contract.test.mjs` (in `pnpm test:scripts`) reads the event tables of the main specs and of every active change's delta specs, and every event type under `src/ios/Packages/GrimoireEvents/Sources/`: each struct, enum, class, or actor whose conformances (its own or an extension's) name `UsageEvent`, directly or through a typealias or refining protocol, must declare one `static let name: EventName = "<name>"` with its `// payload:` comment, and the keys its payload sets, read from its literal `payload.set("<key>", …)` calls, must equal that comment's keys, with the kind (and token values) wherever the value argument shows it: a literal, or a stored property of type `Int`, `Double`, `Bool`, or a token enum in the same file. It fails when an event in code appears in no main spec and no active delta; when an event in a main spec is missing from code; when an event present on both sides differs in its payload items, kinds, or token values; when a payload key is not a string literal or is set outside an event type, through `payload.set(` or a bare `set(`; when any file but `UsageEvent.swift` extends `EventPayload` (directly or through a typealias); or when an event name is declared outside an event type (whole-change review, 12/14/2026; generic parameters, bare calls, and `EventPayload` extensions added in its round 2). An event that appears only in an active delta may be missing from code, because a change lands on `main` as `planned` before its code exists.
- **Mac report.** `scripts/ios/events-report.mjs` (`pnpm ios:events-report <file>`) reads an export and prints the date range, the number of sessions, each event's count, events per day, and for each numeric payload field its count, median, and 90th percentile; `--json` prints the same as JSON. It reads only the file it is given. A median or percentile interpolates linearly between the two closest ranks, at rank (n − 1) × p of the sorted values (NumPy's default and Excel's `PERCENTILE.INC`), so an even count's median is the mean of the two middle values; both are rounded to three decimal places, halves away from zero (added 12/14/2026 by group 10).

**Alternatives considered.** os_log or MetricKit: neither gives the owner a file of named events that a later sync can replay. A free-form `[String: Any]` payload with a review rule: the rule fails silently; the type cannot. One shared event table that each change modifies: two changes building at once would fail the same-requirement check.

### Decision 10: The web's tokens, generated into Swift

`scripts/ios/design-tokens.mjs` reads `src/frontend/src/app/styles.css` and writes the asset-catalog colour sets under `src/ios/Grimoire/Resources/Assets.xcassets/Grimoire/` and `src/ios/Grimoire/Design/DesignTokens.generated.swift`; `--check` exits 1 when any committed file differs from what it would write. `scripts/ios/design-tokens.test.mjs` runs the check and tests the parser. So the palette and foundations keep one source. The Swift names follow the UX design (exact identifiers in Interfaces, "Design Tokens").

- **Palette.** Every token of the light block and the "palette: dark" block (the two dark blocks are already held identical) becomes a colour set `Grimoire/<camelName>` with Any (light) and Dark appearances, exposed as `Color.grimoire.<camelName>`. Two tokens are added for change 5's scanner: `scanBoxTracking` (the dark palette's `--text`) and `scanBoxReady` (the dark palette's `--accent`), the same value in both appearances. `#rrggbb` and `rgb(r g b / a%)` are the only forms; anything else fails the generator. Colour set components are written as upper-case hex strings and the alpha as a three-decimal string, so the files are byte-stable. `ASSETCATALOG_COMPILER_GENERATE_SWIFT_ASSET_SYMBOL_EXTENSIONS = NO`, so Xcode's generated symbols never shadow `Color.grimoire`.
- **Foundations.** Spacing, padding, radii, the stripe and focus widths, the control and bottom bar heights, and the elevations become `CGFloat` points: the `rem` value × 16, rounded to the nearest whole point, halves up (`0.45rem` → 7, `0.3rem` → 5). A `clamp()` value (the padding tokens) takes its first (minimum) bound. A `px` value is taken as points, except `--radius-pill: 999px`, which is not generated: pills use `Capsule()`. Each elevation becomes a y offset and a radius of half the CSS blur, drawn in `Color.grimoire.shadow`. `--duration-fast` and `--ease-standard` become `Motion.fast`, `.easeOut(duration: 0.15)`. Font families, type sizes, weights, line heights, letter spacing, layers, and breakpoints are not generated.
- **Type** maps to Dynamic Type text styles by the fixed table in Global Constraints, hand-written in `src/ios/Grimoire/Design/Typography.swift` as `Font.typeTitle` … `Font.typeMicro`, so the reader's text size setting works everywhere. Display headings use `design: .serif` (New York, iOS's system serif) at medium weight, as the web's `h1` and `h2` use `--font-serif` at `--weight-display` 500. Georgia was the first draft's choice and is rejected: it has no medium weight, needs a family-name lookup, and the web picks Georgia only as the serif a browser is sure to have, which New York is on iOS; the app ships no font file either way.
- **Appearance** follows the system light or dark setting. There is no Appearance control in the app (coordinator's binding decision C); the scan screen of change 5 is always dark.
- Contrast: the palette's contrast pairs are already held by `palette.test.ts`; the generator copies values exactly, so the phone inherits them.

**Alternatives considered.** Hand-copied colours: a second source that drifts. A Swift-only `Color(light:dark:)` helper instead of colour sets (the first draft): works, but the UX design reads colours from the asset catalog, where Xcode previews and accessibility tools see them. Fixed point sizes from the `rem` type tokens: breaks Dynamic Type.

### Decision 11: The app icon comes from the owner's source, as one 1024-pixel image

The iOS icon is a single-size, "Any appearance" AppIcon set in `src/ios/Grimoire/Resources/Assets.xcassets/AppIcon.appiconset/` holding `grimoire-emblem-1024.png`, made from the owner's 1024-pixel source (the builder has it; regenerating needs the owner's copy, as for the web icons):

```bash
magick <source> -strip -define png:compression-level=9 -define png:color-type=2 full-1024.png
pngquant --quality 85-98 --speed 1 --output grimoire-emblem-1024.png -- full-1024.png
```

iOS derives every home-screen and Settings size from it, and derives the dark and tinted looks; no Icon Composer file. The image is opaque (no alpha), as iOS requires. A `BrandMark.imageset` holds `grimoire-emblem-240.png` (80 points at 3x) for the About screen, made with `-filter Lanczos -resize 240x240` and the same quantization.

`ASSETCATALOG_COMPILER_APPICON_NAME` is not set by group 5 (12/14/2026, from the group 5 review): `Shared.xcconfig` holds exactly the Global Constraints keys, so group 8 sets `ASSETCATALOG_COMPILER_APPICON_NAME = AppIcon` on the app target `Grimoire` (Debug and Release) in `project.pbxproj` when it adds the asset catalog.

The web keeps its own sizes in `src/frontend/src/assets/brand/`; the phone does not read them, because the web's largest is 512 pixels and an upscale would blur the Settings and App Library icons.

This commits a quantized 1024-pixel derivative of art whose source the `add-app-icons` brief kept out of the repository. The emblem is already public at 512 pixels; the owner confirms this default (Defaults For Owner To Confirm).

### Decision 12: The shell

- **Tabs**, in this order: Collection, Search, Scan, Settings (strings and symbols in Global Constraints). The app restores the last selected tab with `@SceneStorage("selectedTab")`; a first launch opens Collection.
- **Placeholders.** Collection, Search, and Scan each show their title and one sentence saying the tool is not built yet, until changes 3 and 5 replace them. The docs say the same (honest current state).
- **Settings** has three sections: Catalog (the bundled catalog's data date, price date, and counts, from the manifest), Usage Log (count, Export Usage Log, Clear Usage Log), and About (About Grimoire, Version).
- **About** shows the brand mark, the version, a one-line description, and the Data And Trademarks notices (Global Constraints). `scripts/ios/about-notice.test.mjs` fails when the Fan Content Policy notice or the Scryfall non-endorsement sentence in `src/ios/Grimoire/Settings/AboutNotice.swift` differs from the README's.
- **App model.** One `@MainActor @Observable final class AppModel` owns the `CatalogStore`, `UserDatabase`, and `EventLog`, created at launch, and exposes `catalogState: CatalogState` (`.ready(CatalogManifest)` or `.unavailable`), `collectionState: CollectionStoreState` (`.ready` or `.unavailable(UserDatabaseError)`), and `usageLogAvailable: Bool`. Each store fails on its own: a refused collection store shows the collection-unavailable string on the Collection tab while Search, Scan, and Settings keep working, and reconcile is skipped. Views read the model from the environment.
- **No network.** The shell makes no request; the App Transport Security defaults stay.

### Decision 13: Local configuration and signing

- `src/ios/Config/Shared.xcconfig` (committed) sets every build setting this change needs (Global Constraints) and ends with `#include? "Local.xcconfig"`, so a fresh clone builds and tests for the simulator with no local file.
- `src/ios/Config/Local.example.xcconfig` (committed) shows the three keys with placeholder values; the owner copies it to `Local.xcconfig` (git-ignored) to sign for the phone.
- Free signing: `CODE_SIGN_STYLE = Automatic`, `DEVELOPMENT_TEAM = $(GRIMOIRE_DEVELOPMENT_TEAM)`. A simulator build needs no team.
- `GRIMOIRE_RECOGNITION_ASSETS_DIR` is declared here with an empty default and is read by nothing until change 5 adds its copy phase. Recognition assets are never committed: their fingerprints derive from Scryfall images.
- Nothing personal is committed: no team id, Apple ID, bundle prefix of the owner's, or device id.

### Decision 14: Validation stays local for Swift

- **`pnpm ios:test`** runs `node scripts/ios/ios-test.mjs`, which:
  1. refuses on anything but macOS (`process.platform !== "darwin"`) with "pnpm ios:test runs only on a Mac with Xcode." and exit 2, and when `xcrun --find xcodebuild` fails with "Xcode is not installed or not selected; run xcode-select." and exit 2;
  2. always runs `node scripts/ios/build-catalog.mjs` as a child process before testing; that script alone decides whether the catalog is up to date (Decision 5) and skips the build when it is, so the staleness rule lives in one place;
  3. picks a simulator: `GRIMOIRE_IOS_SIMULATOR` (a name, matched case-sensitively, or a UDID, matched in any case) when set; otherwise, from `xcrun simctl list devices available --json`, the device whose name starts with `iPhone` on the newest available iOS runtime at or above 27.0, first by name in ordinal order; none found exits 2 with `No available iPhone simulator runs iOS 27.0 or later; add one in Xcode, or set GRIMOIRE_IOS_SIMULATOR to a simulator name or UDID.`, and a variable that names no available simulator exits 2 with `GRIMOIRE_IOS_SIMULATOR is "<value>", which names no available iOS simulator.`;
  4. creates `.tmp/ios/results` when it is missing, then runs `xcodebuild test -project src/ios/Grimoire.xcodeproj -scheme Grimoire -testPlan Grimoire -destination id=<udid> -derivedDataPath .tmp/ios/DerivedData -resultBundlePath .tmp/ios/results/Grimoire-<UTC yyyyMMddTHHmmssZ>.xcresult`, streaming its output, and exits with its code.
  A step that cannot start (the catalog build, the simulator listing, or `xcodebuild`) exits 2 with `Could not start <command line>: <error>`; one that ends by a signal exits 1.
  The pure parts (argument handling, simulator choice from simctl JSON, the command sequence) are exported and tested in `scripts/ios/ios-test.test.mjs`, which runs anywhere.
- **`pnpm validate` and CI do not run Xcode.** CI minutes are metered and Linux runners have no Xcode. The Node tests under `scripts/ios/` do run in `pnpm test:scripts`, and so in `pnpm validate` and CI, because they need no Xcode and finish in seconds on tiny fixtures.
- **Merge-back.** A topic branch that changes any path under `src/ios/` or `scripts/ios/` also passes `pnpm ios:test` before it merges (the `openspec-change-governance` delta).
- **Naming.** `src/ios/**` joins the naming scan, except `src/ios/Grimoire.xcodeproj/**` and `src/ios/*.xctestplan`, which Xcode writes (identifiers such as `PBXNativeTarget` are Xcode's, as the generated browser schema is the generator's). `.xcconfig`, `.swift`, and `Package.swift` files are scanned; `.sql` and `.json` files are data files the scan skips. Three names the scan reads as compound `target` identifiers are Apple's and are allowed, as MSBuild's are: the build settings `IPHONEOS_DEPLOYMENT_TARGET` and `TARGET_BUILD_DIR`, and the Swift Package Manager manifest call `.testTarget`. The file is not split (Decision 16a).

### Decision 15: Spec homes

- New capability `ios-application` for the app; changes 3 and 4 extend it, change 5 adds `ios-card-scanning`.
- `delivery-and-operability` gains "Local-Only iOS Test Command" as a new requirement rather than a change to "Compact Validation Gate", which `track-and-shorten-validation` and `clone-migrated-test-databases` both modify; it modifies "Canonical Naming Guard", which no active change touches.
- `current-state-documentation` "Honest Implemented-State And Local-Topology Status" says "the one application"; it becomes the web application plus the iPhone app.
- `openspec-change-governance` "Topic Branch Integration Flow" gains the `pnpm ios:test` merge-back condition.

### Decision 16: One build branch, groups in order

The change is built by one contributor on `change/add-ios-app-foundation/a`, groups 2 to 11 in order, each reviewed at its tier before the next; group 12 is acceptance, the whole-change review, and the merge.

### Decision 16a: The naming term list is not split (12/14/2026)

Task 3.1 first planned to split `scripts/naming/terms.json` per Split On Second Touch, because `deck-builder-loop` is `building` and shares it. The build found that a split cannot hold: the main spec's "Canonical Naming Guard" says the scan reads one term list and that `scripts/naming/terms.json` is the only definition of the terms, the allowlist, and the exemptions, and `scripts/check_naming.mjs` reads that one file. The spec governs, so the guide's listing of `terms.json` is a defect. This change edits only `scan.include`, `scan.exclude`, and `allow`, while `deck-builder-loop` appends to `formatNames.paths`, so the two edits merge without conflict. Task 11.5 removes `scripts/naming/terms.json` from the guide's Split On Second Touch list. Alternative rejected: fragment files with a changed loader and a changed requirement, which widens a CI guard for no gain.

### Decision 17: What decision record 0009 says

`docs/decisions/0009-native-ios-app.md`, "Native iOS App", `Status: Accepted`, `Current state: Not current` until this change lands (then `Current`, with a dated line), dated 2026-12-08. It links only main specs, archived changes, and other records, and names active changes in plain text.

- **Context:** the owner's nine decisions and the standing scan rules, in short.
- **Decision:** a native SwiftUI app in `src/ios`; GRDB with a read-only bundled catalog and a writable user database; a local usage event log whose event list is a contract; free signing and local-only validation; one lossless backup format shared with the web; recognition from the recognition lab's exported artifacts, with the lab's reusable Swift copied in with its provenance noted and no cross-repository dependency.
- **The program**, in order with dependencies: the five changes in the Context table, and a sentence that the recognition lab's phone recognizer work lives in the lab's own repository (a local repository, so no path or link).
- **Not covered** (rewritten 12/14/2026, from the whole-change review: a current document must not commit scope or order for unproposed work): plain statements of what the decision does not cover, with no scope details or ordering: decks on the phone, entries for games other than Magic: The Gathering, value history, a full catalog refresh inside the app, cloud sync, the Apple Developer Program and TestFlight, and a public release. The program names the recognition lab's own plan only as work in the lab's repository, without its milestones.
- **Alternatives considered:** Decision 1's.
- **Consequences:** the new layout and stack rules; iOS outside CI; Debug builds on a phone with real data and the rules that protect it.
- **Becomes Current When** (its own `## Becomes Current When` section, as the decision index requires of a record that is not current): `add-ios-app-foundation` is merged and archived, so the app shell, its stores, and the repository rules exist on `main`.
- **Reassessment trigger:** before any public release, the Apple Developer Program, or sync.

### Plan Approval

Approved by the owner on 12/8/2026; see Owner Approval.

## Global Constraints

### Versions And Settings (`src/ios/Config/Shared.xcconfig`)

| Key | Value |
| --- | --- |
| `IPHONEOS_DEPLOYMENT_TARGET` | `27.0` |
| `TARGETED_DEVICE_FAMILY` | `1` |
| `SUPPORTS_MACCATALYST` | `NO` |
| `SUPPORTS_MAC_DESIGNED_FOR_IPHONE_IPAD` | `NO` |
| `SWIFT_VERSION` | `6.0` |
| `SWIFT_STRICT_CONCURRENCY` | `complete` |
| `SWIFT_TREAT_WARNINGS_AS_ERRORS` | `YES` |
| `ENABLE_USER_SCRIPT_SANDBOXING` | `YES` |
| `ASSETCATALOG_COMPILER_GENERATE_SWIFT_ASSET_SYMBOL_EXTENSIONS` | `NO` |
| `MARKETING_VERSION` | `0.1.0` |
| `CURRENT_PROJECT_VERSION` | `1` |
| `INFOPLIST_KEY_CFBundleDisplayName` | `Grimoire` |
| `INFOPLIST_KEY_UISupportedInterfaceOrientations` | `UIInterfaceOrientationPortrait` |
| `INFOPLIST_KEY_UILaunchScreen_Generation` | `YES` |
| `PRODUCT_BUNDLE_IDENTIFIER` | `$(GRIMOIRE_BUNDLE_ID_PREFIX).grimoire` |
| `DEVELOPMENT_TEAM` | `$(GRIMOIRE_DEVELOPMENT_TEAM)` |
| `CODE_SIGN_STYLE` | `Automatic` |
| `GRIMOIRE_BUNDLE_ID_PREFIX` | `org.example` (default; `Local.xcconfig` overrides) |
| `GRIMOIRE_DEVELOPMENT_TEAM` | empty (default) |
| `GRIMOIRE_RECOGNITION_ASSETS_DIR` | empty (default; read from change 5) |

The version is bumped by hand only when the owner marks a release; changes do not bump it.

### Paths

| Path | Holds | In Git |
| --- | --- | --- |
| `src/ios/Grimoire.xcodeproj/` | Project, shared scheme `Grimoire` | Yes |
| `src/ios/Grimoire.xctestplan` | Test plan `Grimoire`: `GrimoireTests`, `GrimoireUITests`, and the five `<Package>Tests` | Yes |
| `src/ios/Config/` | `Shared.xcconfig`, `Local.example.xcconfig`; `Local.xcconfig` ignored | Partly |
| `src/ios/Grimoire/` | App sources: `GrimoireApp.swift`, `AppModel.swift`, `Shell/`, `Settings/`, `Design/`, `Resources/Assets.xcassets` | Yes |
| `src/ios/GrimoireTests/`, `src/ios/GrimoireUITests/` | App unit tests (Swift Testing), UI smoke test (XCTest) | Yes |
| `src/ios/Packages/<Name>/` | The five packages | Yes |
| `src/ios/Packages/GrimoireData/Sources/GrimoireData/Migrations/UserDatabaseMigrations.swift` | Only the ordered list `UserDatabaseMigrations.all`; later changes append their own lines | Yes |
| `src/ios/Build/` | `.gitignore` (`*` and `!.gitignore`) tracked; `catalog.sqlite`, `catalog-manifest.json` ignored | Only `.gitignore` |
| `src/ios/.gitignore` | `Config/Local.xcconfig`, `xcuserdata/`, `*.xcuserstate`, `.swiftpm/`, `.build/`, `Packages/*/Package.resolved` (a package's own, written by `swift test` in its folder; the project's is committed), and `!/Build/` (Build Record, ignore rule; anchored to `src/ios/Build/` since the whole-change review) | Yes |
| `scripts/ios/` | `build-catalog.mjs`, `ios-test.mjs`, `design-tokens.mjs`, `events-report.mjs`, their tests, `event-contract.test.mjs`, `package-graph.test.mjs`, `xcode-project.test.mjs`, `about-notice.test.mjs`, `fixtures/` | Yes |
| `.tmp/ios/` | DerivedData and result bundles | No (root `.gitignore` already ignores `/.tmp/`) |

Docs name `src/ios/Build/` (a tracked directory) and the bare file names, never `src/ios/Build/catalog.sqlite` in a code span, because `check:docs` requires a code-span path to be tracked.

### Root Scripts (`package.json`)

| Script | Command |
| --- | --- |
| `ios:catalog` | `node scripts/ios/build-catalog.mjs` |
| `ios:test` | `node scripts/ios/ios-test.mjs` |
| `ios:events-report` | `node scripts/ios/events-report.mjs` |

### Naming Scan (`scripts/naming/terms.json`)

- `scan.include` gains `src/ios/**`.
- `scan.exclude` gains `src/ios/Grimoire.xcodeproj/**` and `src/ios/*.xctestplan` (both Xcode-written; the test plan holds names such as `targetForVariableExpansion`).
- `allow` gains `{ "names": ["IPHONEOS_DEPLOYMENT_TARGET", "TARGET_BUILD_DIR"], "reason": "Xcode build settings" }` and `{ "names": ["testTarget"], "reason": "Swift Package Manager manifest API" }`.

### Usage Log Limits

| Limit | Value |
| --- | --- |
| Stored events before trimming | 50,000 |
| Kept after trimming | 45,000 (oldest deleted first) |
| Payload keys | At most 8 |
| Encoded payload | At most 512 bytes |
| Key and token pattern | `^[a-z][a-z0-9_]{0,31}$` |
| Event name pattern | `^[a-z][a-z0-9_]{0,63}$` |
| New session after background | 30 minutes |

### Tabs

| Order | Title | SF Symbol | Token |
| --- | --- | --- | --- |
| 1 | Collection | `square.stack.3d.up` | `collection` |
| 2 | Search | `magnifyingglass` | `search` |
| 3 | Scan | `camera.viewfinder` | `scan` |
| 4 | Settings | `gearshape` | `settings` |

### App Strings

| Where | String |
| --- | --- |
| Collection placeholder | "The collection is not built yet." |
| Search placeholder | "Catalog search is not built yet." |
| Scan placeholder | "Scanning is not built yet." |
| Settings section | "Catalog" |
| Catalog rows | "Card Data From" (seed `source_updated_at`, medium date style), "Prices From" (the same date), "Cards" (Oracle count), "Printings" (print count), "Sets" (set count), all numbers with grouping separators |
| Catalog problem | "The card catalog could not be opened. Reinstall Grimoire from Xcode." |
| Settings section | "Usage Log" |
| Usage Log footer | "Grimoire records what you do in the app on this iPhone, never card names, searches, or notes. Nothing leaves the phone unless you export it." |
| Usage Log rows | "Events" (count), "Export Usage Log", "Clear Usage Log" (destructive) |
| Clear confirmation | Title "Clear Usage Log?", message "This deletes <N> events from this iPhone.", buttons "Clear Usage Log" (destructive) and "Cancel" |
| Export failure | "The usage log could not be exported." |
| Usage log unavailable | "The usage log could not be opened. Grimoire keeps working without it." |
| Collection unavailable (Collection tab, in place of its content) | "Your collection could not be opened. Nothing in it was changed. Install the newest Grimoire build from Xcode." |
| Settings section | "About" |
| About rows | "About Grimoire", "Version" ("0.1.0 (1)") |
| About title | "About Grimoire" |
| About description | "A personal Magic collection manager." |
| About notices heading | "Data And Trademarks" |
| About notice 1 | "Card data and prices come from [Scryfall](https://scryfall.com). Card images load from Scryfall when you view them. Grimoire is not produced by or endorsed by Scryfall." |
| About notice 2 | "Magic: The Gathering card names, card text, mana symbols, and other game content belong to Wizards of the Coast." |
| About notice 3 (verbatim from README) | "Grimoire is unofficial Fan Content permitted under the [Fan Content Policy](https://company.wizards.com/en/legal/fancontentpolicy). Not approved/endorsed by Wizards. Portions of the materials used are property of Wizards of the Coast. ©Wizards of the Coast LLC." |
| About notice 4 | "The MIT license covers Grimoire's own code and documentation only, not Scryfall data or Wizards of the Coast content." |

### Type Mapping (`src/ios/Grimoire/Design/Typography.swift`)

| Swift | Style | Web |
| --- | --- | --- |
| `Font.typeTitle` | `.system(.largeTitle, design: .serif, weight: .medium)` | `--type-title`, `--type-hero` |
| `Font.typeHeading` | `.system(.title2, design: .serif, weight: .medium)` | `--type-heading` |
| `Font.typeStat` | `.system(.title, weight: .bold).monospacedDigit()` | `--type-stat` |
| `Font.typeHeadline` | `.headline` | `--type-lg`, `--type-md` |
| `Font.typeBody` | `.body` | `--type-base`, `--type-lede` |
| `Font.typeSmall` | `.subheadline` | `--type-sm` |
| `Font.typeCaption` | `.caption` | `--type-xs` |
| `Font.typeMicro` | `.caption2` | `--type-micro` |

## Interfaces

These are what changes 3, 4, and 5 build on. Names and signatures are fixed; bodies are the builder's.

### `GrimoireData`

```swift
// Shared value types
public enum Finish: String, Codable, Sendable, CaseIterable { case nonfoil, foil, etched, unknown }
public enum Condition: String, Codable, Sendable, CaseIterable {
    case mint, nearMint = "near_mint", lightPlayed = "light_played",
         moderatelyPlayed = "moderately_played", heavilyPlayed = "heavily_played", damaged
}
public enum Timestamp {                      // "YYYY-MM-DDTHH:MM:SSZ", UTC, whole seconds
    public static func string(from date: Date) -> String
    public static func date(from string: String) -> Date?
    public static func wholeSeconds(_ date: Date) -> Date
}

// One physical copy; a GRDB record over `copies`.
public struct Copy: Codable, Sendable, Equatable, Identifiable, FetchableRecord, PersistableRecord {
    public static let databaseTableName = "copies"
    public var id: UUID
    public var game: String
    public var name: String
    public var setCode: String?
    public var collectorNumber: String?
    public var catalogPrintID: UUID?
    public var finish: Finish
    public var condition: Condition
    public var notes: String?
    public var insertedAt: Date
    public var updatedAt: Date
    // Added 12/14/2026 (group 6): the public memberwise initializer, in stored-property order,
    // with the `copies` defaults for game and condition, so other packages can create copies.
    public init(id: UUID, game: String = "mtg", name: String, setCode: String?, collectorNumber: String?,
                catalogPrintID: UUID?, finish: Finish, condition: Condition = .nearMint, notes: String?,
                insertedAt: Date, updatedAt: Date)
    /// Applies `collection-management` "Collection Field Normalization And Validation":
    /// trims name and collector number, upper-cases the set code, and turns a blank set code,
    /// collector number, or notes into nil. Columns snake_case; UUIDs lower-case text; dates via `Timestamp`.
    public func normalized() -> Copy
}

// The bundled catalog.
public struct CatalogManifest: Codable, Sendable, Equatable {   // decodes catalog-manifest.json
    public struct Seed: Codable, Sendable, Equatable {
        public let generatedAt: String, sourceUpdatedAt: String
        public let manifestSHA256: String, cardsSHA256: String, setsSHA256: String, symbologySHA256: String
    }
    public struct Counts: Codable, Sendable, Equatable { public let oracleCards: Int, prints: Int, sets: Int, symbols: Int }
    public let format: String, schemaVersion: Int, builderVersion: Int, schemaSHA256: String
    public let seed: Seed, counts: Counts
    public let sqliteVersion: String, catalogSHA256: String, catalogBytes: Int
}
public struct CatalogPrices: Sendable, Equatable { public let usd, usdFoil, usdEtched, eur, eurFoil, tix: Decimal? }
public struct CatalogFace: Sendable, Equatable {
    public let index: Int, name: String
    public let manaCost, typeLine, oracleText, power, toughness, loyalty, defense: String?
}
public struct CatalogCard: Sendable, Equatable, Identifiable {          // one Oracle card
    public let id: UUID, name: String, layout: String
    public let manaCost: String?, manaValue: Double?, typeLine: String?, oracleText: String?
    public let power, toughness, loyalty, defense: String?
    public let colors: String, colorIdentity: String, keywords: [String]
    public let legalities: [String: Legality], reserved: Bool, printCount: Int
    public let faces: [CatalogFace]
}
public enum Legality: String, Sendable { case legal, notLegal = "not_legal", restricted, banned }
public struct CatalogPrint: Sendable, Equatable, Identifiable {
    public let id: UUID, oracleID: UUID, name: String
    public let setCode: String, setName: String, collectorNumber: String, lang: String
    public let releasedAt: String?, rarity: String?, layout: String, artist: String?
    public let availableFinishes: [Finish]          // in nonfoil, foil, etched order; empty when none declared
    public let promo: Bool, digital: Bool, fullArt: Bool, frame: String?, borderColor: String?
    public let prices: CatalogPrices
    public let imageStatus: String?, imageFront: URL?, imageBack: URL?
    public func imageURL(_ size: CatalogImageSize, back: Bool = false) -> URL?
}
public enum CatalogImageSize: String, Sendable { case small, normal, large }
public struct CatalogSet: Sendable, Equatable, Identifiable {
    public var id: String { code }
    public let code: String, name: String, setType: String?, releasedAt: String?
    public let parentSetCode: String?, cardCount: Int?, digital: Bool, iconSVGURL: URL?
}
public struct CatalogSearchHit: Sendable, Equatable { public let oracleID: UUID, name: String, typeLine: String? }

public enum CatalogStoreError: Error, Equatable {
    case missing, unreadable, schemaMismatch(expected: Int, found: Int), manifestMismatch
}
public final class CatalogStore: Sendable {
    public static let schemaVersion: Int                     // 1
    public static func schemaSQL() throws -> String          // the bundled catalog-schema.sql, for test fixtures
    public static func bundled(in bundle: Bundle = .main) throws -> CatalogStore
    public init(databaseURL: URL, manifestURL: URL) throws  // read-only, immutable=1; verifies schema and manifest
    public var manifest: CatalogManifest { get }
    public var database: any DatabaseReader { get }          // for change 3's queries
    public func card(id: UUID) async throws -> CatalogCard?
    public func catalogPrint(id: UUID) async throws -> CatalogPrint?
    public func catalogPrints(oracleID: UUID) async throws -> [CatalogPrint]                       // released_at desc, then id
    public func catalogPrints(setCode: String, collectorNumber: String) async throws -> [CatalogPrint]  // set code case-insensitive
    public func set(code: String) async throws -> CatalogSet?
    public func searchNames(prefix: String, limit: Int) async throws -> [CatalogSearchHit]   // FTS5 prefix on name; change 3 adds ranking
    public func existingPrintIDs(among ids: Set<UUID>) async throws -> Set<UUID>
}

// The user database.
public struct CatalogReconcileResult: Sendable, Equatable {
    public let catalogChanged: Bool, firstInstall: Bool
    public let unresolvedCopies: Int          // copies whose catalog_print_id this catalog cannot resolve; none is changed
}
public enum UserDatabaseError: Error, Equatable {
    case newerSchema                          // DatabaseMigrator.hasBeenSuperseded: a migration this build does not know
    case unreadable                           // open or migration threw; the file is left as found
}
public struct UserMigration: Sendable {    // init stays internal (12/14/2026): later changes add migrations inside GrimoireData's Migrations/ folder
    public let identifier: String                            // "NNNN_snake_name"
    public let migrate: @Sendable (Database) throws -> Void
}
public enum UserDatabaseMigrations { public static let all: [UserMigration] }   // ordered by identifier; alone in Migrations/UserDatabaseMigrations.swift
public final class UserDatabase: Sendable {
    public static func openDefault() throws -> UserDatabase   // Application Support/Grimoire/user.sqlite; throws UserDatabaseError
    public init(url: URL, migrations: [UserMigration] = UserDatabaseMigrations.all) throws
    public static func inMemory(migrations: [UserMigration] = UserDatabaseMigrations.all) throws -> UserDatabase
    public var writer: any DatabaseWriter { get }             // for GrimoireCollection and GrimoirePortability
    public func reconcile(with catalog: CatalogStore) async throws -> CatalogReconcileResult   // records the hash; changes no copy
}
```

### `GrimoireEvents`

```swift
public struct EventName: RawRepresentable, Hashable, Sendable, ExpressibleByStringLiteral { public let rawValue: String }
public protocol EventToken: RawRepresentable, CaseIterable, Sendable where RawValue == String {}
public struct EventPayload: Sendable, Equatable, Encodable {
    public init()
    public mutating func set(_ key: String, _ value: Int)
    public mutating func set(_ key: String, _ value: Double)      // non-finite values invalidate the event
    public mutating func set(_ key: String, _ value: Bool)
    public mutating func set<T: EventToken>(_ key: String, _ value: T)
    public var keys: [String] { get }                             // sorted
}
public protocol UsageEvent: Sendable {
    static var name: EventName { get }
    static var schemaVersion: Int { get }                         // default 1
    var payload: EventPayload { get }
}
public struct EventLogCap: Sendable, Equatable {
    public let maxEvents: Int, keepAfterTrim: Int
    public static let standard: EventLogCap                       // 50,000 / 45,000
}
public struct StoredEvent: Codable, Sendable, Equatable {
    public let seq: Int64, id: UUID, name: String, occurredAt: String, appVersion: String
    public let sessionID: UUID, schemaVersion: Int, payload: String  // payload: the JSON object text
}
public struct EventExport: Sendable, Equatable { public let fileURL: URL, eventCount: Int }
public actor EventLog {
    public static func openDefault(appVersion: String) throws -> EventLog   // Application Support/Grimoire/events.sqlite
    public init(url: URL, appVersion: String, cap: EventLogCap = .standard,
                now: @escaping @Sendable () -> Date = { Date() }) throws
    public static func inMemory(appVersion: String, cap: EventLogCap = .standard,
                                now: @escaping @Sendable () -> Date = { Date() }) throws -> EventLog
    public nonisolated func record(_ event: some UsageEvent)       // fire and forget
    public func flush() async                                       // waits for pending records; tests, sceneEnteredBackground(), and UsageLogSection before count()
    public func appBecameActive(coldStart: Bool) -> Bool            // returns whether a new session started
    public func appEnteredBackground()
    public var sessionID: UUID { get }
    public var writeFailures: Int { get }
    public func count() throws -> Int
    public func events(limit: Int) throws -> [StoredEvent]          // newest first
    public func export(to directory: URL) async throws -> EventExport   // flushes first
    public func clear() async throws -> Int                         // flushes first; returns the number removed
}

// This change's events (one file, AppEvents.swift). Each struct carries `// payload: <cell>` in the table grammar of Decision 9.
public struct AppOpened: UsageEvent { public var coldStart: Bool; public var newSession: Bool }
public struct TabSelected: UsageEvent {
    public enum Tab: String, EventToken { case collection, search, scan, settings }
    public var tab: Tab
}
public struct ExportDone: UsageEvent {
    public enum Kind: String, EventToken { case usageEvents = "usage_events", backup, scanRecords = "scan_records" }
    public var kind: Kind; public var itemCount: Int
}
public struct UsageLogCleared: UsageEvent { public var removedCount: Int }
public struct CatalogUpdated: UsageEvent { public var printCount: Int; public var unresolvedCopies: Int; public var firstInstall: Bool }
```

Later changes add their event structs in their own files under `src/ios/Packages/GrimoireEvents/Sources/GrimoireEvents/` (for example `CollectionEvents.swift`), each with its spec table; no shared registry file exists.

### Design Tokens (app target)

```swift
// DesignTokens.generated.swift (generated; colour values live in Assets.xcassets/Grimoire/*.colorset)
extension Color { static let grimoire = GrimoirePalette() }
struct GrimoirePalette: Sendable {
    let bg, surface, surfaceRaised, surfaceSunken: Color
    let border, controlBorder: Color
    let text, textStrong, muted: Color
    let accent, accentStrong, onAccent, link, linkHover, focus: Color
    let danger, dangerText, success, successText, warning, warningText, info: Color
    let setBadgeBg, setBadgeText, brandMarkBorder, shadow, backdrop: Color
    let scanBoxTracking, scanBoxReady: Color        // same value in both appearances
}
enum Spacing { static let hair: CGFloat = 2, xxs: CGFloat = 4, xs: CGFloat = 6, sm: CGFloat = 8, md: CGFloat = 12,
                      lg: CGFloat = 16, xl: CGFloat = 20, xxl: CGFloat = 24, section: CGFloat = 32, sectionLg: CGFloat = 40 }
enum Padding { static let panel: CGFloat = 16, overlay: CGFloat = 20, hero: CGFloat = 24, page: CGFloat = 40 }
enum Radius  { static let xs: CGFloat = 6, sm: CGFloat = 7, md: CGFloat = 9, lg: CGFloat = 12, card: CGFloat = 14 }  // pills: Capsule()
enum Size    { static let stripeWidth: CGFloat = 5, focusWidth: CGFloat = 3, controlHeight: CGFloat = 44, bottomBarHeight: CGFloat = 56 }
struct Elevation: Sendable { let y: CGFloat, radius: CGFloat
    static let overlay = Elevation(y: 20, radius: 28), popover = Elevation(y: 12, radius: 16) }
enum Motion  { static let fast: Animation = .easeOut(duration: 0.15) }

// Typography.swift (hand-written)
extension Font {
    static let typeTitle: Font, typeHeading: Font, typeStat: Font, typeHeadline: Font
    static let typeBody: Font, typeSmall: Font, typeCaption: Font, typeMicro: Font   // values: Global Constraints, Type Mapping
}
```

`accent` is the app's `.tint`. The values above are what the generator writes from today's `styles.css`; the generator, not this table, is the source.

### App Model (app target)

```swift
enum CatalogState: Equatable { case ready(CatalogManifest), unavailable }
enum CollectionStoreState: Equatable { case ready, unavailable(UserDatabaseError) }

@MainActor @Observable
final class AppModel {
    private(set) var catalogState: CatalogState
    private(set) var collectionState: CollectionStoreState
    private(set) var usageLogAvailable: Bool
    private(set) var usageLogRevision: Int        // rises after each record(_:) and when launch() finishes; UsageLogSection reloads its count on it
    var catalog: CatalogStore? { get }            // nil unless catalogState is .ready
    var userDatabase: UserDatabase? { get }       // nil unless collectionState is .ready
    var eventLog: EventLog? { get }               // nil unless usageLogAvailable
    let uiTesting: Bool                           // GrimoireApp's one reading of GRIMOIRE_UI_TESTING; always false in Release
    let exportDirectory: URL                      // where Export Usage Log writes: the temporary directory (added 12/14/2026)
    func record(_ event: some UsageEvent)         // the only way app code records an event (never EventLog.record directly); raises usageLogRevision; no-op when the log is unavailable
    init(catalog: () throws -> CatalogStore = { try .bundled() },
         userDatabase: () throws -> UserDatabase = { try .openDefault() },
         eventLog: () throws -> EventLog,         // each factory may throw; the matching state becomes unavailable
         uiTesting: Bool = false,
         exportDirectory: URL = FileManager.default.temporaryDirectory)
    func launch() async                           // once per process: reconcile (when both stores are ready) and catalog_updated; never app_opened
    func sceneBecameActive()                      // records app_opened: cold_start true on the first activation in this process, whether or not launch() has finished, false after; new_session from EventLog.appBecameActive(coldStart:)
    func sceneEnteredBackground() async           // EventLog.appEnteredBackground(), then awaits EventLog.flush()
    func scenePhaseChanged(to phase: ScenePhase)  // GrimoireApp's handler: .active → sceneBecameActive(); .background notes the background at once, then starts sceneEnteredBackground() in a Task kept as backgroundWork (added 12/14/2026); sceneEnteredBackground() itself does not mark the background
}
```

`GrimoireApp` creates one `AppModel` as `@State` and injects it with `.environment(appModel)`; views read it with `@Environment(AppModel.self)`. `GrimoireApp` calls `launch()` once from a `.task` on the root view, and `scenePhaseChanged(to:)` from `.onChange(of: scenePhase, initial: true)`, which calls `sceneBecameActive()` and, for the background, marks it synchronously before starting a `Task` for the `async` `sceneEnteredBackground()` (so an activation that arrives before that Task runs still records `app_opened`), so the first `.active` phase is handled even when it is already current at the first render. `cold_start` means the first activation in this process, whether or not `launch()` has finished; `AppModel` keeps that flag itself, so a cold start records exactly one `app_opened` whatever order SwiftUI runs the `.task` and the phase change in. `UsageLogSection` loads its count in `.task(id: appModel.usageLogRevision)`, which awaits `eventLog.flush()` before `count()`, so the count it shows includes every event recorded before the reload, and it reloads after each `record(_:)` and when `launch()` finishes. App code, in this change and later ones, records every event through `AppModel.record(_:)` and never calls `EventLog.record(_:)` directly, so `usageLogRevision` counts every record; `AppModel`'s own events (`app_opened`, `catalog_updated`) go through the same method.

**UI testing switch.** `GrimoireApp.swift` reads the launch environment value `GRIMOIRE_UI_TESTING` once, only inside `#if DEBUG`, so a Release build holds no switch. It works out the switch there and hands the result to `AppModel` as `uiTesting`; later code reads `appModel.uiTesting` and never reads the environment for the switch again. When it equals `1`, `GrimoireApp` passes `uiTesting: true`, `{ try .inMemory() }` as the user-database factory and `{ try .inMemory(appVersion: version) }` as the event-log factory, keeps the real bundled catalog, and starts `RootTabView` on Collection instead of the restored tab, so every UI-test launch begins with empty stores and a known tab. Under that switch only, `GRIMOIRE_UI_TESTING_EXPORT_DIRECTORY` names the folder passed as `exportDirectory`, so a UI test can make the export fail (added 12/14/2026). Change 3 extends this same switch with its offline refresher transport and temporary image folder; change 4 uses it as is; change 5 adds `GRIMOIRE_SCAN_SCRIPT`, honoured only in Debug builds when `GRIMOIRE_UI_TESTING=1` (that is, when `appModel.uiTesting` is true). Any later change that records an event during a cold launch or on a tab selection updates the expected count in `src/ios/GrimoireUITests/ShellTests.swift` in the same change. Later changes add their own members to `AppModel` (change 3 adds `effectiveCatalog`, `collection`, `catalogSearch`, `refresher`, `images`, and `toasts`, which changes 4 and 5 read) and never rename or remove the members listed here.

### Shell Packages

```swift
public enum GrimoireCollection { public static let moduleVersion = 1 }
public enum GrimoirePortability { public static let moduleVersion = 1 }
public enum GrimoireRecognition { public static let moduleVersion = 1 }
```

### `catalog.sqlite` (schema version 1)

`src/ios/Packages/GrimoireData/Sources/GrimoireData/Resources/catalog-schema.sql`:

```sql
CREATE TABLE catalog_info (
  key   TEXT PRIMARY KEY,
  value TEXT NOT NULL
) STRICT, WITHOUT ROWID;
-- keys: schema_version, builder_version, seed_generated_at, seed_source_updated_at,
--       seed_manifest_sha256, legality_formats (comma-separated, code-point order),
--       oracle_count, print_count, set_count, symbol_count (decimal text, counted from the inserted rows)

CREATE TABLE sets (
  code            TEXT PRIMARY KEY,                 -- Scryfall code, lower case
  name            TEXT NOT NULL,
  set_type        TEXT,
  released_at     TEXT,                             -- YYYY-MM-DD
  parent_set_code TEXT,
  card_count      INTEGER,
  digital         INTEGER NOT NULL CHECK (digital IN (0, 1)),
  icon_svg_uri    TEXT
) STRICT, WITHOUT ROWID;

CREATE TABLE oracle_cards (
  key            INTEGER PRIMARY KEY,               -- 1..n in (name, id) code-point order; FTS row id
  id             TEXT NOT NULL UNIQUE,              -- Scryfall oracle_id, lower case
  name           TEXT NOT NULL,
  layout         TEXT NOT NULL,
  mana_cost      TEXT,
  mana_value     REAL,
  type_line      TEXT,
  oracle_text    TEXT,
  power          TEXT,
  toughness      TEXT,
  loyalty        TEXT,
  defense        TEXT,
  colors         TEXT NOT NULL,                     -- letters in WUBRG order; '' when colourless
  color_identity TEXT NOT NULL,
  keywords       TEXT NOT NULL,                     -- JSON array, seed order
  legalities     TEXT NOT NULL,                     -- one of L N R B per legality_formats entry
  reserved       INTEGER NOT NULL CHECK (reserved IN (0, 1)),
  print_count    INTEGER NOT NULL CHECK (print_count >= 1)
) STRICT;

CREATE TABLE oracle_faces (
  oracle_key  INTEGER NOT NULL REFERENCES oracle_cards (key),
  face_index  INTEGER NOT NULL CHECK (face_index >= 0),
  name        TEXT NOT NULL,
  mana_cost   TEXT,
  type_line   TEXT,
  oracle_text TEXT,
  power       TEXT,
  toughness   TEXT,
  loyalty     TEXT,
  defense     TEXT,
  PRIMARY KEY (oracle_key, face_index)
) STRICT, WITHOUT ROWID;

CREATE TABLE prints (
  id               TEXT PRIMARY KEY,                -- Scryfall card id, lower case
  oracle_key       INTEGER NOT NULL REFERENCES oracle_cards (key),
  name             TEXT NOT NULL,
  set_code         TEXT NOT NULL REFERENCES sets (code),
  collector_number TEXT NOT NULL,
  lang             TEXT NOT NULL,
  released_at      TEXT,
  rarity           TEXT,
  layout           TEXT NOT NULL,
  artist           TEXT,
  has_nonfoil      INTEGER NOT NULL CHECK (has_nonfoil IN (0, 1)),
  has_foil         INTEGER NOT NULL CHECK (has_foil IN (0, 1)),
  has_etched       INTEGER NOT NULL CHECK (has_etched IN (0, 1)),
  promo            INTEGER NOT NULL CHECK (promo IN (0, 1)),
  digital          INTEGER NOT NULL CHECK (digital IN (0, 1)),
  full_art         INTEGER NOT NULL CHECK (full_art IN (0, 1)),
  frame            TEXT,
  border_color     TEXT,
  price_usd        TEXT,                            -- decimal text as the seed gives it
  price_usd_foil   TEXT,
  price_usd_etched TEXT,
  price_eur        TEXT,
  price_eur_foil   TEXT,
  price_tix        TEXT,
  image_status     TEXT,
  image_front      TEXT,                            -- `normal` URL of the card or its first face
  image_back       TEXT                             -- `normal` URL of the second face, when faces have images
) STRICT, WITHOUT ROWID;

CREATE INDEX prints_by_oracle ON prints (oracle_key, released_at DESC, id);
CREATE INDEX prints_by_set_number ON prints (set_code, collector_number);

CREATE TABLE symbols (
  symbol          TEXT PRIMARY KEY,
  english         TEXT NOT NULL,
  svg_uri         TEXT,
  represents_mana INTEGER NOT NULL CHECK (represents_mana IN (0, 1)),
  mana_value      REAL
) STRICT, WITHOUT ROWID;

CREATE VIRTUAL TABLE oracle_search USING fts5 (
  name, type_line, oracle_text,
  content = '',
  tokenize = 'unicode61 remove_diacritics 2',
  prefix = '2 3'
);

PRAGMA user_version = 1;
```

### `catalog-manifest.json`

Written with sorted keys, two-space indentation, and a final newline:

```json
{
  "builder_version": 1,
  "catalog_bytes": 0,
  "catalog_sha256": "<sha256 of catalog.sqlite>",
  "counts": { "oracle_cards": 39412, "prints": 120276, "sets": 1070, "symbols": 84 },
  "format": "grimoire-ios-catalog",
  "schema_sha256": "<sha256 of catalog-schema.sql>",
  "schema_version": 1,
  "seed": {
    "cards_sha256": "<sha256 of default_cards_seed.json.gz>",
    "generated_at": "2026-12-04T17:54:50Z",
    "manifest_sha256": "<sha256 of default_cards_seed_manifest.json>",
    "sets_sha256": "<sha256 of sets_seed.json>",
    "source_updated_at": "2026-11-27T10:06:22Z",
    "symbology_sha256": "<sha256 of symbology_seed.json>"
  },
  "sqlite_version": "3.53.0"
}
```

### `user.sqlite`, Migration `0001_copies`

```sql
CREATE TABLE copies (
  id               TEXT PRIMARY KEY NOT NULL
                   CHECK (length(id) = 36 AND length(CAST(id AS BLOB)) = 36 AND id = lower(id)),
  game             TEXT NOT NULL DEFAULT 'mtg'
                   CHECK (game IN ('mtg', 'pokemon', 'lorcana', 'yugioh', 'other')),
  name             TEXT NOT NULL
                   CHECK (length(name) BETWEEN 1 AND 255 AND instr(name, char(0)) = 0),
  set_code         TEXT
                   CHECK (set_code IS NULL OR (length(set_code) BETWEEN 1 AND 255 AND set_code = upper(set_code)
                                               AND instr(set_code, char(0)) = 0)),
  collector_number TEXT
                   CHECK (collector_number IS NULL OR (length(collector_number) BETWEEN 1 AND 255
                                                       AND instr(collector_number, char(0)) = 0)),
  catalog_print_id TEXT
                   CHECK (catalog_print_id IS NULL OR (length(catalog_print_id) = 36 AND length(CAST(catalog_print_id AS BLOB)) = 36
                                                       AND catalog_print_id = lower(catalog_print_id))),
  finish           TEXT NOT NULL
                   CHECK (finish IN ('nonfoil', 'foil', 'etched', 'unknown')),
  condition        TEXT NOT NULL DEFAULT 'near_mint'
                   CHECK (condition IN ('mint', 'near_mint', 'light_played', 'moderately_played', 'heavily_played', 'damaged')),
  notes            TEXT
                   CHECK (notes IS NULL OR (length(notes) BETWEEN 1 AND 255 AND instr(notes, char(0)) = 0)),
  inserted_at      TEXT NOT NULL
                   CHECK (inserted_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9]Z'
                          AND length(CAST(inserted_at AS BLOB)) = 20),
  updated_at       TEXT NOT NULL
                   CHECK (updated_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9]:[0-9][0-9]:[0-9][0-9]Z'
                          AND length(CAST(updated_at AS BLOB)) = 20)
) STRICT;

CREATE INDEX copies_catalog_print_id ON copies (catalog_print_id);
CREATE INDEX copies_name ON copies (name);
```

`game` takes the web's value set (`CollectionTokens.Games` in the Collection feature's casting rule, and `public-api` "Collection Card Creation Contract"). SQLite's `length()` and `GLOB` stop at a NUL, so the fixed-length columns also check their byte length and the free-text columns refuse a NUL (12/14/2026, from the whole-change review; no phone held `0001_copies` yet). `ShippedMigrationTests` pins each shipped migration's resulting schema by its SHA-256.

### `user.sqlite`, Migration `0002_app_state`

```sql
CREATE TABLE app_state (
  key   TEXT PRIMARY KEY NOT NULL,
  value TEXT NOT NULL
) STRICT, WITHOUT ROWID;
-- key used by this change: catalog_sha256
```

### `events.sqlite`, Migration `0001_events`

```sql
CREATE TABLE events (
  seq            INTEGER PRIMARY KEY AUTOINCREMENT,
  id             TEXT NOT NULL UNIQUE CHECK (length(id) = 36),
  name           TEXT NOT NULL CHECK (length(name) BETWEEN 1 AND 64),
  occurred_at    TEXT NOT NULL,                     -- YYYY-MM-DDTHH:MM:SS.sssZ
  app_version    TEXT NOT NULL,
  session_id     TEXT NOT NULL CHECK (length(session_id) = 36),
  schema_version INTEGER NOT NULL CHECK (schema_version >= 1),
  payload        TEXT NOT NULL
                 CHECK (json_valid(payload) AND json_type(payload) = 'object' AND length(payload) <= 512)
) STRICT;

CREATE INDEX events_occurred_at ON events (occurred_at);
```

### Usage Log Export

File name `grimoire-usage-events-<UTC yyyyMMddTHHmmssZ>.jsonl`, UTF-8, one JSON object per line with sorted keys, `\n` line ends. Line 1 is the header; then one line per event in `seq` order:

```json
{"app_version":"0.1.0 (1)","event_count":2,"exported_at":"2026-12-08T10:15:30Z","format":"grimoire-usage-events","version":1}
{"app_version":"0.1.0 (1)","id":"…","name":"app_opened","occurred_at":"2026-12-08T10:15:00.120Z","payload":{"cold_start":true,"new_session":true},"schema_version":1,"session_id":"…"}
```

Change 5's scan-record export may include this file unchanged.

### Initial Event Table

The authority is the `ios-application` requirement "App Usage Events"; repeated here for drafters:

| Event | Recorded When | Payload |
| --- | --- | --- |
| `app_opened` | The app becomes active | `cold_start` bool; `new_session` bool |
| `tab_selected` | The reader selects a tab (not the restore at launch) | `tab` token: `collection`, `search`, `scan`, `settings` |
| `export_done` | An export file is written and offered to the reader | `kind` token: `usage_events`, `backup`, `scan_records`; `item_count` int |
| `usage_log_cleared` | The reader clears the usage log | `removed_count` int |
| `catalog_updated` | A launch opens a catalog whose hash differs from the recorded one | `print_count` int; `unresolved_copies` int; `first_install` bool |

`export_done`'s `backup` kind is recorded by change 4, which builds the backup export, and `scan_records` by change 5, which writes the scan records and their export; naming them now keeps those changes from modifying this table.

### `Local.example.xcconfig`

```text
// Copy to Local.xcconfig (git-ignored) and fill in to sign for your iPhone.
GRIMOIRE_DEVELOPMENT_TEAM = YOURTEAMID
GRIMOIRE_BUNDLE_ID_PREFIX = com.example.yourname
GRIMOIRE_RECOGNITION_ASSETS_DIR =
```

### Script Command Lines

| Command | Arguments | Exit |
| --- | --- | --- |
| `node scripts/ios/build-catalog.mjs` | `--seed <dir>`, `--out <dir>`, `--force` | 0 built or up to date; 1 seed or count error; 2 usage |
| `node scripts/ios/ios-test.mjs` | none; `GRIMOIRE_IOS_SIMULATOR` | `xcodebuild`'s code; 2 when it cannot run |
| `node scripts/ios/design-tokens.mjs` | `--check` | 0 written or matching; 1 drift; 2 parse error |
| `node scripts/ios/events-report.mjs` | `<file>`, `--json` | 0; 1 usage error, unreadable, or not a usage events export |

## Risks / Trade-offs

- **GRDB and out-of-order migrations.** Decision 8's block numbering relies on GRDB applying an unapplied migration registered before applied ones. Task 6.2 tests it first; the fallback is a merge-time sequence.
- **Node and iOS SQLite versions differ.** Node 24's SQLite 3.53 writes the file; iOS reads it with its own SQLite. The schema uses STRICT tables (3.37), `json_valid` (built in since 3.38), and plain FTS5 options. Task 6.4 proves the read on the simulator.
- **A Node upgrade changes the catalog bytes.** Same rows, different SQLite, different bytes. The manifest records the SQLite version and the script rebuilds when it changes; determinism is tested within one Node.
- **Catalog size and build time.** Unknown until the first real build (task 4.5). Install over cable copies the whole bundle each time.
- **`project.pbxproj` is shared by later changes** that add a target or build phase (change 5's recognition asset phase). Synchronized folders keep those edits rare; they are listed as shared in those changes' write sets.
- **Debug builds hold real data.** Free signing means the owner runs Xcode builds. No erase-on-schema-change, append-only migrations, refusing a newer store instead of opening it, and main-only installs protect the data; the backup export arrives in change 4.
- **Unresolved print links stay unresolved.** A copy whose print is not in the phone's catalog has no price in change 3's views until a newer build's catalog has it. That is the cost of never losing a link the web or a newer catalog knows.
- **Builds expire after 7 days.** The data stays in the app's container across reinstalls of the same bundle id, but deleting the app deletes it. docs/development/ios.md says so.
- **No iOS check in CI.** A Swift break lands only if the merge-back rule is skipped. The rule is in the governance spec; the Node tests do run in CI.

## Review Focus

- **The copy table matches the web.** Every column, limit, and value set in `0001_copies` against `CollectionShapeDdl.cs` and the `collection-management` field rules; `unknown` is allowed in the table, as the web stores it.
- **Nothing writes the catalog.** The open uses `immutable=1` and read-only; the file's directory gains no sidecar file.
- **The catalog build is deterministic.** Two builds, a shuffled input, and a rebuild from the same seed give the same bytes; no clock or random value enters.
- **The selection matches the web's.** The reversible-card Oracle rule and the count check against the seed manifest.
- **No free text can enter an event.** `EventPayload` has no `String` setter; the contract test ties the spec tables to the Swift structs.
- **The cap and Clear delete only events.** They never touch `user.sqlite`.
- **No code path clears a print link.** `reconcile(with:)` and every other `GrimoireData` write leave `catalog_print_id` as written.
- **A newer store is refused, not erased.** `hasBeenSuperseded` and a failed open both leave the file byte-identical.
- **No personal value is committed.** `Shared.xcconfig`, `Local.example.xcconfig`, the scheme, and the pbxproj hold no team id or personal bundle prefix; `Local.xcconfig` is ignored.
- **Docs describe only what exists.** Placeholders are described as not built; nothing claims scanning or collection screens.
- **The governance and naming deltas** copy the main spec text exactly, apart from the stated additions.

## Open Questions

1. **Launch tab.** Collection opens first in this change. Should change 5 make Scan the launch tab, as the ManaBox reference suggests?

Closed: how later changes add events. The coordinator's amendments settle it: each change adds its own requirement with its own event table (Decision 9).

## Defaults For Owner To Confirm

1. Commit a quantized 1024-pixel derivative of the emblem as the iOS app icon (Decision 11). Alternative: upscale the committed 512-pixel file, which blurs the largest icon sizes.
2. Tab names and order: Collection, Search, Scan, Settings; first launch opens Collection.
3. Usage log cap of 50,000 events, trimmed to 45,000 oldest-first; Clear asks for confirmation.
4. The About screen text in Global Constraints.
5. Only builds from `main` go on the owner's phone.

## Owner Approval

The Repository Owner approved the plan on 12/8/2026 on the plan approval page (version 2), with no changes.

- **Open Question 1, launch tab:** Collection. Collection stays the launch tab; change 5 does not change it.
- **Defaults For Owner To Confirm 1 to 5:** confirmed as written (the 1024-pixel icon derivative; Collection, Search, Scan, Settings with Collection first; the 50,000-event cap trimmed to 45,000 with a confirmed Clear; the About text; `main`-only installs).

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/8/2026) | Independent plan reviewer, via the coordinator | 7: the naming scan flags `IPHONEOS_DEPLOYMENT_TARGET`, `TARGET_BUILD_DIR`, and `.testTarget`; the event contract test would fail `main` once changes 3 to 5 land as `planned`; the event-table grammar was ambiguous; `catalog_info` lacked the counts Decision 7 compares; Swift token and type identifiers were not exact and did not follow the UX design; group 7 (migration, cap and Clear deletes) was under-tiered at T2; the unexpected-schema scenario had no behaviour. Minor (10): `.sql` is not scanned; `clamp()`, `px`, and rounding rules; Decision 16's group range; Open Question 1 already settled; `export_done` kind owners; token values unchecked; staleness gaps (catalog hash, schema hash, unchanged catalog on a count error); blank set code and number, and `Copy`'s GRDB strategies; the guide section and record 0009's Becomes Current When; Split On Second Touch for `terms.json` and a package-graph test. Plus the coordinator's binding decisions A (never clear a print link), B ("Usage Log" in the interface), and C (no Appearance control; scanner always dark) | Allow entries and cases (task 3.1, Decision 14, Global Constraints, the naming delta's Allowed bullet, the proposal); contract rule for delta-only events (Decision 9, "Usage Event Contract", task 7.4); table grammar in Decision 9 and the two rows rewritten; four count keys in `catalog_info`, Decision 7, and task 6.4; asset-catalog colours as `Color.grimoire.<name>`, `Font.typeTitle` … `typeMicro`, `Motion.fast`, and `design: .serif` (Decision 10, Interfaces "Design Tokens"); group 7 at T3; `UserDatabaseError`, the collection-unavailable string, and task 9.1's case; every minor applied; Decision 8 and the print-link requirement rewritten for decision A; Usage Log naming; no Appearance control stated in Decision 10 and the App Shell requirement. Open Question 1 closed |
| Plan 2 (12/8/2026) | Same reviewer, via the coordinator | 1: the print-links requirement promised a display label and an export behaviour this change neither builds nor tests, and the label clashed with change 3's string. Minor (6): the Xcode-written test plan holds `targetForVariableExpansion`; Xcode's own "Build input file cannot be found" error preempts the custom missing message; task 3.2 lacked the Xcode-not-selected and catalog-staleness cases; the governance scenario named only `src/ios/`; group 3 and tasks 11.3 and 11.5 were under-tiered; `AppModel` was prose only | The requirement keeps and counts the id only, with the reviewer's scenario; Decision 8 hands display to change 3 and export to change 4; `src/ios/*.xctestplan` excluded from the scan with a case; Xcode's error accepted (Decision 7, task 5.4); both cases added to task 3.2; the governance scenario covers `scripts/ios/` and a Mac; group 3 and tasks 11.3 and 11.5 at T3; an App Model block in Interfaces |
| Plan 3 (12/8/2026) | Same reviewer, via the coordinator | 2: the App Model block forbade the members change 3 adds (`effectiveCatalog`, `collection`, `catalogSearch`, `refresher`, `images`, `toasts`) that changes 4 and 5 read; the naming delta's scan bullet and scenario named only the project exclusion, and the proposal said one exclusion. Minor (4): `AppModel` had no scene hooks and `launch()` would double-log `app_opened`; the staleness rule was duplicated in `ios-test.mjs`; the unresolved-link risk said "shows no price"; the naming requirement still said "one application" | Later changes add members and never rename or remove change 1's; both delta places and the proposal name the test plan exclusion; `sceneBecameActive()` and `sceneEnteredBackground()` added, `launch()` records no `app_opened`, task 9.1 asserts one per cold start; `ios-test.mjs` always runs `build-catalog.mjs`, which alone decides (Decision 14, task 3.2); risk reworded; the naming requirement says two applications |
| Plan 4 (12/8/2026) | Same reviewer, via the coordinator | 1: the file holding `UserDatabaseMigrations.all`, which changes 3 and 5 share, was never named. Minor (1): a cold start's single `app_opened` depended on unstated SwiftUI timing | `src/ios/Packages/GrimoireData/Sources/GrimoireData/Migrations/UserDatabaseMigrations.swift`, holding only the ordered list, named in Decision 8, the Paths table, the Interfaces comment, and task 6.2. `.onChange(of: scenePhase, initial: true)`; `cold_start` defined as the first activation in the process whether or not `launch()` has finished; task 9.5 checks that a cold launch stores exactly one `app_opened` (its test store switch was replaced in round 5 by `GRIMOIRE_UI_TESTING`) |
| Plan 5 (12/8/2026) | Same reviewer, via the coordinator | 1: `GRIMOIRE_TEST_STORE` clashed with change 3's `GRIMOIRE_UI_TESTING=1`, leaving two overrides with no precedence, allowed path traversal to the real `user.sqlite`, and was not Debug-gated. Minor (3): the "Events 3" check could race the fire-and-forget log and async `launch()`; it would break when change 3 records during cold launch, and a restored Settings tab would make the tap record nothing; no task owned `GrimoireApp.swift`'s wiring | `GRIMOIRE_TEST_STORE` dropped. Change 1 defines `GRIMOIRE_UI_TESTING=1`, read in `GrimoireApp.swift` inside `#if DEBUG`, which passes the in-memory user database and event log and starts on Collection; change 3 extends the same switch. `UsageLogSection` reloads on `AppModel.usageLogRevision` and awaits `flush()` before `count()`; task 9.5 asserts Collection is selected, then waits for "Events 3"; a design note makes later changes update that count. Task 9.2 now owns `GrimoireApp.swift` with its wiring list; task 11.1 documents the switch |
| Plan 6 (12/8/2026) | Same reviewer, via the coordinator | None. Minor (3): the switch paragraph said changes 4 and 5 use it as is, though change 5 adds `GRIMOIRE_SCAN_SCRIPT`, and later code could read the environment again; nothing required events to go through `AppModel.record(_:)`, which `usageLogRevision` relies on; the UI count check had no stable element | The paragraph now says change 4 uses the switch as is and change 5 adds `GRIMOIRE_SCAN_SCRIPT`, honoured only in Debug builds when `GRIMOIRE_UI_TESTING=1`; `GrimoireApp` works out the switch once and passes `AppModel.uiTesting`. App code records only through `AppModel.record(_:)`. The count carries accessibility identifier `usage-log-count`, and task 9.5 asserts its value is 3. No further material findings |
| Plan 7 (12/8/2026) | Program zoom-out reviewer across changes 1 to 5 and the lab plan, via the coordinator | 1 (cross-change): changes 3 and 4 use GRDB directly in `GrimoireCollection` and `GrimoirePortability`, which the package graph did not allow, and change 4's fallback `Package.swift` edit would fail `package-graph.test.mjs`. Minor (1): the program table described change 5's dependency as the lab's "M3 handoff" rather than its gates | Decision 3's graph and the GRDB bullet now let `GrimoireCollection` and `GrimoirePortability` declare GRDB from the start; task 5.2 pins it in all four manifests. The program table names changes 1, 3 and 4 and the lab's G-pack, G-device and G-intake-format gates. A local fix; no further material findings |
| Build 1 (12/14/2026) | Independent reviewer, group 3 at T3 | 0 material, 6 minor: Decision 14 still named the split; no Review Record row for Decision 16a; spawn errors discarded; two ios-test messages not in the design; a case-sensitivity test gap; broad allow entries (kept as designed) | Decision 14 corrected; this row; spawn errors exit 2 with a message; both messages recorded in Decision 14; name-case test added |
| Whole change 1 (12/14/2026) | Six independent reviewers across the whole change at T3, via the coordinator | 5 material: the event contract scan missed a `nonisolated` struct, a comment before the colon, and a `public enum` inside the package (M1); the script never compared a payload's keys with its comment (M2); the migration order test would fail once a later change appends a migration (M3); record 0009 committed scope and order for unproposed work (M4); the share sheet could open before the export file existed and offered no failure message (M5). Minor (16): `Copy` normalized only by convention; `game` took any text; a NUL slipped past the fixed-length CHECKs; "left exactly as it was" overstated a partial migration; shipped migrations unpinned; no rule tying builder edits to `BUILDER_VERSION`; the builder's extra required fields unrecorded; `!Build/` unanchored; `Package.resolved` unchecked against the pin; old exports left behind; navigation titles not serif; the "exactly 3" UI check could pass before a late event; the background flag set inside a Task; Clear untested at app level; two recovery rows untrue; the governance merge scenario omitted `pnpm ios:test`. Plus reviewer notes | Every item fixed (Build Record, "Whole-change review fixes, round 1"); compile-time sealing of `UsageEvent`, offered as optional, not done. Confirmation round (12/14/2026, the same reviewers): most items closed; 2 material: a nested generic parameter (`LeakF<T: Collection<Int>>`) hid an app conformance, and a bare `set(` in an `extension EventPayload` added a key unseen. Minor (4): the export UI test's Close tap was flaky in class runs; `sceneEnteredBackground()` set the background flag again inside its Task, so a later Control Center return recorded an extra `app_opened`; the guide's collection row still said nothing changed after a partial migration; the guide did not name the two packages holding `ShippedMigrationTests.swift`. All fixed (Build Record, "Whole-change review fixes, round 2"). Reviewer 6 also found change 4's design still described the old `ShareLink` export row; fixed on `main` in the designs of changes 3 and 4 (75f42fc4), merged here. Second confirmation round (12/14/2026, reviewers 2 and 4 on the round 2 delta; reviewers 1, 3, 5 and 6 closed in the first round): no further material findings. **Closed: no further material findings.** |

## Build Record

Empty until the build. The builder records here: the GRDB version, the Node and SQLite versions, the real catalog size and build time, and each acceptance result.

- **Catalog build (task 4.5, 12/14/2026; rebuilt after the group 4 review's fixes).** Node 24.16.0, with its bundled SQLite 3.53.0. `pnpm ios:catalog --force` on the committed seed built `catalog.sqlite` in 5.3 to 5.6 s (5.5 s wall time through pnpm) at 74,358,784 bytes (74.4 MB): inside the expected 70 to 120 MB and under the 200 MB stop. The manifest's counts equal the seed manifest's: 39,412 Oracle cards, 120,276 prints, 1,070 sets, and 84 symbols. A run without `--force` printed "Catalog is up to date." and wrote nothing; `pnpm ios:catalog --force`, run twice, gave the same `catalog_sha256` both times (`2a411f616e3ebc3dc7433ec638478c02c1afafcb86e6610499aca7f6269d6d09`). The file holds 6,779 face rows, 4,274 prints with a back image, and 162 prints with no image link; no Oracle card takes its fields from a `reversible_card` print, and a `MATCH 'lightning*'` query answers from it. The first build (before the review) was 74,366,976 bytes with `catalog_sha256` `674839533c0b034ffe0772d3e5eafe6cfde72899e7490b52fd057ff7d86c86be`.
- **Ignore rule for group 5 (12/14/2026).** The root `.gitignore` rule `build/` matches `src/ios/Build/` on case-insensitive macOS (`core.ignorecase=true`), so the built files are already ignored there, and so is the `.gitignore` that task 5.1 adds to that folder. Group 5 adds the exception line `!Build/` to `src/ios/.gitignore` rather than using `git add -f`; with it, the folder's own `.gitignore` (`*` and `!.gitignore`) decides, as a trial repository confirmed. On a case-sensitive checkout the root rule does not match.
- **Xcode project and packages (group 5, 12/14/2026).** Xcode 27.2 (27B52), Swift 6.4.2, iPhone 17 simulator on iOS 27.2. GRDB 7.12.1, pinned with `exact:` in `GrimoireData`, `GrimoireEvents`, `GrimoireCollection`, and `GrimoirePortability`; `Package.resolved` is committed in the project's shared workspace data. Each local package is both a package reference and a folder reference in the project: with the package references alone, Xcode 27.2 skipped the five package test targets in the test plan. `pnpm ios:test` ran all seven test bundles and passed. The four "Bundle Catalog" failure checks, each on fresh DerivedData with `xcodebuild build` for the simulator (the script prints the absolute path; shown here from the repository root), and each ending in BUILD FAILED:
  - `catalog-manifest.json` renamed away: `error: Grimoire catalog input not found: src/ios/Build/catalog-manifest.json. Run pnpm ios:catalog.`
  - `catalog.sqlite` renamed away: `error: Grimoire catalog input not found: src/ios/Build/catalog.sqlite. Run pnpm ios:catalog.`
  - `seed.manifest_sha256` edited in the manifest: `error: Grimoire catalog is stale. Run pnpm ios:catalog.`
  - `schema_sha256` edited in the manifest: `error: Grimoire catalog is stale. Run pnpm ios:catalog.`
  The manifest and catalog were restored afterwards (`cmp` equal) and the build succeeded. A grep of `src/ios` outside ignored files finds no team id or personal bundle prefix (only `YOURTEAMID`, `com.example.yourname`, and `org.example`).
  `package-graph.test.mjs` failed first (1 of 9: the real-tree case, before the manifests existed), then passed 9 of 9; `BundledCatalogTests` failed first on both files before the "Bundle Catalog" phase existed. Checks for the group 5 commit: `pnpm check:naming` no hits; `pnpm test:scripts` 634 of 634; `pnpm ios:test` passed all seven test bundles; `pnpm run check:openspec`, `openspec validate add-ios-app-foundation --strict`, and `pnpm run check:docs` passed; `git diff --check` clean; `pnpm check:write-set` 46 paths inside the declared set.
- **Group 5 review follow-up (12/14/2026, T2, no material findings).** The phase also compares `catalog.sqlite` with `catalog_sha256`, hashing every file from standard input. With one byte of `catalog.sqlite` flipped (offset 40,000,000), the build failed with `error: Grimoire catalog is stale. Run pnpm ios:catalog.`; restored, its hash again equals `catalog_sha256` (`2a411f61…6d09`) and the build succeeded. The four checks above, rerun on the changed script, gave the same four messages. `package-graph.test.mjs` now fails closed on any `.package(` or `.product(` call outside the two forms it reads (13 of 13; the four new form cases failed first). `xcode-project.test.mjs` checks that `project.pbxproj` has both the local package reference and the `Packages` folder reference for each package and that `Grimoire.xctestplan` lists the seven test bundles (6 of 6; its four mutation cases failed against stubbed checks). Checks: `pnpm check:naming` no hits; `pnpm test:scripts` 644 of 644; `pnpm ios:test` passed all seven test bundles; `pnpm run check:openspec`, `openspec validate add-ios-app-foundation --strict`, and `pnpm run check:docs` passed; `git diff --check` clean.
- **GrimoireData (group 6, 12/14/2026).** `GrimoireDataTests` holds 64 tests in 11 suites (113 cases counting arguments; after the group 6 review and its confirmation pass): `CopyTests.swift` 3 suites, 12 tests; `CopyPublicInitTests.swift` 2 (plain `import GrimoireData`, so only the public interface; they failed to compile before `Copy.init` was public); `MigrationOrderTests.swift` 13; `CopiesTableTests.swift` 8; `CatalogStoreTests.swift` 3 suites, 21; `ReconcileTests.swift` 2 suites, 8, whose scan allows only `Copy.init`'s own `self.catalogPrintID = catalogPrintID` (the fixture is `CatalogFixture.swift`). All passed under `swift test` on the Mac and under `pnpm ios:test` on the iPhone 17 simulator (iOS 27.2), where all seven test bundles passed. Each test file failed first, before its types existed.
  - **Out-of-order migrations.** GRDB 7.12.1 applies a migration registered before applied ones: with `0001_copies` and a test `0030` applied, registering a test `0010` between them applied `0010` and left `0001`'s and `0030`'s rows unchanged. Decision 8's identifier blocks stand; no merge-time sequence is needed.
  - **Refusing without writing (corrected after the group 6 review).** GRDB commits each migration on its own, so a failure partway (with `0001` applied, `0002` succeeding and `0003` failing) used to leave the file at `0002`, and a 0-byte file grew to 12,288 bytes; opening a `DatabasePool` also writes to the file (GRDB creates and drops `grdb_issue_102` when the WAL file is empty). `UserDatabase(url:)` now opens an existing file read-only, refuses it as `.newerSchema` when `hasBeenSuperseded`, and, when migrations are pending, backs it up into a `DatabaseQueue` in memory and rehearses them there; a failed rehearsal throws `.unreadable` before the real file is touched. Only then does it open the pool and migrate. A new file goes into WAL mode before its first migration (so a crash partway leaves an unfinished WAL transaction SQLite ignores, not a hot rollback journal the read-only check cannot roll back). When a new file's migration fails, the file is kept rather than deleted, because a second open at the same moment could be using it; it holds no copy, and the next open rehearses what is still pending. A WAL store whose `-wal` and `-shm` files are gone cannot be opened read-only, so when that open fails and no `-wal` file exists, the check reads the file through `file:<path>?immutable=1` instead (with no `-wal` there is no WAL content to miss); such a store opens with nothing pending and with a migration pending, its copies intact, while a non-SQLite file is still `.unreadable`. The system SQLite keeps the `-wal` file after the last connection closes, so the refusal tests compare every file in the folder except the `-shm` shared-memory index, which holds no data: a newer store, a non-SQLite file, a failing migration, a failure after an earlier pending migration, and a 0-byte file with a failing migration each leave them byte-identical, and a new file whose migration fails holds no copy and opens on the next try with a good migration list. A failure while migrating the real file after a successful rehearsal (a full disk, say) can still leave a migration applied; every such failure is reported as `.unreadable` for now.
  - **Review fixes (group 6 T3 review, 12/14/2026).** The text CHECKs in `0001_copies` also refuse a NUL (`instr(<column>, char(0)) = 0`), since SQLite's `length()` stops at one; `searchNames` strips a NUL and drops a word with no letter or digit; `normalized()` truncates both timestamps to whole seconds; the print-link scan also flags `REPLACE INTO copies`, `onConflict: .replace`, and a bare `catalogPrintID =`, and allows `self.catalogPrintID = catalogPrintID` only inside `Copy.init`. Each new test failed on the code before the fix.
  - **Catalog open.** `CatalogStore` opens `file:<path>?immutable=1` read-only. Opened without `immutable=1`, the lock test failed (`database is locked` while another connection held an exclusive lock); with it, the read succeeds and the folder gains no file. On the simulator, the same store opened the Node-built `catalog.sqlite` from `src/ios/Build/`, passed its schema and manifest checks, and answered an FTS5 `MATCH`, `card(id:)`, `catalogPrints(oracleID:)`, and `existingPrintIDs(among:)`.
  - **Mutation checks.** Dropping the `notes` CHECK and replacing `unknown` with `shiny` in the finish CHECK failed five `CopiesTableTests` cases; both were restored.
- **GrimoireEvents (group 7, 12/14/2026).** `GrimoireEventsTests` holds 49 tests in 5 suites (68 cases counting arguments; after the group 7 review): `EventPayloadTests.swift` 18; `EventLogTests.swift` 2 suites, 26 (the log, and the open and `0001_events` CHECKs); `AppEventsTests.swift` 4; `PublicInterfaceTests.swift` 1 (plain `import GrimoireEvents`, so only the public interface). All passed under `swift test` on the Mac and under `pnpm ios:test` on the iPhone 17 simulator (iOS 27.2), where all seven test bundles passed. Each Swift test file failed first, before its types existed; `scripts/ios/event-contract.test.mjs` failed 15 of its first 21 cases against a stub checker, then passed 22 of 22, including the real tree (24 of 24 after the review and its confirmation pass).
  - **Open.** `events.sqlite` opens the way `user.sqlite` does (group 6): an existing file is checked read-only (through `immutable=1` when its `-wal` file is gone), refused when `hasBeenSuperseded`, and its pending migrations rehearsed in memory before the file is written; a new file is in WAL mode (`Configuration.journalMode = .wal`) before its first migration, and is kept when that migration fails. A newer store, a non-SQLite file, and a failing pending migration each leave every file but `-shm` byte-identical. An open beside an idle open connection succeeds. An open that runs while the previous log's connection is still closing (just after the last reference to that `EventLog` is released) found the file locked in 40 of 40 tries and was refused as unreadable, and so was about half of two opens racing on a brand-new file; 200 ms after the release, 40 of 40 opened. The app opens the log once.
  - **Recording.** `record(_:)` reads the clock and the session and yields to the one `AsyncStream` a single task drains, all under one lock, so an event keeps the session it was recorded in and the stored order is the timestamp order across callers; that task holds the store, not the log, and ends when the log is released. `flush()` queues a marker behind the pending events; `clear()` and `export(to:)` await it first (so both are `async`), so an event recorded before Clear cannot survive it and an export includes what was recorded before it. An invalid event, and a write refused because another connection holds the database locked, are each counted in `writeFailures`; the insert and the cap's delete run in one transaction, so a failed trim rolls the insert back and counts it.
  - **Mutation checks.** Disabling the trim failed the cap test; dropping `length(payload) <= 512` from the CHECK failed the 513-byte case; renaming `removed_count` in `UsageLogCleared`'s comment failed `AppEventsTests` (and, in `tab_selected`'s comment, a changed token failed the contract test's real-tree case). Each was restored.
  - **Choices the design left open.** Internal names: `EventMigration`, `EventLogMigrations.all` (in `Migrations/EventLogMigrations.swift`, with `Migrations/Migration0001Events.swift`), `EventLogError` (`newerSchema`, `unreadable`; not public, since `EventLog`'s initializers only say they throw), `EventStore`, and `PendingEvent`. The five event structs have public memberwise initializers for the app target. A cold start returns `true` and keeps the session that began when the log opened, so an event recorded during launch before activation shares it; a second background entry before activation keeps the first time; ids and session ids are stored in lower case; `occurred_at` is rounded to the nearest millisecond; the export ends every line, the last included, with `\n`, and a second export in the same second replaces the first file (tested). The `// payload:` comment sits on the line directly above `public static let name`. The contract test reads the event tables only in the `ios-application` and `ios-card-scanning` capabilities (where "Usage Event Contract" puts them; `analytics-and-operations` has an unrelated `| Event | Allowed surfaces | Context |` table), treats a table there with an `Event` or `Payload` header cell as an event table, compares token values as sets, compares an event in code with every main and active-change row that lists it, and fails a file whose `UsageEvent` structs outnumber its readable names. `AppEventsTests` holds the table rows as literals rather than reading a spec file, whose path changes at archive.
  - **Review fixes (group 7 T3 review, 12/14/2026; 1 material, 6 minor).** A token type with a free-text raw value and no cases (`struct Sneaky: EventToken { var rawValue: String; static var allCases: [Sneaky] { [] } }`) recorded `lightning_bolt`; `set` now also requires the value to be one of `T.allCases`, and the contract test fails a `UsageEvent` or `EventToken` conformance (extensions included) in any Swift file under `src/ios/` outside `GrimoireEvents/Sources` and `GrimoireEvents/Tests` (the package's own tests declare probe types). As built then, the scan read only declarations whose modifiers were on a fixed list and whose colon followed the name, did not strip comments, and counted only `struct` conformances inside the package; the whole-change review showed `nonisolated struct`, a comment before the colon, and a `public enum` inside the package getting past it, and round 1 of its fixes (below) replaced it. Also: a 513-byte payload case; time, session, and queue place taken under one lock, tested with six concurrent callers and a clock that pauses after each read; `clear()` and `export(to:)` flush first; the same-second export test; and the narrowed open note above. Each new test failed first on the code before its fix, except the 513-byte case, which the existing limit already refused. The confirmation pass (no material findings) added: the scan also fails a `protocol` refining, or a `typealias` naming, `UsageEvent` or `EventToken` outside those folders, and reads attributes with arguments (`@available(iOS 27, *) struct S: EventToken`), whose new test failed first; `sceneEnteredBackground()` is `async` and awaits `flush()`, started in a `Task` from the scene-phase handler (App Model, tasks 9.1 and 9.2); and `flush()`'s comment says a background exit is very unlikely to lose an event, since no background-task assertion holds the process open yet.
- **Design mapping and app icon (group 8, 12/14/2026).** `scripts/ios/design-tokens.test.mjs` failed first (the generator did not exist), then passed 26 of 26 (27 of 27 after the review). `node scripts/ios/design-tokens.mjs` wrote 29 colour sets (the 27 palette tokens, `scanBoxTracking`, and `scanBoxReady`) under `Assets.xcassets/Grimoire/` and `DesignTokens.generated.swift`, whose constants equal Interfaces, "Design Tokens"; `--check` passes on the committed files. `GrimoireTests/DesignTokensTests.swift` failed first to compile (`Font` had no `typeTitle` … `typeMicro`), then passed 6 tests (34 cases) under `pnpm ios:test`, with all seven test bundles passing: `UIColor(Color.grimoire.bg)` resolves to `#f7f4ee` light and `#18161f` dark, both scanner colours are the same in both appearances, every palette name is in the asset catalog, the constants have the design's values, and each `Font.type…` equals its Type Mapping row.
  - **Icon.** Made with Decision 11's commands (ImageMagick 7.1.2-38, pngquant 3.0.3) from the owner's 1024-pixel source, kept outside the repository; the same source and the archived `add-app-icons` commands reproduce the web's committed `grimoire-emblem-512.png` byte for byte, which identifies it. `grimoire-emblem-1024.png` is 506,270 bytes (1,413,525 before quantizing; RMSE 1.4% against it) and `grimoire-emblem-240.png` 34,524 bytes (90,851 before; RMSE 1.4%); `sips -g hasAlpha` reports `no` for both. `ASSETCATALOG_COMPILER_APPICON_NAME = AppIcon` is set on the `Grimoire` target, Debug and Release (`xcodebuild -showBuildSettings` shows it in both). The built simulator app runs `actool --app-icon AppIcon`, holds `AppIcon60x60@2x.png` and an `Assets.car` with the `AppIcon` icon image (1024 pixels), the `BrandMark` image (240 pixels at 3x), and 29 colours, and its `Info.plist` has `CFBundleIcons` with `CFBundleIconName` `AppIcon`.
  - **Choices the design left open.** The generator also writes `Grimoire/Contents.json` with `provides-namespace`, so the colour names are `Grimoire/<camelName>`; `--check` also fails on a colour set folder there that the styles no longer name, and a write removes it. It reads the `palette: light` and `palette: dark` blocks (not `palette: dark (system)`, which `palette.test.ts` holds identical), and exits 2 when the two name different tokens. Foundations are chosen by prefix (`--space-*`, `--pad-*`, `--radius-*` but `--radius-pill`, `--elevation-*`) plus the four size tokens, listed in the design's order. An elevation must be `0 <y> <blur> var(--shadow)`, and its radius is half the unrounded blur, rounded halves up. `--ease-standard` may be `ease-out`, `ease-in`, `ease-in-out`, or `linear`. The scanner colour sets carry the same value in an Any and a Dark entry. `GrimoirePalette`'s members are `let <name> = Color("Grimoire/<name>")`, so `GrimoirePalette()` needs no arguments. The script exports `runDesignTokens(args, { root, report })`, so the tests run it on a scratch copy; its command line is still only `--check`, and an unknown argument exits 2. `BrandMark.imageset` holds one 3x entry; `AppIcon.appiconset` one universal iOS 1024 entry with no dark or tinted variant.
  - **Review fixes (group 8 T1 review, 12/14/2026; no material findings, 2 minor).** The all-tokens test now also compares each `rgb()` value (`shadow`, `backdrop`) with the CSS, and passed on the existing output. A fractional alpha percentage is rounded halves up to three decimals (`roundHalfUp(percent * 10) / 1000`) rather than by `toFixed(3)` on a binary float, which wrote 14.25% as `0.142`; its new test failed first (`0.1425`, expected `0.143`). Regenerating changed no generated file.
- **App shell, Settings, and About (group 9, 12/14/2026).** `GrimoireTests` ran 27 tests in 4 suites: `AppModelTests.swift` 17 (its `AppModelTests` suite 16, 18 cases, and `SettingsCatalogRowsTests` 1), `AppTabTests.swift` 4 (7 cases), and the existing `DesignTokensTests` 5 and bundled-catalog test 1. `AppTabTests` and `AppModelTests` failed first to compile (no `AppTab`, `AppModel`, `SettingsView`, or `UsageLogSection`); `ShellTests` (5 UI tests) failed 3 of 5 on its first run, because a `LabeledContent` row in a `List` exposes one combined label (`Events, 3`, `Printings, 120,276`) and no value, then passed once the count row became one accessibility element with label `Events` and the count as its value; `about-notice.test.mjs` failed 5 of 9 against a stub checker that found no difference, then passed 9 of 9. The UI test's cold launch counts 3 events after one Settings tap. Simulator screenshots of each tab, Settings, the Clear confirmation, and About, in light and dark, went to the review and are not committed. Checks: `pnpm check:naming` no hits; `pnpm test:scripts` 704 of 704; `pnpm ios:test` passed all seven test bundles (iPhone 17, iOS 27.2); `git diff --check` clean.
  - **Choices the design left open.** The stores open in `AppModel.init`, whose factories are non-escaping, so `sceneBecameActive()` can record before `launch()` finishes. `sceneBecameActive()` takes the cold-start flag at once and records `app_opened` from a `Task`, after awaiting `EventLog.appBecameActive(coldStart:)`; `record(_:)` is a no-op, and does not raise `usageLogRevision`, when the log is unavailable. A reconcile that throws records nothing and leaves `collectionState` as it was. `GrimoireApp` calls `sceneBecameActive()` on every `.active` phase, and `AppModel` records `app_opened` only on the first activation and after a background (review fix below). Choosing the tab already shown records no `tab_selected`; under `GRIMOIRE_UI_TESTING`, `RootTabView` sets the stored tab to Collection on first appearance, without recording. Internal names: `AppTab` (`title`, `symbol`, `eventToken`, `placeholder`, `collectionUnavailable`, `message(in:)`), `PlaceholderView(tab:)`, `SettingsView.catalogRows(_:)` and `catalogProblem`, `UsageLogSection.notice(for:)`, `unavailable`, `footer`, and `clearMessage(_:)`, `UsageLogFile`, `AboutNotice` (`scryfall`, `wizards`, `fanContentPolicy`, `license`, `all`), and `Bundle.appVersion`. Both catalog dates are the seed's `source_updated_at` as a medium date in UTC. Export is one `ShareLink` labelled "Export Usage Log" over a `Transferable` file: the export is written when the share sheet asks for it, at most once per share, and `export_done` is recorded right after the write; a failed write shows the export-failure string as an alert. Its share preview title is "Usage Log". The Clear confirmation is an alert, so Cancel is always a button, and says "1 event" for one. A failed Clear records nothing and shows no message, since the design gives none (a known gap, kept after the review). About shows the 240-pixel brand mark at its natural 80 points in a circle with a 1-point `brandMarkBorder` stroke, as the web's `.brand-mark` does; its notices are Markdown, with links in `link`. `AppModelTests`' fixture catalog is the bundled `catalog.sqlite` read through a manifest copy with a chosen `catalog_sha256`; `ShellTests` reads the print count from `src/ios/Build/`'s manifest through `#filePath`.
  - **Review fixes (group 9 T2 review, 12/14/2026; 2 material, 6 minor).** The Release build failed: with `let uiTesting = false`, `if uiTesting {` was dead code, and warnings are errors (`GrimoireApp.swift:20:22: error: will never be executed`, reproduced before the fix). The UI-testing branch now sits inside `#if DEBUG` and returns early, so Release holds only the normal `AppModel` line: `xcodebuild build -configuration Release -destination 'generic/platform=iOS Simulator'` ends in BUILD SUCCEEDED, and `strings -a` on the Release `Grimoire` binary finds `GRIMOIRE_UI_TESTING` 0 times (1 time in the Debug app, the positive control). `app_opened` was recorded on every return to `.active`, Control Center and system alerts included; `AppModel` now keeps `backgroundedSinceActive`, set as the first statement of `sceneEnteredBackground()`, and `sceneBecameActive()` records only on the first activation or when that flag is set, then clears it. Its new test (two activations with no background record one `app_opened`; a background and then two activations record one more, with `cold_start` false) failed first on the old code. The cold-start test now waits 200 ms more and requires `usageLogRevision` 3 and exactly `app_opened` and `catalog_updated`; with an extra `app_opened` recorded in `launch()`, it and 9 other tests failed. The background test records 5,000 events; with `flush()` removed from `sceneEnteredBackground()` it failed 3 of 3 runs. Settings' hosted check is renamed `hostSettings(_:)` and says it fails only by trapping: a unit test gets an empty accessibility tree from a hosted SwiftUI view (tried), so the strings stay checked through `UsageLogSection.notice(for:)`, `AppTab.message(in:)`, and `ShellTests`. Clear Usage Log is disabled until the count has loaded. `GrimoireTests` now runs 28 tests in 4 suites: `AppModelTests.swift` 18 (`AppModelTests` 17, 19 cases, and `SettingsCatalogRowsTests` 1), `AppTabTests.swift` 4, `DesignTokensTests` 5, and the bundled-catalog test 1. The group's evidence adds the Release simulator build and the `strings` check.
- **Usage report (group 10, 12/14/2026).** `scripts/ios/events-report.test.mjs` failed first (no `events-report.mjs`), then passed 36 of 36 on Node 24.16. It reads the synthetic `scripts/ios/fixtures/usage-events-sample.jsonl` (14 events, 3 sessions over 3 UTC days, one session crossing midnight) and the Swift golden export in `GrimoireEventsTests/Fixtures`, whose report is 2 events, 1 session, and no numeric field. `pnpm ios:events-report` on the sample prints the range `2026-12-01T09:00:00.120Z` to `2026-12-03T18:33:00.000Z`, 14 events, 3 sessions, the per-event and per-day counts, and `export_done.item_count` 5 values, median 3, 90th percentile 4.6; `--json` gives the same numbers. Mutations that drop the interpolation, the rounding, the version check, or the `event_count` check, or count per month, each fail at least one test. Checks: `pnpm test:scripts` 740 of 740; `pnpm check:naming` no hits; `git diff --check` clean.
  - **Choices the design left open.** The percentile method, now in Decision 9. A numeric field is an event name and a payload key whose value is a JSON number (booleans and tokens are not), so the same key under two events is two fields; a field's count is the events that hold the key; an export with none prints `none`. The date range is the earliest and latest `occurred_at`, printed in full; days are UTC (the first 10 characters of `occurred_at`) and only days with events are listed. Names, days, and fields are sorted by code point. The text layout: `Date range:`, `Events:`, `Sessions:`, then the sections `Events by name:`, `Events per day (UTC):`, and `Numeric payload fields:` (columns Field, Count, Median, P90), each two-space indented, or `none`. The `--json` keys: `date_range` (`first`, `last`, or `null`), `event_count`, `session_count`, `events_by_name`, `events_per_day`, and `numeric_fields` (`event`, `key`, `count`, `median`, `p90`). The file is refused (exit 1, `<file> is not a Grimoire usage events export: <reason>.`) when it is empty, its first line is not a `grimoire-usage-events` version 1 header, its `event_count` is not a whole number or differs from the number of event lines, or an event line is not a JSON object or lacks a valid `name` (the event name pattern), `occurred_at` (`YYYY-MM-DDTHH:MM:SS.sssZ`), `session_id`, or object `payload`; other fields are not checked. A final line end is optional; a blank line between events is refused. An unreadable file prints `Cannot read <file>: <code>.` A usage error (no file, two files, or an unknown option) prints `Usage: pnpm ios:events-report <file> [--json]` and exits 1, so the script keeps to two exit codes (Script Command Lines now says so).
  - **Review fixes (group 10 T1 review, 12/14/2026; no material findings, 5 minor).** The "reads only the file" test now requires the script's imports to be exactly `readFileSync` and `realpathSync` from `node:fs` and `fileURLToPath` from `node:url`, with no `import(` or `require(` and no file-system write, open, or `fetch` call; an added `import("node:https")`, an imported and called `writeFileSync`, and a bare `fs.writeFileSync(` call each failed it, and were removed. A case with events out of timestamp order (a device clock set back) checks the date range is the earliest and latest `occurred_at`; it passed on the existing code. `--csv` alone is a usage-error case. Percentiles now round halves away from zero (`-0.0005` to `-0.001`, as `0.0005` to `0.001`); every payload number is non-negative today, but the report is generic, and the new test failed first on `Math.round`. Script Command Lines gives exit 1 for a usage error. `events-report.test.mjs` 40 of 40.
- **Documentation, part 1 (group 11, tasks 11.1, 11.2, 11.4, and 11.6's code spans; 12/14/2026, T1).** `main` was merged first (one commit, an `add-ios-collection-portability` design line). New guide `docs/development/ios.md`, listed in `docs/README.md` (now six guides) and linked from the README's Documentation table. README: an iPhone row in Status, an iPhone line in Stack, a sentence after the Data And Trademarks notices, and a Known Gaps bullet for what the app lacks in place of "mobile-native clients". `docs/architecture.md`: `src/ios` and `scripts/ios` in Repository Layout, the `scripts/ios` tests in the `frontend` job's `pnpm test:scripts` and a paragraph that no job runs Xcode in Delivery Gates, and a new "iPhone App" section at the end. Record 0009's paths and `pnpm ios:test` are code spans again; its current state stays `Not current` until the merge.
  - **Choices the design left open.** The current-state requirement this change modifies asks `README.md` and `docs/architecture.md` to describe both applications and to state that there is no app store distribution and that the iPhone app installs only from Xcode with the owner's signing, so the README's local-only paragraph and the architecture's opening paragraph and Status And Scope each gained a sentence beyond tasks 11.2 and 11.4's lists. The guide and the architecture name the design system guide's "iPhone Mapping" section in prose with a link to the file, not an anchor, because that section lands with task 11.5 in its own commit. The naming scan bans the possessive "the [app] target's", so the docs say "the app's" or name the `Grimoire` app. The guide names `src/ios/Build/`'s files by their bare names, as Global Constraints requires.
  - **Checked by running.** `pnpm ios:catalog` printed "Catalog is up to date." (exit 0); `node scripts/ios/build-catalog.mjs --bogus` printed the unknown argument and the usage line (exit 2); `pnpm ios:events-report` on the sample printed the report (exit 0) and with no file the usage line (exit 1); `node scripts/ios/design-tokens.mjs --check` exit 0; `swift test` in `src/ios/Packages/GrimoireCollection` passed its 1 test and left only ignored files. The phase and `pnpm ios:test` messages are quoted from the project file and `scripts/ios/ios-test.mjs`. Not yet checked: the guide's phone install steps (picking the phone as the run destination, the personal team id), which task 12.2 exercises.
  - **Checks.** `pnpm check:docs` passed; `pnpm check:naming` no hits; `pnpm check:openspec` passed; `openspec validate add-ios-app-foundation --strict` valid; `pnpm test:scripts` 744 of 744; `git diff --check` clean.
- **Documentation, part 2 (group 11, tasks 11.3, 11.5, and 11.7; 12/14/2026, T3, committed on its own).** `AGENTS.md`: Swift source under `src/ios` in the layout rule; a Working Rules line that changes under `src/ios` or `scripts/ios` run `pnpm ios:test` on a Mac; a Stack Rules line for SwiftUI, Swift 6, iOS 27, GRDB as the only third-party dependency, non-view code in the packages under `src/ios/Packages/`, and events only from the app target. `docs/development/development.md`: Prerequisites and Narrower Checks point to the iOS guide, and the `pnpm test:scripts` row names the `scripts/ios` tests. `docs/development/parallel-changes.md`: step 4 adds `pnpm ios:test` for a branch that changes `src/ios/` or `scripts/ios/`, and Split On Second Touch no longer lists `scripts/naming/terms.json` (Decision 16a). `docs/design/design-system.md`: an "iPhone Mapping" section between Foundations and Allowed Literals And System Fonts, so the Foundations table parse ends before it, and the App Icon bullet names `grimoire-emblem-1024.png` and `grimoire-emblem-240.png`.
  - **Choices the design left open.** The `AGENTS.md` stack line also says a new dependency needs a decision in a change's design, as the "Native iPhone App Project" requirement does. The `pnpm test:scripts` row in the development guide gained the `scripts/ios` tests, which it otherwise left out. The iOS guide and the architecture keep their prose-and-file link to "iPhone Mapping", so this commit touches only the T3 files and the change's own files.
  - **Checks.** `pnpm --filter @grimoire/frontend exec vitest run src/app/designSystemGuide.test.ts` 77 of 77; `pnpm check:docs` passed; `pnpm check:naming` no hits; `pnpm check:openspec` passed; `openspec validate add-ios-app-foundation --strict` valid; `pnpm test:scripts` 744 of 744; `git diff --check` clean.
- **Group 11 review fixes (12/14/2026; 1 material, 7 minor).** The README summary, the `AGENTS.md` summary, and the architecture's opening line now name the web app and the iPhone app instead of one application (material). The iOS guide says `Shared.xcconfig` holds the shared build settings (the project file sets others, such as `ASSETCATALOG_COMPILER_APPICON_NAME`) and that the migration list is the one file iPhone changes share to register a migration; the guide and the architecture link `design-system.md#iphone-mapping` now that the section exists; the development guide says the iPhone app also needs a Mac with Xcode; the design system guide attributes the always-dark scanner to the planned `add-ios-card-scanning` change, whose spec holds that rule. Task 12.4 now also finishes task 11.6 and links the `ios-application` main spec from the iOS guide and the architecture after the archive.
- **Acceptance (task 12.1, 12/14/2026).** `main` was already merged (group 11; `main` has nothing the branch lacks). On the build branch: `openspec validate add-ios-app-foundation --strict` valid; `check:openspec` 14 of 14; `check:docs`, `check:naming`, `test:naming`, `test:scripts`, `ios:catalog` ("Catalog is up to date."), `ios:test` (TEST SUCCEEDED), `stop --profile validate`, `check:write-set` (131 paths inside the declared set), and `git diff --check main...HEAD` all exit 0. `pnpm ios:catalog --force` twice gives the same `catalog_sha256` (`2a411f61…6d09`). `git ls-files src/ios` lists no `Local.xcconfig`, `catalog.sqlite`, `catalog-manifest.json`, or recognition asset (only the `GrimoireRecognition` placeholder package's three source files match "recognition"). A fresh clone with no `Local.xcconfig` runs `pnpm ios:catalog` and `pnpm ios:test` to TEST SUCCEEDED.
  - **`pnpm validate` fails before this change's code, at `dotnet format src/backend/Grimoire.slnx --verify-no-changes`.** Its restore stops on NuGet audit error NU1903: a high-severity advisory (GHSA-jhxf-6qff-p2jg) now covers `Microsoft.Bcl.Cryptography` 10.0.2, which the backend pulls in through `Microsoft.AspNetCore.Authentication.OpenIdConnect` 11.0.0 → `Microsoft.IdentityModel.Tokens` 8.23.0. This change touches no file under `src/backend`, `tests`, or any `.props`, `.targets`, `global.json`, or NuGet config, so `main` fails the same way; the advisory is new since the last green run. The fix is a backend dependency change of its own, outside this change's scope and write set. The `pnpm validate` steps before it (frontend check, 24 s) passed.
- **Whole-change review fixes, round 1 (12/14/2026).** Each item from the whole-change T3 review, with its evidence. Failing-first logs and probes stayed outside the repository.
  - **M1, M2 (event contract scan).** `event-contract.test.mjs` now blanks comments and string contents before it reads Swift (offsets kept), reads struct, enum, class, actor, extension, and protocol declarations with any attributes or modifiers, follows typealiases and refining protocols to a fixed point across `src/ios`, requires every `UsageEvent` type inside `GrimoireEvents/Sources` (any kind, extension conformances included) to declare one readable name with its comment, fails any conformance, refinement, or alias outside `GrimoireEvents/Sources` and `Tests`, and compares each event's literal `payload.set("<key>", …)` keys, and the kinds and token values its value arguments show, with its `// payload:` comment; a non-literal key, a key set outside an event type, or a name outside an event type fails. Eight new tests (the reviewer's LeakA, LeakB, and LeakC probes; an alias chain; actor, enum, class, and extension conformances; a name in a decoy type; the `ok` comment against a `lightning_bolt` set; kind and token mismatches; non-literal keys). Against the old checker the file ran 32 tests, 24 passing and 8 failing; after, 32 of 32. On the real tree, renaming the `removed_count` set, adding a `tab_selected` token case, and typing `itemCount` as `Double` each failed the test, and passed again once restored. The group 7 claim above is annotated. Compile-time sealing (optional) was not done: a requirement only the package can satisfy is not expressible in Swift, since any witness, even `fatalError()`, satisfies a public requirement and an internal one cannot be required of a public protocol.
  - **M3.** `MigrationOrderTests` asserts only that the list starts with `0001_copies` and `0002_app_state`, that identifiers are sorted and unique, and that each matches the pattern; the WAL test compares with the whole list. With a test `0010_later_change` appended, the old file failed and the new one passed (68 tests), and the list was restored.
  - **M4.** Record 0009's later-roadmap list and the lab's milestone line became a "Not Covered" section and one sentence, with no scope details or order; the Program table stays. Decision 17 matches.
  - **M5, m10, m14 (Usage Log).** Export Usage Log is a button that awaits `UsageLogSection.export(_:model:)`, which removes earlier `grimoire-usage-events-*.jsonl` files from `AppModel.exportDirectory`, writes the export, records `export_done`, and returns the file; only then does a `UIActivityViewController` sheet open, and its completion clears the state. A failed write shows "The usage log could not be exported." and opens nothing. `UsageLogSection.clear(_:model:)` records `usage_log_cleared` and removes the export files. New `UsageLogSectionTests.swift` (6 tests: export count and `export_done` payload, a failed export, the failure string, earlier exports removed and nothing else, a confirmed clear, the confirmation text for 0, 1, 3, and 1,234) did not compile against the old app (`type 'UsageLogSection' has no member 'export'`, `extra argument 'exportDirectory' in call`, `'clear' is inaccessible due to 'private' protection level`). New UI tests: a failed export (via `GRIMOIRE_UI_TESTING_EXPORT_DIRECTORY=/dev/null/exports`) and a successful one both failed against the old app (no alert; no share sheet to dismiss), then passed; the confirmed-clear UI test (count 3, the alert's sentence, then count 1) passed on both, since Clear already worked.
  - **m1.** `Copy.encode(to:)` encodes `normalized()`. Two new tests (an unnormalized insert and an unnormalized update are stored normalized) failed first with the `set_code` CHECK, then passed.
  - **m2, m3.** `0001_copies` restricts `game` to the web's five values and checks the byte length of `id`, `catalog_print_id`, `inserted_at`, and `updated_at` with `length(CAST(x AS BLOB))`; the Interfaces DDL and the spec delta's field rules match. New raw-SQL cases (`game` `magic` and `MTG`, and a NUL appended to each of the four columns) were accepted before, refused after; a new test accepts all five games. No phone held `0001_copies`, so it changed in place.
  - **m4.** The spec delta's refusal requirement now says each migration is atomic, a refused, unreadable, or rehearsal-failed store is left as found, and a failure while migrating the real file leaves a valid earlier state the next open continues; a scenario covers the partway case. Decision 8 and the guide match.
  - **m5.** `ShippedMigrationTests.swift` in each package pins the SHA-256 of the schema each shipped migration leaves (`0001_copies`, `0002_app_state`, events `0001_events`); a failure prints the new hash and says to revert and add a new migration. Raising the notes limit to 256 failed the `0001_copies` pin and `<= 513` failed the events pin; both were restored.
  - **m6.** Decision 5 and the guide state the `BUILDER_VERSION` rule; `build-catalog.test.mjs` pins the script's SHA-256 next to version 1. A trailing comment added to the script failed it; restored, it passed. The catalog bytes did not change.
  - **m7.** Decision 6 records the fields the build requires beyond selection. Probe seeds without `lang`, `layout`, or a face name, or with an unknown set code, each exited 1 with `The seed could not be written to the catalog: NOT NULL constraint failed: prints.lang` (and `oracle_cards.layout`, `oracle_faces.name`, `FOREIGN KEY constraint failed`).
  - **m8.** `src/ios/.gitignore` holds `!/Build/`. `git check-ignore` shows `src/ios/Build/catalog.sqlite` ignored by `src/ios/Build/.gitignore`, and a file under a package's `Build/` folder ignored by the root `build/` rule; the guide and the Paths table say so.
  - **m9.** `package-graph.test.mjs` requires the project's `Package.resolved` GRDB pin to equal the manifests' `exact:` version; its two new cases failed first (13 of 15), then 15 of 15.
  - **m11.** `NavigationTitleStyle.apply()`, called once in `GrimoireApp.init`, sets the navigation bar's large and inline titles to the system serif at medium weight, scaled by `UIFontMetrics`; a new `DesignTokensTests` case did not compile before (no `NavigationTitleStyle`) and passes. Screenshots of Collection and Settings in light and dark show serif titles.
  - **m12.** The cold-launch UI test checks the count is still 3 after a 2-second settle.
  - **m13.** `AppModel.scenePhaseChanged(to:)` is `GrimoireApp`'s handler and sets `backgroundedSinceActive` before starting the background Task. A new test (background then active in one turn) failed with the flag set inside the Task (`opened.count == 2` and `cold_start == false` failed), then passed.
  - **m15.** The guide's recovery rows say a migration on the phone cannot be reverted (fix forward by registering it again), and that a usage log refused as newer or damaged stays unavailable on every launch, with what to do for each.
  - **m16.** The governance delta's merge scenario names `pnpm ios:test` for a branch that changes `src/ios/` or `scripts/ios/`.
  - **Choices the fix list left open.** `AppModel.exportDirectory`, and the Debug-only `GRIMOIRE_UI_TESTING_EXPORT_DIRECTORY`, honoured only under `GRIMOIRE_UI_TESTING`; `AppModel.scenePhaseChanged(to:)` as the testable handler; static `UsageLogSection.export` and `clear`; export-file removal in the app target rather than in `EventLog`; both navigation title sizes serif; schema hashes for the pins; the builder pin in the test file.
  - **Checks.** `pnpm ios:test`: `GrimoireDataTests` 68 tests in 12 suites, `GrimoireEventsTests` 50 in 6, `GrimoireTests` 37 in 5, UI tests 9, all passing. `pnpm test:scripts` 755 of 755. `pnpm check:naming` no hits; `pnpm check:docs` passed; `pnpm check:openspec` 14 of 14; `openspec validate add-ios-app-foundation --strict` valid; `git diff --check` clean.
- **Whole-change review fixes, round 2 (12/14/2026).** From the confirmation round; logs stayed outside the repository.
  - **R2-1 (material).** `event-contract.test.mjs` read a declaration's generic clause only up to its first `>`, so `struct LeakF<T: Collection<Int>>: UsageEvent` in the app passed. It now skips the generic clause by counting angle brackets (an arrow's `>` excepted), for typealiases too. A new test (a generic event inside the package, one-line and multi-line generic conformances in the app, and a generic typealias naming `UsageEvent`) failed first and passes.
  - **R2-2 (material).** A bare `set(` inside `extension EventPayload` added a key the event's type never showed. The scan now matches bare `set(` calls as well as `.set(` (not `func set(`, `didSet`, or a `set(newValue) {` setter) and fails any extension of `EventPayload`, directly or through a typealias, outside `UsageEvent.swift`. A new test (the reviewer's `sneak()` probe, a local `set` function laundering a key, a setter left alone, and an app `extension Bag` over `typealias Bag = EventPayload`) failed first and passes. With the file at 34 tests, 32 passed and 2 failed before the fix; after, 34 of 34. On the real tree, the `sneak()` extension appended to `AppEvents.swift` and `LeakF` added to the app each failed the real-tree test; both were removed. The guide states both rules.
  - **R2-3.** The export UI test now waits for the share sheet's Copy action and a hittable Close before tapping, and taps again if the sheet stays. Before the fix the test passed 10 of 10 run alone (the reviewer's failures came in class runs); after it, the whole `ShellTests` class ran 5 times with 40 of 40 tests passing.
  - **R2-4.** `sceneEnteredBackground()` no longer marks the background; `scenePhaseChanged(to:)` does, and keeps the Task as `backgroundWork` so tests can await it (the two session tests that called `sceneEnteredBackground()` directly now go through the handler). A new test (background and active in one turn, the background Task finishing after the activation, then a Control Center return) failed first (3 `app_opened` where 2 were expected) and passes.
  - **R2-5, R2-6.** The guide's collection row says a failure partway through migrating changes no copy but may leave earlier pending migrations applied, which the next open continues; it names `GrimoireData` and `GrimoireEvents` as the packages holding `ShippedMigrationTests.swift`.
  - **Checks.** `pnpm ios:test`: `GrimoireDataTests` 68 tests in 12 suites, `GrimoireEventsTests` 50 in 6, `GrimoireTests` 38 in 5, UI tests 9, all passing. `pnpm test:scripts` 757 of 757. `pnpm check:naming` no hits; `pnpm check:docs` passed; `pnpm check:openspec` 14 of 14; `openspec validate add-ios-app-foundation --strict` valid; `git diff --check` clean.
- **Acceptance re-run after merging `main` (task 12.1, 12/14/2026).** `main` was merged in at 64557e39, bringing the archived `fix-dotnet-crypto-advisory` change (the NU1903 pin and .NET 11.0.1) and 75f42fc4. Every Acceptance command now exits 0, `pnpm validate` included (9m04s on `grimoire-validate`); `ios:test` and the fresh-clone `ios:test` both TEST SUCCEEDED; `pnpm ios:catalog --force` twice still gives `2a411f61…6d09`; `check:write-set` 135 paths inside the declared set.
- **Install on the owner's iPhone (task 12.2, 12/14/2026).** Built from the reviewed branch at 4a4babd2 (Debug, `-allowProvisioningUpdates`), signed through `Local.xcconfig` with the owner's free personal team, and installed over the network with `xcrun devicectl device install app` on an iPhone 15 Pro. The first launch from the Mac was refused until the owner trusted the developer profile under Settings → General → VPN & Device Management; then the app launched. The owner confirmed: the four tabs show; Settings shows 39,412 cards, 120,276 printings, 1,070 sets, and Card Data From Nov 27, 2026; About shows the notices; Export Usage Log offered a file. `pnpm ios:events-report` on that file exits 0: 11 events in 1 session (`app_opened` 1, `catalog_updated` 1, `tab_selected` 9), `catalog_updated.print_count` 120276, `unresolved_copies` 0. The phone held no Grimoire data before this install, so installing a build of the reviewed branch before the merge did not risk the "only builds from `main`" rule's concern; the branch merges unchanged. The guide's trust step was missing; see the next entry.
- **Guide: trusting the developer (12/14/2026).** The owner's first install showed iOS's untrusted-developer refusal; `docs/development/ios.md` (Signing With Local.xcconfig) now says how to trust the developer and that Developer Mode must be on.
- **Merge and archive (task 12.4, 12/14/2026).** The owner approved the merge in chat. The build branch merged into `main` with `--no-ff` as d7978ea7, and the change archived with spec sync (+16 added, 3 modified; `ios-application` created). In the same slice: record 0009 is Current since 2026-12-14 with its index row, the `ios-application` spec has a Purpose, and the iOS guide (User Database Migrations, Usage Log) and the architecture's iPhone App section link it.
