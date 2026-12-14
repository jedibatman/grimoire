Status: drafted 12/8/2026 from the Repository Owner's iPhone decisions; approved by the Repository Owner 12/8/2026 (design, Owner Approval). Plan review rounds 1 to 6 (12 material, 27 minor, and the coordinator's binding decisions A to C) applied 12/8/2026 (design, Review Record); round 6 closed with no further material findings.

Rules for every group:
- Every path, name, value, string, and signature is in the design's Global Constraints and Interfaces. A builder who needs one the design does not give, or finds the code differs from the design's Context, stops and reports it.
- Write the failing test first in every task that names one, and run it to see it fail.
- Swift paths are under `src/ios/`, package paths under `src/ios/Packages/`, and script paths under `scripts/ios/`, unless they start with another top-level folder.
- No new dependency besides GRDB 7 (Swift) and Node's built-in `node:sqlite`. Never commit `Local.xcconfig`, a team id, a personal bundle prefix, a recognition asset, `catalog.sqlite`, or the owner's 1024-pixel source.
- Never touch the `grimoire-app` Compose project. One validate-profile stack command at a time.
- Before each commit: `pnpm check:naming`, `pnpm test:scripts`, and, from group 5 on, `pnpm ios:test`. Commit the group's code, evidence, and ticked tasks together, unsigned.
- Groups 2 to 11 are built in order by one contributor on `change/add-ios-app-foundation/a` (design, Decision 16). Each group has an independent review at its tier before the next starts.

Review tiers: T3 for migrations, persistent data shape, destructive writes, governance, and CI; T2 for exported signatures, file formats, event schemas, build scripts, and concurrency; T1 for views, copy, documents, and assets; T0 for mechanical documentation fixes. Group 2 T1; group 3 T3 (the CI naming guard); group 4 T2; group 5 T2; group 6 T3; group 7 T3; group 8 T1; group 9 T2; group 10 T1; group 11 T1, except tasks 11.3 and 11.5, which are T3 (the `AGENTS.md` rules and the merge-back guide) and are committed and reviewed on their own; group 12 (whole change) T3.

## 1. Plan Approval (Orchestrator)

- [x] 1.1 Run `pnpm exec openspec validate add-ios-app-foundation --strict`, `pnpm run check:openspec`, `pnpm run check:docs`, `pnpm check:naming`, and `git diff --check`
- [x] 1.2 Independent plan review until no material feedback remains, recorded in the design's Review Record. The reviewer checks the copy DDL against `src/backend/Grimoire.Server/Features/Collection/Internal/Persistence/CollectionShapeDdl.cs` and the `collection-management` field rules, the MODIFIED requirements against the main spec text, the catalog schema against the seed's card objects, and the write set against every path the tasks name
- [x] 1.3 The Repository Owner approves the plan and answers the design's Defaults For Owner To Confirm; record the date and each answer in the design, and apply any changed answer to the design, the spec deltas, `write-set.json`, and these tasks before approval, with a rereview of that revision
- [x] 1.4 Land the change on `main`, set `write-set.json` to `building`, claim it with `pnpm change:claim add-ios-app-foundation`, and cut `change/add-ios-app-foundation/a` in its own worktree

## 2. Decision Record

Review tier: T1.

- [x] 2.1 `docs/decisions/0009-native-ios-app.md` with the content of the design's Decision 17, `Current state: Not current`, and a `## Becomes Current When` section naming `add-ios-app-foundation` as the change that makes it current
- [x] 2.2 `docs/decisions/decision-index.md`: add the 0009 row (Accepted, Not current)
- [x] 2.3 Evidence: `pnpm run check:docs` and `pnpm check:naming` pass

## 3. Repository Scripts And Naming Scan

Review tier: T3 (the naming guard runs in CI).

