## Context

On 12/8/2026 the Repository Owner decided that the iPhone app imports a ManaBox CSV export and exports and imports one lossless Grimoire backup, the same format the web reads and writes (iPhone app decisions 3 and 4, agent-office page `mobile-app-decisions`). This is change 4 of the iPhone program that decision record 0009 records. It builds the phone half of that portability on three earlier changes:

| Change | What This Change Takes From It |
| --- | --- |
| 1 `add-ios-app-foundation` | `GrimoireData` (`Copy`, `Finish`, `Condition`, `Timestamp`, `CatalogStore`, `UserDatabase`), the empty `GrimoirePortability` package and its dependencies (`GrimoireData`, `GrimoireCollection`), `GrimoireEvents` and its contract test, the app shell (`GrimoireApp.swift`, `AppModel.swift` with `record(_:)`, `Settings/SettingsView.swift`), the Xcode project, the UI test switch `GRIMOIRE_UI_TESTING=1` (`AppModel.uiTesting`), the migration block `0020`–`0029`, the `export_done` event with kind `backup`, and the rule that the phone never clears a print link (`reconcile(with:)` changes no copy) |
| 2 `add-collection-backup-format` | Backup format version 1, its exact text rules (the 25-code-point trim set, Unicode 17.0 full upper-casing, lengths after normalization, the lexical integer), its file identity (`.grimoirebackup`, `application/vnd.grimoire.collection-backup+json`, `app.grimoire.collection-backup`), limits, file and row codes in order, the six warnings including `print_link_removed`, row actions, merge and replace, the field mapping, the requirement that the phone keep unresolved print links, the fixtures in `src/contracts/collection-backup/v1/`, and the account marker with its rules for a client without accounts (its "Account Marker Contract For Change 4") |
| 3 `add-ios-catalog-and-collection` | `EffectiveCatalog` (catalog plus refresh overlay, and the overlay's override rule), `CollectionService.addBatch(_:)` with `CopySource.import`, `ToastCenter`, the Collection screen and its toolbar, `CollectionEmptyState.swift` (shared), the `copy_added` event's `import` source, and the shared case table: `src/contracts/text/case-v1.json` (written by a .NET test from the web's `TextCaseMapping`, run on the developer's machine in .NET invariant globalization mode, which is how production runs, since its image has no ICU), `scripts/ios/text-tables.mjs` with its CI drift check, and `TextCase` in `GrimoireData/Text/` with `lower`, `lowerSimple`, `upper`, and `upperSimple` (coordinator decision, 12/8/2026) |

What the repository has today for the ManaBox CSV import (`main` at `2bf4e5a1`, rechecked 12/23/2026):

| Area | Today |
| --- | --- |
| Rules | `collection-management` "Scanner Export Collection Import" and "Collection Import Resolution And Field Mapping": 2 MiB, 10,000 rows, 25,000 copies, header by name, nine file-level codes and eight row errors in order, three warnings, the condition map, add-only |
| Code | `src/backend/Grimoire.Server/Features/Collection/Internal/Import/` (`Csv/CollectionCsvReader.cs`, `ManaBox/ManaBoxHeader.cs`, `ManaBox/ManaBoxFieldMapping.cs`, `CollectionImportResolver.cs`, `CollectionImportRecords.cs` with each code's message, `CollectionImportParser.cs` with the refused control characters), run since change 2 as the provider `ManaBoxCsvImportProvider.cs` on the shared `CollectionImportPipeline`, with the same outcomes; resolution by set code and collector number, and the name check behind `CatalogImportKeyMatch.NameMatches`, are in the Catalog feature's `Internal/Reading/CatalogPrintLookup.cs` (`ImportByKeySql`, `ImportKey`, `MatchesFor`) over `Internal/DeckSupport/DeckImportKeys.cs` |
| Fixtures | `tests/Fixtures/collection/manabox/` (six import CSV files, four under `malformed/`, and `grimoire-export.csv`, the byte-for-byte golden of the web's own ManaBox export, which `Collection/Portability/ManaBoxCsvExportPostgreSqlTests.cs` reads); the ten import files are read through `PostgreSqlFixture.FixturePath` by `CollectionImportParserTests.cs`, `CollectionImportPreviewBuilderTests.cs`, and `CollectionImportFixturePostgreSqlTests.cs`. The expected outcomes are C# in the last file, a snapshot and a baseline of each file's preview fingerprint, source hash, totals, and issue codes (`EveryFixtureKeepsItsPreviewFingerprintAndTotals`, added by change 2), so no other platform can read them |
| Text rules | Backup: the trim set in `CollectionNormalizationProductRule` (`CollectionCastingProductRule.cs`) and `TextCaseMapping.Upcase` (`Features/Catalog/Contracts/TextCaseMapping.cs`). ManaBox: fields trimmed by .NET `string.Trim()` (`ManaBoxFieldMapping.cs` lines 65, 81, 105, 122; `ManaBoxHeader.cs` line 65); header, finish, condition, language, and flag compares by `StringComparer.OrdinalIgnoreCase`; resolution keys by `DeckImportKeys` (`UnicodeWhitespace.Trim`, `TextCaseMapping.Downcase` and `Upcase`, the separator rewrite, ASCII-whitespace collapsing) |
| Docs | `docs/development/development.md` names the fixture folder twice |

Change 2 names what the phone does not apply: the insert-conflict path (one owner per phone, so no other account holds an id), the preview fingerprint, `catalog_not_synced` (the phone's catalog always ships), and the web's no-account choice. Its `cases.json` marks those cases `web` only. It also names two rules the phone applies differently. The account marker: a web file names the account whose copy ids it holds, and the phone, which has no account, follows at most one (Decision 16). And the program's binding print-link rule: a row whose print the phone's catalog lacks keeps its `catalog_print_id` on the phone, where the web stores no print.

## Goals / Non-Goals

**Goals:**

- The phone writes and reads backup format version 1 exactly as change 2's spec says, proven on every shared case marked `ios`.
- A print link the phone's catalog cannot resolve survives import, every later edit this change makes, and export, unchanged.
- The phone follows one web account's marker at most, writes it in its exports, and never lets another account's ids into a merge.
- Merge and replace on `user.sqlite`, each previewed first, applying exactly what the preview showed; replace saves a verified backup of the current collection first.
- A ManaBox CSV import on the phone with the web's limits, mapping, codes, order, and messages, proven by shared fixtures both platforms run.
- A custom file type that Files, AirDrop, and the share sheet know, plus `fileExporter`, `fileImporter`, and `ShareLink`.
- One Import And Export screen, reachable from Settings and the Collection toolbar, that change 5 adds one row to.
- Portability events in the usage log.

**Non-Goals:**

- The scan-record export and its format (change 5 writes and exports scan records; the recognition lab's phone recognizer plan owns the format).
- Any web behavior change. The web's ManaBox and text code is untouched; only the ManaBox fixture files move, its tests read their expectations from data, and one .NET test checks the web's case-insensitive compares and field trimming against change 3's case table.
- Sync, the bearer export route, or any network call. The phone never calls the web.
- Import undo, deck import or export, and other CSV shapes.
- A migration. No table is needed (Decision 13).

## Decisions

### Decision 1: `GrimoirePortability` is pure logic over plain values, plus one service over the stores

The package splits like change 2's backend: a reader (bytes to rows, file-level checks), a planner (rows, prints, current copies, mode, clock to a plan), and a writer, all pure and synchronous; and one `CollectionPortability` service that reads `user.sqlite` and the catalog and applies a plan. The cases runners drive the pure parts with no database, then one test runs every case again through the service on a real `UserDatabase` and a catalog file.

The catalog is reached through a small `PrintCatalog` protocol (Interfaces). The app uses `EffectivePrintCatalog`, an adapter over change 3's `EffectiveCatalog`, so the importers see the same finishes the collection's add and edit rules see (the refresh overlay included); identity (name, set, number, Oracle name, face names) always comes from the bundled catalog. Tests use `FixturePrintCatalog`, built from a fixture's `catalog.json`. The cases depend only on those facts, as change 2's Decision 4 requires.

`PrintCatalog` has two read paths, because a GRDB write closure is synchronous and `EffectiveCatalog.prints(ids:)` is `async`:

- **Outside a transaction** (previews, the ManaBox apply): `prints(ids:)` and `prints(setCodes:)`, `async`, catalog plus overlay.
- **Inside the backup apply's write transaction:** `basePrints(ids:)` reads the bundled catalog's facts before the transaction opens (the catalog file is immutable while the app runs; change 1 swaps it only at launch), then `applyingOverlay(to:in:)` replaces each fact's finishes with the effective ones, read synchronously through the transaction's `Database`. Finishes are the only print fact the overlay changes that the importers use; identity never comes from the overlay. `EffectivePrintCatalog` implements it with one synchronous method this change adds to change 3's `EffectiveCatalog` in a new file, `Overlay/EffectiveCatalog+Transaction.swift`: `availableFinishes(base:in:)`, which takes the catalog's finishes per print id and answers the effective finishes, reading the `catalog_print_overlay` rows for those ids through `db`. It takes and answers plain `[UUID: [Finish]]`, because `CatalogPrint` has no public initializer and `GrimoireData` has no public synchronous catalog read. Both change 3's `async` path and the new method call one internal override function, which the builder factors out of change 3's `EffectiveCatalog.swift` (shared), so the rule has one copy and the overlay is still read only by `EffectiveCatalog`.

**Alternatives considered.** Logic inside the app target: untestable without the app host and against the rule that only views live there. Reading `CatalogStore` alone: an import could accept a finish that change 3's add path then refuses, or the reverse.

### Decision 2: A strict JSON reader of our own, not `JSONDecoder` or `JSONSerialization`

Format version 1 (change 2's design, "Format Version 1") needs facts Foundation's parsers hide:

- **Duplicate member names** in any object are `malformed_json`. Names are compared after unescaping, scalar by scalar, so `"name"` and `"\u006eame"` are duplicates and `"name"` and `"Name"` are not.
- **Nesting:** more than 64 nested arrays and objects, the top-level object counting as depth 1, is `malformed_json` wherever the deep value is, an unknown member included; depth 64 is accepted.
- **The `version` token** must match `-?[0-9]+` exactly and is compared as text (`1.0`, `2.0`, and `1e1` are `unsupported_version`; `99999999999999999999` is `newer_version`).
- **Invalid text:** an escaped `\u0000` or an unpaired surrogate escape in a value is the member's row error, not a file error. An unpaired surrogate escape in any member name, unknown members included, is `malformed_json`.
- **The `account` member** is null, absent (read as null), or a hyphenated UUID of exactly 36 characters in either case, not trimmed, read as lowercase, and not the nil UUID; anything else is `invalid_document`.
- **Tokens** (`format`, `game`, `finish`, `condition`, and `source`'s characters) are compared exactly: case-sensitive and never trimmed, so `"MTG"`, `" mtg"`, and `"Foil"` are not tokens. Only free text (name, set code, collector number, notes) is trimmed and, for the set code, upper-cased.
- **Ids** are read case-insensitively, stored and compared as lowercase text, and ordered by ordinal comparison of the 36-character lowercase text. Swift's `UUID.uuidString` is upper case, so every id is written and sorted through one helper, `CopyID.text(_:)`, that lower-cases it.

`JSONSerialization` keeps the last duplicate and turns `1.0` into `1`; `JSONDecoder` does the same and fails the whole file on an unpaired surrogate.

`StrictJSONReader` is a single pass over the bytes (RFC 8259): it validates UTF-8 first (`invalid_encoding`), skips one leading byte-order mark, then tokenizes. It is iterative, with an explicit stack of open containers and their member-name sets, never recursive, so a hostile depth cannot overflow the thread's stack; it stops at depth 65 with `malformed_json`. It keeps each number's source text, marks each string as valid text or invalid text (U+0000 or an unpaired surrogate escape), and refuses a duplicate member name in any object. It does not build a tree for `copies`: each element becomes one `RawCopy` (member name to scalar, or "not a scalar"), so 100,000 copies cost about one string per member. The caller passes the most copies to keep (`BackupFormat.maxCopies`): copies past it are still checked and counted, but not kept, so a file of millions of tiny copies reports `too_many_copies` without filling memory. Top-level members may come in any order; the file-level checks run in change 2's order after the parse.

**Alternatives considered.** A third-party parser: the design forbids dependencies beyond GRDB without a decision, and none reports all four facts. Two passes (Foundation, then a duplicate scan): two parsers that can disagree.

### Decision 3: The web's text rules, through change 3's case table

The case mappings come from change 3's `TextCase` (in `GrimoireData`), generated from `src/contracts/text/case-v1.json`, which a .NET test writes from the web's `TextCaseMapping`; change 3 owns the table, the generator, and the drift check (coordinator decision, 12/8/2026). This change adds no table and no generator. `PortabilityText` holds the rest: the fixed trim set and the compares below. Neither importer uses `String.uppercased()`, `lowercased()`, `caseInsensitiveCompare`, or Foundation's whitespace sets.

**Backup (change 2 pins these):**

- **Trim:** the 25 code points U+0009–U+000D, U+0020, U+0085, U+00A0, U+1680, U+2000–U+200A, U+2028, U+2029, U+202F, U+205F, and U+3000, from both ends; nothing else (`PortabilityText.trimSet`).
- **Upper case (set code):** `TextCase.upper` (`TextCaseMapping.Upcase`: `ß` to `SS`, `ﬁ` to `FI`, `ı` to `I`, `İ` unchanged).
- **Lengths:** code points after trimming and upper-casing.

**ManaBox CSV (ported from the web's code, not from change 2):**

- **Field trim.** The web trims fields with .NET `string.Trim()`, whose set is `char.IsWhiteSpace`. The phone trims with the same 25-point set, and this is exact: the web's parser refuses, as `invalid_encoding`, every C0 control but tab, line feed, and carriage return, DEL, and every C1 control (`CollectionImportParser.RefusedControls`), and among the characters left `char.IsWhiteSpace` holds for exactly the 25-point set less U+000B, U+000C, and U+0085 (which are refused anyway). The .NET test `ManaBoxTextRulesTests` asserts this for every UTF-16 code unit the parser admits, so a runtime change that broke it fails on the web side.
- **Case-insensitive compares** (header names, `Foil`, `Condition`, `Language`, the flag values): the web uses `StringComparer.OrdinalIgnoreCase`. Production runs .NET in invariant globalization mode (its runtime image has no `icu-libs`), and change 3's table is written in that mode, so the table's `upper.simple` is the simple invariant upper case production uses. `OrdinalIgnoreCase` compares scalar by scalar after that mapping, with one difference the web's own hosts show: it never folds U+017F `ſ`, even on an ICU host where `Rune.ToUpperInvariant(ſ)` is `S`. So the phone's `equalsIgnoringCase` compares `TextCase.upperSimple` of each scalar, except that U+017F maps to itself. A header written `ſet code` therefore does not match `Set code` on either platform, and a `K` written as the Kelvin sign (U+212A, its own simple upper case) does not match `k`. `ManaBoxTextRulesTests` asserts this rule against the host's `OrdinalIgnoreCase` for every scalar, with change 3's host-skew tolerance: a scalar that only one side folds is tolerated, and counted, at or above U+0250 (the Mac's ICU differs for some recent letters, such as U+A7CE–U+A7D5), and so is U+019B when only the table folds it (CI's ICU predates its Unicode 16 upper case); below U+0250 any other difference fails.
- **Resolution keys** port `DeckImportKeys` exactly:
  - *Name:* `UnicodeWhitespace.Trim` (the 25-point set), then `TextCase.lower` (`Downcase`: full lower case per scalar, `İ` to `i̇`, `Σ` to `σ` in every position, no final sigma), then the separator rewrite (every run of `char.IsWhiteSpace` characters, one or two `/`, and `char.IsWhiteSpace` characters becomes ` // `, leftmost first, greedy, backtracking from two slashes to one as the web's loop does), then each run of ASCII whitespace (U+0009–U+000D, U+0020) collapsed to one space. The separator rule's whitespace is `char.IsWhiteSpace` over UTF-16 code units, which the phone applies as the 25-point set over scalars (no astral scalar is whitespace, and the parser refuses the rest).
  - *Set code:* trim, then `TextCase.upper`; matched against `TextCase.upper` of the print's set code (the web's `upper(p.set_code)`).
  - *Collector number:* trim, then drop leading `#` characters, then `TextCase.lower`; matched against `TextCase.lower` of the print's collector number (`lower(p.collector_number)`).
  - *Hint:* only when both set code and collector number hold something besides the trim set, and both are storable (`CatalogSearchProductRule.IsStorable`).
  - *Name check:* the row's name key is among the keys of the print's Oracle card name and face names (not the print's own name), compared ordinally.
  - *Several matches* are ordered by the lowercase text of the print id.

The backup fixtures pin each backup case (change 2, task 2.3). This change's `non-ascii.csv` pins the ManaBox ones (Decision 10).

**Alternatives considered.** Swift's own mappings: they follow the device's Unicode version, which change 2 rules out, and `caseInsensitiveCompare` folds `ß` and `ı` unlike `OrdinalIgnoreCase`. A second table in this change: two copies of one fact (the coordinator's decision moved it to change 3).

### Decision 4: The phone writer writes the web writer's exact bytes

Change 2 fixes the web writer's layout (first line ending in `"copies":[`, one compact Copy per line, `]}` and a final line feed) and its escaping (`Utf8JsonWriter` with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`), and its golden `states/` files pin those bytes. The phone writes the same layout and escaping, with `"source":"ios"` and `"account"` (after `source`) the marker the phone follows, or null (Decision 16). So:

- every web `states/` file is also a phone golden: read it, write its copies back with the same `exported_at` and `account`, and the bytes equal the file's with `"source":"web"` replaced by `"source":"ios"`;
- every phone state file (`states/<case>.ios.grimoirebackup`, written with `source` `ios`) is matched byte for byte as it stands;
- a backup round-trips between the platforms byte for byte apart from `exported_at`, `source`, while the phone follows no account, `account`, and the escaping of unassigned code points (below).

`BackupWriter` escapes as the goldens show; the golden test is the authority. Change 2's web golden `states/escapes.grimoirebackup` is one copy whose name and notes hold U+0001–U+001F, U+007F, `"`, `\`, `<`, `>`, `&`, `'`, `+`, `` ` ``, U+2028, U+2029, a non-ASCII BMP character, and an astral character, as `Utf8JsonWriter` writes them. .NET also escapes what that file does not hold: U+0080–U+00A0 and every other space but U+0020, private-use code points, U+FEFF, and noncharacters. `JSONEscapingTests` pins those, read from .NET 11, so no phone-only golden is needed.

**Unassigned code points stay as themselves.** .NET escapes the 1,398 code points below U+10000 that its Unicode data leaves unassigned, noncharacters aside, such as U+0378; the phone writes them raw. Both are the same JSON text, so either platform reads either file the same, and copying the list would tie the phone to one .NET Unicode version. The digest of a collection holding such a character would differ between the platforms, but each compares its digest only with its own (Decision 6).

Ids are written as lowercase text and `copies` are sorted by ordinal comparison of that text (Decision 2), which is how change 2's goldens order them.

**Alternatives considered.** `JSONEncoder` with sorted keys: a different member order and escaping, so no shared goldens and no byte round trip.

### Decision 5: The export reads one snapshot and streams to a file

`exportBackup` reads every copy and the followed account marker in one GRDB read (a `DatabasePool` snapshot), sorted by lowercase id text, and writes `tmp/Exports/grimoire-YYYY-MM-DD.grimoirebackup` through a `FileHandle` in chunks of 1,000 copies, then the screen hands that file to `fileExporter`. Every column is written as stored, so a `catalog_print_id` this catalog cannot resolve is exported unchanged. `exported_at` is the read instant in whole seconds. A failure removes the partial file. The screen then also offers the same file through a `ShareLink`, for AirDrop to a Mac. The `tmp/Exports/` folder is emptied at launch and before each export, so two exports at once would delete each other's file: while one runs, a second `exportBackup` or a `clearExports` throws `ExportInProgressError` and touches nothing. The screen stops offering the previous file through Share Backup when a new export starts. Progress starts with 0 of the total, so a collection under 500 copies shows its total too. A canceled export throws `CancellationError`, which the screen does not show as a failure.

### Decision 6: Import previews and applies the same plan; the apply checks the collection digest and the plan under the write lock

The phone holds the file's bytes (at most 64 MiB) and the preview in memory between preview and apply. The preview holds the plan, the clock reading it used, and the **collection digest** of the copies it planned against: change 2's definition ("Preview Fingerprint And Collection Digest"), the lowercase SHA-256 hex of `["grimoire-collection-digest-v1", [[id, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes, inserted_at, updated_at], …]]` over every copy ordered by lowercase id text, as compact UTF-8 JSON with timestamps as Timestamp strings and nulls as JSON null. The phone has one owner, so "every copy of the owner" is every row of `copies`.

A backup apply:

1. Before the transaction: reads the base catalog facts for every print id the file names (`PrintCatalog.basePrints(ids:)`, `async`; the catalog is immutable while the app runs).
2. In one `user.sqlite` write transaction, synchronously through its `Database`: reads every copy and the followed account marker; computes the digest; applies the overlay to the base facts (`applyingOverlay(to:in:)`, Decision 1); and rebuilds the plan from the same bytes, mode, facts, copies, marker, and the preview's clock reading. The plan holds the marker it was built against, so a change of marker makes the rebuilt plan differ.
3. If the digest differs from the preview's, or the rebuilt plan differs from the previewed one (`BackupPlan` is `Equatable`), it writes nothing and answers `stale` with the new preview, which the screen shows as a fresh preview. Otherwise it writes as planned and commits.

The digest catches any change to the collection, including one that leaves the plan equal (an edit to a copy the file does not name in merge, for example, or a change that happens to plan the same action); the plan comparison catches a catalog change, such as change 3's refresh changing a print's finishes. Together they are the phone's form of the web's fingerprint without the source hash: the bytes never leave memory, so they cannot change. Reusing the preview's clock reading keeps `future_timestamp` from flipping between preview and apply.

**Alternatives considered.** Apply the held plan without checks: a background write between preview and apply could make the apply differ from what the owner approved. Plan equality alone: misses a collection change that leaves the plan equal, so the owner would approve one collection and change another. Change 2's whole fingerprint: its source hash adds nothing when the bytes are held in memory.

### Decision 7: Merge and replace follow change 2, with the phone's print-link rule

- **Lookup** is the copy with the row's id, except in a merge of another account's file, whose rows match no stored copy and are all `create` under fresh ids (Decision 16). Replace always looks up by id.
- **Merge:** `create` when absent; `update` when the stored `updated_at` is strictly earlier; `unchanged` on a tie, with `same_time_differs` when another member differs; `kept_newer` when the stored copy is later. Merge never deletes.
- **Replace:** `create`; `update` when any member differs, timestamps included; `unchanged` when all are equal; every copy whose id no row names is deleted. Any row error makes replace incomplete (`row_errors_block_replace`).
- **Restore values:** the file's timestamps verbatim; `unknown` and unadvertised finishes kept; when the print resolves, the print's canonical name, set code (upper case), and collector number, with `identity_from_catalog` when they differ.
- **A print the phone's catalog lacks (binding print-link rule):** the row carries `print_not_in_catalog`, and the copy is written with the row's `catalog_print_id` exactly as read (lowercase), and the row's own name, set code, and collector number. This differs from the web, which stores no print. The copy is valued `missing_price` and change 3's screens show it as "Print Not In This Catalog". Replace and merge compare that raw id, so re-importing the same file is `unchanged`.
- **`print_link_removed`:** an `update` whose row has a null `catalog_print_id` over a stored copy that has one carries the warning (details: the stored print id), and is written as the row says, as on the web. A row with an unresolved id never raises it on the phone, because the phone writes that id. The phone itself never produces a file that clears a link, because it never clears one.
- **`future_timestamp`** uses the phone's clock.
- **File-level codes** are change 2's list without `catalog_not_synced`. When the catalog cannot be opened, the import actions are disabled with change 1's catalog problem string.
- **Validation.** The reader's row validation (change 2's row errors) and the `copies` table's `CHECK` constraints guard the values. The table's timestamp `CHECK` is a pattern only and accepts impossible dates such as `2026-02-30`, which would make every later `Copy` fetch throw, so the reader validates each timestamp through `Timestamp.date(from:)`, exact after Decision 17, before any write (noted 12/14/2026 from change 1's group 6 review). A restore does not go through change 3's add path, whose create rules a restore is exempt from (change 2's Decision 5: no print, `unknown`, unadvertised finishes, file timestamps).
- **The `updated_at` invariant** (change 3, from `collection-lookup-quick-add`) does not apply to restores, as on the web: restored copies keep the file's timestamps, so one with `updated_at` equal to `inserted_at` counts as unedited for change 3's exact undo. Change 3's guard test covers `UPDATE copies` in `GrimoireCollection` only; this change's update statement lives in `GrimoirePortability`.

**The shared cases.** Change 2's `cases.json` carries `expect.ios` on its `print_not_in_catalog` cases: an object whose members replace the same-named members of `expect` on the phone. Its `after` names a phone state file, `states/<case>.ios.grimoirebackup`, holding the copy with the id as written; the merge case over a stored linked copy also replaces `rows`, because the phone raises no `print_link_removed` there. The account cases carry `iosBoundBefore` and `expect.ios.boundAfter` (Decision 16). This change only reads those files.

### Decision 8: Replace saves a verified safety backup first, inside the write transaction

Per the UX design, a replace first saves the current collection. Inside the apply's write transaction, after the digest and plan checks and before any write, the service:

1. **Creates the file exclusively** (`open` with `O_CREAT | O_EXCL`, through the `System` module's `FileDescriptor` with `.exclusiveCreate`) under an unfinished name, `Documents/Safety Backups/grimoire-safety-<UTC yyyyMMddTHHmmssZ>.unfinished`, so that a file a kill cuts short never counts as a backup.
2. **Writes** every current copy (the ones the digest covered) as a format version 1 backup with `source` `ios` and `account` the marker the phone follows before the apply, then puts it on the disk itself with `fcntl(F_FULLFSYNC)`, or with `fsync` on a file system that does not support that.
3. **Verifies** by reading the file back with `BackupReader`: no file issue, no row error, the same `account`, and the read rows' copies equal the current copies member for member, in the same order and number.
4. **Names** it `grimoire-safety-<UTC yyyyMMddTHHmmssZ>.grimoirebackup`, with `renamex_np` and `RENAME_EXCL`, which never replaces a file. The stamp has 1-second resolution, so on a name collision it tries `-2`, `-3`, and so on up to `-99` before the extension (`grimoire-safety-20261208T101530Z-2.grimoirebackup`); past `-99` it fails. Unfinished names collide by the same rule.
5. **Puts the name on the disk** by synchronizing the folder, and the one above it, since the folder may be new, as in step 2.

Any failure up to there removes the file, rolls back, and answers `safetyBackupFailed`; nothing is replaced. After a committed replace, safety backups beyond the newest 5 are deleted, oldest first, ordered by stamp and then suffix number parsed from the name, but never the one just written, which can look older when the clock was set back or a lower number was free. Unfinished files of exactly the pattern above, which only a kill leaves, are deleted then too. A file in the folder whose name matches neither pattern is never deleted.

**A failure after that.** Until the database's `COMMIT` starts, a failure or a cancellation rolls back and removes the safety backup, which then holds what the collection still is. Once `COMMIT` has started, the safety backup stays whatever happens. SQLite writes the whole transaction to the `-wal` file before it updates the `-shm` index; if the second step fails, as on a disk that fills in between, `COMMIT` throws and the app goes on with the old collection, but the next process to open the database recovers the new one from the `-wal` file. So after a failed `COMMIT` of a merge or a replace, the apply does two things, in a task of its own, because GRDB refuses the statements of a canceled one:

1. It tries a `TRUNCATE` checkpoint, which empties that file. A full disk or a read that holds the file refuses it.
2. It commits the database's `user_version` as it already is. SQLite writes that page even though nothing changed, as one frame in the place of the failed transaction's first one, so it needs no space. The frames after it no longer follow from the one before them, so recovery stops there. It works even when this commit fails at the `-shm` index as the first did, because its frame is written by then. Nothing gives `user.sqlite`'s `user_version` a meaning: GRDB does not use it, and the app reads only the catalog file's.

The apply writes the followed account (Decision 16) only after the safety backup is verified, in the same transaction, so a failed safety backup leaves it as it was, and a replace with the safety backup restores it.

Writing inside the transaction makes the safety backup exactly the state the replace changes. It holds the write lock for a few seconds on a large collection; reads continue (WAL).

The app's Documents folder is shown in Files (`UIFileSharingEnabled` and `LSSupportsOpeningDocumentsInPlace`), so a safety backup can be restored, or sent to the Mac, even if the app's screens fail. Nothing else is stored in the main app's Documents: the databases stay in Application Support. Under the UI test switch and in unit tests, the folder is a temporary one, passed in. Change 5's Grimoire Bench variant is a separate bundle with its own container, so its `Documents/agreement/` files never share this folder.

**Alternatives considered.** A copy of `user.sqlite`: not readable by the web or the owner. A safety backup before merge too: merge never deletes and replaces only strictly older copies, so the UX design limits it to replace (Open Question 1).

### Decision 9: The ManaBox CSV importer ports the web's code; the add goes through change 3

`ManaBoxImporter` ports the web's parser, header match, field mapping, resolver, and preview totals rule for rule: the refused control characters (`invalid_encoding`); RFC 4180 with `\r\n`, `\n`, or `\r`; blank records ignored; the header by trimmed, `OrdinalIgnoreCase` name; the file-level codes in order without `catalog_not_synced`; the row errors and warnings in order; the condition map; quantity 1 to 5,000; resolution by `Scryfall ID` (trimmed, hyphenated), then by set code and collector number with the name check. Field trimming, the case-insensitive compares, and the resolution keys are Decision 3's. Messages are the web's, verbatim. Finishes are checked against the effective print (Decision 1).

Resolution reads the catalog in sets: print ids in chunks of 500, and, for set-and-number lookups, every print of each set named (with its Oracle name and face names), compared in Swift with Decision 3's keys (SQLite's `NOCASE` folds ASCII only, so it is not used).

**Apply.** The phone rebuilds the preview from the same bytes through the `async` `PrintCatalog` path and compares it with the held one; if they differ it answers `stale`. The ManaBox apply needs no synchronous lookup and no digest: it only adds, so the collection's other copies cannot change what it writes, and `addBatch` checks every finish again, against prints it reads just before its transaction. Otherwise it calls change 3's `CollectionService.addBatch(_:)` with one `AddCopiesRequest` per print, finish, and condition among the importable rows, in the order each first appears in the file: identity `.print(id)`, finish `.exactly(finish)`, the mapped condition, no notes, `count` the sum of those rows' copies, source `.import`. A sum over 5,000, the most `addBatch` takes in one request, is split into requests of 5,000 and one of the rest. The stored copies are those that one request per row would give; rows are joined because `addBatch` reads a request's whole group back, which made many rows of one group slow (Build Record, Group 7). `addBatch` writes all or nothing in one transaction, assigns new lowercase ids, sets both timestamps to its now in whole seconds, and enforces the web's finish rule and the 25,000-copy cap. If it throws a `CollectionError` (a refresh changed a finish between the rebuild and the write), the phone rebuilds once more and answers `stale` with that preview. The import is add-only.

**Alternative considered.** Inserting `Copy` rows directly, as the backup apply does: a second add path whose rules could drift from change 3's, which already enforces exactly the web's create rules.

### Decision 10: Shared ManaBox CSV fixtures move to `src/contracts/manabox-csv/v1/`

The fixtures exist, but only for .NET, with outcomes in C#; change 2's Decision 4 rejected that shape for the backup. This change:

- moves the ten import CSV files from `tests/Fixtures/collection/manabox/` to `src/contracts/manabox-csv/v1/` with `git mv`, keeping their names and the `malformed/` folder. `grimoire-export.csv` stays where it is: it is the golden of the web's export, which no other platform writes;
- adds files for what no committed file covers: `invalid-utf8.csv`, `control-character.csv`, `too-many-copies.csv`, `all-rows-skipped.csv`, `long-s-header.csv`, and `non-ascii.csv`, plus two `generate` rules for files too large to commit. `long-s-header.csv` is a valid file whose `Set code` header is written `ſet code` (U+017F); `OrdinalIgnoreCase` does not fold `ſ`, so the required column is missing and the file fails with `unsupported_csv_header`. `non-ascii.csv` holds one row per text rule of Decision 3 that the web's seeded catalog can witness, each with no `Scryfall ID` so it resolves by set code and collector number: a seeded set code that contains `I`, written in lower case with a dotless `ı` for that `i` (`Upcase` maps `ı` to `I`, so the key equals the seeded code and the row is expected to resolve; the recorded web run decides); a name whose `K` is the Kelvin sign (U+212A, which `Downcase` maps to `k`, so it matches a seeded name with `k`); a name whose `I` is `İ` against a seeded name with `i` (`Downcase` gives `i̇`, so `print_name_mismatch`); a name with a capital `Σ` (`Downcase` gives `σ` in every position, so it never matches a Latin name: `print_name_mismatch`); `Fire/Ice` with no spaces (not rewritten, so `print_name_mismatch`) and `Fire  /  Ice` (rewritten to ` // `, so it matches); a name with a U+3000 inside a run of spaces (not collapsed, since only ASCII whitespace collapses); a collector number `##225` (leading `#` dropped); and a `Foil` value `FOİL` (no match, so `invalid_finish`). Every row names a non-synthetic print already in the web's seed;
- adds four files for the field, resolution, and reading rules that would otherwise be pinned only by C# tests, every row naming a non-synthetic print already in the seed (or, for a row that must not resolve, none):
  - `field-rules.csv`, one row per rule, named in its `Binder Name` column, which the import ignores: a face name passes the name check; the name and collector number keys, `Foil`, `Condition`, and `Language` ignore case; values are trimmed; a blank `Foil` is nonfoil and a blank `Language` gives no warning; 5,000 is accepted, and 5,001, a sign, a decimal point, a full-width digit, a blank, and a number too long for an integer are `invalid_quantity`; the first row error wins (field count, quantity, finish, condition) and a skipped row has no warnings; `nonfoil` and `damaged` are not ManaBox values; an unhyphenated or non-UUID `Scryfall ID` falls back with `scryfall_id_not_in_catalog`, an uppercase one matches, and one of spaces counts as blank; a matching ID skips the name check and beats another set code and number; the three warnings keep their order, and only `true` sets a flag; `finish_unavailable` applies to a print found without its ID; a blank set code or collector number is `print_not_found`;
  - `repeated-optional-column.csv`: header names in any order and case and with spaces, and `Condition`, `Language`, and `Signed` twice, the first occurrence counting;
  - `copies-at-limit.csv`: exactly 25,000 copies import, a skipped row's copies are not counted, and the optional columns may be absent;
  - `bom-crlf-quotes.csv`: a byte-order mark before a quoted header; CRLF, LF, and CR record ends, and none on the last record; a blank line; commas, doubled quotes, and line breaks in quoted fields; and quotes and text outside quotes. A row's line is the one its record starts on, and a CRLF inside a field reads as one line feed. A `.gitattributes` beside the files keeps Git from converting any CSV's line endings;
- adds `name-keys.json`: input and expected key vectors for `DeckImportKeys.Name`, `SetCode`, and `CollectorNumber`, recorded from the web's code, for the cases the seeded catalog cannot witness: a final `Σ` (key ends in `σ`, never `ς`), a final `ς` (kept), `İ`, the Kelvin sign, `ß`, a separator with U+3000 on each side, a run of spaces and a tab inside a name (collapsed to one space), `A///B`, and leading and trailing trim-set characters. The seed's Greek coverage is one synthetic final-sigma name in `catalog.v1.data.sql`, which `non-ascii.csv` does not use because its rows name only non-synthetic prints (so the bundled-catalog check of task 6.8 applies to them); adding real Greek prints would change the deck tests' shared seed;
- adds `catalog.json` (the print facts the cases need, copied from the catalog fixture and deck supplement the web's PostgreSQL test seeds, plus Oracle names and face names). Each print carries `"synthetic": true` when it is one of the invented prints the two fixture files list in their header comments' synthetic-anchor lists (for example the 18 `ldg` prints behind the `row-errors` case's `ambiguous_print` on line 7, which exist only in `tests/Fixtures/catalog/catalog.v1.data.sql`), and `false` when it is a real Scryfall print that the committed seed bundle `src/catalog-seed/mtg` also holds; `messages.json` (every code's message, as `CollectionImportRecords.cs` has it), and `cases.json` (format in Interfaces);
- points the three .NET test files at the new folder, and replaces the C# snapshot in `CollectionImportFixturePostgreSqlTests.cs` with one theory over every `web` case of `cases.json`, run on PostgreSQL, plus a messages drift test. Change 2's baseline fact stays, trimmed to each moved file's preview fingerprint and source hash, which only the web computes and `cases.json` does not hold.

**The expected outcomes come from a real web run.** For every case, existing files included, the builder runs the web's preview on the PostgreSQL validate stack with `GRIMOIRE_MANABOX_CONTRACT_WRITE=1` (task 2.3) and records the whole outcome: completeness, file issue, every row (status, print id, set code, collector number, finish, condition, copies), every issue with its details, and the totals. For the existing files the recording is cross-checked against the C# snapshot for what the snapshot holds (codes, lines, statuses, finishes, conditions, copy counts); the snapshot lacks details, totals, print ids, and group counts, so those come from the run alone. A mismatch with the snapshot stops the build. Each recorded case is reviewed line by line before commit. No web code changes. `docs/development/development.md` follows the move.

**Alternatives considered.** Copy the files into the Swift package: two copies drift. Leave them in `tests/Fixtures` and add a phone-only `cases.json`: the web's own truth stays in C# and the two lists can disagree.

### Decision 11: Files, types, and opening a backup from elsewhere

- **Type.** The app exports `app.grimoire.collection-backup` (change 2's identity), conforming to `public.json`, with extension `grimoirebackup` and media type `application/vnd.grimoire.collection-backup+json`, and declares itself the owner (`CFBundleDocumentTypes`, role Viewer, rank Owner). Swift names it `UTType.grimoireBackup`.
- **Info.plist.** `src/ios/Config/Grimoire-Info.plist` holds every Info.plist key this program writes by hand. `UTExportedTypeDeclarations` and `CFBundleDocumentTypes` are arrays of dictionaries, which `INFOPLIST_KEY_*` build settings cannot express, so they need the file. `UIFileSharingEnabled` and `LSSupportsOpeningDocumentsInPlace` could be build settings, but they are kept in the same file, on for every configuration, so that one change owns them (the coordinator has change 5 drop its Debug-only settings for them). The app target alone gets `INFOPLIST_FILE = Config/Grimoire-Info.plist`, as a target build setting in `project.pbxproj` (Debug and Release), not in `Shared.xcconfig`, which every target, the test targets included, inherits; Xcode merges the generated Info.plist with the file. The file sits outside the synchronized `Grimoire/` folder, so it is never copied as a resource. Change 5's Grimoire Bench variant does not use this file: its build passes an empty `INFOPLIST_FILE` and sets only the two file-sharing keys, so it declares no backup type and only the owner's app opens backups.
- **Import.** `fileImporter` with `[.grimoireBackup, .json]` for a backup and `[.commaSeparatedText, .plainText]` for a CSV. The app checks the file's size before reading it (`file_too_large` without loading the file), reads it inside `startAccessingSecurityScopedResource`, and decides what a file is from its content only.
- **Files still in iCloud (coordinator decision, 12/23/2026).** Moving a backup from a Mac to the phone through iCloud Drive is an ordinary path, and such a file is often not downloaded yet, so the app downloads it instead of refusing it. Every file is read through `NSFileCoordinator` with a reading intent, off the main actor and inside the file's security scope. A size that is known is checked before the download starts. While it waits, no thread is held, and closing the sheet or opening another file cancels it at once. A failed download is its own problem, apart from a file that cannot be read (Messages).
- **Opening from Files, AirDrop, or Share.** A backup opened with Grimoire arrives through `.onOpenURL` and opens the Import Backup preview as a sheet over whatever is showing. A CSV is never claimed.
  - **A window of its own.** The sheet is in a window above the app's. On iOS 27, a sheet asked for at the app's root dismisses any sheet or alert already open, and with it what was typed (seen in UI tests with Edit Group's notes and with an alert). From its own window it leaves them as they were. That window inherits no environment from the app's views, so the sheet is passed what it needs.
  - **While an import is being saved,** an opened backup waits. It shows once the sheet has closed: right after a success, which closes the sheet, or after the owner has closed a failure or stale notice. Of several, the last shows.
  - **The opened file is never changed or deleted, with one exception (coordinator decision, 12/23/2026).** The app keeps the newest five safety backups (Decision 8), and opening one doesn't protect it. Any replace saves a sixth, so the oldest ages out even while its preview was the last thing open, and whether or not it was ever imported: preview the oldest, choose another file instead, replace with that, and the oldest is gone.
- **Export.** `fileExporter` with a `Transferable` `BackupFile` (a `FileRepresentation` of the written file), and a `ShareLink` of the same item.

### Decision 12: Change 4 owns the Import And Export screen; change 5 adds one row

The UX design puts every file action on one screen. This change builds it with three sections: Backup, ManaBox, and For The Recognition Lab. The last section's rows come from `LabExportRows.swift`, which this change creates with one row, Export Usage Log (it calls change 1's `UsageLogSection.export(_:model:)`, which removes earlier export files, writes the file, and records `export_done` with kind `usage_events` through `AppModel.record(_:)`; the row opens the share sheet only on a written file and shows "The usage log could not be exported." otherwise, as Settings' own row does). Change 5 adds its Export Scan Records row to that file and nothing else on the screen.

`LabExportRows.swift` is in this change's write set under `exclude` and `shared`, so change 5 can share it. Change 5 edits it only after this change has merged into `main`; if change 5 is otherwise ready first, its row waits.

The screen opens from a "Data" section that this change adds to `SettingsView.swift` (before About), and from an "Import And Export" item in the Collection toolbar's menu (`Collection/CollectionView.swift`). The empty Collection's message gains imports: "Add cards from Search, or import a backup or a ManaBox export." (`CollectionEmptyState.swift`, shared with changes 3 and 5; change 5 adds scanning to the same sentence). Under its filled "Search Cards" button, the empty Collection gains an outlined "Import Cards" button with the icon `square.and.arrow.down`, which opens the same screen as the menu item (Owner Approval, Screens).

### Coordination: The Collection Toolbar

`shorten-ios-add-labels` settles the Collection toolbar (`Collection/CollectionView.swift`) that this change adds its "Import And Export" item to (Decision 12):

- The trailing side stays Filters and Add, each its own button. This change adds no trailing item.
- "Import And Export" goes in the leading menu, in its own section below the Sort picker.
- This change shows the leading menu whenever the collection is loaded, empty included, with the Sort picker only when there are copies. Today the menu hides on an empty collection, where importing matters most.
- The menu keeps its name "Sort" and icon `arrow.up.arrow.down` while there are copies. On an empty collection it is named "Import And Export", with the icon `square.and.arrow.down`, because it then holds nothing to sort by.
- The item pushes the Import And Export screen on the Collection tab's own navigation stack, as Settings pushes it on its own.

### Decision 13: No migration

Nothing this change keeps needs a table: previews live in memory, safety backups are files, events go to `events.sqlite`, and the followed account is one row, key `backup_account`, in the `app_state` table that change 1's migration `0002_app_state` made. Block `0020`–`0029` stays reserved and unused.

### Decision 14: Events are recorded by the app target

Following change 1, `GrimoirePortability` returns results and the app target records every event through `AppModel.record(_:)`, never `EventLog.record(_:)`, so change 1's `usageLogRevision` counts them. This change adds "Portability Usage Events" (its own requirement, per the program's amendments) with five events in `PortabilityEvents.swift`, and records two events other changes defined:

- change 1's `export_done` with kind `backup`, when a backup file is written and offered;
- change 3's `copy_added` with source `import`, once per committed ManaBox import, with the total count, the first importable row's finish and condition, and `finish_fell_back` false (change 3's Event Table note).

A backup import records no `copy_added`, `copy_edited`, or `copy_deleted`: a restore is not an add or edit, and 100,000 events would push the rest of the log out of the 50,000-event cap. `import_done` carries its counts.

### Decision 15: One build branch, groups in order, claimed after changes 1 to 3 archive

The change is built on `change/add-ios-collection-portability/a`, groups 2 to 11 in order, each reviewed at its tier before the next, except that tasks 7.1 and 7.2 come before group 6, which previews the ManaBox cases (task 6.2), and that group 6 is built on `change/add-ios-collection-portability/b` until the owner approves its merge. It is claimed only after `add-ios-app-foundation`, `add-collection-backup-format`, and `add-ios-catalog-and-collection` have archived, as change 3 waits for change 1 (its Decision 1): change 1 owns `src/ios/**` while it builds, change 2's fixtures and spec must be on `main`, and change 3 owns `GrimoireCollection`, `src/ios/Grimoire/Collection/**`, the overlay, and the case table while it builds.

When it claims, it owns only its own subpaths, listed one by one in `write-set.json`, so change 5 can build alongside:

- **In `GrimoirePortability`:** `Sources/GrimoirePortability/` folders `Text/`, `JSON/`, `Backup/`, `ManaBox/`, `Catalog/`, and `Service/`, and `Tests/GrimoirePortabilityTests/` folders of the same names plus `Support/`. Change 5 owns the `ScanRecords/` folders beside them. The package's `Package.swift` and the shell file `Sources/GrimoirePortability/GrimoirePortability.swift` are shared, because both changes may need to touch them.
- **Shared with change 5:** `Package.swift`, `GrimoirePortability.swift`, `project.pbxproj` (this change adds the app target's `INFOPLIST_FILE`), `Settings/SettingsView.swift`, `Collection/CollectionEmptyState.swift` and `GrimoireUITests/CollectionTests.swift` (which asserts its sentence), `Portability/LabExportRows.swift`, and `README.md`.
- **Shared with archived changes only:** `GrimoireData`'s `Copy.swift` and its `CopyTests.swift` (Decision 17), `GrimoireApp.swift` (change 1's; one modifier here; change 5 does not edit it), `Collection/CollectionView.swift` (change 3's toolbar), change 3's `Overlay/EffectiveCatalog.swift` (the override rule factored into one internal function, Decision 1), the three web test files, and the docs.

Whichever of changes 4 and 5 merges second merges `main` first.

### Decision 16: The phone follows at most one account

Change 2's Revision 4, which the Repository Owner approved on 12/17/2026 after this plan, put an account marker in every web backup, so that one account's copy ids are never used in another. The phone has no account, so it follows the marker of a web account. Change 2's "Account Marker Contract For Change 4" sets the rules, and this change makes them normative for the phone in "Phone Backup Account Binding":

| Item | Rule |
| --- | --- |
| Followed marker | at most one, in `app_state` under `backup_account`, lowercase; no row means the phone follows none |
| Account match | `same`: the file's marker equals the followed one, or the phone follows none and the file has a marker. `none`: the file has no marker. `other`: the file has a marker and the phone follows a different one |
| Merge | `same` and `none`: by id (Decision 7). `other`: every valid row is `create`, with no restored copy id in the plan, inserted under a fresh random version 4 id chosen at the apply; it never raises `same_time_differs` or `print_link_removed` |
| Replace | by id, whatever the marker |
| After a committed merge | a phone that followed none follows the file's marker, if it has one and the merge created or updated a copy; otherwise nothing changes |
| After a committed replace | the phone follows the file's marker, or none when the file has none, even when no copy changed |
| Export and safety backup | carry the followed marker, or null; the safety backup's is the one before the apply |

- **The plan carries it.** `BackupPlan` holds the marker it was planned against (`boundAccount`), the match, and the change an apply would make (`accountChange`: `keeps`, `binds`, `moves`, or `unbinds`). So the preview states exactly what the apply does, and a marker changed in between is stale (Decision 6). A merge that creates and updates nothing plans `keeps`, and applying it writes nothing.
- **Fresh ids are not in the plan,** because the rebuilt plan must equal the previewed one. A row to be inserted under a fresh id has `restoredCopyID` nil; its `written` copy holds the file's id only as a placeholder, which the apply must replace.
- **The preview says so before anything is written** (Screens): when an apply starts, moves, or stops following an account, and when a merge adds every copy as new. The replace confirmation says a move or a stop again. A merge of another account's file asks first, as the web does by the owner's 12/17/2026 direction that the person importing picks whether to take another account's copies.
- **No no-account choice.** The web's "match by ID" or "add as new" choice stays web-only; a file with no marker keeps its ids here.

**Alternatives considered.** Leaving `account` null on every phone export: a phone holding copies restored from the web would write that account's ids without saying whose they are, and merging a second account's file would mix ids. Rebinding on merge: one stray merge would move the phone's whole collection to another account.

### Decision 17: `Timestamp` uses the proleptic Gregorian calendar

Format version 1's Timestamp is proleptic Gregorian. Change 1's `Timestamp` (in `Copy.swift`) goes through Foundation's Gregorian calendar, which switches to Julian dates before 10/15/1582: measured on 12/23/2026, it accepts `1500-02-29`, which the format refuses, and cannot represent `1582-10-05` to `1582-10-14`, which the format allows; `Calendar(identifier: .iso8601)` does the same. This change rewrites `Timestamp.date(from:)` and `string(from:)` with integer day arithmetic and no `Calendar`. A date outside years 0001 to 9999, which no text gives, prints as the nearest end of that range, so `string(from:)` always gives text `date(from:)` reads. Text for every date from 10/15/1582 to 12/31/9999 is unchanged, no stored text changes, and `Copy` can then hold every timestamp the format allows. It also takes `Calendar` out of 200,000 parses in a large restore.

**Alternative considered.** A second timestamp parser in `GrimoirePortability`: `Copy` holds `Date`s and its record reads and writes them through `Timestamp`, so the two would still disagree in the database.

### Decision 18: A form left open under an import never undoes it

An opened backup leaves any open form as it was (Decision 11), so an import can change a group while its Edit Group form is open. The form compares its values with the group as it is at Save, so a form opened on 4 copies, left at 4, and saved after a merge brought the group to 14 sets the count to 4 and deletes the 10 imported copies. A merge has no safety backup. An untouched note, condition, or finish that the import changed goes back to its old value the same way, in Edit Copy too. (Found by the whole-change review, 12/23/2026.)

- **Only what the owner changed is sent.** Edit Group and Edit Copy keep the group they opened with and compare the form with that, not with the live group.
- **Every change to a group names the copies and the print it was shown for.** `updateGroup`, `updateCopy`, and `deleteGroup` take `expecting: ShownCopies? = nil`, a value of the copy ids and the print id as stored on the copies (`catalogPrintID`), never the id of the print the catalog resolved, which an unresolved link does not have. Inside the write transaction, before any write, the copies about to change must be exactly those ids, and the addressed copy must have that print; otherwise the call throws `CollectionError.groupChanged` and writes nothing. Edit Group and Choose Printing pass the group their sheet opened with, Edit Copy its one copy and that copy's print, and the Delete Group confirmation the group it was shown for; its title counts those copies too. Delete Copy names one copy and deletes only that.
- **A refused save keeps the form open** with a toast (Messages). The form then takes the group as it is now, read again by a copy it edits: for Edit Copy that is `group(containing:)` of its own copy, since an import can move that copy away from the group on the screen. Fields the owner did not touch and Copies show its values, everything else keeps what was typed, and the next Save compares with this group. A printing the owner chose stays chosen. A finish that the form's printing does not offer is cleared, with the notice the form already has for that, naming the finish that was cleared, so Save waits for a finish. A save refused because the print does not offer a finish the owner left alone, which an import can cause without changing the copies or the print, is answered the same way.
- **A refused Choose Printing** closes its sheet, and **a refused delete** its alert, each with a toast on the group screen.
- **When the group, or Edit Copy's copy, is no longer in the collection,** nothing can be saved: the form, sheet, or confirmation closes with a toast that outlives the group screen, which closes too when no copy it showed is left.

The print is part of the check because an import can link the addressed copy to a print whose group the owner already has: Choose Printing would then change that whole group, copies that were never on its screen (found by the plan's review).

**Alternatives considered.** Comparing only the count misses a replace that swaps copies one for one. Checking in the form before the call leaves a gap between the check and the write. Closing forms when a backup is opened loses what was typed, which Decision 11 exists to prevent.

### Plan Approval

The owner approved the plan on 12/8/2026 and answered Open Questions 1 and 2 (Owner Approval). Revision 1 (12/23/2026) brings it up to date with changes 1 to 3 as built; the Review Record lists what changed.

Decided by the coordinator on 12/8/2026, with the defaults the draft proposed:

- **Safety backups kept:** the newest 5 (Decision 8).
- **Replace confirmation:** always shown, because it also names the safety backup, though the web confirms only when copies will be deleted (Global Constraints, Screens).
- **Opening a backup from Files or AirDrop** opens the Import Backup preview straight away, with nothing imported (Decision 11).
- **The web's ManaBox fixtures move** to `src/contracts/manabox-csv/v1/`, and the web side gains the .NET text-rules test, in this phone change, with no web behavior change (Decision 10).

## Global Constraints

### Limits

| Limit | Backup | ManaBox CSV |
| --- | --- | --- |
| File size | 67,108,864 bytes (64 MiB), `file_too_large` | 2,097,152 bytes (2 MiB), `file_too_large` |
| Rows | 100,000 copies, `too_many_copies` | 10,000 data records, `too_many_rows` |
| Copies added | no limit beyond rows | 25,000, `import_too_large` |
| Quantity per row | not applicable | 1 to 5,000, else `invalid_quantity` |
| Text members | 255 code points after trimming and upper-casing | as the web |
| Size checked | before reading the file into memory | before reading the file into memory |
| Safety backups kept | the newest 5 | not applicable |
| Progress updates | at most every 500 items | at most every 500 items |
| Catalog read chunk | 500 print ids per query | 500 print ids per query |
| Export write chunk | 1,000 copies per write | not applicable |

### Performance Budgets

Measured on the simulator in task 6.7 and on the owner's iPhone in task 12.2; a breach is a material finding.

| Operation | Budget |
| --- | --- |
| Export 100,000 copies | 10 s |
| Preview a 100,000-copy backup (merge or replace) | 15 s |
| Apply a 100,000-copy replace, safety backup included | 60 s |
| Preview a 10,000-row ManaBox CSV | 5 s |
| Peak memory during a 100,000-copy apply | 600 MB above the app's idle footprint |

### Backup File-Level Codes On The Phone

Change 2's order without `catalog_not_synced`: `file_too_large`, `invalid_encoding`, `malformed_json`, `unsupported_format`, `newer_version`, `unsupported_version`, `invalid_document`, `too_many_copies`, `duplicate_copy_id` (ids equal ignoring case, whatever the file's account), then `no_importable_copies` (merge) or `row_errors_block_replace` (replace).

### Backup Row Warnings On The Phone

In order: `print_not_in_catalog` (copy keeps the id as read, and the row's name, set code, and collector number), `identity_from_catalog`, `finish_not_offered`, `future_timestamp`, `same_time_differs`, `print_link_removed`.

### ManaBox File-Level Codes On The Phone

The web's order without `catalog_not_synced`: `file_too_large`, `invalid_encoding`, `malformed_csv`, `unsupported_csv_header`, `too_many_rows`, `empty_import`, `import_too_large`, `no_importable_rows`.

### Paths

| Path | Holds |
| --- | --- |
| `src/ios/Packages/GrimoirePortability/Sources/GrimoirePortability/` | `Text/`, `JSON/`, `Backup/`, `ManaBox/`, `Catalog/`, `Service/` (change 5 owns `ScanRecords/`) |
| `src/ios/Packages/GrimoirePortability/Tests/GrimoirePortabilityTests/` | the package tests in `Text/`, `JSON/`, `Backup/`, `ManaBox/`, `Catalog/`, `Service/`, and `Support/` |
| `src/ios/Packages/GrimoireData/Sources/GrimoireData/Overlay/EffectiveCatalog+Transaction.swift` | the synchronous effective-print read (Decision 1), with its test in `Tests/GrimoireDataTests/Overlay/EffectiveCatalogTransactionTests.swift` |
| `src/ios/Packages/GrimoireEvents/Sources/GrimoireEvents/PortabilityEvents.swift` | this change's five events |
| `src/ios/Grimoire/Portability/` | the screens, `PortabilityModel.swift`, `BackupFile.swift`, `UTType+Grimoire.swift`, `PortabilityStrings.swift`, `PortabilityFileOpening.swift`, `LabExportRows.swift` |
| `src/ios/GrimoireTests/Portability/` | app unit tests |
| `src/ios/GrimoireUITests/PortabilityUITests.swift` | the UI smoke test |
| `src/ios/Config/Grimoire-Info.plist` | the type and document keys |
| `src/contracts/manabox-csv/v1/` | the shared CSV fixtures and `name-keys.json` |
| `tests/Grimoire.Server.IntegrationTests/Collection/Import/ManaBoxTextRulesTests.cs` | the .NET checks of Decision 3's ManaBox text rules |
| On the phone: `tmp/Exports/` | the last export |
| On the phone: `Documents/Safety Backups/` | safety backups, visible in Files |

### `src/ios/Config/Grimoire-Info.plist`

```xml
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>UTExportedTypeDeclarations</key>
  <array>
    <dict>
      <key>UTTypeIdentifier</key><string>app.grimoire.collection-backup</string>
      <key>UTTypeDescription</key><string>Grimoire Backup</string>
      <key>UTTypeConformsTo</key><array><string>public.json</string></array>
      <key>UTTypeTagSpecification</key>
      <dict>
        <key>public.filename-extension</key><array><string>grimoirebackup</string></array>
        <key>public.mime-type</key><array><string>application/vnd.grimoire.collection-backup+json</string></array>
      </dict>
    </dict>
  </array>
  <key>CFBundleDocumentTypes</key>
  <array>
    <dict>
      <key>CFBundleTypeName</key><string>Grimoire Backup</string>
      <key>CFBundleTypeRole</key><string>Viewer</string>
      <key>LSHandlerRank</key><string>Owner</string>
      <key>LSItemContentTypes</key><array><string>app.grimoire.collection-backup</string></array>
    </dict>
  </array>
  <key>UIFileSharingEnabled</key><true/>
  <key>LSSupportsOpeningDocumentsInPlace</key><true/>
</dict>
</plist>
```

The app target's build settings in `project.pbxproj` gain exactly one key, `INFOPLIST_FILE = Config/Grimoire-Info.plist`, in Debug and Release; `GENERATE_INFOPLIST_FILE` stays on, so change 1's `INFOPLIST_KEY_*` settings still apply. The unit and UI test targets do not get it. `Shared.xcconfig` does not change.

### File Names

| File | Name |
| --- | --- |
| Export | `grimoire-YYYY-MM-DD.grimoirebackup`, the UTC date of `exported_at` (change 2's "Backup File Identity"; the UX design's `grimoire-backup-<date>.json` is superseded) |
| Safety backup | `grimoire-safety-<UTC yyyyMMddTHHmmssZ>.grimoirebackup` |

### Screens

**Import And Export** (navigation title "Import And Export"):

| Section | Rows | Footer |
| --- | --- | --- |
| Backup | "Export Backup", "Import Backup"; after an export, "Share Backup" (`ShareLink`) with the file name as its subtitle | "A backup holds every copy in your collection. Restore it here or on the Grimoire website." |
| ManaBox | "Import ManaBox CSV" | "Adds the cards in a ManaBox collection, binder, or list export. Nothing is changed or removed." |
| For The Recognition Lab | "Export Usage Log" (this change); "Export Scan Records" (change 5) | "Usage events stay on this iPhone unless you export them. They hold no card names or notes." |

When the collection could not be opened (`AppModel.collection` is nil), Export Backup and both import rows are disabled and the Backup footer reads `AppTab.collectionUnavailable`. Otherwise, when the catalog is unavailable, the two import rows are disabled and the Backup footer reads change 1's catalog problem string. While a task runs, its row shows a spinner and the status line under its section; the row keeps its label. During an export the screen's other rows are disabled too, because iOS drops the file exporter when a file picker or a sheet is open as the export ends; and when a backup is opened from outside during an export, the exporter shows once its import sheet is closed.

**Import Backup** (a sheet, title "Import Backup"):

- **Header:** "{source} · Exported {date} · {n} copies", where source is "From the website" (`web`), "From an iPhone" (`ios`), or "From {source}".
- **Account note** (Decision 16), a panel with an outline and a person icon in the `info` color above the Merge and Replace switch (Owner Approval, Screens), only on a complete plan, the first that applies:

  | Plan | Note |
  | --- | --- |
  | Merge, `other` | "This backup is from a different Grimoire account than the one this iPhone follows, so its copies will be added as new copies. Merging it again will add them again." |
  | `binds` | "This iPhone will start following the Grimoire account this backup is from. Its own backups will name that account, and merging a backup from any other account will add those copies as new." |
  | `moves` | "This backup is from a different Grimoire account than the one this iPhone follows. Replacing makes this iPhone follow the backup's account instead." |
  | `unbinds` | "This backup doesn't name a Grimoire account. Replacing makes this iPhone stop following the account it follows now." |

- **Mode:** a segmented control "Merge" | "Replace", Merge selected. Changing it re-plans at once. Captions: Merge "Adds new copies and updates changed ones. Nothing is removed."; Replace "Makes your collection match the backup exactly. Copies not in the backup are deleted."
- **Counts:** "New", "Updated", "Unchanged", "Kept" (caption "Newer on this iPhone"), "Skipped", and, for Replace, "Will Delete". Zero counts are shown.
- **Issues:** one row per issue, "Copy {index + 1}: {message}", errors first, then warnings, each in copy order; the list is lazy and uncapped.
- **Filled action:** Merge "Import {n} Copies" (n = new plus updated); Replace "Replace Collection". When n is 0 in merge, the action is disabled and the caption reads "Everything in this backup is already in your collection."
- **Replace confirmation** (always shown for replace): title "Replace Your Collection?"; message "{d} copies not in the backup will be deleted and {u} will be changed to match it. A backup of your current collection is saved first, in Files › On My iPhone › Grimoire › Safety Backups."; buttons "Replace Collection" (destructive) and "Cancel". For `moves` the message gains " This iPhone will then follow the backup's Grimoire account.", and for `unbinds` " This iPhone will then follow no Grimoire account."
- **Another account's confirmation** (a merge whose match is `other`, with a copy to add): title "Add Copies From Another Account?"; message "{n} copies will be added as new copies, and merging this backup again will add them again."; buttons "Add {n} Copies" and "Cancel". Cancel writes nothing and keeps the preview.
- **Cancel** in the toolbar closes the sheet and records `import_cancelled`. While an import is being saved, Cancel is disabled and the sheet cannot be swiped away, so the app never cancels an apply.

**Import ManaBox CSV** (a sheet, title "Import ManaBox CSV"):

- **Counts:** "Rows Read", "Rows To Import", "Rows Skipped", "Copies To Add", "Groups".
- **Filter:** a segmented control "All" | "Skipped" | "Warnings".
- **Rows:** "Line {n}: {name} · {SET} #{number} · {Finish} · {Condition} ×{copies}" for an importable row; a skipped row shows "Line {n}: {source name}". Each issue reads "Line {n}: {message}".
- **Filled action:** "Import {n} Copies" (n = copies to add), disabled when the preview is incomplete.

### Messages

**Backup problem panels.** Each shows a title, change 2's message for the code as its body, and one action, "Choose Another File".

| Codes | Title |
| --- | --- |
| `invalid_encoding`, `unsupported_format` | Not A Grimoire Backup |
| `newer_version` | Backup From A Newer Version |
| `malformed_json`, `unsupported_version`, `invalid_document`, `duplicate_copy_id` | Backup Is Damaged |
| `file_too_large`, `too_many_copies` | Backup Is Too Large |
| `no_importable_copies` | Nothing To Import |

`row_errors_block_replace` is not a panel: Replace shows change 2's message above the counts and disables the action.

**Backup row messages:** change 2's messages verbatim (its design's Row Errors and Row Warnings tables), held as constants in `Backup/BackupMessages.swift`, with one phone wording:

| Code | Phone Message |
| --- | --- |
| `print_not_in_catalog` | This print isn't in this iPhone's card catalog. The copy keeps its print and has no price here. |

Change 2's wording ("The copy is restored without a print") describes the web's outcome, which the phone does not have (Decision 7). Every other code uses change 2's text, so the web and the phone show the same sentence for the same problem.

**ManaBox messages:** the web's, verbatim, from `src/contracts/manabox-csv/v1/messages.json`; a row issue reads "Line {n}: {message}". An issue that has details shows them after its message, in the web's words (`importIssueDetails` in `src/frontend/src/features/collection/presentation.ts`), such as "Missing columns: …". A file-level problem shows the panel title "This File Can't Be Imported", the message, and "Choose Another File". A skipped row's name comes from the file, so line breaks, control characters, and bidirectional controls in it show as spaces, on at most three lines.

**Results and failures:**

| When | Text |
| --- | --- |
| Export written | Toast "Exported {n} copies.", once the system's file exporter, which covers a toast, has closed |
| Export failed, or the system's file exporter could not save the file | Panel "Couldn't Export Your Collection", body "The backup file could not be written.", action "Try Again", plus "Details" |
| Merge applied | Toast "Backup merged: {created} added, {updated} updated." |
| Replace applied | Toast "Collection replaced: {created} added, {updated} updated, {deleted} deleted." |
| CSV applied | Toast "Imported {n} copies." |
| Stale, backup | The new preview replaces the old, with the notice "Your collection or its card details changed since the preview. Check the new preview, then import again." |
| Stale, ManaBox | The new preview replaces the old, with the notice "Card details were updated since the preview. Check the new preview, then import again.", because a catalog refresh causes it (Risks names one other cause, which no card in the catalog reaches) |
| Edit Group saved after the group's copies or print changed, or after an import gave them a finish the print lacks | Toast "This group changed while you were editing. Check it, then save again."; the form stays open (Decision 18) |
| Edit Copy saved after the copy's print changed, or after an import gave it a finish the print lacks | Toast "This copy changed while you were editing. Check it, then save again."; the form stays open (Decision 18) |
| Choose Printing answered after the group changed | Toast "This group changed, so its printing didn't. Check it, then choose again."; the sheet closes (Decision 18) |
| The group, or the copy that Edit Copy or Delete Copy names, is gone | Toast "{name} is no longer in your collection.", or "This copy is no longer in your collection."; what was open closes (Decision 18) |
| Delete Group confirmed after the group changed | Toast "This group changed, so nothing was deleted. Check it, then delete it again." (Decision 18) |
| Safety backup failed | Panel "Nothing Was Replaced", body "Grimoire couldn't save a backup of your current collection, so it didn't replace anything.", action "Try Again", plus "Details" |
| Write failed | Panel "Nothing Was Imported", body "The import couldn't be saved. Your collection is unchanged.", action "Try Again", plus "Details" |
| Waiting for a file to download | Status line "Downloading the file…" |
| Download failed | Panel "This File Couldn't Be Downloaded", body "Check your internet connection, then try again.", action "Try Again", plus "Details" |
| File unreadable | Panel "This File Couldn't Be Opened", body "Grimoire couldn't read the file. Choose it again, or choose another file.", action "Choose Another File", plus "Details" |
| Preview failed | Panel "Couldn't Prepare the Preview", body "Nothing was imported. Try again.", action "Try Again", plus "Details" |
| Reading a backup | Status line "Reading {done} of {total} copies" |
| Reading a ManaBox file | Status line "Reading the file…" |
| Saving a backup | Status line "Saving {done} of {total} copies", from the tap on; "Saving…" when a replace has no copy to write |
| Saving a ManaBox file | Status line "Saving {n} copies…" |
| Exporting | Status line "Writing {done} of {total} copies" |

Toasts go through change 3's `ToastCenter`, with no action. A count of one takes the singular in every string here ("1 copy", "Import 1 Copy", "1 row", "will be added as a new copy, and merging this backup again will add it again", "Saving 1 copy…"). A ManaBox file's status lines hold no progress count, because its service reports none and a 10,000-row file takes about a second to preview and another to apply (coordinator decision, 12/23/2026). Numbers use grouping separators; dates the medium `en-US` style. SQLite errors and file paths appear only behind "Details" (decision record 0008).

## Interfaces

### Consumed

- **Change 1 (package graph):** `GrimoirePortability` depends on `GrimoireData`, `GrimoireCollection`, and the GRDB product from the start (change 1's Decision 3).
- **Change 1 (`GrimoireData`):** `Copy` and its GRDB record mapping, `Finish`, `Condition`, `Timestamp`, `CatalogStore` (`database`, `catalogPrints(setCode:collectorNumber:)`, `existingPrintIDs(among:)`, `schemaSQL()`, `init(databaseURL:manifestURL:)` for the catalog-backed test), `UserDatabase` (`writer`, `inMemory(migrations:)`, `init(url:migrations:)`, `reconcile(with:)`, which changes no copy).
- **Change 1 (`GrimoireEvents`):** `UsageEvent`, `EventPayload`, `EventToken`, `EventLog.export(to:)`, `ExportDone` (kinds `.backup` and `.usageEvents`), and the `// payload:` comment convention the contract test reads.
- **Change 1 (app):** `AppModel` (its `CatalogStore`, `UserDatabase`, `EventLog`, `CatalogState`, `uiTesting` from `GRIMOIRE_UI_TESTING=1`, and `record(_:)`, the only way app code records an event; this change never calls `EventLog.record(_:)`), `GrimoireApp.swift`, `Settings/SettingsView.swift`, `project.pbxproj` (the app target's build settings), the catalog problem string.
- **Change 2:** the `collection-portability` spec; the design's Format Version 1 (depth 64, escaped duplicate names, exact tokens, ordinal lowercase id order), File-Level Issues, Row Errors, Row Warnings, and Row Actions with their messages, and the collection digest ("Preview Fingerprint And Collection Digest"); `src/contracts/collection-backup/v1/` (`catalog.json`, `cases.json` with `platforms`, `accountMarkers`, `iosBoundBefore`, and `expect.ios` with `boundAfter`, `freshIds`, and `fileIssueDetails`, `valid/`, `invalid/`, `states/` including `escapes.grimoirebackup` and the phone state files `states/<case>.ios.grimoirebackup`, the two `generate` rules).
- **Change 3 (`GrimoireData`):** `EffectiveCatalog` (`prints(ids:)`, `catalog`, and its override rule, which this change factors into one internal function), `EffectivePrint` (`base`, `availableFinishes`), the `catalog_print_overlay` table read only through `EffectiveCatalog`, and `TextCase` generated from `src/contracts/text/case-v1.json`: `lower(_:)` (`TextCaseMapping.Downcase`), `upper(_:)` (`TextCaseMapping.Upcase`), and `upperSimple(_:)` (`Rune.ToUpperInvariant` per scalar, the table's `upper.simple`, the mapping `OrdinalIgnoreCase` compares by), generated into `GrimoireData/Text/`.
- **Change 3 (`GrimoireCollection`):** `CollectionService.addBatch(_:)`, `AddCopiesRequest`, `CopyIdentity.print`, `FinishChoice.exactly`, `CopySource.import`, `CollectionError`.
- **Change 3 (`GrimoireEvents`):** `CopyAdded` with `Source.import`.
- **Change 3 (app):** `AppModel.effectiveCatalog`, `AppModel.collection`, `AppModel.toasts` (`ToastCenter`), `Collection/CollectionView.swift` (toolbar menu), and `Collection/CollectionEmptyState.swift`.

### Produced (`GrimoirePortability`)

```swift
// Text rules shared by both importers (Decision 3).
// Case mappings come from change 3's TextCase (lower, upper, upperSimple).
public enum PortabilityText {
    public static let trimSet: Set<Unicode.Scalar>             // the 25 code points
    public static func trimmed(_ text: String) -> String       // the backup's trim and the ManaBox field trim
    public static func codePointCount(_ text: String) -> Int
    public static func equalsIgnoringCase(_ a: String, _ b: String) -> Bool   // OrdinalIgnoreCase: TextCase.upperSimple per scalar, U+017F to itself
    public static func nameKey(_ text: String) -> String       // DeckImportKeys.Name
    public static func setCodeKey(_ text: String) -> String    // DeckImportKeys.SetCode
    public static func collectorNumberKey(_ text: String) -> String   // DeckImportKeys.CollectorNumber
    public static func isPresent(_ text: String?) -> Bool      // DeckImportKeys.IsPresent
}
public enum CopyID {
    public static func text(_ id: UUID) -> String              // lowercase hyphenated
    public static func ordered(_ ids: some Sequence<UUID>) -> [UUID]   // ordinal order of the lowercase text
}
public enum CollectionDigest {
    public static func digest(_ copies: [Copy]) -> String      // change 2's collection digest, lowercase hex
}

// Catalog facts the importers need (Decision 1).
public struct PrintFacts: Sendable, Equatable {
    public let id: UUID, oracleID: UUID
    public let name: String                    // the print's canonical name
    public let oracleName: String, faceNames: [String]   // the ManaBox name check's keys
    public let setCode: String                 // upper case
    public let collectorNumber: String
    public let finishes: [Finish]              // advertised (effective), nonfoil, foil, etched order; empty when none
}
public protocol PrintCatalog: Sendable {
    // Outside a transaction: catalog plus overlay.
    func prints(ids: Set<UUID>) async throws -> [UUID: PrintFacts]
    func prints(setCodes: Set<String>) async throws -> [PrintFacts]   // every print of each set; codes compared by TextCase.upper; the ManaBox preview asks for ASCII codes only
    // The backup apply (Decision 6): catalog-only facts read before the write transaction,
    // then the overlay applied synchronously through that transaction's Database.
    func basePrints(ids: Set<UUID>) async throws -> [UUID: PrintFacts]
    func applyingOverlay(to base: [UUID: PrintFacts], in db: Database) throws -> [UUID: PrintFacts]   // replaces finishes only
}
public struct EffectivePrintCatalog: PrintCatalog {
    public init(_ catalog: EffectiveCatalog)
    // prints(setCodes:): one SQL read on CatalogStore.database for the sets' prints, Oracle names and
    // face names batched by Oracle id (never one card(id:) per print: 10,000 rows have a 5 s budget),
    // then EffectiveCatalog.prints(ids:) for the effective finishes.
    // prints(ids:) and basePrints: EffectiveCatalog.prints(ids:) (basePrints takes each print's `base`,
    // with the catalog's own availableFinishes), names batched by Oracle id the same way.
    // applyingOverlay: EffectiveCatalog.availableFinishes(base:in:) over those finishes.
}

// Backup format version 1 (change 2).
public enum BackupFormat {
    public static let formatName: String       // "grimoire-collection-backup"
    public static let version: Int             // 1
    public static let maxFileBytes: Int        // 67_108_864
    public static let maxCopies: Int           // 100_000
    public static let maxTextCodePoints: Int   // 255
    public static let fileExtension: String    // "grimoirebackup"
    public static let mediaType: String        // "application/vnd.grimoire.collection-backup+json"
    public static let typeIdentifier: String   // "app.grimoire.collection-backup"
    public static func fileName(exportedAt: Date) -> String
}
public enum BackupMode: String, Sendable, CaseIterable { case merge, replace }
public enum BackupFileIssue: String, Sendable, CaseIterable {
    case fileTooLarge = "file_too_large", invalidEncoding = "invalid_encoding", malformedJSON = "malformed_json",
         unsupportedFormat = "unsupported_format", newerVersion = "newer_version",
         unsupportedVersion = "unsupported_version", invalidDocument = "invalid_document",
         tooManyCopies = "too_many_copies", duplicateCopyID = "duplicate_copy_id",
         noImportableCopies = "no_importable_copies", rowErrorsBlockReplace = "row_errors_block_replace"
}
public enum BackupRowError: String, Sendable, CaseIterable { /* change 2's twelve codes, in order */ }
public enum BackupRowWarning: String, Sendable, CaseIterable {
    case printNotInCatalog = "print_not_in_catalog", identityFromCatalog = "identity_from_catalog",
         finishNotOffered = "finish_not_offered", futureTimestamp = "future_timestamp",
         sameTimeDiffers = "same_time_differs", printLinkRemoved = "print_link_removed"
}
public enum BackupRowAction: String, Sendable { case create, update, unchanged, keptNewer = "kept_newer", skipped }

public struct BackupHeader: Sendable, Equatable {
    public let version: Int, exportedAt: String, source: String, account: UUID?, copyCount: Int   // account nil: the file names none
}
public struct BackupReadRow: Sendable, Equatable {
    public let index: Int, copyID: UUID?
    public let copy: Copy?                     // normalized values as read; nil when the row has an error
    public let error: BackupRowError?
}
public struct BackupDocument: Sendable, Equatable {
    public let header: BackupHeader?           // nil after file issues 1 to 7
    public let fileIssue: BackupFileIssue?     // only issues 1 to 9
    public let fileIssueDetails: [String: String]   // "copyId" for duplicate_copy_id, else empty
    public let copiesRead: Int                 // the length of `copies` once the format check (issue 4) passes and it is an
                                               // array, even after a later file issue; else 0. BackupTotals.copiesRead is this
    public let rows: [BackupReadRow]           // empty after any file issue
}
public enum BackupReader { public static func read(_ data: Data) -> BackupDocument }

public struct BackupRowIssue: Sendable, Equatable { public let warning: BackupRowWarning, details: [String: String] }
public struct BackupPlannedRow: Sendable, Equatable {
    public let index: Int, copyID: UUID?, action: BackupRowAction
    public let restoredCopyID: UUID?           // the row's id; nil when skipped, or inserted under a fresh id (Decision 16)
    public let written: Copy?                  // the values create or update writes; nil otherwise. Its id is only a
                                               // placeholder when restoredCopyID is nil: the apply must replace it
    public let error: BackupRowError?
    public let warnings: [BackupRowIssue]      // in change 2's order
}
public struct BackupTotals: Sendable, Equatable {
    public let copiesRead, copiesToCreate, copiesToUpdate, copiesUnchanged, copiesKeptNewer, copiesSkipped, copiesToDelete: Int
}
public enum BackupAccountMatch: String, Sendable { case same, noAccount = "none", other }
public enum BackupAccountChange: String, Sendable { case keeps, binds, moves, unbinds }
public struct BackupPlan: Sendable, Equatable {
    public let mode: BackupMode, complete: Bool, header: BackupHeader?
    public let boundAccount: UUID?             // the marker the phone followed when this was planned
    public let accountMatch: BackupAccountMatch?     // nil without a header
    public let accountChange: BackupAccountChange    // what the apply does to the followed marker; keeps when incomplete
    public let fileIssue: BackupFileIssue?
    public let fileIssueDetails: [String: String]
    public let rows: [BackupPlannedRow], deletions: [UUID]   // deletions sorted by lowercase text
    public let totals: BackupTotals
}
public enum BackupPlanner {
    /// `prints` holds every print the rows name that the catalog resolves; an id absent from it is
    /// unresolved and kept as written (Decision 7).
    public static func plan(_ document: BackupDocument, mode: BackupMode, boundAccount: UUID?,
                            prints: [UUID: PrintFacts], current: [Copy], now: Date) -> BackupPlan
}
public enum BackupWriter {
    public static func encode(_ copies: [Copy], exportedAt: Date, source: String, account: UUID?) -> Data
    public static func write(_ copies: [Copy], exportedAt: Date, source: String, account: UUID?, to url: URL,
                             progress: (@Sendable (Int) -> Void)?) throws
}

// The ManaBox CSV importer (Decision 9).
public enum ManaBoxLimits { public static let maxFileBytes = 2_097_152, maxRows = 10_000, maxCopies = 25_000, maxQuantity = 5_000 }
public enum ManaBoxFileIssue: String, Sendable, CaseIterable {
    case fileTooLarge = "file_too_large", invalidEncoding = "invalid_encoding", malformedCSV = "malformed_csv",
         unsupportedCSVHeader = "unsupported_csv_header", tooManyRows = "too_many_rows", emptyImport = "empty_import",
         importTooLarge = "import_too_large", noImportableRows = "no_importable_rows"
}
public enum ManaBoxRowError: String, Sendable, CaseIterable { /* the web's eight, in order */ }
public enum ManaBoxRowWarning: String, Sendable, CaseIterable { /* the web's three */ }
public struct ManaBoxIssue: Sendable, Equatable {
    public enum Severity: String, Sendable { case error, warning }
    public let severity: Severity, code: String, line: Int?, message: String, details: [String: String]
}
public struct ManaBoxRow: Sendable, Equatable {
    public enum Status: String, Sendable { case importable, skipped }
    public let line: Int, status: Status, sourceName: String
    public let print: PrintFacts?, finish: Finish?, condition: Condition?, copies: Int?
}
public struct ManaBoxTotals: Sendable, Equatable { public let rowsRead, importableRows, skippedRows, copiesToAdd, groups: Int }
public struct ManaBoxPreview: Sendable, Equatable {
    public let complete: Bool, rows: [ManaBoxRow], issues: [ManaBoxIssue], totals: ManaBoxTotals
}
public enum ManaBoxImporter {
    public static let messages: [String: String]        // equals messages.json
    public static func preview(_ data: Data, catalog: some PrintCatalog) async throws -> ManaBoxPreview
}

// Added to change 3's GrimoireData (Overlay/EffectiveCatalog+Transaction.swift, Decision 1).
extension EffectiveCatalog {
    /// The effective finishes of each print, given the bundled catalog's finishes for it: the
    /// overlay rows for those ids are read through `db` and change 3's override rule applied.
    public func availableFinishes(base: [UUID: [Finish]], in db: Database) throws -> [UUID: [Finish]]
}

// The service (Decisions 5, 6, 8, 9).
public struct PortabilityProgress: Sendable, Equatable {
    public enum Phase: String, Sendable { case reading, saving, exporting }
    public let phase: Phase, done: Int, total: Int
}
public struct ExportInProgressError: Error, Equatable {}   // a second export, or clearExports, while one runs
public struct BackupExport: Sendable, Equatable { public let fileURL: URL, copyCount: Int, exportedAt: Date }
public struct BackupPreview: Sendable, Equatable {
    public let plan: BackupPlan, previewedAt: Date
    public let collectionDigest: String        // CollectionDigest of the copies the plan was built against
}
public struct BackupApplied: Sendable, Equatable {
    public let copiesCreated, copiesUpdated, copiesDeleted, copiesUnchanged, copiesKeptNewer, copiesSkipped: Int
    public let safetyBackupURL: URL?           // replace only
}
public enum BackupApplyOutcome: Sendable, Equatable {
    case applied(BackupApplied), stale(BackupPreview), incomplete(BackupPreview), safetyBackupFailed(String)
}
public struct ManaBoxApplied: Sendable, Equatable { public let copiesAdded: Int, groupsTouched: Int, rowsSkipped: Int }
public enum ManaBoxApplyOutcome: Sendable, Equatable { case applied(ManaBoxApplied), stale(ManaBoxPreview), incomplete(ManaBoxPreview) }

public final class CollectionPortability: Sendable {
    public init(user: UserDatabase, catalog: some PrintCatalog, collection: CollectionService,
                safetyBackupDirectory: URL, exportDirectory: URL,
                now: @escaping @Sendable () -> Date = { Date() },
                newID: @escaping @Sendable () -> UUID = { UUID() })   // fresh ids, version 4 (Decision 16)
    public func exportBackup(progress: (@Sendable (PortabilityProgress) -> Void)?) async throws -> BackupExport   // ExportInProgressError while one runs
    public func previewBackup(_ data: Data, mode: BackupMode,
                              progress: (@Sendable (PortabilityProgress) -> Void)?) async throws -> BackupPreview
    public func applyBackup(_ data: Data, preview: BackupPreview,
                            progress: (@Sendable (PortabilityProgress) -> Void)?) async throws -> BackupApplyOutcome
    public func previewManaBox(_ data: Data) async throws -> ManaBoxPreview
    public func applyManaBox(_ data: Data, preview: ManaBoxPreview) async throws -> ManaBoxApplyOutcome
    public func clearExports() throws   // ExportInProgressError while an export runs
}
```

Names and signatures are fixed; bodies are the builder's. A thrown error means a read or write failed and the collection is as it was; only when the database's commit itself failed might the import still take effect at the next launch (Decision 8 and Risks). `Database` is GRDB's; change 1 already declares the GRDB product as a dependency of the `GrimoirePortability` target (its Decision 3, pinned in all four package manifests by its task 5.2), so this change adds nothing to `Package.swift` for it.

### Produced For Other Changes

- **For change 5:** `src/ios/Grimoire/Portability/LabExportRows.swift`, a `View` whose body is a list of rows; change 5 adds its Export Scan Records row there (Decision 12).
- **For every change with a table that names copy ids** (change 3's undo state, change 5's scan list): a merge can update and a replace can update or delete any copy, as an ordinary edit or delete can. Those tables must already tolerate a copy that changed or no longer exists; this change never touches them.
- **For every reader of `copies`:** after an import, a copy may hold a `catalog_print_id` that neither the bundled catalog nor the overlay resolves. Change 1 and change 3 already treat such a copy as unresolved ("Print Not In This Catalog"); nothing may clear the id.
- **For the program:** `PortabilityText` is the one place on the phone that applies the web's trim set, `OrdinalIgnoreCase`, and `DeckImportKeys` rules; the case mappings stay in change 3's `TextCase`. `EffectiveCatalog.availableFinishes(base:in:)` is available to any later change that must read effective prints inside a write transaction.

### `src/contracts/manabox-csv/v1/`

```
catalog.json          the print facts every case assumes (the backup fixtures' catalog.json shape, plus "oracle_name", "face_names", and "synthetic": true for an invented fixture print, false for a real one)
messages.json         {"<code>": "<message>", …} for every file-level code, row error, and warning, as the web words them
name-keys.json        {"keys": [{"rule": "name" | "set_code" | "collector_number", "input": "…", "key": "…"}, …]}, recorded from DeckImportKeys
cases.json            every case and its expected outcome
*.csv                 the moved files and the new ones
malformed/*.csv       the moved malformed files
```

`cases.json`:

```json
{
  "fixtures": "grimoire-manabox-csv-cases",
  "version": 1,
  "cases": [
    {
      "name": "collection-export",
      "description": "A current ManaBox collection export resolved by Scryfall ID.",
      "platforms": ["web", "ios"],
      "catalog": "catalog.json",
      "file": "collection-export.csv",
      "expect": {
        "complete": true,
        "fileIssue": null,
        "rows": [
          { "line": 2, "status": "importable", "printId": "b14fae63-2e82-49c1-8e62-d84a65f27479", "setCode": "STA", "collectorNumber": "105", "finish": "foil", "condition": "near_mint", "copies": 2 }
        ],
        "issues": [ { "severity": "warning", "code": "attribute_not_recorded", "line": 5, "details": { "attributes": "Signed, Proxy" } } ],
        "totals": { "rowsRead": 5, "importableRows": 5, "skippedRows": 0, "copiesToAdd": 8, "groups": 5 }
      }
    }
  ]
}
```

- `catalog` is `catalog.json`, or `none` for the `catalog-not-synced` case (`web` only).
- `rows[]` gives, for a skipped row, the values the web shows (null where it shows none) and no `printId`.
- `issues[]` lists every issue in the web's order, with `line` null for a file-level issue and `details` exactly as the web sets them.
- `file` may instead be `{"generate": "file-too-large"}` (a valid header and one valid row whose `Name` is padded with trailing spaces to 2,097,153 bytes) or `{"generate": "too-many-rows"}` (a valid header and 10,001 copies of one valid row).
- An `expect.ios` member, when present, replaces the named members of `expect` on the phone. None is needed for the CSV cases today.

The committed case list: every moved file (`collection-export`, `older-export`, `list-export`, `foreign-rows`, `flagged-rows`, `row-errors`, and the four `malformed/` files), plus `invalid-utf8` (the bytes `0xC3 0x28` in a row), `control-character` (a U+0007 in a field), `too-many-copies` (six rows of quantity 5,000), `all-rows-skipped`, `long-s-header`, `non-ascii`, `field-rules`, `repeated-optional-column`, `copies-at-limit`, `bom-crlf-quotes`, the two generated cases, and `catalog-not-synced` (`web`).

### Portability Usage Events

The authority is the `ios-application` requirement "Portability Usage Events"; repeated here for builders:

| Event | Recorded When | Payload |
| --- | --- | --- |
| `import_previewed` | A backup or ManaBox preview is shown, including after a mode change or a stale apply | `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `complete` bool; `item_count` int; `file_issue` token: one of the phone's backup or ManaBox file-level codes, or `none` |
| `import_done` | An import's apply commits | `kind`; `mode`; `created_count` int; `updated_count` int; `deleted_count` int; `skipped_count` int; `safety_backup` bool; `elapsed_ms` int |
| `import_stale` | An apply finds the collection, the followed account, or the catalog changed since its preview and writes nothing | `kind`; `mode` |
| `import_cancelled` | The reader closes a preview without importing | `kind`; `mode`; `complete` bool |
| `import_failed` | An apply's safety backup or write fails and nothing is written, unless the database's commit itself failed (Decision 8) | `kind`; `mode`; `stage` token: `safety_backup`, `write` |

`item_count` is copies read for a backup and rows read for a CSV. ManaBox imports use `mode` `add`.

## Risks / Trade-offs

- **A set code that is not ASCII matches no print by set and number.** The preview asks the catalog only for ASCII codes, because Swift's string sets normalize what they hold and a crafted code of combining marks took minutes. Every set code in the bundled catalog is ASCII; a Scryfall ID still resolves any print.
- **A collection past the import limits cannot be restored or replaced.** Over 100,000 copies, or 64 MiB (about 20,000 copies with the longest emoji notes), the export writes a file every import refuses, as change 2 accepted for the web. A replace then stops at the safety backup's read-back with `safetyBackupFailed` and changes nothing, though the message's advice to try again cannot help. No known collection comes near either limit.
- **An import reported as failed can, rarely, take effect at the next launch.** It takes a `COMMIT` that fails after its transaction reached the `-wal` file, and then an app that ends before the apply has dealt with it (Decision 8), in the same moment, or a disk that refuses even to write over what the `-wal` file holds. A power cut soon after can undo the small commit too, since SQLite does not wait for the disk at each commit in this mode; that is not tested. A replace leaves its safety backup, which brings the old collection back; a merge has none, but it deletes no copy and replaces only older ones; merging another account's file again would then add its copies twice. A ManaBox import runs the same cleanup when its write fails (task 7.3), and importing its file again would likewise add its copies twice. The "Nothing Was Imported" panel would then be wrong.
- **A safety backup kept after a failed commit counts among the 5.** Several such failures in a row leave several backups of one collection, and the next committed replace then deletes older ones for them.
- **A hostile backup can use much memory.** The reader bounds copies, not members: a 64 MiB file whose one copy has millions of unknown members peaked at 944 MB on a Mac, one with 6.9 million top-level members at 1,347 MB, and iOS could end the app while reading it. Nothing has been written by then, and a realistic generated 100,000-copy file took 156 MB.
- **A copy added in the last second of year 9999 cannot be edited.** The format allows `9999-12-31T23:59:59Z`, and change 3's edit asks SQLite for one second later, which has no answer. No real copy has that date; the fix belongs to `GrimoireCollection` and is left for a later change.
- **The phone and the web store an unresolved print differently.** The web stores no print; the phone keeps the id (binding print-link rule). A phone backup carrying such an id restores on the web with `print_not_in_catalog` and no print, which is the web's rule; the phone's own copy keeps its link. The shared case states both outcomes (`expect.ios`).
- **Two importers of one CSV format can drift.** The shared `cases.json` and `messages.json` hold both to the same outcomes; the `collection-portability` requirement makes the fixtures the place every rule change lands.
- **Moving the web's fixtures** touches three web test files and a guide. The move is mechanical, the web's behavior does not change, and `pnpm validate` proves it (task 2.7).
- **The case table is change 3's.** This change depends on its `upper.simple` column through `TextCase.upperSimple`. The .NET `ManaBoxTextRulesTests` fails if the web's `OrdinalIgnoreCase` or field trimming stops matching the table and the trim set.
- **The web's set-and-number match runs `upper()` and `lower()` in PostgreSQL** on the stored values, under the database's collation; the phone applies `TextCase` to them. They agree on the catalog's set codes and collector numbers, which are ASCII letters, digits, and a few symbols such as `★`; the shared cases resolve the same prints on both platforms.
- **Escaping must match `Utf8JsonWriter`.** The goldens decide; change 2's `states/escapes.grimoirebackup` covers every escape class (Decision 4).
- **Memory on a 64 MiB file.** The bytes, the rows, and the plan are in memory at once. The budget is 600 MB above idle, measured in task 6.7 and on the device.
- **The write lock during a large replace.** The safety backup and the writes hold `user.sqlite`'s write lock for seconds; other writes wait, reads continue.
- **A ManaBox apply and a refresh can race.** When the refresh commits between the rebuild and `addBatch`'s read of the prints, the batch fails as a whole and the owner sees a fresh preview. When it commits after that read, while `addBatch` waits to write, the copies are added with the finish the preview showed, exactly as if the import had come just before the refresh. Every add through change 3's path has that window.
- **A card whose name passes 255 characters cannot be imported from a ManaBox file.** `addBatch` refuses it while the preview shows it as importable, so every apply answers `stale` with the same preview. The longest name in the seed catalog has 141 characters.
- **`addBatch` reads each request's whole group back.** One request per row therefore took 333 s for 10,000 rows of one group. The apply joins the rows of a group (Decision 9), so a file makes at most 5 requests for one group and the same file takes 0.6 s. A caller that sent many requests for one group would be slow again; the fix belongs to `GrimoireCollection` and is left for a later change.
- **A backup apply reads the base catalog outside its transaction.** That is safe only because the catalog file is immutable while the app runs (change 1 swaps it at launch). If a later change swapped the catalog while the app runs, it must invalidate held previews.
- **An export can finish behind something opened elsewhere.** The rows of the Import And Export screen are off during an export, but the owner can switch tabs during a slow one and open a sheet there. iOS may then drop the file exporter, and its toast with it. The file is written: Share Backup offers it, and the next export works.
- **Documents is visible in Files.** Safety backups are reachable without the app, which is the point; the owner could also delete them there.
- **Opened copies pile up.** The app never deletes a copy that iOS hands over (its one exception is its own safety backups, Decision 11), so these stay in the app's `Documents/Inbox/` folder, which Files shows, until the owner deletes them.
- **The type identifier's domain** is not owned (change 2's Decision 3).

## Review Focus

- **Unresolved print links survive.** Import keeps the id as read; the planner compares the raw id; the export writes it unchanged; nothing in this change writes `catalog_print_id = NULL` except a row that itself has no print (with `print_link_removed` when it replaces a link).
- **The followed account** (Decision 16): another account's merge never matches, updates, or reuses an id; the placeholder id is never inserted; the marker is written only by a committed apply, after the safety backup, exactly as the preview said; every export and safety backup carries it.
- **Replace deletes only what the preview showed.** The apply compares the collection digest and the rebuilt plan under the write lock, reading the overlay and copies through the transaction's `Database`; a row error blocks replace; deletions are exactly the copies whose ids no row names.
- **The safety backup is the pre-replace state and is verified** (no file issue, no row error, the same account, member-for-member equal) before any write, in a file created exclusively; a failure writes nothing.
- **Every `ios` case of both `cases.json` files passes,** through the pure runners and through the service on a real database; no expected outcome lives in Swift or C#.
- **The strict reader:** duplicate members (escaped names included), depth 64 with an iterative parser, the lexical integer, exact tokens, invalid text in members, lowercase ids, and the order of file-level codes.
- **The text rules** come from change 3's `TextCase` and the fixed trim set, never from Foundation; the ManaBox keys port `DeckImportKeys` exactly, and compares use the simple mapping with U+017F left as is, as `OrdinalIgnoreCase` does.
- **The phone writer's bytes equal the goldens** with `source` `ios`.
- **The CSV port matches the web rule for rule,** including the name check, collector numbers with `#`, case-insensitive compares, and the order of errors; the add goes through `addBatch`.
- **The fixture move changes no web behavior:** the web's PostgreSQL test reads the same outcomes it had, now from data.
- **No event can carry a name, note, or file name;** the payload tokens are closed sets.
- **The write set** names every path the tasks touch, and the claim waits for changes 1 to 3 to archive.

## Open Questions

Owner questions (task 1.3):

1. **Safety backup before merge.** The UX design saves one before replace only; merge never deletes and replaces only strictly older copies. (Default: replace only.)
2. **Documents in Files.** Showing the app's Documents folder in Files makes safety backups reachable without the app, and also lets the owner delete them there. (Default: show it.)

Dependencies, not owner questions:

3. **Change 1's catalog reconcile (dependency, not an owner question).** This change relies on change 1's revised rule that `reconcile(with:)` changes no copy. If that rule were reverted to clearing unresolved links, an imported link would survive only until the next catalog build and then leave in the next phone export, which is the failure the print-link rule prevents. Task 6.5 holds it: an imported unresolved id survives `reconcile(with:)` against a new catalog that also lacks it.
4. **Change 3's `EffectiveCatalog` file (dependency).** This change factors change 3's override rule into one internal function and adds `Overlay/EffectiveCatalog+Transaction.swift`; it assumes change 3's type lives in `GrimoireData/Sources/GrimoireData/Overlay/EffectiveCatalog.swift`. Change 3's task 2 names that file; task 1.4 confirms it on `main`, and a difference goes back to plan review. (Alternative: change 3 adds the synchronous read itself before it archives.)
5. **Change 5's `Package.swift` (dependency).** This change lists the `GrimoirePortability` package's `Package.swift` and shell file as shared; change 5's write set does not yet list them. (Default: change 5 lists them as shared if it edits them.)

## Owner Approval

The Repository Owner approved the plan on 12/8/2026 on the plan approval page (version 2), with no changes.

- **Open Question 1, safety backup before merge:** before replace only. A merge never deletes copies, so it saves no safety backup.
- **Open Question 2, Documents in Files:** yes. The app's Documents folder shows in the Files app.
- The coordinator's decisions recorded under Plan Approval stand (five safety backups kept, a replace always confirmed, backups opened from Files or AirDrop go straight to the preview, the web fixtures move).

### Group 6 (12/23/2026)

Before group 6 merged into the build branch, the Repository Owner picked a direction for each of its four sensitive parts on the page "How Should the iPhone App Import a Backup?" (version 1), and kept every one as built:

- **Replace deletion path:** a replace deletes the copies the backup does not hold.
- **Safety backup:** before a replace only.
- **Followed account:** a merge of another account's backup adds all its copies as new.
- **Kept print links:** a print id the phone's catalog lacks is kept.

The whole change still needs the owner's approval before `main` (tasks.md).

### Screens (12/23/2026)

The Repository Owner picked both from drawings on the page "How Should the Import Screens Look?" (version 1):

- **Account note:** an outlined panel with a person icon, not plain text. The drawing's blue, on the outline and the icon, is the `info` token.
- **Import from an empty collection:** the toolbar menu's icon plus an "Import Cards" button under "Search Cards", not the icon alone.

### Merge Into `main` (12/24/2026)

After the check on their iPhone, the Repository Owner approved in chat the merge into the local `main`, and with it the four sensitive parts as built: a replace deletes the copies the backup does not hold, after asking; a safety backup before a replace only, the newest five kept; the followed account; and kept print links. The approval covers the archive and the removal of this change's local branches, worktrees, and simulator. It does not cover an upload to GitHub or an install over the owner's own app.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/8/2026) | Independent plan reviewer, via the coordinator | Ten material, nine minor. Material: (M1) the write set's `GrimoirePortability/**` clashed with change 5's `ScanRecords/`; (M2) the in-transaction re-plan called `async` catalog reads from a synchronous GRDB write closure; (M3) plan equality misses collection changes that leave the plan equal; (M4) the ManaBox keys used `OrdinalIgnoreCase`-style folding instead of `DeckImportKeys` (Downcase, trim, separator rewrite, ASCII-whitespace collapse), the field trim set was unstated, and no test tied `OrdinalIgnoreCase` to the table; (M5) out of step with change 2: `expect.ios` fallback, depth 64, escaped duplicate names, exact tokens, lowercase id order, and change 2's messages; (M6) "Phone Backup Merge And Replace" lacked the unresolved-print exception; (M8) a loose .NET recording run for escape classes; (M9) web expectations copied from an incomplete C# snapshot, and the PostgreSQL test not a theory over every case; (M10) the safety backup check compared ids only, and the file was not created exclusively. Minor: PrintCatalog's creation task; plist ownership and wording, Bench container, and `INFOPLIST_FILE` leaking into test targets; group 10 tier; the text table requirement's scope; the round trip's seed precondition; security scope on opened files; a relink assumption; `GrimoireApp.swift` wrongly shared with change 5; timestamp checks by text and a file-backed pool for the snapshot test | (M1) owned paths are the six source and seven test folders one by one; `Package.swift` and the shell file are shared; Decision 15 lists them. (M2) `PrintCatalog.basePrints(ids:)` before the transaction and `applyingOverlay(to:in:)` through `db`, backed by `EffectiveCatalog.prints(base:in:)` in a new `Overlay/EffectiveCatalog+Transaction.swift` (Decision 1, Interfaces, tasks 4.1, 6.1 to 6.3, and 7.3). (M3) `BackupPreview.collectionDigest`, change 2's digest, compared under the lock with the plan (Decision 6, spec, task 6.1). (M4) after the coordinator's decision, change 3 owns `case-v1.json`, the generator, and `TextCase`; this change drops its table, generator, and .NET writer, ports `DeckImportKeys` exactly (Decision 3), proves the field trim equals the 25-point set once the parser's refused controls are out, and adds `ManaBoxTextRulesTests.cs` (`OrdinalIgnoreCase` equals the simple mapping for every scalar; trim set; `name-keys.json`); `non-ascii.csv` gains Kelvin, `İ`, and capital-`Σ` rows, with final-sigma keys in `name-keys.json` because the web's seed has no Greek names. (M5) the fallback is gone (tasks 1.4, 4.2, Decision 7, Open Questions); Decision 2 adds depth 64 with an iterative parser, escaped duplicate names, exact tokens, and `CopyID` lowercase ordering; row messages are change 2's verbatim except `print_not_in_catalog`. (M6) spec exception added. (M8) task 5.1 and Decision 4 rely on change 2's `states/escapes.grimoirebackup`. (M9) task 2.3 records every case from a real web run, cross-checked against the snapshot; task 2.5 is a PostgreSQL theory over every `web` case; the stand-in runner is dropped. (M10) verification needs no row error and member-for-member equality; exclusive create with `-2` to `-99` suffixes; pruning parses stamp and suffix. Minors: task 4.1 creates `PrintCatalog` and `PrintFacts`; the plist owns both Boolean keys for every configuration with corrected wording, the app target alone sets `INFOPLIST_FILE` in `project.pbxproj` and task 9.1 checks the test targets; the Bench variant's container is named; group 10 is T2; "Shared Text Case Table" is replaced by "Shared ManaBox Text Rules", limited to reading backup and ManaBox files; task 12.3 states the seed precondition; task 9.3 covers security scope on opened URLs; no relink text remains; Decision 15 no longer says change 5 edits `GrimoireApp.swift`; task 4.3 checks timestamps by text with the proleptic Gregorian calendar; task 5.2 uses a file-backed `DatabasePool`. Coordinator follow-ups: every event goes through change 1's `AppModel.record(_:)` (Decisions 12 and 14, Interfaces, task 10.1); `scripts/ios/text-tables.mjs`, its test, `src/contracts/text/**`, and the .NET table writer left this write set and the tasks for change 3 |
| Plan 2 (12/8/2026) | Same reviewer, via the coordinator | Nine of ten round-1 fixes held; the `name-keys.json` deviation judged sound. Three material: (N1) `OrdinalIgnoreCase` never folds U+017F `ſ` (on .NET 11.0.100 `ToUpperInvariant(ſ)` is `S` on an ICU host, yet `Equals("ſet code", "Set code", OrdinalIgnoreCase)` is false), and some astral scalars from U+16EBB differ by host, so the `ſ` scenario, task 3.1, task 2.6, and the planned `ſ` header row were wrong; (N2) `applyingOverlay` needed `CatalogPrint`, which has no public initializer, and `GrimoireData` has no public synchronous catalog read; (N3) no test ran the ManaBox path on a real catalog. Minor (8): the write variable's name; the deck-supplement sentence; the `ı` set-code row's reasoning; `GRIMOIRE_UI_TESTING` credited to change 3; the CSV byte-order mark; `derivedChain` on the phone; change 5 staleness (sent to change 5); Open Questions 2, 4, 5, and 6 decided by the coordinator | (N1) `equalsIgnoringCase` folds by `TextCase.upperSimple` with U+017F to itself (Decision 3, Interfaces); the spec's scenario now says an `ſ` header does not match; the `ſ` header is its own case, `long-s-header.csv`, expecting `unsupported_csv_header` (Decision 10, task 2.2); task 2.6 asserts the rule against the host's `OrdinalIgnoreCase` with change 3's host-skew tolerance at or above U+0250; task 3.1 expects no match. (N2) the `GrimoireData` method is `EffectiveCatalog.availableFinishes(base: [UUID: [Finish]], in:)`; `applyingOverlay` replaces finishes only (Decision 1, Interfaces, tasks 6.1 and 6.2). (N3) task 6.2 also builds a catalog from the ManaBox `catalog.json` and runs every `ios` ManaBox case through `EffectivePrintCatalog`; task 6.8 and an Acceptance line check the `pnpm ios:catalog` catalog's Oracle and face names against that fixture. Minors: `GRIMOIRE_MANABOX_CONTRACT_WRITE` (tasks 2.1, 2.3, 2.4, 11.1); the supplement sentence is gone and task 2.2 says no seed file changes; the `ı` row is expected to resolve, the recorded run deciding; `GRIMOIRE_UI_TESTING` is change 1's (Context, Interfaces, task 1.4); task 7.1 tests the byte-order mark; task 4.1 ignores `derivedChain`; Plan Approval records the four decisions and Open Questions keeps only the merge safety backup and Documents in Files for the owner |
| Plan 3 (12/8/2026) | Same reviewer, via the coordinator | N1 (probed: no mismatch against `OrdinalIgnoreCase` in invariant mode) and N2 held. One material: task 6.8 and its Acceptance line could never pass, because the ManaBox `catalog.json` must hold synthetic fixture prints (the `row-errors` case's `ambiguous_print` on `LDG` rests on 28 invented `ldg` prints in `catalog.v1.data.sql`) that the bundled seed lacks. Minor (4): `EffectivePrintCatalog` read one card per print, too slow for 10,000 rows; the status lines; the Mac's `OrdinalIgnoreCase` skew is U+A7CE–U+A7D5, not astral; the fixture does hold a synthetic final-sigma name | Each `catalog.json` print carries `synthetic` from the fixture files' header synthetic-anchor lists (Decision 10, Interfaces, task 2.2); task 6.8 checks every non-synthetic print's facts against the bundled catalog and that every synthetic print id is absent from it; the Acceptance line says so; `non-ascii.csv` rows name only non-synthetic prints. Minors: `prints(setCodes:)` is one SQL read on `CatalogStore.database` with names batched by Oracle id, then `prints(ids:)` for finishes; status lines in `proposal.md` and `tasks.md` name rounds 1 to 3; Decision 3 and task 2.6 name U+A7CE–U+A7D5; Decision 10 names the synthetic final-sigma name and why `name-keys.json` covers it |
| Plan 4 (12/8/2026) | Program zoom-out review, via the coordinator | One material, cross-change: change 1's package graph did not allow GRDB in `GrimoirePortability`, so this change's conditional `Package.swift` edit would have failed `package-graph.test.mjs`; change 1 now declares GRDB for that target from the start. Minor (1): Context said the case table runs on the production image's .NET, but change 3 writes it on the host in invariant mode | Interfaces drop the conditional and say change 1 already declares the GRDB product (its Decision 3 and task 5.2), with a package-graph line under Consumed; task 1.4 confirms the declaration instead of deciding an edit. Context says change 3 writes the table on the developer's machine in .NET invariant mode, as production runs without ICU. `Package.swift` stays shared only for change 5's sake |
| Revision 1 (12/23/2026) | The builder's check against `main` at `2bf4e5a1` (task 1.4) | Drift, before the claim: (1) change 2's Revision 4 account marker, whose contract asks this change to adopt it; (2) `cases.json` lost `derivedChain` and gained `accountMarkers`, `iosBoundBefore`, `boundAfter`, `freshIds`, and `fileIssueDetails`; (3) an unpaired surrogate in a member name is `malformed_json`; (4) change 2 added `grimoire-export.csv` and a fingerprint baseline to the ManaBox tests, and moved the import onto a provider pipeline; (5) change 1's `Timestamp` is not proleptic. Changes 1 and 3 otherwise match the Context and Interfaces; `add-ios-card-scanning` still owns only `ScanRecords/` in `GrimoirePortability` | Decision 16 and "Phone Backup Account Binding"; Decisions 2, 4 to 8, 10, 13, and 15, Screens, Interfaces, Review Focus, and tasks follow it; Decision 17; the leading menu's name and icon on an empty collection; singular strings; `Copy.swift` and `CopyTests.swift` shared |
| Round 5 (12/23/2026), on Revision 1 | Independent plan reviewer | (1) After file issues 5 to 7 the reader's result had no header or rows, so five phone cases' `copiesRead` of 1 could not be met; (2) task 4.2 kept a `source` of `"Web"`, which the format refuses; (3) `CollectionTests.swift` asserts the empty-state sentence this change edits, and was not in the write set. Eight minor findings | `BackupDocument.copiesRead`; task 4.2 follows the shared case; `CollectionTests.swift` shared and in task 10.3. Minor findings all taken: the escaped-duplicate example, emptying the export folder at launch (task 9.3), the unavailable collection's state, the Bench's keys, wider `Timestamp` tests and its range rule, group 3 at T3, named sentences in task 11.2, and task 6.3's wording |
| Round 5 confirmation (12/23/2026) | The same reviewer | No further material findings; one wrong issue number, corrected | None |
| Coordination note (12/22/2026) | `shorten-ios-add-labels`, task 1.5; the Repository Owner approved it with that change's plan on 12/17/2026 | None | Added "Coordination: The Collection Toolbar": where Import And Export goes, and the leading menu on an empty collection |
| Export limits and build order (12/23/2026) | The group 7 reviewer (tasks 7.1 and 7.2) | None in this text: the no-cap sentence repeats the web's rule in `collection-portability`, one export at a time and the order of groups 6 and 7 change no product behavior, and the owner's gate on group 6 stands |
| Group 10 implementation (12/23/2026), at `a56a1920` | Independent implementation reviewer, via the coordinator | No further material findings. Minor: (1) no status text at the start of a backup save; (2) a backup that waited for a successful import also waited for an open ManaBox preview; (3) no test for a backup's `skipped_count` or for the mode of an `import_cancelled` during a mode change; (4) an export that ends while something else is on screen may never be offered | All four fixed (Build Record, Group 10 Review) |
| Whole-change review (12/23/2026), at `be045402` | Six independent reviewers, tier T3, via the coordinator: replacing and deleting; web and phone meaning; ManaBox; the app; hostile files and privacy; plan, specs, and documents | One material: saving an Edit Group form that was open during a merge deletes the imported copies. Eleven minor, among them a failed file exporter save that still showed "Exported {n} copies." (raised by two reviewers), ManaBox details that were never shown, and a skipped row's name shown raw | Decision 18, the requirement "Imports And Open Forms", and task group 13; wording in Messages, Risks, and the delta |
| Fix plan (12/23/2026), at `7467c9bf` | The reviewer who found the bug, via the coordinator | One material: Choose Printing passed no copies, so a merge that moved the addressed copy into another group let it change copies never shown. Minor: no outcome for an emptied group; no rule for a finish the new print lacks; the proposal omitted the new files | Decision 18 checks the print as well, covers Choose Printing and Edit Copy, and states both outcomes; the requirement, Messages, 13.1, 13.2, and the proposal follow |
| Fix plan confirmation (12/23/2026), at `41c1f655` | The same reviewer | The first finding is closed. One material: a refused Edit Copy took the values of the group on the screen, which its copy may have left, so every later save was refused too. Minor: use the stored print id; name the cleared finish | Decision 18 and 13.2 say all three |
| Fixes 13.1 and 13.2 (12/24/2026), at `33056a7f` | The reviewer who found the bug, via the coordinator | No further material findings, after 2,880 random rounds against the real services, about 930 with a commit between a save's first read and its write. Minor: no test for that race; the import's result toast replaced when a form's group is gone; Delete Copy's message for a copy that is gone; a note with trailing invisible text counted as edited; an untouched finish the print lacks refused with "Try again" until the form is reopened | Task 13.7 |
| Fixes 13.3 to 13.6 (12/24/2026), at `83fb3073` | Independent implementation reviewer, via the coordinator | No further material findings, the crash fix and the merge included. Minor: two older tests that take the key window did not take turns; Try Again stayed enabled while the usage log was written | Task 13.7 |
| Task 13.7 (12/24/2026), at `b83610d1` | The reviewer who found the bug, via the coordinator | No further material findings, with 2,880 random rounds rerun on the new code. Minor: two Messages rows left out a case | Both rows name it |
| Whole-change review, closed (12/24/2026), at `b83610d1` | The reviewers above, via the coordinator | No further material findings open. Human approval was required (tier T3) and given: Owner Approval, Merge Into `main`. Later commits change only this record, `tasks.md`, and one troubleshooting row in the iOS guide | None |

## Build Record

The builder records here: the task 1.4 confirmations, the web run that recorded the ManaBox expectations (task 2.3), the measured budgets (tasks 6.7 and 12.2), and each acceptance result.

### Task 1.4: Confirmations Before The Claim (12/23/2026)

Checked by reading the code on `main` at `2bf4e5a1`, with changes 1, 2, and 3 archived:

- **Change 1:** `UserDatabase.reconcile(with:)` changes no copy; the `GrimoirePortability` target declares the GRDB product; `AppModel.uiTesting` holds the `GRIMOIRE_UI_TESTING` switch.
- **Change 2:** `cases.json` carries `expect.ios` on both `print_not_in_catalog` cases; their `states/<case>.ios.grimoirebackup` files and `states/escapes.grimoirebackup` exist.
- **Change 3:** `TextCase` has `lower`, `upper`, and `upperSimple`; `src/contracts/text/case-v1.json` has `upper.simple`; `Overlay/EffectiveCatalog.swift`, `addBatch`, `ToastCenter`, `CollectionView.swift`, and `CollectionEmptyState.swift` exist.
- **Change 5:** `add-ios-card-scanning` owns only the `ScanRecords/` folders of `GrimoirePortability`.

The differences found, mainly change 2's account marker, went back to plan review as Revision 1 (Review Record), and task 1.1 was rerun.

### Task 2.3: The Web Run That Recorded The ManaBox Outcomes (12/23/2026)

**The run.** Every `web` case of `src/contracts/manabox-csv/v1/cases.json` (19) was previewed through `CollectionImportPipeline`, `ManaBoxCsvImportProvider`, and the production `CatalogPrintLookup`, against PostgreSQL 16 holding the catalog fixture and the deck supplement. No outcome was typed by hand. The database is the test suite's own disposable container, the one `pnpm validate` also uses for these tests, not the `grimoire-validate` Compose stack. Before the run, all 19 cases failed for want of an `expect` member. The command:

```bash
GRIMOIRE_MANABOX_CONTRACT_WRITE=1 dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-class Grimoire.Server.IntegrationTests.Collection.Import.CollectionImportFixturePostgreSqlTests
```

24 of 24 passed: the 19 cases and the 5 existing facts, the C# snapshot and the fingerprint baseline included. The same command without the variable then passed 24 of 24, and again with `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true` (production's mode), with the file unchanged.

**The cross-check.** A script compared `cases.json` with the C# snapshot and baseline while both were still in the test. All 39 snapshot entries of the five snapshot files match (lines, statuses, set codes, collector numbers, finishes, conditions, copy counts, issue codes, and completeness), and so do the completeness, five totals, and issue lines and codes of all ten baseline files. No mismatch.

**The review.** Every row, issue, detail, and total was read against the CSV row that caused it and the rules of Decisions 3 and 9. All are as the rules say. Every `non-ascii` row does what Decision 10 expects: the dotless `ı` set code, the Kelvin sign, `Fire  /  Ice`, and `##225` resolve; `İ`, capital `Σ`, `Fire/Ice`, and U+3000 between spaces are `print_name_mismatch`; `FOİL` is `invalid_finish`. `long-s-header` is `unsupported_csv_header` with `Set code` missing.

**What the format leaves open, settled by the run:**

- A row's `setCode` and `collectorNumber` are its resolved print's, null when it did not resolve, as the C# snapshot had them. A `finish_unavailable` row therefore shows both, and no `printId`.
- Line 5 of `collection-export` is signed and a proxy, so its detail is `Signed, Proxy`; the Interfaces example, which showed only `Signed`, is corrected.
- `catalog-not-synced` runs with a stand-in readiness answer of `not_ready`, as the other catalog tests do, because the test database's catalog is loaded.
- The seed holds 18 `LDG` prints; Decision 10 said 28 and is corrected. `catalog.json` has all 18, the four numbered `7` that make line 7 of `row-errors` ambiguous among them, beside the real prints (seven at this run, eight after the next).

### Task 2.3: Four More Cases After Group 2's Review (12/23/2026)

The group's independent review mutated a port of the importer and found ten import rules no case witnessed. `field-rules` (28 rows), `repeated-optional-column` (2), `copies-at-limit` (6), and `bom-crlf-quotes` (7) now do, with other rules found by going through the branches of the parser, CSV reader, header, field mapping, resolver, and preview builder. `cases.json` holds 23 cases, and `catalog.json` gains one real print, `SLD` `IFIYW-2`.

**The run.** Before recording, exactly the four new cases failed for want of an `expect`. The command of the first run then recorded them, 25 of 25 passing: the 23 cases, the fingerprints, and `CatalogJsonMatchesTheSeed`. The 19 earlier outcomes did not change. The whole import test namespace then passed without the variable, 224 of 224, and again in invariant mode, with every fixture unchanged.

**The review.** Every new row, issue, detail, and total was read against its CSV row and the web's code, and all follow the rules. Two outcomes a port could easily miss: a matching `Scryfall ID` applies no name check, and a CRLF inside a quoted field shows as one line feed, because the web normalizes line ends before it reads the CSV.

**Left to C# or Swift tests:**

- The exact 2 MiB and 10,000-row limits: each needs another generated file, the second with 10,000 expected rows.
- The order of file-level problems when a file has two, a file with no record at all, a header that both lacks and repeats columns, and each refused control character but U+0007: each needs its own file. Task 7.1 covers the control characters.
- `ambiguous_print` coming before the name check: only synthetic prints share a set code and collector number.
- The name check reading the Oracle and face names and not the print's own: no seeded print's name differs from its Oracle name.
- The order of several matches, and the skipped lookup for a blank set code or collector number: neither changes an outcome.

### Task 2.4: The Recorded Key Vectors (12/23/2026)

`name-keys.json` holds 19 vectors: Decision 10's inputs for the name rule, and the ones that apply for the set code and collector number rules. The same variable wrote the keys from `DeckImportKeys` through `ManaBoxContractTests`, which had failed without them and passes with them, in invariant mode too. Each key was read against Decision 3: a capital `Σ` at the end gives `σ` and a written `ς` stays; `İ` gives `i` and U+0307 in lower case and stays in upper case; the Kelvin sign gives `k` in lower case and stays in upper case; `ß` stays in lower case and gives `SS` in upper case; U+3000 on each side of `//` is rewritten to plain spaces; `A///B` is only lower-cased; `Lightning`, a space, a tab, two spaces, `Bolt` gives `lightning bolt`; the 25 trim characters go from both ends; and leading `#` characters go after the trim.

### Task 2.6: The Text Rules On This Host (12/23/2026)

`ManaBoxTextRulesTests` was run first with a deliberately wrong rule in each of its four tests, and all four failed. With the right rules all four pass. On the Mac's ICU, three scalars are tolerated: U+A7CF, U+A7D3, and U+A7D5. In invariant mode, none is.

**U+019B on an older ICU (plan correction).** The table maps U+019B to U+A7DC, which Unicode 16 added. `fix-text-case-unicode-16-skew` (12/17/2026, after this plan was approved) found that CI's `ubuntu-24.04` ICU lacks that mapping, and made change 3's table test tolerate it. Task 2.6 and the spec delta tolerated nothing below U+0250, so this test would have failed there. They now carry the tolerance that "Web Text Case Table For The Phone" already states, in that one direction, as do Decision 3 and the test. No host with an older ICU has run it; `OnlyKnownHostSkewIsTolerated` checks the rule itself.

### Group 2 Review (12/23/2026)

An independent reviewer (T2) ported the web's import rules to a scratch script and checked every recorded outcome against it.

- **Round 1:** one material finding. Ten import rules could be broken without failing a shared case. Fixed with `field-rules`, `repeated-optional-column`, `copies-at-limit`, and `bom-crlf-quotes`. Five minor findings, all fixed.
- **Round 2:** one material finding. No case or key vector held the ASCII whitespace collapse. Fixed with the `Lightning Bolt` vector. Also added: a skipped row in `too-many-copies`, which pins the file issue ahead of row issues, and the file-level tests that only Swift can hold (task 7.2).
- **Close:** the reviewer had no further material findings once those two were in. Both were then recorded from the web, with the predicted outcomes.

### Group 2 Validation (12/23/2026)

- **`pnpm validate` on the reviewed group (`1ec25a5e`):** exit 0. Every lane passed: 8,079 .NET tests with 12 explicit tests not run, the browser lane, and the stack lane.
This run came before the review fixes above; the coordinator runs the gate again after the re-review.

- **`pnpm validate`, first run (`e04bd4fc`):** exit 1, because of the browser lane. Format, `frontend:check`, the build, the .NET lane (8,070 passed, 0 failed, 12 explicit tests not run), and the stack lane passed. The browser lane had 1,002 passed, 13 skipped, and 9 failed by timeout, in the accessibility matrix, decks, external identities, and glossary specs, while the machine's load average was near 100 on 14 CPUs. This group changes no frontend file. Those tests rerun on their own passed, 26 of 26 with their theme variants.
- **Other checks:** `pnpm test:scripts` (966 of 966), `pnpm run check:docs`, and `pnpm check:naming` pass. `git grep tests/Fixtures/collection/manabox -- docs src tests` finds nothing.
- **Not run here:** `pnpm ios:test`, which the coordinator runs for this group.

### Group 3 (12/23/2026)

- **Checks:** `swift test` passes in `GrimoireData` (267), `GrimoireCollection` (108), and `GrimoirePortability` (51); `pnpm test:scripts` passes (966).
- **Speed, release build on a Mac:** 200,000 timestamps parse in 0.02 s (0.84 to 0.94 s before Decision 17); a 100,000-copy file of 31 MB reads in 0.28 to 0.37 s; the digest of 100,000 copies takes 0.34 s.
- **Review (T3), an independent reviewer:** one material finding, in text only: the Export requirement promised the web's exact escaping, and unassigned code points differ (Decision 4, corrected). Minor findings taken: Decision 4's claim about the golden, missing escape and copy-limit tests, and two risks recorded. The reader agreed with .NET's `JsonDocument` and a strict Python oracle on 239,103 mutated inputs; the text rules with the web's `DeckImportKeys` on 200,000 strings; the escaping with .NET on every scalar but the 1,398; and `Timestamp` round-trips every day from year 1 to 9999.
- **`pnpm ios:test` (`587b81cb`):** 741 of 742 passed. The failure is `AddCardsScrollTests.aPlainFormJumpsToItsField`, a control test this change does not touch, whose own setup scroll stops 40 points short in full runs. It failed the same way in the full run before any Swift change here (group 2's commits), and passed in three partial runs. Its cause is not known; a separate change is proposed.

### Group 4 (12/23/2026)

- **Cases:** all 70 `ios` cases of the backup `cases.json` (76 in all) pass, with the count asserted and unknown members refused.
- **Checks:** `swift test` passes in `GrimoirePortability` (126) and `GrimoireData` (267); `pnpm test:scripts` passes (966).
- **Speed, release build on a loaded Mac:** a 100,000-copy file of 34 MB reads in 0.8 to 1.6 s and plans in 0.16 to 0.36 s.
- **A resolved print's facts** (name, set code, collector number) are normalized as `Copy` stores them before they are compared and planned, so a planned copy is stored exactly as planned.

### Group 5 (12/23/2026)

- **Goldens:** the writer reproduces all 37 `states/` files: 35 web files with only `source` changed, and 2 `.ios` files as they stand.
- **Checks:** `swift test` passes in `GrimoirePortability` (153); `pnpm test:scripts` passes (966).
- **Speed and memory, release build on a loaded Mac:** exporting 100,000 copies (32 MB) takes 0.31 to 0.37 s, and the test process's footprint peaks at 21 MB, about 11 MB above where it starts.
- **Unreadable stored values:** an id, print id, finish, condition, or timestamp in `copies` that no copy can hold, or a `backup_account` that is not a lowercase, non-nil UUID, fails the export; it is never skipped or read as no account.
- **Cancellation:** a canceled export throws and leaves the exports folder empty, even when its file was complete.
- **Review (T2), an independent reviewer:** no material findings. 19,035 random copies with hostile text were exported, read back with no row error, and planned as `unchanged`; a full disk, a read-only folder, and a folder removed mid-export each threw and left no file. Minor findings taken: a race test for the single snapshot, close errors that `FileHandle` hides, one export at a time (Decision 5), a first progress report, tests for an unreadable finish and condition, and the text for a collection past the import limits.
- **After the review:** the minor fixes are in, and each new test fails under the fault it names. `FileHandle.close()` returns normally on a closed descriptor, so the writer closes the `FileDescriptor` itself; the test of a real close error runs in a process of its own, on the Mac only. A missing `synchronize()` is caught by putting a pipe, which cannot be synchronized, in the file's place. 200 exports against a writer that changes the account and the only copy together each hold one commit's pair; with the account read on its own, that test failed 5 of 5 times.
- **`pnpm ios:test` (`236b34ff`):** 843 of 844 passed; the failure is the same `AddCardsScrollTests` control as in group 3. Group 4's run (`b5c4afa5`) passed 813 of 817: that control, two five-second waits, and one card detail UI test, all four of which passed twice when rerun on the same build.
- **Order:** task 6.2 previews the ManaBox cases, so 7.1 and 7.2 are built before group 6, and 7.3 after it. No requirement changes.

### Tasks 7.1 And 7.2 (12/23/2026)

- **Cases:** all 22 `ios` cases of the ManaBox `cases.json` (23 in all) pass, compared in full, with the count asserted and unknown members refused. `ManaBoxImporter.messages` equals `messages.json`, all 20 entries.
- **Checks:** `swift test` passes in `GrimoirePortability` (191); `pnpm test:scripts` passes (966).
- **Against the web's own code:** 200,000 random files (749,331 rows read, 376,329 importable) were previewed by the phone and by the web's parser, header, mapping, resolver, and preview builder, compiled unchanged in invariant mode over an in-memory `catalog.json`: 0 differences in rows, issues, details, messages, totals, or completeness. Every code but `file_too_large`, `too_many_rows`, and `import_too_large`, which tests cover, came up at least 5,000 times.
- **Speed, release build on a loaded Mac, over the fixture catalog:** 10,000 rows (0.8 MB) preview in 0.03 s by Scryfall ID and 0.04 s by set and number, twice the time of 5,000. Task 6.7 times it again.
- **One known difference:** .NET reads `0x` or `+` in place of a group's first digits as part of a hyphenated UUID, so the web takes `0x000000-0000-4000-8000-000000000001` for an id. The phone does not; the row then resolves by set and number.

### Group 6 (12/23/2026)

- **Cases:** all 70 `ios` backup cases run through `previewBackup` and `applyBackup` on a real database file and leave the expected copies and followed account. The backup and ManaBox cases also pass over `EffectivePrintCatalog` with a generated catalog file.
- **Checks:** `swift test` passes in `GrimoirePortability` (243) and `GrimoireData` (270). `BundledCatalogFactsTests` passes in the app on the simulator: the 8 real prints of the ManaBox fixture match the bundled catalog, and none of its 18 synthetic prints is in it.
- **Failures and cancellation:** a thrown error or a cancellation at each step, a failed commit, a full database, and a write the database drops without an error each leave the copies, the account, and the older safety backups as they were, and no new file (changed for a failed commit after the review below). A cancellation after the commit is still `applied`.
- **Pruning** runs after the commit, still on the database's writer. A backup it cannot delete stays and does not fail the replace; the next replace tries again. The file just written is never deleted, even when the clock was set back and it looks oldest.
- **Fresh ids:** an id already stored, named anywhere in the file, or just given is drawn again; after 100 such draws for one copy the apply fails and writes nothing.
- **Speed and memory, two release-build runs on a loaded Mac (before the review fixes; task 6.7's record is below):** a 100,000-copy replace with 150,000 writes applies in 4.4 to 4.6 s; its previews take 1.0 to 1.1 s, the export 0.3 s, and 10,000 ManaBox rows 0.16 s. The footprint peaks at 261 MB, about 253 MB above idle. One debug run on the simulator: export 2.1 s, previews 8.8 and 9.5 s, apply 21.9 s, ManaBox 0.75 s, and a peak 157 MB above idle.
- **Mutations:** 38 faults were put in the new code one at a time. Four went unnoticed at first; three got tests (a create that overwrites, an update that brings a copy back, and an unreadable safety backup of an empty collection). The fourth, a transaction that takes the write lock at its first write, went unnoticed until the review asked for a test with a second connection.
- **Not run here:** `pnpm ios:test` (task 6.6), which the coordinator runs.

### Group 6 Reviews And Fixes (12/23/2026)

Two independent reviewers (T3) checked the group, reported through the coordinator.

- **Database writes:** no material finding. 33,200 random rounds gave 0 differences.
- **Safety backup, one material finding:** a replace whose `COMMIT` threw deleted its safety backup, though the commit could still take effect. The reviewer reproduced it on a small disk image with 52,000 copies: a new collection and no safety backup.
- **Reproduced here** in `FailedCommitTests`, without a disk image: a child process puts a SQLite file layer under the app that refuses to grow the `-shm` index once `COMMIT` starts, and then dies by SIGKILL. Before the fix, the next open found the new collection with no safety backup, and a merge reported as failed had taken effect. After it, neither came back under that fault, which refused only the `-shm` index. That was not enough on a disk that is really full: see the rereview below.
- **Also fixed:** a kill during a save left a file cut short under a name that pruning counted (Decision 8, steps 1 and 4); the file, its folder, and the folder above now reach the disk itself before the first delete (steps 2 and 5); the comment on a refused apply's clock.
- **Tests added:** a refused apply under a clock that moves at each reading; suffixes in number order, with `-99` used and the next save refused; a second connection refused while the backup is checked; a set code matched by code point.
- **Mutations:** 22 of 23 faults put in the fixes were caught. `fsync` in place of `F_FULLFSYNC` was not: only a power cut shows the difference.
- **Not tested then:** a disk that is really full, and a checkpoint refused after a merge. The rereview tested both.
- **Performance Budgets (task 6.7), all met,** with two release-build runs on the Mac and one debug run on the simulator:

| Operation | Budget | Mac, release | Simulator, debug |
| --- | --- | --- | --- |
| Export 100,000 copies | 10 s | 0.31 to 0.35 s | 2.4 s |
| Preview a 100,000-copy merge | 15 s | 1.2 s | 10.4 s |
| Preview a 100,000-copy replace | 15 s | 1.2 to 1.3 s | 10.3 s |
| Apply a 100,000-copy replace | 60 s | 5.3 to 5.6 s | 25.6 s |
| Preview a 10,000-row ManaBox CSV | 5 s | 0.18 to 0.20 s | 1.1 s |
| Peak memory above idle | 600 MB | 246 MB | 221 MB |

### Group 6 Rereview (12/23/2026)

- **One material finding:** on a really full disk the checkpoint fails as well, so the failed import still took effect after a kill: 6 of 6 replaces, each with its safety backup, and a 112,000-copy merge. Everything else held, in 110 kills and 150 round trips.
- **Fixed** with the small commit of Decision 8, which the reviewer proposed. On real `-wal` bytes, committing the same `user_version` changes exactly one frame, the first after the last commit, and the file keeps its length.
- **On small disk images here,** with SIGKILL and a new process: before the fix, 10 of 10 imports came back (4 on APFS, 6 on HFS+). After it, 26 of 26 did not: 10 on APFS and 16 on HFS+, replaces and merges, with and without a read holding the `-wal` file. `COMMIT` failed for lack of space each time.
- **`FailedCommitTests` now fills the disk for good:** once the `-shm` index is refused, no file can grow, and the checkpoint fails too. Replace and merge each pass alone, with a read holding the file, with a `-wal` file whose next frame needs the `-shm` index to grow, and with the import canceled as its commit fails. A cancellation leaves an interruption behind that stops the checkpoint; the small commit still works. Without it, or without the task of its own, the tests fail.
- **A replace that does come back,** because the kill lands before the apply can act, still has its safety backup, which restores the old collection and account.
- **Also:** a set code spelled with U+017F matches no set.
- **Not tested:** a full iPhone, and a power cut (Risks).

### Group 6 Second Rereview (12/23/2026)

- **No further material findings,** at `7b6a57fe`. On really full disk images, 32 of 32 failed imports stayed undone after SIGKILL and a new process (16 on APFS, 16 on HFS+; replaces and merges, with and without a read holding the `-wal` file), and all 16 replaces kept a good safety backup. 70 kills gave 38 old collections, 32 new ones, and no mixed one; all 7 mutations were caught.
- **Minor findings taken:** the ManaBox apply gets the same cleanup (task 7.3), and the risk names the copies that importing again would add twice.
- **`pnpm ios:test`:** at `bebd56fd`, before the review fixes, 936 passed, none failed, and the 2 scale tests were skipped, as they run only on request. At `ef40e708`, 943 of 947 passed; the `AddCardsScrollTests` control and one five-second wait failed, and both passed twice when rerun on the same build. At `7b6a57fe`, 944 of 947 passed, 2 were skipped, and one five-second wait (`QuickAddModelTests`) failed; its suite passed twice alone on the same build. On the merged branch, at `36968efa`, whose files are those of the merge, 945 of 947 passed, none failed, and the 2 scale tests were skipped, which closes task 6.6.

### Group 7 (12/23/2026)

Tasks 7.1 and 7.2 are recorded above; this is task 7.3.

- **Cases:** all 22 `ios` ManaBox cases run through `previewManaBox` and `applyManaBox` on a real database and catalog file. A complete one adds exactly the copies its rows name, with the counts it answers; the others write nothing. Copies already there and the followed account stay as they were.
- **Checks:** `swift test` passes in `GrimoirePortability` (272), `GrimoireCollection` (108), and `GrimoireData` (270); `pnpm test:scripts` passes (966).
- **Failed commits:** the backup and ManaBox applies share one cleanup, which the ManaBox apply runs after any error that is not a `CollectionError`, because `addBatch` does not say whether its commit failed. `FailedCommitTests` runs a 25,000-copy ManaBox import through the same four circumstances as a backup. Without the cleanup the import came back in all four; without the task of its own, it came back when canceled.
- **A refresh during the add:** Decision 9 said that `addBatch` checks finishes inside its transaction. It reads the prints just before, and a refresh held open in between let a dropped finish through once here. No requirement breaks, since the result is that of an import just before the refresh; Decision 9 and Risks now say so. It has no test, because only timing can hit that window.
- **Speed, two release-build runs on a loaded Mac, over 25,000 stored copies:** 10,000 rows that add 25,000 copies to 10,000 groups preview in 0.18 s and apply in 1.1 to 1.3 s. The design has no budget for this apply. Many rows of one group were far slower, which the next entry fixes.
- **Rows of one group joined (coordinator decision, after the first commit; Decision 9):** in two release-build runs, 1,000 rows of one group that add 2 copies each apply in 0.04 to 0.05 s (3 s before), 2,000 in 0.09 s (13 s before), and 10,000 in 0.55 to 0.57 s (333 s before). 10,000 rows in 10,000 groups still take 1.1 to 1.2 s. On 12 random files the stored copies, ids aside, and the counts equal those of one request per row. A test holds the phone's 5,000 to `addBatch`'s own limit, which `GrimoireCollection` does not publish. All 12 faults put in the new code were caught, one of them, an order by print id, only after the order test was changed.
- **Mutations:** 19 of 20 faults put in the new code were caught. The other also ran the cleanup after a refused batch, which does no harm.
- **Not run here:** `pnpm ios:test`, which the coordinator runs.

### Group 8 (12/23/2026)

- **Events:** `PortabilityEvents.swift` holds the table's five events. They share two token enums, `ImportKind` and `ImportMode`, since every event carries the same two; `FileIssue` and `Stage` sit in their own events. The `none` token is the case `noIssue`, so it cannot be mistaken for a nil optional.
- **Mapping:** `PortabilityModel.swift` holds only the two initializers that turn a `BackupFileIssue?` or `ManaBoxFileIssue?` into its token, as `switch` statements with no `default`. Nothing records these events yet; group 10 does.
- **Left for group 10:** a `ManaBoxPreview` gives its file issue only as the code of an issue without a line, so the model must turn that text back into a `ManaBoxFileIssue`, and must not record `none` if it cannot. The delta now says what `skipped_count` counts and what `elapsed_ms` spans.
- **Checks:** `swift test` passes in `GrimoireEvents` (60), `PortabilityEventMappingTests` passes on the simulator (4), and `pnpm test:scripts` passes (966), the event contract over this change's delta included.
- **Mutations:** 26 faults, in a copy of the tree. The contract test caught every change to a name, key, kind, or token, on the code's side and on the delta's. A constant `safety_backup` got through until a test encoded both of its values. A new case in either file-issue enum does not compile until the mapping names it.
- **Not run here:** `pnpm ios:test`, which the coordinator runs.

### Group 8 Review (12/23/2026)

- **No further material findings,** at `c505438f`. The contract test caught all 13 faults put in the table or the code, 7 of them in the delta, and the Swift tests caught all 10 put in the events and the mapping. A probe that uses only the package's public API could fill in all five events, `export_done`, and `copy_added`.
- **Minor findings taken:** the backup stale notice also names card details, which a catalog refresh can change; `copy_added` takes the first importable row; and the delta says which `stage` a failed read records. The sheet cannot be closed while an import is being saved.

### Group 7 Review (12/23/2026)

- **No further material findings,** at `859594fe`. 500 random files matched the reviewer's own oracle: 479 applied (1,108,226 copies, 35 files with a split group, 10 at exactly 25,000 copies) and 21 were refused with nothing written. 1,500 cancellations timed around the commit gave 678 errors and 822 imports, none partial, and 150 failed applies among 2,000 other writes lost none of them. All 14 mutations were caught.
- **Minor findings taken:** the ManaBox stale notice has its own text (Messages), and Risks names the 255-character limit.
- **`pnpm ios:test`** at `859594fe`: 959 of 964 passed and 3 on-request tests were skipped. The `AddCardsScrollTests` control and a five-second wait in `QuickAddModelTests` failed; both suites passed twice when rerun on the same build.

### Group 9 (12/23/2026)

**Task 9.1, the file type.**

- **Build settings:** `xcodebuild -project src/ios/Grimoire.xcodeproj -showBuildSettings`, run for each target in Debug and Release, lists `INFOPLIST_FILE = Config/Grimoire-Info.plist` for `Grimoire` only, in both. `GrimoireTests` and `GrimoireUITests` have no `INFOPLIST_FILE`, and all three keep `GENERATE_INFOPLIST_FILE = YES`. `src/ios/Config/Shared.xcconfig` is unchanged.
- **The built app:** the Info.plist inside `Grimoire.app`, compared with the one built before the change, gains exactly the file's four keys and loses or changes none, in Debug and in Release. The display name, orientation, launch screen, and scene manifest are all still there. No test bundle's Info.plist declares a type or a document type.

**Tasks 9.2 and 9.3, reading and opening files.**

- **Reading:** the read stops one byte past the limit, so a file whose size is unknown or grows meanwhile is refused too. It goes through `NSFileCoordinator` (Decision 11); the first version, `574bc4f3`, refused a file that was not downloaded. Coordination adds 1 to 2 ms: a 1.5 KB file takes 0.9 ms, and one of 64 MiB 13 ms instead of 11 (medians of 20 in a debug build on the simulator).
- **Try Again:** the import on screen keeps the file's URL, which carries the access the system granted, and `retryBackupImport()` opens it again inside a new security scope. That the grant really lasts can be seen only on an iPhone.
- **One model:** `GrimoireApp` owns the one `PortabilityModel`, and so the one `CollectionPortability`, as `@State` beside its `AppModel`, for as long as the process lives. A view's state ends with its window, and a new window would then clear an export still on offer. `AppModel.swift` is not in the write set, so it does not hold the model.
- **A second file (not settled above):** a backup opened while another is being read or previewed takes its place at once. One opened while an import is being saved waits (Decision 11).
- **No collection or catalog:** the file is not read, and the sheet shows `AppTab.collectionUnavailable` or the catalog problem string. Both stores open before any view does, so no file can arrive earlier.
- **On the simulator, by hand:** `simctl openurl` with a committed backup showed its preview with the app running, over an earlier preview, and from a cold launch, which also emptied `tmp/Exports/`. iOS handed over copies in `Documents/Inbox/`, where they stay, since the app never deletes them.
- **Left for group 10:** `BackupImportView.swift` is an interim sheet with only the panels' titles and no import action, and nothing records an event yet. Applies must run inside `whileImporting(_:)`; `isImporting` tells when to disable Cancel.
- **Checks:** `FileTypeTests` (6), `FileAccessTests` (21, now 23), and `FileOpeningTests` (19, now 20) pass on the simulator, and the app builds in Release. With the real coordinator, a read waits for another writer of a local file and sees what it wrote, a canceled one ends while the writer still holds the file, and 4 waiting reads per processor core all get as far as waiting.
- **Mutations:** 31 of 32 faults in the first version were caught, and 23 of 24 in the follow-up; in each, one of them only after a test was added. The first survivor removes `.onOpenURL`, which no unit test can reach. The other removed a second `cancel()`, which the review found redundant; it is gone.
- **Only on an iPhone (task 12.2):** a real download from iCloud Drive, canceling it or losing the connection during it, a real security scope, and AirDrop. The tests replace the system's answers for these.
- **The simulator:** PosterBoard, Apple's wallpaper process, crashed on it five times during the follow-up's test runs, so it was shut down and the by-hand check above was not repeated on the follow-up. The coordinator runs `pnpm ios:test`.

### Group 9 Review (12/23/2026)

- **No material findings,** at `3a662ff7`. The reviewer ran 9,000 cancellation races (none stuck, and starts equaled stops) and 1,500 unblocked reads. A `cancel()` before `coordinate` cancels that coordinator for good, so the second `cancel()` call was redundant and is removed.
- **`pnpm ios:test`** at `3a662ff7`: 1,014 of 1,019 passed and 3 were skipped. `FileAccessTests/aCanceledWaitEndsAtOnceThoughTheFileIsStillHeld` failed, and so did the known unreliable `CardDetailTests/testTheTappedRowStaysPutAtALargerTextSize`.
- **Fixed after it** (Decision 11 has the behavior):
  - An import's failure or stale notice stays until it is closed, even when another backup waits.
  - Opening a backup no longer dismisses an open form or alert. Both cases in `PortabilityUITests` failed on the earlier code.
  - The failed test canceled before the coordinated read had begun. The canceled reads now wait for that step, and the other new tests wait for a condition instead of a set time.
  - New tests cover a file moved during the wait and a file whose contents are elsewhere (`SF_DATALESS`).
- **Found while fixing:** a file opened while the sheet was closing could leave an empty window that blocked every touch. The next file now gets a new window. The window test opens files at six moments of the close.
- **Checks:** the three suites (49 tests) passed 20 times in a row, and both UI tests pass. The whole `GrimoireTests` target passed in two of three runs since the window fix; the other failed only `AddCardsScrollTests/aPlainFormJumpsToItsField`, whose suite was already unreliable (Group 7 Review).
- **Mutations:** of 22 faults, 19 were caught, two of them only after the window test was extended. One showed a needless condition, now removed. Two survive: not hiding the closed window, which releasing it does anyway, and asking a closing sheet back, which SwiftUI loses only now and then.
- **For group 10:** `PortabilityModel` holds a waiting backup back only while `backupImport` is set, so a ManaBox import's result needs the same.
- **Recheck at `1a189a9f`:** no material findings. A probe on the Mac closed the window 32 times in quick succession with none left behind, and 39 reopens during a close all showed. Three minor points went to group 10: a file opened while the reader swipes the sheet away was lost with it, a waiting file's sheet could cover the success toast, and the rule for an opened safety backup was stated too narrowly (Decision 11).

### Group 10 (12/23/2026)

- **Built:** `PortabilityModel` and `PortabilityStrings`; `FileImport.swift`, one file on its way in, with its bytes, mode, and preview; the Import And Export screen, both import sheets, and `ImportSheetParts.swift`, what they share; and the entry points in Settings and Collection.
- **How an action stays with its preview:** each preview has a new version, and an action or a confirmation names the version it was shown with. A mode change, a stale answer, or another file makes a new one, so an old tap or an old yes does nothing.
- **From the Group 9 recheck:**
  - A file opened while the reader swipes the sheet away opens in the next window. The window test opens files at six moments of the swipe, and fails on the earlier code. A one-time run every 5 ms from 440 to 595 ms also passed.
  - Both import sheets show toasts and have the app's tint, so a success shows over a waiting file's sheet.
- **Choices the design left open:**
  - The "Exported {n} copies." toast shows when the system's file exporter closes. Shown earlier, it was gone before the exporter was.
  - The filled action comes before the issues and rows, so a long list doesn't push it away.
  - The account panel is the header of the Merge and Replace section, because a list row's corners cut its outline.
  - At accessibility text sizes, the segmented controls become one row per choice.
  - A backup with no importable copies keeps the switch, so an empty backup can still replace the collection.
  - `import_cancelled` is recorded when the reader closes a sheet that showed a preview, not when another file takes its place.
- **Changed after the build (coordinator decisions):** a ManaBox file's status lines hold no count (Messages), since `previewManaBox` and `applyManaBox` report no progress; the account panel's outline and icon use the `info` token; and this change's filled buttons and "Search Cards" use `onAccent` for their text, and `muted` while disabled.
- **Checks:** the three unit suites (69 tests) passed 5 times in a row, and the whole `GrimoireTests` target (324 tests) once. `PortabilityUITests` and `CollectionTests` (9 tests) passed twice in a row, and `CollectionToolbarTests`, `ShellTests`, and `LaunchTests` once. `pnpm test:scripts` passed (966 tests).
- **Checks after those changes:** the three unit suites (70 tests) and the 9 UI tests passed, and the affected screens were looked at again in light, dark, and at AX5. `GrimoireTests` (325 tests) passed in one of two runs; the other failed only the unreliable `AddCardsScrollTests/aPlainFormJumpsToItsField` (Group 7 Review).
- **Checked once, with temporary tests:** choosing a ManaBox file in the system's picker, swiping its sheet away, choosing it again, and importing it; "Details" and "Choose Another File" in the import window; and every main state in light, dark, and at AX5. With 100,000 issues and with 9,999 CSV rows, the main actor was never held for more than about 40 ms on the simulator.
- **Mutations:** 23 faults, all caught. Two of them survived at first (an older plan that ignores its cancellation, and an old tap on a stale ManaBox preview), and tests were added for them. A third, a confirmation kept after its preview is gone, survived one run and was caught in the next with the same test; why is not known, and a stale build is the likely reason.
- **For a later change:** in dark appearance, the filled buttons on the app's other screens still have white text on gold, which is hard to read. They need `onAccent` too.

### Group 10 Review (12/23/2026)

- **No further material findings,** at `a56a1920`. The four minor ones are fixed:
  - A backup import says "Saving 0 of {n} copies" from the tap on, also while the plan is rebuilt and the safety backup written. A replace with no copy to write says "Saving…".
  - A waiting backup shows right after a success even over an open ManaBox preview. It still waits for the result of a ManaBox import.
  - New tests cover `skipped_count` and the mode of `import_cancelled` during a mode change. Each fails when the fault is put in.
  - Nothing the app opens can keep the file exporter away any more, as below.
- **An export that ends while something else is open,** seen on the simulator with the export slowed to 14 seconds:

| Open When The Export Ended | Before | Now |
| --- | --- | --- |
| ManaBox sheet | The exporter never showed, and neither did a later export's | Cannot be open: the row is disabled |
| File picker | The exporter never showed; a later export's did | Cannot be open: the row is disabled |
| Import window | The exporter opened under it, and was there once it closed | The exporter shows once the window closes |
| Another tab | The exporter showed over that tab | Unchanged |
| Collection, after leaving the screen | No exporter and no toast; Share Backup was there on return, and a later export was offered | Unchanged |

- **Also seen:** a backup opened while the exporter is already up covers it, takes taps, and leaves the exporter as it was.
- **Checks:** the three portability unit suites (76 tests) passed three times in a row, and the 9 UI tests passed. `GrimoireTests` (331 tests) passed in two of four runs; the other two each failed one test in `AddCardsScrollTests`, a different one each time. That suite passed three times alone, and also failed in one of four runs with the portability suites left out. Group 13 found the main cause, the import window. `pnpm test:scripts` (966 tests) and the naming, docs, OpenSpec, and write-set checks passed.

### Group 11 (12/23/2026)

- **Written:** "Collection Portability" in `docs/development/ios.md`; "Import and export" in `docs/architecture.md`'s iPhone App section, with its Repository Layout and package rows; and `README.md`'s Collection and iPhone rows and Known Gaps. Statements were checked against the code at `a56a1920`.
- **Also corrected:** the architecture guide said that every surface adds copies through one add path, and that every write to `copies` moves `updated_at`. A backup import does neither, as the guide now says.
- **From this record, not the code:** that iOS leaves copies in the app's `Inbox` folder was seen only on the simulator (Group 9). Moving a backup by AirDrop or iCloud Drive waits for task 12.2.
- **Checks:** `pnpm run check:docs` and `pnpm check:naming` pass.

### Fixes 13.1 And 13.2 (12/23/2026)

- **Package:** a change that names `ShownCopies` is checked first thing after its copies are read inside the write transaction, so `groupChanged` also comes before any other refusal of the same edit.
- **App:** `GroupDetailModel` holds the open form or sheet with the group it opened on, and the delete confirmation holds the group it names. The form's draft holds the group it compares with, and takes the new one after a refused save.
- **Closing without a save:** the screen reads the group again after an import, so what is open closes as soon as its group, or Edit Copy's copy, is gone. Its toast then replaces the import's own result toast, because the newest toast wins.
- **A print this catalog lacks** offers only the stored finish, so another finish that the owner had chosen is cleared there too, with the same notice.
- **Usage events:** `copy_edited` no longer counts a finish, condition, or note that an import changed as the owner's edit.
- **After the review (task 13.7, 12/24/2026):**
  - **A finish the print lacks:** if an import gives the same copies such a finish and the owner left the finish alone, the save is refused like the others. The form takes the group as it is now, clears the finish with its notice, and waits for one.
  - **Delete Copy** on a copy that is gone says "This copy is no longer in your collection."
  - **Notes:** a note counts as edited only when its text differs from the text the form opened with, so a stored note that ends in what the form trims is no edit.
  - **The race:** a test commits a change to the group while a save waits to write. With the check moved out of the write transaction, it is the only package test that fails.
  - **Try Again** on the export failure is off while the usage log is written, like the Export Backup row, and so is the panel's Details. No test covers this, since a UI test cannot make an export fail.
  - **The key window:** the thumbnail test and the two `AppModelTests` tests that show Settings take `.keyWindow`, each on the test alone, because neither suite takes it.
- **Faults:** all 28 put in the code were caught: 8 in the package, 19 in the model and the form's draft, and 1 that hid the notice under the sheet.
- **Checks:** `swift test` passes in `GrimoireCollection` (113) and `GrimoirePortability` (272), `GrimoireTests` passes on the simulator (350), as do the UI suites `PortabilityUITests` (8) and `CollectionTests` (3), and `pnpm test:scripts` passes (966). `pnpm ios:test` was not run.
- **Checks for 13.7:** `swift test` passes in `GrimoireCollection` (114); `GrimoireTests` (358) passed three times in a row; `PortabilityUITests` (8), `CollectionTests` (3), and `pnpm test:scripts` (966) pass. Each new test fails without its change.

### Group 13, Tasks 13.3 To 13.6 (12/23/2026)

- **A crash, found while fixing the tests (13.5).** The app could abort with "Fatal access conflict detected" when the Import Backup sheet closed over a form that was being typed in, or when the next backup showed then. The window closed, and made another window key, inside SwiftUI's own dismissal call; the keyboard moved with the key window and entered that call again. It closes in a turn of its own now. The window test's form has a focused field: the app crashed in three of three runs before the fix and in none of eight after, and the field still has the focus once the sheet is gone.
- **`AddCardsScrollTests` (13.5).** The import window also took the key window from it. Both now take `KeyWindowTurn`, a test trait with one shared lock: the whole of `AddCardsScrollTests`, and the one test in `FileOpeningTests` that shows windows. The two suites passed together six times in a row, and then the whole `GrimoireTests` target (336 tests) ten times in a row.
- **A backup that could not be saved (13.3).** On the simulator, iOS first clears the file exporter's `isPresented`, and a few milliseconds later reports the saved file or a cancel; a swipe is a cancel. So the result, not the closing, decides between the toast and the failure panel. A cancel keeps the toast, because the backup is written and Share Backup offers it. Share Backup also stays beside the failure panel. The panel, Details, and Try Again were seen on the simulator with a failure put in by hand.
- **iOS can save an empty backup and report success.** That happened when the app's own file was gone, or could not be handed over, as the exporter opened. The app offers the file right after writing it, so this is not expected, and it is not handled.
- **One export at a time (13.3).** While the usage log is written or shared, Export Backup, both import rows, and Share Backup are off, and they come back when the share sheet is closed or swiped away.
- **Text from a ManaBox file (13.4).** Each detail has a line of its own under the message, as on the web. The language comes from the file too, so it gets the same cleaning and the same limit of 255 code points as a skipped row's name.
- **Checks:** `PortabilityUITests`, `CollectionTests`, and `ShellTests` (17 UI tests) passed. ManaBox details and a long skipped name were looked at in the default size and at AX5. `pnpm test:scripts` (966 tests) and the naming, docs, OpenSpec, and write-set checks passed.

### Unreliable Tests, Measured (12/24/2026)

- **`AddCardsScrollTests`** failed in 4 of 6 `GrimoireTests` runs at `be045402` and in none of 6 on `main` in between, and in 4 of 4 runs beside `FileOpeningTests` against none of 4 beside `CardTextOverflowTests`. This change made it worse: the import window took the key window. Task 13.5 fixed it.
- **`CardDetailTests/testTheTappedRowStaysPutAtALargerTextSize`** fails on `main` too, in 1 of 10 runs, with the same error ("No shown print row with another below it"). This change does not touch that screen or test. A separate task is proposed.
- **`pnpm ios:test`** at `83fb3073`: 1,111 of 1,115 passed, 3 on-request tests were skipped, and that card detail test failed. At `a56a1920`, 1,075 of 1,078 passed, 3 were skipped, and none failed.

### Task 12.1: Acceptance (12/24/2026)

`main` (`ccfa936c`) is merged in. Between `b83610d1` and `8d4c436c` only this document changed.

- **`TEST_RUNNER_GRIMOIRE_IOS_SCALE=1 pnpm ios:test`** at `b83610d1`: 1,119 of 1,119 passed, none skipped. On the simulator, 100,000 copies: export 1.86 s, merge preview 7.85 s, replace preview 8.07 s, replace 20.59 s, peak 21 MB above idle. A 10,000-row ManaBox preview took 0.70 s. Every budget is met.
- **`pnpm stop --profile validate` and `pnpm validate`** at `8d4c436c`: exit 0, with 1,710, 5,908, and 461 .NET tests passed and none failed, the browser tests, `pnpm test:scripts`, and the stack checks.
- **The other commands** pass: strict OpenSpec validation, `check:openspec`, `check:docs`, `check:naming`, `check:write-set` (156 paths), `ios:catalog`, and `git diff --check`.
- **The two searches:** the second finds nothing. The first finds one line, also on `main`: the sample in `ReconcileTests` that proves the ban works. The Acceptance line now says so.

### Task 12.3: The Web Round Trip (12/24/2026)

On the `grimoire-validate` stack and the simulator, with a test account. Both catalogs have the source date 2026-11-27T10:06:22Z and 120,276 prints.

- **The web export (A)** held 59 copies in 32 groups: every condition and finish, notes with accents, emoji, quotes, and line breaks up to the 255 limit, multi-face cards, letters and `★` in collector numbers, 16 edited copies, and one copy with no print link.
- **Into an empty phone:** replacing with A added 59. Merging A again found 59 unchanged, with no account note.
- **Back to the web:** the phone's export (B) equals A byte for byte apart from `source` and `exported_at`. As a replace into the same account it was 59 unchanged, and the next web export (C) equals A apart from `exported_at`.
- **Safety backup:** after a ManaBox import of 8 copies, replacing with A deleted those 8. The safety backup held all 67, A's 59 identical.
- **Not covered:** A was opened with `simctl openurl`, not from Files or AirDrop.
- **Files on the simulator:** tapping the Grimoire folder in Files, or in the app's picker, does not open it. A tiny app with only the same two file sharing keys does the same on a fresh iOS 27.2 simulator, while a plain folder opens, so this is not the app's doing. Task 12.2 checks it on the iPhone.

### Task 12.2: The Owner's iPhone (12/24/2026)

An iPhone 15 Pro on iOS 27.2.1, with a debug build of `8d4c436c`'s app installed beside the owner's own app, under its own name and bundle id. The data was the owner's ManaBox collection, imported into their Grimoire website account and exported there. Times come from the app's usage log, or from the owner where marked.

| Check | Result |
| --- | --- |
| A web export of 11,718 copies, by AirDrop, opened with the app | The preview appeared in about 2 s (owner). Merged in 1.6 s |
| A ManaBox CSV of 5,668 rows, from the picker | 11,719 copies in 1.8 s, 1 row skipped. The web read 11,718: its catalog was loaded earlier and lacks one print that the phone has |
| Replace with the web export | 11,718 unchanged, 11,719 deleted, in 3.3 s, safety backup included |
| The safety backup in Files | The app's folder opens, unlike on the simulator, and the backup opens in the app: 11,718 unchanged, 11,719 new |
| Export to Files | The save screen appeared on the second and third exports |
| A backup in iCloud Drive with its download removed | It downloaded, and the preview opened |

- **One blank screen, probably iOS's.** The first export wrote its file, but the screen then stayed empty for at least 30 s, in the background color of the system's save screen, with no crash report. The same steps worked twice afterward, and 56 rounds of them on the simulator did not show it. Ending iOS's file picker process (`com.apple.DocumentManager.Service`) as the save screen opens gives the same picture, in 9 of 11 tries: usually for about 4 s, and for 40 s when its replacement was held up. iOS tells the app nothing, so the app does not handle it. The phone kept no report that says why the process would have ended, so this cause is likely, not proven. The iOS guide says what to do.
- **Not reported:** whether the owner saw the account note. The simulator check in task 12.3 covers it.
- **Not measured:** a 100,000-copy collection, and memory, on the phone.