- [x] 3.1 Do not split `scripts/naming/terms.json` (design, Decision 16a); edit only the keys named here. First `scripts/naming/cases.json`, failing first: a Swift file under `src/ios/Grimoire/` with a banned term is a hit; the same text under `src/ios/Grimoire.xcodeproj/` is not; `"targetForVariableExpansion"` in `src/ios/Grimoire.xctestplan` is not a hit; `IPHONEOS_DEPLOYMENT_TARGET = 27.0` in `src/ios/Config/Shared.xcconfig`, `TARGET_BUILD_DIR` in a doc, and `.testTarget(name: "GrimoireDataTests")` in `src/ios/Packages/GrimoireData/Package.swift` are not hits, while `TargetGrimoireApp` in a Swift file still is. Then `scripts/naming/terms.json`: `src/ios/**` in `scan.include`, `src/ios/Grimoire.xcodeproj/**` and `src/ios/*.xctestplan` in `scan.exclude`, and the two `allow` entries in the design's Global Constraints (Xcode build settings; Swift Package Manager manifest API). Check: `pnpm test:naming` and `pnpm check:naming` pass
- [x] 3.2 `scripts/ios/ios-test.test.mjs`, failing first, then `scripts/ios/ios-test.mjs` (design, Decision 14) with its pure functions exported. Cases: a non-macOS platform exits 2 with the message; a failing `xcrun --find xcodebuild` (a stubbed runner) exits 2 with "Xcode is not installed or not selected; run xcode-select." and runs nothing else; with a stubbed runner, every run invokes `node scripts/ios/build-catalog.mjs` before `xcodebuild`, and a nonzero exit from it stops the run with that code before `xcodebuild` (the up-to-date rule itself is `build-catalog.mjs`'s, tested in task 4.3); `GRIMOIRE_IOS_SIMULATOR` by name and by UDID; the default choice from a recorded `simctl list devices available --json` sample (newest iOS runtime at or above 27.0, first `iPhone` by name; an iPad and an older runtime are skipped; none found exits 2 naming the variable); the `xcodebuild` arguments, including the result bundle name from a fixed clock
- [x] 3.3 `package.json`: the three `ios:` scripts in Global Constraints. Merge `main` first, because `package.json` is shared
- [x] 3.4 Evidence: `node --test scripts/ios/ios-test.test.mjs`, `pnpm test:naming`, and `pnpm check:naming` pass
  Done 12/14/2026 on Node 24.16: `ios-test.test.mjs` 24 of 24 (its simulator sample is `scripts/ios/fixtures/simctl-devices.json`, recorded on Xcode 27.2 and trimmed, with an iOS 26.4 iPhone and a watchOS device added); `pnpm test:naming` 121 of 121 (three of the seven new cases failed before the `terms.json` edit); `pnpm check:naming` no hits; `pnpm test:scripts` 580 of 580; `git diff --check` clean. `main` was already merged (`git merge main`: already up to date).

## 4. Catalog Build Script

Review tier: T2. Produces `catalog-schema.sql`, the manifest format, and `catalog.sqlite` (design, Interfaces).

- [x] 4.1 `src/ios/Packages/GrimoireData/Sources/GrimoireData/Resources/catalog-schema.sql`, exactly the design's schema
- [x] 4.2 `scripts/ios/fixtures/catalog-seed/`: a synthetic seed bundle (no Scryfall text): `default_cards_seed.json.gz` (one-line JSON array), `sets_seed.json`, `symbology_seed.json`, and `default_cards_seed_manifest.json` with matching counts. Rows: a normal card with all six prices; a card with null prices; two prints of one Oracle card; a modal double-faced card whose faces carry their own images; a `reversible_card` whose faces share one `oracle_id`; a `reversible_card` whose faces disagree (excluded); a row without a collector number (excluded); a name with a combining diacritic; each legality status; a string field containing `{`, `}`, `"`, and an escaped quote
- [x] 4.3 `scripts/ios/build-catalog.test.mjs`, failing first. Cases: two builds into two temporary folders give byte-identical `catalog.sqlite` and `catalog-manifest.json`; `catalog_info` holds `oracle_count`, `print_count`, `set_count`, and `symbol_count` equal to the manifest's counts; a fixture with the same rows in shuffled order gives the same bytes; the manifest's counts, hashes, `schema_version`, `builder_version`, and `sqlite_version`; the two excluded rows are absent and the reversible card is kept; prices are stored as the seed's text and nulls as `NULL`; legalities letters follow `legality_formats`; `image_back` is set only for the face-imaged card; `oracle_search` answers `MATCH 'lig*'` and a diacritic-free query for the diacritic name; a second run without `--force` prints "Catalog is up to date." and leaves the file's modification time unchanged; a catalog file edited after its build is rebuilt without `--force` (its hash no longer matches `catalog_sha256`); a seed manifest whose `print_count` is off by one exits 1 naming the count and leaves an existing catalog and manifest byte-identical; an unknown legality status exits 1; unknown arguments exit 2; the byte splitter on its own handles chunk boundaries inside a string, an escape, and a multibyte character
- [x] 4.4 `scripts/ios/build-catalog.mjs` (design, Decisions 5 and 6); the group 4.3 tests pass
- [x] 4.5 Evidence: `pnpm ios:catalog` on the committed seed. Record in the design's Build Record the Node and SQLite versions, the build time, the file size, and the manifest's counts; run `pnpm ios:catalog --force` again and record that `catalog_sha256` is unchanged. If the file is over 200 MB, stop and report before group 5
  Done 12/14/2026 on Node 24.16 (SQLite 3.53.0): `build-catalog.test.mjs` 29 of 29 (it failed first on the missing module); `pnpm test:scripts` 612 of 612; `pnpm check:naming` no hits; `git diff --check` clean. The real build is 74.4 MB in 4.9 s, and `--force` twice gives one `catalog_sha256` (design, Build Record).
  Review fixes 12/14/2026 (2 material, 6 minor): `build-catalog.test.mjs` 41 of 41; the 11 tests for the fixes failed first on the reviewed code, and the coverage-only cases (shuffled two-print pairs, legality key order, an empty price, a number price, an edited `sqlite_version`) each fail against a mutation that removes the rule they cover. The rebuilt catalog is 74.4 MB in 5.5 s with one `catalog_sha256` over two `--force` runs (design, Build Record).
  Confirmation-pass minors 12/14/2026: an interrupted build's temporary files are removed once their process is gone (the new test failed first), and removing the format-list sort now fails two tests. `build-catalog.test.mjs` 42 of 42; the real catalog's `catalog_sha256` is unchanged over two `--force` runs.

## 5. Xcode Project, Configuration, And Package Shells

Review tier: T2.

- [x] 5.1 `src/ios/.gitignore`, `src/ios/Build/.gitignore`, `src/ios/Config/Shared.xcconfig`, and `src/ios/Config/Local.example.xcconfig` (Global Constraints); `git check-ignore` shows `src/ios/Config/Local.xcconfig` and `src/ios/Build/catalog.sqlite` ignored
- [x] 5.2 `scripts/ios/package-graph.test.mjs`, failing first against a temporary manifest in which `GrimoireCollection` names `GrimoireEvents`, then the five packages (design, Decision 3): `Package.swift` each; GRDB pinned exactly in `GrimoireData`, `GrimoireEvents`, `GrimoireCollection`, and `GrimoirePortability` (one version) and `Package.resolved` committed; one source file and one Swift Testing test per package (`moduleVersion == 1` for the three shells; a placeholder test in `GrimoireData` and `GrimoireEvents` that groups 6 and 7 replace). The graph test passes on the real manifests
- [x] 5.3 `src/ios/Grimoire.xcodeproj` with the app target `Grimoire`, `GrimoireTests`, and `GrimoireUITests` on folder-synchronized groups, the shared scheme `Grimoire`, the five local package references, `src/ios/Grimoire.xctestplan` (all seven test targets), the Shared.xcconfig base configuration, and the "Bundle Catalog" phase (design, Decision 7). App sources: `Grimoire/GrimoireApp.swift` with an empty root view. Tests: `GrimoireTests/BundledCatalogTests.swift` asserts the built app bundle contains both catalog files; `GrimoireUITests/LaunchTests.swift` launches the app
- [x] 5.4 Evidence: `pnpm ios:test` passes; with `catalog-manifest.json` renamed away, and separately with `catalog.sqlite` renamed away, `xcodebuild build` for the simulator fails with `error: Grimoire catalog input not found: <path>. Run pnpm ios:catalog.` naming that path (Decision 7); with the seed manifest hash edited in a copy of the manifest, with the "stale" error, and with `schema_sha256` edited, with the "stale" error; `grep` of `src/ios` (outside ignored files) finds no team id or personal bundle prefix
  Done 12/14/2026 on Xcode 27.2 (27B52), GRDB 7.12.1: `package-graph.test.mjs` 9 of 9 (it failed first on the missing manifests); `BundledCatalogTests` failed first on both files before the "Bundle Catalog" phase; `pnpm ios:test` passed all seven test bundles; the two missing-file checks gave the "input not found" message naming the path and the two edited-hash checks the "stale" message; `pnpm check:naming` no hits; `pnpm test:scripts` 634 of 634; `git diff --check` clean; the grep found only the placeholders (design, Build Record).
  Review fixes 12/14/2026 (0 material, 6 minor): the phase also checks `catalog_sha256` (a one-byte flip gives the "stale" message), hashing from standard input; `package-graph.test.mjs` fails closed on unread dependency forms (13 of 13; the four new cases failed first); `xcode-project.test.mjs` holds both package references and the seven test bundles (6 of 6; its mutation cases failed against stubbed checks); `Packages/*/Package.resolved` ignored; group 8's `AppIcon` setting noted in Decision 11. `pnpm test:scripts` 644 of 644; `pnpm ios:test` passed all seven test bundles.

## 6. GrimoireData

Review tier: T3 (persistent data shape and migrations). Produces the `GrimoireData` interfaces in the design.

- [x] 6.1 `GrimoireDataTests/CopyTests.swift`, failing first, then `Finish`, `Condition`, `Timestamp`, and `Copy` (with `normalized()`). Cases: `Timestamp` round-trips `2026-12-08T10:15:30Z` and truncates milliseconds; `normalized()` trims name and collector number, upper-cases the set code, and turns a blank or whitespace-only set code, collector number, or notes into nil; every `Condition` raw value equals the web's; a saved `Copy` is stored with snake_case columns, a lower-case UUID text id and print id, and `Timestamp` text dates
- [x] 6.2 `GrimoireDataTests/MigrationOrderTests.swift`, failing first: register `0001` and a test `0030`, migrate a file database, then register a test `0010` before `0030` and migrate again; `0010` applies and the others are not rerun. If GRDB refuses, stop and report (design, Decision 8). In the same file: a database carrying a migration this build does not register (`hasBeenSuperseded`) makes `UserDatabase(url:)` throw `UserDatabaseError.newerSchema`, and a file that is not SQLite throws `.unreadable`; in both cases the file's bytes are unchanged afterwards. Then `UserMigration`, `UserDatabaseMigrations` (the ordered list alone in `src/ios/Packages/GrimoireData/Sources/GrimoireData/Migrations/UserDatabaseMigrations.swift`, holding `0001_copies` and `0002_app_state`, each defined in its own `Migrations/Migration<NNNN><Name>.swift`), `UserDatabaseError`, and `UserDatabase`
- [x] 6.3 `GrimoireDataTests/CopiesTableTests.swift`, failing first: each `CHECK` in `0001_copies` rejects its bad value (upper-case id, empty name, 256-character name, lower-case set code, empty notes, 256-character notes, finish `shiny`, condition `played`, a timestamp with milliseconds); `finish` `unknown` is accepted; a `Copy` saved and fetched is equal; the database file is opened in WAL mode and `eraseDatabaseOnSchemaChange` is false
- [x] 6.4 `GrimoireDataTests/CatalogFixture.swift` (writes a small catalog from the bundled `catalog-schema.sql` with a handful of rows and a matching manifest into a temporary folder) and `GrimoireDataTests/CatalogStoreTests.swift`, failing first, then `CatalogStore` and the catalog types. Cases: open from the fixture with `immutable=1` and read-only, and the folder holds no `-wal`, `-shm`, or `-journal` file afterwards; `user_version` 2 throws `schemaMismatch(expected: 1, found: 2)`; a manifest whose `prints` count differs from `catalog_info.print_count` throws `manifestMismatch`, and so does each of the other three counts; a missing file throws `missing`; `card(id:)` decodes faces, colours, keywords, and legalities; `catalogPrint(id:)` decodes `"0.25"` as `Decimal` 0.25 exactly and a null price as nil; `availableFinishes` order; `imageURL(.small)` replaces `/normal/` with `/small/`; `catalogPrints(oracleID:)` order; `catalogPrints(setCode: "LEA", collectorNumber:)` matches lower-case `lea`; `searchNames(prefix:limit:)` uses FTS5 `MATCH` and finds a diacritic name without the diacritic; `existingPrintIDs(among:)`
- [x] 6.5 `GrimoireDataTests/ReconcileTests.swift`, failing first, then `UserDatabase.reconcile(with:)` (design, Decision 8, print links). Cases: first install records the hash and reports `firstInstall` with 0 unresolved; the same hash changes nothing; a new hash whose catalog lacks one copy's print reports `unresolvedCopies` 1 and leaves every copy row byte-identical, including that copy's `catalog_print_id`; a copy whose print id is newer than the catalog (imported as written) is counted and kept; a test scans `GrimoireData`'s sources for any `UPDATE` that sets `catalog_print_id` and finds none
- [x] 6.6 Evidence: `pnpm ios:test` passes; record the `GrimoireDataTests` counts in the design

  Done 12/14/2026 on GRDB 7.12.1: each test file failed first (its types did not exist); GRDB applied `0010` registered before an applied `0030` without rerunning `0001` or `0030`, so no merge-time sequence is needed; a newer store, a non-SQLite file, a failing migration, a failure after an earlier pending migration, and a 0-byte file with a failing migration each leave every file but `-shm` byte-identical (pending migrations are rehearsed on an in-memory copy first), a new file whose migration fails is kept with no copy and opens on the next try, and a WAL store missing its `-wal` and `-shm` files opens through an immutable read-only check; `GrimoireDataTests` 64 tests in 11 suites (113 cases, after the T3 review fixes and confirmation pass) passed under `swift test` and `pnpm ios:test` (design, Build Record). Coordinator follow-up: `Copy` gained a public memberwise initializer, tested from a plain `import GrimoireData`; `UserMigration`'s stays internal.

## 7. GrimoireEvents

Review tier: T3 (the `0001_events` migration, and the cap and Clear deletes). Produces the `GrimoireEvents` interfaces in the design.

- [x] 7.1 `GrimoireEventsTests/EventPayloadTests.swift`, failing first, then `EventName`, `EventToken`, `EventPayload`, and `UsageEvent`. Cases: keys and tokens outside the pattern, a ninth key, an encoded payload over 512 bytes, and a non-finite `Double` each make the event invalid; encoding sorts keys; a token encodes as its raw value. That `EventPayload` has no `String` setter is checked in review (design, Review Focus)
- [x] 7.2 `GrimoireEventsTests/EventLogTests.swift`, failing first, then the `0001_events` migration and `EventLog`. Cases with an injected clock: 100 `record` calls from several tasks are stored in call order per caller and all fields are set; an invalid event is dropped and counted in `writeFailures`; a cold start begins a session, a return after 29 minutes keeps it, after 30 minutes starts a new one; with a cap of 10 and keep 7, the eleventh event leaves 7, the newest; `clear()` returns the count and leaves 0; `export(to:)` writes the header and lines exactly as the design's example for two fixed events (a golden file in the test target); a write failure never throws to the caller
- [x] 7.3 `GrimoireEventsTests/AppEventsTests.swift`, failing first, then `AppEvents.swift` with the five events of the design's Initial Event Table, each struct carrying a `// payload: <cell>` comment in the table grammar of Decision 9. Cases: each event's name, encoded payload keys, value kinds, and `EventToken.allCases` equal its comment and the table row
- [x] 7.4 `scripts/ios/event-contract.test.mjs`, failing first, then passing on the real tree (design, Decision 9). Cases on temporary trees: an event in code but in no main spec or active delta fails; an event in a main spec but not in code fails; an event only in an active (`planned`) change's delta and not in code passes; a payload key, kind, or token value that differs between a spec row and the `// payload:` comment fails; a table whose header is not `| Event | Recorded When | Payload |` or whose payload cell breaks the grammar fails, naming the file and line
- [x] 7.5 Evidence: `pnpm ios:test` and `node --test scripts/ios/event-contract.test.mjs` pass

  Done 12/14/2026: each test file failed first (`EventPayloadTests.swift`, `EventLogTests.swift`, and `AppEventsTests.swift` on types that did not exist; `event-contract.test.mjs` 15 of 21 cases against a stub checker); `GrimoireEventsTests` 49 tests in 5 suites (68 cases, after the group 7 review) passed under `swift test` and `pnpm ios:test`, and `event-contract.test.mjs` 24 of 24, including the real tree (design, Build Record).

## 8. Design Mapping And App Icon

Review tier: T1.

- [x] 8.1 `scripts/ios/design-tokens.test.mjs`, failing first, then `scripts/ios/design-tokens.mjs` (design, Decision 10). Cases: every light and dark palette token becomes a colour set with its Any and Dark values, plus `scanBoxTracking` and `scanBoxReady`; an `rgb(… / 14%)` value keeps its alpha; an unsupported colour form exits 2; `0.45rem` maps to 7 and `0.3rem` to 5; `clamp(1rem, 3vw, 1.5rem)` maps to its first bound, 16; `--radius-pill` produces no constant; the Swift identifiers equal the design's Interfaces, "Design Tokens"; `--check` fails on an edited copy of a colour set and of the Swift file. Then generate and commit `src/ios/Grimoire/Resources/Assets.xcassets/Grimoire/` and `src/ios/Grimoire/Design/DesignTokens.generated.swift`
- [x] 8.2 `src/ios/Grimoire/Design/Typography.swift` (`Font.typeTitle` … `Font.typeMicro`, the Type Mapping table); `GrimoireTests/DesignTokensTests.swift`: `UIColor(Color.grimoire.bg)` resolves to `#f7f4ee` in a light and `#18161f` in a dark trait collection; `Motion.fast` and the `Spacing`, `Radius`, and `Size` constants exist with the design's values
- [x] 8.3 `src/ios/Grimoire/Resources/Assets.xcassets`: `AppIcon.appiconset` (`grimoire-emblem-1024.png`, single size, Any appearance) and `BrandMark.imageset` (`grimoire-emblem-240.png`), made with the commands in Decision 11; `sips -g hasAlpha` reports `no` for the icon; record both files' sizes in the design's Build Record

## 9. App Shell, Settings, And About

Review tier: T2 (app model and event hooks).

- [ ] 9.1 `GrimoireTests/AppModelTests.swift`, failing first, then `src/ios/Grimoire/AppModel.swift`. Cases with a fixture catalog, a user database, and an in-memory event log: launch opens the catalog and reports `.ready`; a catalog that fails to open reports `.unavailable` and records no `catalog_updated`; a first launch records `catalog_updated` with `first_install` true; a launch after a catalog change records the unresolved count and changes no copy; `usageLogRevision` rises after `record(_:)` and after `launch()` finishes; a user database file carrying an unknown migration gives `collectionState == .unavailable(.newerSchema)`, the Collection tab shows the collection-unavailable string, Settings still opens, reconcile does not run, and the file's bytes are unchanged; an event log that fails to open gives `usageLogAvailable == false` and Settings shows the usage-log-unavailable string; `launch()` records no `app_opened`; a cold start (`launch()` then `sceneBecameActive()`) records exactly one `app_opened` with `cold_start` true; a later `sceneEnteredBackground()` and `sceneBecameActive()` records one with `cold_start` false and the session flag; `sceneEnteredBackground()` is `async` and awaits `EventLog.flush()` after `appEnteredBackground()`, so events recorded before the app leaves the foreground are written
- [ ] 9.2 `src/ios/Grimoire/Shell/` (`RootTabView.swift`, `AppTab.swift`, `PlaceholderView.swift`): the four tabs, order, symbols, and placeholder strings of Global Constraints; `@SceneStorage("selectedTab")`; `tab_selected` on a user selection only. Then `src/ios/Grimoire/GrimoireApp.swift` (design, App Model): one `AppModel` held as `@State` and injected with `.environment(appModel)`; a `.task` on the root view calling `launch()`; `.onChange(of: scenePhase, initial: true)` calling `sceneBecameActive()` and, in a `Task`, `sceneEnteredBackground()`; the event-log factory `{ try .openDefault(appVersion: version) }` with the bundle's version; and, inside `#if DEBUG`, the `GRIMOIRE_UI_TESTING` switch, read once and passed to `AppModel` as `uiTesting` (in-memory user database and event log, start on Collection). Test in `GrimoireTests/AppTabTests.swift`, failing first: each `AppTab` maps to its event token and title; the wiring is covered by task 9.5
- [ ] 9.3 `src/ios/Grimoire/Settings/` (`SettingsView.swift`, `UsageLogSection.swift`, `AboutView.swift`, `AboutNotice.swift`): the strings of Global Constraints, with "Usage Log" (never "Event Log") everywhere in the interface and no Appearance control; Export Usage Log writes the file and offers it through `ShareLink`, then records `export_done` with kind `usage_events`; Clear Usage Log confirms, clears, then records `usage_log_cleared`; `UsageLogSection` loads its count in `.task(id: appModel.usageLogRevision)`, awaiting `eventLog.flush()` before `count()`, and gives the count the accessibility identifier `usage-log-count`; every event goes through `AppModel.record(_:)`
- [ ] 9.4 `scripts/ios/about-notice.test.mjs`, failing first against an edited copy, then passing: the Fan Content Policy notice and the Scryfall non-endorsement sentence in `AboutNotice.swift` equal the README's, ignoring Markdown link syntax
- [ ] 9.5 `GrimoireUITests/ShellTests.swift`, failing first, each test launching with `GRIMOIRE_UI_TESTING=1`: on a cold launch Collection is selected, and after one tap on Settings the element `usage-log-count` exists (`waitForExistence`) and its value becomes 3 within the same timeout (`catalog_updated`, exactly one `app_opened`, and `tab_selected`; a later change that records during a cold launch or on a tab selection updates this count); the four tabs exist in order; Settings shows the Catalog labels and a Printings value equal to the bundled manifest's print count; About shows the Fan Content Policy notice; Clear Usage Log asks, and Cancel keeps the count
- [ ] 9.6 Evidence: `pnpm ios:test` passes; simulator screenshots of each tab, Settings, and About, in light and dark, attached to the review (not committed)

## 10. Usage Report Script

Review tier: T1.

- [ ] 10.1 `scripts/ios/fixtures/usage-events-sample.jsonl` (synthetic) and `scripts/ios/events-report.test.mjs`, failing first, then `scripts/ios/events-report.mjs` (design, Decision 9). Cases: the text report's date range, session count, per-event counts, per-day counts, and a numeric field's median and 90th percentile; `--json` gives the same numbers; a file whose header is not `grimoire-usage-events` version 1 exits 1; a missing file exits 1
- [ ] 10.2 Evidence: `pnpm ios:events-report scripts/ios/fixtures/usage-events-sample.jsonl` prints the report; `pnpm test:scripts` passes

## 11. Documentation

Review tier: T1. Every statement is true on the build branch. Merge `main` into the branch before this commit, because these files are shared.

- [ ] 11.1 `docs/development/ios.md` (new): prerequisites (a Mac, Xcode with the iOS 27 SDK, Node and pnpm as for the web), `pnpm ios:catalog` and where it writes (`src/ios/Build/`), opening `src/ios/Grimoire.xcodeproj`, signing with `Local.xcconfig` copied from `src/ios/Config/Local.example.xcconfig`, free signing's 7-day expiry and what deleting the app loses, main-only installs on the owner's phone, `pnpm ios:test` and `GRIMOIRE_IOS_SIMULATOR`, the migration block rule, the UI test switch `GRIMOIRE_UI_TESTING` (Debug builds only), the event contract, `pnpm ios:events-report`, and that iOS is not in `pnpm validate` or CI
- [ ] 11.2 `docs/README.md`: list `docs/development/ios.md`; `README.md`: Status gains an iPhone row (shell, bundled catalog, usage log; collection, search, and scanning not built), Stack gains an iOS line, Documentation links the guide, Data And Trademarks gains one sentence that the iPhone app bundles a catalog built from the seed bundle and shows these notices in About, and Known Gaps drops "mobile-native clients" and states what the iPhone app lacks
- [ ] 11.3 (T3) `AGENTS.md`: Swift source under `src/ios` in the layout rule; a Stack Rules line (SwiftUI, Swift 6, iOS 27, GRDB only, packages under `src/ios/Packages/`, events only from the app target); a Working Rules line that iOS changes run `pnpm ios:test`
- [ ] 11.4 `docs/architecture.md`: Repository Layout gains `src/ios` and `scripts/ios`; a new "iPhone App" section (the packages, the three databases, the catalog build and bundling, the event log, no network); Delivery Gates notes the `scripts/ios` tests in `pnpm test:scripts` and that iOS is outside CI
- [ ] 11.5 (T3) `docs/development/development.md`: Prerequisites and Narrower Checks point to the iOS guide; `docs/development/parallel-changes.md`: step 4 adds `pnpm ios:test` for branches that change `src/ios` or `scripts/ios`, and Split On Second Touch drops `scripts/naming/terms.json` (Decision 16a); `docs/design/design-system.md`: a `##` section "iPhone Mapping" after Foundations and outside it, so `designSystemGuide.test.ts`, which parses only the Foundations tables, does not read it: the generator, the colour set names, the two scanner tokens `scanBoxTracking` and `scanBoxReady`, the rounding rules, the Type Mapping table, `design: .serif`, and that the app follows the system appearance with no Appearance control while the scanner is always dark; the App Icon bullet names the iOS icon files. Check: `pnpm --filter @grimoire/frontend exec vitest run src/app/designSystemGuide.test.ts`
- [ ] 11.6 `docs/decisions/0009-native-ios-app.md`: `Current state: Current` with a dated line, in the merge commit's slice; index row updated; turn the plain-text src/ios, src/ios/Packages/, scripts/ios/, and pnpm ios:test back into code spans
- [ ] 11.7 Evidence: `pnpm run check:docs` and `pnpm check:naming` pass

## 12. Acceptance, Review, And Integration

Review tier: T3 for the whole change.

- [ ] 12.1 Merge `main` into the build branch, then run the Acceptance commands below; record the results in the design's Build Record
- [ ] 12.2 The owner, with the builder, signs with `Local.xcconfig`, installs the app on the owner's iPhone from Xcode, and confirms: it launches, the four tabs show, Settings shows the catalog counts and date, About shows the notices, and Export Usage Log offers a file that `pnpm ios:events-report` reads on the Mac. Record the result (no device id) in the Build Record
- [ ] 12.3 Independent whole-change review at tier T3 against the design's Review Focus until no material findings remain; record it in the Review Record
- [ ] 12.4 Merge the build branch into `main` with `--no-ff`; archive the change on `main` with spec sync; run `pnpm exec openspec validate --all --strict`, `pnpm run check:openspec`, and `pnpm run check:docs`
- [ ] 12.5 Ask the owner before any upload of `main` or any retirement of the change's branch

## Acceptance

Run on the build branch with `main` merged in, on a Mac with Xcode:

```bash
pnpm exec openspec validate add-ios-app-foundation --strict
pnpm run check:openspec
pnpm run check:docs
pnpm check:naming
pnpm test:naming
pnpm test:scripts
pnpm ios:catalog
pnpm ios:test
pnpm stop --profile validate
pnpm validate
pnpm check:write-set
git diff --check main...HEAD
```

Every command exits 0. In addition:

- `pnpm ios:catalog --force` twice gives the same `catalog_sha256`.
- A fresh clone with no `Local.xcconfig` passes `pnpm ios:test`.
- `git ls-files src/ios` lists no `Local.xcconfig`, `catalog.sqlite`, `catalog-manifest.json`, or recognition asset.
- The app installs on the owner's iPhone with free signing (task 12.2).
