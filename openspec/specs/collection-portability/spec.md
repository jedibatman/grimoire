# collection-portability Specification

## Purpose
Moving an owner's collection in and out of Grimoire: the import and export format registry and its pipeline, the Grimoire backup file (`.grimoirebackup`, format version 1, with its account marker and copy ids) and its merge and replace import, the ManaBox CSV import and export, the shared contract fixtures under `src/contracts/collection-backup/v1/` and `src/contracts/manabox-csv/v1/` that the web app and the iPhone app both run, and the export-in-progress notice. Created by archiving `add-collection-backup-format`.
## Requirements
### Requirement: Grimoire Collection Backup Format Version 1

A Grimoire collection backup SHALL be one UTF-8 JSON text whose top-level value is an object with `format` (the string `grimoire-collection-backup`), `version` (the integer `1`), `exported_at` (a Timestamp), `source` (1 to 32 characters of `a`–`z`, `0`–`9`, and `-`; Grimoire's writers write `web` or `ios`), `account` (the account marker, "Backup Account Marker And Copy Ids": a hyphenated UUID in either letter case, read as lowercase, not trimmed, not the nil UUID; or null; absent reads as null), and `copies` (an array of 0 to 100,000 Copy objects). A leading byte-order mark SHALL be stripped after the UTF-8 validity check and otherwise ignored. Each Copy SHALL hold one physical copy and SHALL have:

- `id`: a hyphenated UUID in either letter case, read as lowercase, not the nil UUID, unique in the file ignoring case;
- `game`: `mtg`, `pokemon`, `lorcana`, `yugioh`, or `other`;
- `name`: a string that is 1 to 255 code points after trimming;
- `set_code` and `collector_number`: a string, or null, read trimmed with blank read as null, the set code then upper-cased, and at most 255 code points after that;
- `catalog_print_id`: a string, or null, read trimmed with blank read as null, and otherwise a hyphenated UUID read as lowercase, non-null only when `game` is `mtg`;
- `finish`: `nonfoil`, `foil`, `etched`, or the stored-only `unknown`;
- `condition`: `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, or `damaged`;
- `notes`: a string, or null, read trimmed with blank read as null, and at most 255 code points after that;
- `inserted_at` and `updated_at`: Timestamps, `updated_at` not earlier than `inserted_at`.

A Timestamp SHALL be exactly `YYYY-MM-DDTHH:MM:SSZ` in ASCII digits, with year `0001` to `9999`, a month and day that exist in the proleptic Gregorian calendar, hour `00` to `23`, and minute and second `00` to `59`. The `version` member SHALL be an integer only when its JSON number token matches `-?[0-9]+` exactly, compared as text, never through a floating-point value. To trim SHALL remove leading and trailing code points in exactly this set: U+0009 to U+000D, U+0020, U+0085, U+00A0, U+1680, U+2000 to U+200A, U+2028, U+2029, U+202F, U+205F, and U+3000. To upper-case SHALL apply the full Unicode 17.0 uppercase mapping with the unconditional multi-character mappings of SpecialCasing and no language-specific or context-dependent mapping. Lengths SHALL count Unicode code points after trimming and upper-casing; `id` is not trimmed. A text member value holding U+0000 or an unpaired surrogate SHALL be invalid, and an unpaired surrogate escape in any member name, unknown members included, SHALL make the file `malformed_json`. A Copy member that may be null MAY be absent and SHALL then read as null. A Copy has no quantity member. Duplicate member names in any object, compared after unescaping, SHALL make the file malformed, and so SHALL more than 64 nested arrays and objects counting the top-level object as depth 1. The `format`, `game`, `finish`, and `condition` tokens SHALL be compared exactly, case-sensitive and untrimmed. Ordering by `id` SHALL mean ordinal order of the lowercase hyphenated text. Grimoire's writers SHALL write every top-level member, `account` included, and every member of every Copy, with nulls explicit, members in the order listed here after the top-level members in the order listed here, and `copies` sorted by `id` in ascending lowercase text order; readers SHALL accept any valid JSON whitespace and member order.

#### Scenario: Read a minimal backup

- **WHEN** a reader reads a version 1 backup with one MTG copy whose every member is valid
- **THEN** it reads one copy with those values, normalized as this requirement states

#### Scenario: Read absent nullable members

- **WHEN** a Copy has no `set_code`, `collector_number`, `catalog_print_id`, or `notes` member
- **THEN** the reader reads each as null and the copy is valid

#### Scenario: Read a copy with the stored-only finish

- **WHEN** a Copy has `finish` `unknown`
- **THEN** the reader accepts it as a valid finish

#### Scenario: Normalize text exactly

- **WHEN** a Copy has `name` `"\u3000Bolt\u0085"`, `notes` `"\u200Bnote"`, and `set_code` `"stra\u00DFe"`
- **THEN** the name reads `Bolt`, the notes keep their leading U+200B, and the set code reads `STRASSE`

#### Scenario: Count length after upper-casing

- **WHEN** a Copy's `set_code` is 128 `ß` characters
- **THEN** it upper-cases to 256 code points and the row fails with `invalid_set_code`

#### Scenario: Refuse an impossible timestamp

- **WHEN** a Copy's `updated_at` is `2025-02-29T10:00:00Z` or `2026-06-01T23:59:60Z`
- **THEN** the row fails with `invalid_timestamp`, and `0001-01-01T00:00:00Z` would have been accepted

#### Scenario: Refuse an escaped duplicate member name

- **WHEN** a Copy object holds the members `"name"` and `"n\u0061me"`
- **THEN** the whole file is malformed and nothing is read

#### Scenario: Refuse deep nesting

- **WHEN** an unknown member of a Copy holds arrays nested so the file's depth is 65
- **THEN** the whole file is malformed

#### Scenario: Tokens are exact

- **WHEN** a Copy has `game` `MTG` or `finish` `" foil"`
- **THEN** the row fails with `invalid_game` or `invalid_finish`

#### Scenario: Refuse duplicate member names

- **WHEN** a Copy object holds the member `name` twice
- **THEN** the whole file is malformed and nothing is read

#### Scenario: Read an account marker in upper case

- **WHEN** a file's `account` is `34C20E5A-40F3-57E0-A0E4-35661196B308`
- **THEN** the reader reads the marker `34c20e5a-40f3-57e0-a0e4-35661196b308`

#### Scenario: Read a file with no account

- **WHEN** a file has no `account` member, or `account` is null
- **THEN** the reader reads the file as naming no account, and the file is valid

#### Scenario: Refuse an invalid account marker

- **WHEN** a file's `account` is `"34c20e5a"`, the nil UUID, or the number `1`
- **THEN** the reader refuses the file with `invalid_document` and reads no copy

### Requirement: Backup Format Versioning And Forward Compatibility

The `version` member SHALL name the whole backup contract. A reader built for version N SHALL refuse a file whose `version` is an integer above N as a newer version, and any other value other than a version it supports (a string, a number token that is not an integer such as `2.0` or `1e1`, zero, or a negative) as an unsupported version. A reader SHALL ignore members it does not know, at the top level and in every Copy. Within version 1, a writer MAY add a member only when a version 1 reader that ignores it restores the same copies; a new member that restore depends on, a new `game`, `finish`, or `condition` token, or a changed meaning MUST use a new version. The `account` member is part of version 1, and a version 1 reader SHALL read it. A version 1 reader SHALL therefore treat an unknown token as the member's row error, never ignore it.

#### Scenario: Refuse a newer version

- **WHEN** a version 1 reader reads a file whose `version` is `2`
- **THEN** it refuses the file with `newer_version` and reads no copy

#### Scenario: Refuse a non-integer version

- **WHEN** a file's `version` is `1.0`, `2.0`, `1e1`, or the string `"1"`
- **THEN** the reader refuses the file with `unsupported_version`, never `newer_version`

#### Scenario: Refuse a very large version

- **WHEN** a file's `version` is `99999999999999999999`
- **THEN** the reader refuses the file with `newer_version`

#### Scenario: Ignore an unknown member

- **WHEN** a file has an extra top-level member and a Copy with an extra member
- **THEN** the reader reads the file as if neither member were there

#### Scenario: Refuse an unknown condition token

- **WHEN** a Copy has `condition` `excellent`
- **THEN** the row fails with `invalid_condition` rather than being read with the token ignored

### Requirement: Backup File Identity

Grimoire's writers SHALL name a backup file `grimoire-YYYY-MM-DD.grimoirebackup`, the date being `exported_at` in UTC. The file extension SHALL be `grimoirebackup` and the media type `application/vnd.grimoire.collection-backup+json`. A Grimoire client that declares a type identifier for backup files SHALL declare `app.grimoire.collection-backup`, conforming to `public.json`, with that extension and media type as its tags. Importers SHALL also accept a backup file named with the extension `json`, and SHALL decide what a file is from its content, never from its name.

#### Scenario: Name an export

- **WHEN** the web exports a backup at `2026-12-08T23:59:59Z`
- **THEN** the file is named `grimoire-2026-12-08.grimoirebackup`

#### Scenario: Import a renamed backup

- **WHEN** an owner chooses a valid backup renamed to `collection.json`
- **THEN** the importer reads it as a backup

### Requirement: Backup Import Limits

A backup import SHALL refuse a file larger than 67,108,864 bytes with `file_too_large` and a file with more than 100,000 copies with `too_many_copies`. Text members SHALL be bounded at 255 code points, as the web's collection input bounds count them. The web export SHALL NOT cap the number of copies it writes.

#### Scenario: Refuse an oversized backup

- **WHEN** an owner previews a backup of 67,108,865 bytes, or one with 100,001 copies
- **THEN** the preview reports `file_too_large` or `too_many_copies` and cannot be applied

#### Scenario: Accept the largest notes

- **WHEN** a Copy's notes hold 255 code points outside the Basic Multilingual Plane
- **THEN** the row is valid, and 256 such code points fail with `invalid_notes`

### Requirement: Shared Backup Contract Fixtures

The repository SHALL keep the backup format's fixtures in `src/contracts/collection-backup/v1/`, outside every platform's test tree, so that every Grimoire platform's tests read the same files. The folder SHALL hold `schema.json` (an informative JSON Schema of version 1), `catalog.json` (the print facts every case assumes: id, Oracle card id, name, set code, collector number, and advertised finishes), `cases.json` (every case and its expected outcome), and backup files under `valid/`, `invalid/`, and `states/`. Each case SHALL name its file (or a generation rule for a file too large to commit, as `{"generate": "<rule>"}`), mode, platforms, catalog, the owner's collection before, and another owner's collection before when it needs one, and SHALL state the expected completeness, file-level issue and its details (for `duplicate_copy_id`, the `copyId` detail as "Backup Import Validation And Issue Codes" defines it: the id of the first row in file order whose id another row shares ignoring case), each row's action, restored copy id, issue codes, and the details of each issue that has them, the totals, and the owner's and other owner's collections after apply, marking a case whose apply writes copies under fresh ids so that those copies are compared without their ids. `cases.json` SHALL also state the account markers of the cases' owner and other owner, and a case MAY state the iPhone app's account binding before it and after it. Every platform SHALL build a generated file exactly by its rule, from `valid/minimal.grimoirebackup`, whose three lines are the top-level members ending in `"copies":[`, its one Copy, and `]}`, each ending in a line feed. Rule `too-many-copies` SHALL be the first line, then 100,001 copies of the Copy line, separated by `,` and a line feed, the n-th (counting from 1) with its `id` value replaced by `00000000-0000-4000-8000-` followed by n in decimal, zero-padded on the left to 12 digits (`000000000001` to `000000100001`), then a line feed, `]}`, and a final line feed. Rule `file-too-large` SHALL be the bytes of `valid/minimal.grimoirebackup` followed by ASCII spaces (byte `0x20`) to exactly 67,108,865 bytes. Expected outcomes SHALL live only in `cases.json`, never only in test code. A case MAY carry `expect.ios`, whose members replace the same-named members of the expected outcome on the iPhone app, for a rule the phone applies differently; a case whose print the catalog lacks SHALL carry it, naming a phone state that keeps the print id as written. The .NET tests SHALL run every case marked for the web against `expect` alone, SHALL check that every file an `expect.ios` names exists, and SHALL fail when `schema.json`'s members, enumerations, or limits differ from the server's format constants.

#### Scenario: Run the shared cases on the web

- **WHEN** the .NET test suite runs
- **THEN** every `cases.json` case marked for `web` previews and applies against PostgreSQL with exactly its expected outcome and resulting collections

#### Scenario: Drift between the schema and the code

- **WHEN** a change adds a finish token to the server's format constants without changing `schema.json`
- **THEN** the contract test fails

### Requirement: Collection Backup Export

The web SHALL export the `grimoire-backup` format, through the export pipeline, as an owner's whole collection in one version 1 backup with `source` `web`, `account` the owner's account marker ("Backup Account Marker And Copy Ids"), every game included, and no copy of another owner. Each `public.cards` row SHALL become one Copy: `id` and `catalog_print_id` lowercase hyphenated, `game`, `name`, `set_code`, `collector_number`, `finish`, `condition`, and `notes` as stored, and `inserted_at` and `updated_at` as stored in UTC whole seconds; `user_id` and `quantity` SHALL NOT be written. `exported_at` SHALL be the export's read instant in whole seconds. The export SHALL read in one read-only `REPEATABLE READ` transaction ordered by `id` and stream the document, flushing at least every 1,000 copies, so it never holds the whole file in memory. The web writer SHALL write exactly: the top-level members as compact JSON on the first line, `account` after `source`, ending in `"copies":[`; each Copy as compact JSON with no spaces on its own line, lines separated by `,` and a line feed; then a line holding `]}` and a final line feed. Strings SHALL be escaped exactly as `Utf8JsonWriter` escapes them with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`. Every authorization and availability check SHALL finish before the first byte is sent; a failure after that SHALL abort the response so the received file is not valid JSON. A flush that does not complete within 60 seconds, or a client disconnect, SHALL end the export the same way, roll back its transaction, and release its database connection. The export SHALL ignore query parameters.

#### Scenario: Export a mixed collection

- **WHEN** an owner with an MTG copy, an MTG copy whose print a catalog replacement removed, a copy with finish `unknown`, and a Pokémon copy exports a backup
- **THEN** the file holds four Copies sorted by id with exactly their stored values, and no copy of any other owner

#### Scenario: Export an empty collection

- **WHEN** an owner with no copies exports a backup
- **THEN** the file is a valid backup with an empty `copies` array

#### Scenario: Fail during the stream

- **WHEN** the database read fails after some copies were sent
- **THEN** the connection is aborted, the received bytes are not a valid backup, and no closing `]}` was written

#### Scenario: Stall the download

- **WHEN** a client stops reading and a flush has not completed after 60 seconds
- **THEN** the response is aborted, the transaction is rolled back, and the connection returns to the pool

#### Scenario: Round trip into the same owner

- **WHEN** an owner whose copies are all in normalized, canonical form (trimmed text, blank optional text as null, an upper-case set code, and a linked copy's name, set code, and collector number equal to its catalog print's) exports a backup, then edits, deletes, and adds copies, then replaces with that backup against the same catalog and exports again
- **THEN** the two files are byte-identical apart from `exported_at`

#### Scenario: Round trip into a restored database

- **WHEN** an owner's backup of copies all in normalized, canonical form replaces the empty collection of the same account, with the same `users.id`, on another database with the same catalog, and that account exports
- **THEN** the two files are byte-identical apart from `exported_at`

#### Scenario: Round trip into another account

- **WHEN** an owner's backup of copies all in normalized, canonical form replaces another account's collection while the first owner keeps their copies, and that account exports
- **THEN** the second file holds the same copies as the first, every member equal apart from `id`, each under an id the first file does not hold, and its `account` is that account's marker

### Requirement: Backup Import Validation And Issue Codes

A backup import SHALL check the file before its rows, in this order, and report only the first file-level issue found: `file_too_large`, `invalid_encoding`, `malformed_json` (not one JSON value, trailing content, or a duplicate member name), `unsupported_format` (no top-level object or wrong `format`), `newer_version`, `unsupported_version`, `invalid_document` (`exported_at`, `source`, or `copies` absent or invalid, or `account` present and neither null nor an account marker), `too_many_copies`, `duplicate_copy_id` (two valid ids equal ignoring case, whatever the file's account), `catalog_not_synced` (the catalog is not generally ready, observed as the CSV import observes it), then, for merge, `no_importable_copies` (no copies, or every copy has a row error), and for replace, `row_errors_block_replace` (any copy has a row error). After any of the first nine, no row SHALL be evaluated. The file-level issue, when there is one, SHALL be listed first among the preview's issues. A `duplicate_copy_id` SHALL name, as its `copyId` detail, the id of the first row in file order whose id another row shares ignoring case.

Each element of `copies` SHALL be one row, identified by its zero-based index and, when readable, its copy id. A row SHALL be skipped with exactly one error, the first of: `invalid_copy`, `invalid_id`, `invalid_game`, `invalid_name`, `invalid_set_code`, `invalid_collector_number`, `invalid_print_id`, `print_game_mismatch`, `invalid_finish`, `invalid_condition`, `invalid_notes`, `invalid_timestamp`. A valid row SHALL carry, in this order, any of the warnings `print_not_in_catalog` (its print is not an MTG Scryfall print in the catalog), `identity_from_catalog` (its print resolves and the print's canonical name, set code, or collector number differs from the row's, naming the differing members in the order `name`, `set_code`, `collector_number`), `finish_not_offered` (its print resolves and advertises at least one finish but not the row's concrete finish), `future_timestamp` (`updated_at` more than 24 hours after the server's clock), `same_time_differs` (merge, defined there), and `print_link_removed` (an `update` would write no print over a stored copy that has one, naming the stored print). A warning SHALL never skip a row. An issue's details SHALL carry its variable parts under fixed keys: `fields` for `identity_from_catalog`, `storedPrintId` for `print_link_removed`, and `copyId` for `duplicate_copy_id`; every other issue's details SHALL be empty.

#### Scenario: Report only the first file-level issue

- **WHEN** a file has a `format` of `other` and a `version` of `2`
- **THEN** the preview reports only `unsupported_format`

#### Scenario: Report only the first row error

- **WHEN** a row has an invalid game and an invalid condition
- **THEN** the row is skipped with `invalid_game` only

#### Scenario: Restore a print the catalog lacks

- **WHEN** an MTG row names a print id the catalog does not hold
- **THEN** the row is importable with `print_not_in_catalog`, and its copy is written with no print and the row's own name, set code, and collector number

#### Scenario: Canonicalize a resolved print's identity

- **WHEN** a row names a catalog print but spells the card name differently from the catalog
- **THEN** the row is importable with `identity_from_catalog` naming `name`, and the copy takes the print's canonical name

#### Scenario: Import before the catalog is synchronized

- **WHEN** an owner previews a backup while no catalog import has completed
- **THEN** the preview reports `catalog_not_synced`, evaluates no row, and cannot be applied

### Requirement: Backup Import Restore Rules

A backup import SHALL write each importable row as a restore, not as a create or update under the collection's create rules. The written copy SHALL take: the restored copy id, or the fresh id "Backup Account Marker And Copy Ids" gives; the importing owner; the row's `game`; the print's canonical name, set code, and collector number when the print resolves, else the row's normalized values; the resolved print, else, on the web, no print (the iPhone app instead keeps an unresolved print id as written, by the `ios-application` requirement "Phone Backup Keeps Unresolved Print Links"); the row's `finish` and `condition` as written, including `unknown` and a finish the print does not advertise; the row's normalized notes; quantity one; and the row's `inserted_at` and `updated_at` exactly. Restored copies SHALL group with other copies by the normal grouping rule. The import SHALL compare a row with a stored copy using the values it would write.

#### Scenario: Warn before clearing a print link

- **WHEN** a merge row with a later `updated_at` and a null `catalog_print_id` matches the owner's copy that has a print
- **THEN** the preview shows `update` with `print_link_removed` naming the stored print, and the apply writes the copy with no print

#### Scenario: Restore an MTG copy without a print

- **WHEN** a row is `mtg` with a null `catalog_print_id`
- **THEN** the copy is written with no print and its own name, set code, and collector number, and is valued `missing_price`

#### Scenario: Keep the file's timestamps

- **WHEN** a row with `inserted_at` and `updated_at` both `2026-06-01T10:00:00Z` is created
- **THEN** the stored copy has both timestamps equal to that instant

### Requirement: Backup Import Merge Mode

In merge mode, a backup import SHALL, for each importable row of a file from the importing account or naming no account (unless imported with `noAccountIds` `new`), find the owner's copy with the row's id, and then:

- with no such copy, `create` it;
- when the stored `updated_at` is strictly earlier than the row's, `update` the copy to the row's values;
- when they are equal, keep the stored copy as `unchanged`, adding `same_time_differs` when any other member differs;
- when the stored `updated_at` is later, keep the stored copy as `kept_newer`.

Every importable row of another account's file, or of a file naming no account imported with `noAccountIds` `new`, SHALL be `create`, matched with no stored copy ("Backup Account Marker And Copy Ids"). Merge MUST NOT delete any copy. A skipped row SHALL be skipped only, and the other rows SHALL still apply.

#### Scenario: A newer row updates

- **WHEN** a row's `updated_at` is later than the owner's copy with the same id and its condition differs
- **THEN** the preview shows `update`, and the apply writes the row's condition and timestamps

#### Scenario: An older row is kept out

- **WHEN** a row's `updated_at` is earlier than the owner's copy with the same id
- **THEN** the preview shows `kept_newer` and the stored copy is unchanged

#### Scenario: A tie keeps the stored copy

- **WHEN** a row's `updated_at` equals the stored copy's and its notes differ
- **THEN** the preview shows `unchanged` with `same_time_differs`, and nothing is written for that row

#### Scenario: Merge never deletes

- **WHEN** an owner merges a backup that lacks some of their copies
- **THEN** those copies remain

#### Scenario: Merge the same file twice

- **WHEN** an owner merges a backup from their own account or naming no account, then previews the same file again, and no insert of the first apply conflicted
- **THEN** every row is `unchanged` and applying writes nothing

### Requirement: Backup Import Replace Mode

In replace mode, a backup import SHALL make the owner's collection equal the file: each row's restored copy SHALL be created when absent, updated when any member differs (timestamps included), and left `unchanged` when every member is equal; and every copy of the owner that is not a row's restored copy SHALL be deleted. For another account's file, or a file naming no account imported with `noAccountIds` `new`, no row has a restored copy, so a replace SHALL delete every copy of the owner and create every row under a fresh id, making the collection equal the file in every member but `id`. A replace preview with any row error MUST NOT be complete (`row_errors_block_replace`), so a skipped row can never become a deletion; such a preview SHALL still count each row's action but SHALL report zero copies to delete and no delete change group. A file with no copies SHALL be a complete replace that deletes every copy of the owner.

#### Scenario: Replace a collection

- **WHEN** an owner holding copies A, B, and C replaces with a file holding a changed A and a new D
- **THEN** the preview shows A `update`, D `create`, and two copies to delete, and the apply leaves exactly A and D, equal to the file

#### Scenario: Refuse a replace with a bad row

- **WHEN** a replace preview's file has one row with `invalid_finish`
- **THEN** the preview reports `row_errors_block_replace` and cannot be applied

#### Scenario: Replace twice with one file

- **WHEN** an owner replaces with a file from their own account or naming no account, then previews a replace with the same file, and no insert of the first apply conflicted
- **THEN** every row is `unchanged` and nothing is deleted

#### Scenario: Replace with an empty backup

- **WHEN** an owner with five copies previews a replace with a backup holding no copies
- **THEN** the preview is complete with five copies to delete

### Requirement: Backup Account Marker And Copy Ids

A backup's `account` member SHALL name the account whose copy ids the file holds. A web account's marker SHALL be the UUID version 5 (RFC 9562) with namespace `b18ae0b3-dc1e-415b-9b80-6c821e63f661` and name the UTF-8 text of the account's `users.id`, lowercase hyphenated, so a file never holds the internal id itself; the web export SHALL write the exporting owner's marker. A web import SHALL classify the file against the importing owner as `same` (its marker is the owner's), `none` (it names no account), or `other` (any other marker). For a `same` or `none` file the import SHALL use the file's ids: a row matches the owner's copy with the row's id, and a created row is inserted under the row's id. For an `other` file the import SHALL use none of the file's ids: every importable row SHALL be `create`, matched with no stored copy, with no restored copy id in the preview, and inserted under a fresh random version 4 id. Every read, update, and delete SHALL carry the importing owner's predicate. An insert whose id another account holds SHALL insert that row under a fresh random version 4 id instead; such a conflict MUST NOT fail the apply or change another account's copy, and that apply's preview, apply answer, error answers, and diagnostics MUST carry the same values whether or not one occurs, apart from elapsed time. The written id MAY show in the importing owner's later exports, and a later preview of the same file MAY plan that row `create` again. The iPhone app, which has no accounts, writes and matches the marker of the web account it follows, by the `ios-application` requirement "Phone Backup Account Binding" (added by `add-ios-collection-portability`). A web import SHALL take an optional choice for a file naming no account, the request part `noAccountIds`: `use` (the default when the part is absent) or `new`; a blank part SHALL be invalid. With `new`, a `none` file's importable rows SHALL be planned and written exactly as an `other` file's; with `use`, or for a `same` or `other` file, the choice SHALL change nothing. The choice SHALL NOT change the file's reported account classification, and it SHALL be part of the preview fingerprint, so changing it between preview and apply makes the apply stale. The marker SHALL NOT be treated as an authorization: an import only ever writes the importing session's own collection.

#### Scenario: Export the account marker

- **WHEN** the owner whose `users.id` is `00000000-0000-4000-8000-0000000000a1` exports a backup
- **THEN** the file's `account` is `34c20e5a-40f3-57e0-a0e4-35661196b308`

#### Scenario: Merge another account's backup

- **WHEN** an owner merges a backup whose `account` is another account's marker, one of whose rows has the id of a copy the owner holds
- **THEN** the preview shows every row as `create` with no restored copy id, the apply writes each under a new id, and the owner's copy with that id and every copy of the other account are unchanged

#### Scenario: Merge another account's backup again

- **WHEN** the owner merges the same backup a second time
- **THEN** every row is `create` again and the apply adds every copy again

#### Scenario: Replace with another account's backup

- **WHEN** an owner holding five copies replaces with another account's backup of three copies
- **THEN** the preview shows three to create and five to delete, and the apply leaves exactly three copies, equal to the file's apart from their ids

#### Scenario: A backup naming no account keeps its ids

- **WHEN** an owner merges a backup with no `account` whose copy ids no account holds
- **THEN** each copy is written under its own id, and merging the file again shows every row `unchanged`

#### Scenario: Add a backup naming no account as new

- **WHEN** an owner holding a copy merges a backup with no `account` that holds that copy's id, with `noAccountIds` `new`
- **THEN** the preview shows the row as `create` with no restored copy id and the document's `account` as `none`, and the apply adds a second copy under a new id and leaves the stored copy unchanged

#### Scenario: Change the no-account choice after a preview

- **WHEN** an owner previews a backup with no `account` with `noAccountIds` `use` and applies it with `noAccountIds` `new` and that preview's fingerprint
- **THEN** the apply answers stale and writes nothing

#### Scenario: An id another account holds

- **WHEN** an owner merges a backup naming their own account or no account, and another account holds one of its row ids
- **THEN** the preview shows that row as `create` under the row's id, the apply succeeds with the same counts as if no account held the id and writes the copy under a new random version 4 id, and the other account's copy is unchanged

#### Scenario: A restored database keeps the marker

- **WHEN** the database is restored from a backup and the owner merges a collection backup they exported before
- **THEN** the file is the owner's own account's, and its rows match the owner's copies by id

### Requirement: Backup Import Preview And Verified Apply

The server SHALL hold no backup preview between requests. A preview SHALL run in one read-only `REPEATABLE READ` transaction and MUST NOT change the collection. It SHALL answer the mode, completeness, the source hash (lowercase SHA-256 hex of the file's bytes as received), a preview fingerprint, the document header with the file's account classification (`same`, `none`, or `other`, or none when the file's `version` is not 1 or its `account` is invalid), the totals (copies read, to create, to update, unchanged, kept newer, skipped, to delete), every issue's count by severity and code, the first 1,000 issues by row index, and the first 2,000 change groups (created, updated, and deleted copies grouped by action and the eight grouping fields, with their copy counts), each list with a truncation flag. When a file-level issue stops the file before any row is evaluated (any issue through `catalog_not_synced`), `copiesRead` SHALL be the `copies` array's length when the reader got past the format check and `copies` is an array, else 0, and every other total SHALL be 0; a replace preview refused with `row_errors_block_replace` SHALL still count every row's action in its totals. The fingerprint SHALL be a SHA-256 over a canonical text of the mode, the file's account classification, the no-account choice, the source hash, a digest of every copy of the owner (every member, ordered by id), completeness, every row's index, copy id, action, restored copy id, resolved print, written name, set code, collector number, finish, and condition (a skipped row contributing only its index, its copy id when readable, and the action, with every other value null), and every issue's severity, code, and row index.

An apply SHALL carry the same file, the mode, and the preview fingerprint, and SHALL run as one collection mutation serialized with every other mutation of the owner. Inside it the system SHALL re-read the file, re-resolve its prints, re-read the owner's copies, rebuild the preview, hold every resolved print against concurrent removal in ascending id order, and compare the fingerprint, all before any write. A fingerprint mismatch, or a resolved print the hold no longer finds, MUST answer stale; otherwise an incomplete rebuilt preview MUST answer incomplete; each writes nothing. The system SHALL then delete, update, and insert as the preview showed, in set-based batches of at most 1,000. A deadlock SHALL be retried once and a second SHALL answer the collection conflict outcome. A committed apply SHALL answer the copies created, updated, deleted, unchanged, kept newer, and skipped, and, when at least one copy was created, updated, or deleted, SHALL notify the mutation observers once with the update kind. An apply that writes nothing SHALL end without committing and notify no observer.

#### Scenario: The collection changes between preview and apply

- **WHEN** an owner previews a merge, edits one of their copies in another tab, and then applies
- **THEN** the apply answers stale and writes nothing

#### Scenario: The catalog changes between preview and apply

- **WHEN** a catalog replacement removes a print a row resolved to after the preview
- **THEN** the apply answers stale and writes nothing

#### Scenario: A forged apply

- **WHEN** an apply carries a fingerprint that matches no preview of its file
- **THEN** the apply answers stale and writes nothing

#### Scenario: Apply a merge that changes nothing

- **WHEN** an owner applies a complete merge preview whose rows are all `unchanged` or `kept_newer`
- **THEN** the apply answers zero created, updated, and deleted copies, and no mutation observer is notified

#### Scenario: Apply a fresh replace

- **WHEN** the owner applies a complete replace preview whose fingerprint equals the rebuilt one
- **THEN** one transaction makes the collection equal the file and answers the six counts

### Requirement: Backup Import Browser Transport

The backup import SHALL be the `grimoire-backup` format of the collection import pipeline ("Collection Import And Export Pipeline"), served only through `POST /app-api/collection/import/grimoire-backup/preview` and `POST /app-api/collection/import/grimoire-backup/apply`, with no bearer transport. Its `mode` part SHALL be `merge` or `replace`, its optional `noAccountIds` part `use` or `new` ("Backup Account Marker And Copy Ids"), its file limit 67,108,864 bytes, and its request body limit 67,174,400 bytes for the preview and the apply alike.

- A preview MUST answer `200` with the pipeline's preview envelope whose `grimoireBackup` section holds the document header (its `account` member `same`, `none`, `other`, or null when the file's `version` is not 1 or its marker is invalid, never the marker itself), the totals, the issue counts, the first 1,000 issues, and the first 2,000 change groups, complete or not.
- A committed apply MUST answer `200` with the applied envelope whose `grimoireBackup` section holds `copiesCreated`, `copiesUpdated`, `copiesDeleted`, `copiesUnchanged`, `copiesKeptNewer`, and `copiesSkipped`.
- A stale apply MUST answer `409` `urn:grimoire:problem:collection-import-stale`, judged before completeness, and an incomplete apply `422` `urn:grimoire:problem:collection-import-incomplete` with the rebuilt preview envelope as `preview`.
- A body over 67,174,400 bytes MUST answer `413`; a file over 67,108,864 bytes within that limit MUST produce a preview with `file_too_large`.

#### Scenario: Call the backup import with a bearer token

- **WHEN** a caller with a valid bearer token and no browser session calls either backup import route
- **THEN** the application answers `401` Problem Details without reading or writing collection data

#### Scenario: Apply without a mode

- **WHEN** an apply request has a `file` and a `previewFingerprint` but no `mode`
- **THEN** the application answers `400` validation keyed by `mode` and writes nothing

#### Scenario: Apply a stale and incomplete request

- **WHEN** an apply carries a file with a file-level problem and a fingerprint that matches no preview
- **THEN** the application answers `409` `collection-import-stale` and writes nothing

#### Scenario: Ask a backup import for the add mode

- **WHEN** a backup preview request carries `mode` `add`
- **THEN** the application answers `400` validation keyed by `mode` with "is invalid"

#### Scenario: Refuse the no-account choice outside backups

- **WHEN** a `manabox-csv` preview request carries a `noAccountIds` part, or a backup preview request carries `noAccountIds` `keep` or a blank `noAccountIds`
- **THEN** the application answers `400` validation keyed by `noAccountIds` with "is invalid"

### Requirement: ManaBox CSV Import Rules For Every Client

Every Grimoire client that imports a ManaBox CSV export SHALL apply the rules of the `collection-management` requirements "Scanner Export Collection Import" and "Collection Import Resolution And Field Mapping": the same file limits, header matching, file-level codes, print resolution, field mapping, row errors, and warnings, in the same order. A ManaBox CSV import SHALL only add copies; updating and deleting copies belong to the backup import alone.

#### Scenario: One mapping on every client

- **WHEN** a ManaBox row has `Condition` `excellent` and `Foil` `foil` for a print that offers foil
- **THEN** every Grimoire client maps it to condition `light_played` and finish `foil`, as the web does

### Requirement: Collection Import And Export Formats

The web SHALL import and export collection files through registered formats, each with a format id, a display name, the file extensions and media types its import accepts, its import modes with a default, its file and request body limits, and its export media type and file name. The registered formats SHALL be exactly:

- `manabox-csv` (ManaBox CSV): import mode `add` only; accepts `.csv` and `text/csv`; file limit 2,097,152 bytes and request body limit 2,162,688 bytes; exports `text/csv; charset=utf-8` named `grimoire-manabox-YYYY-MM-DD.csv`.
- `grimoire-backup` (Grimoire backup): import modes `merge` (the default) and `replace`; accepts `.grimoirebackup`, `.json`, `application/json`, and `application/vnd.grimoire.collection-backup+json`; file limit 67,108,864 bytes and request body limit 67,174,400 bytes; exports `application/vnd.grimoire.collection-backup+json` named `grimoire-YYYY-MM-DD.grimoirebackup`.

`YYYY-MM-DD` SHALL be the export instant's date in UTC. A format id SHALL appear as a path segment of its routes, and a path naming an id that is not registered for that direction SHALL match no import or export route, so it answers as any unknown path does, for any caller, before any authorization. The server SHALL decide what an uploaded file is from its content and the format the path names, never from the file's name.

#### Scenario: Name the export files

- **WHEN** an owner exports both formats at `2026-12-16T23:59:59Z`
- **THEN** the files are named `grimoire-2026-12-16.grimoirebackup` and `grimoire-manabox-2026-12-16.csv`

#### Scenario: Ask for an unknown format

- **WHEN** a signed-in owner, or an anonymous caller, sends `POST /app-api/collection/import/zip/preview`
- **THEN** the application answers the `/app-api` fallback's `404` and reads no collection data

### Requirement: Collection Import And Export Pipeline

Every import format SHALL run through one import pipeline and every export format through one export pipeline, so that each format supplies only how it reads, plans, describes, and writes a file.

- **Import routes:** `POST /app-api/collection/import/{format}/preview` and `POST /app-api/collection/import/{format}/apply`, under the authenticated-user policy, the application request protection, the collection gate, and Problem Details, with no bearer transport. The checks SHALL run in this order: format, matched during routing before any authorization, so an unregistered id answers the anonymous `/app-api` fallback's `404` to any caller, anonymous included; then session, request protection, collection gate, the format's request body limit (`413` `urn:grimoire:problem:payload-too-large` past it), the request members, then the pipeline.
- **Import request:** one `multipart/form-data` body with exactly one `file` part, one `mode` part naming one of the format's modes, and, on apply, one `previewFingerprint` part of 64 lowercase hex characters; a `grimoire-backup` request MAY add one `noAccountIds` part, and a `manabox-csv` request MUST NOT have one. A missing, repeated, or invalid member MUST answer `400` `urn:grimoire:problem:validation` keyed by `file`, `mode`, `previewFingerprint`, or `noAccountIds`: no file "Choose a ManaBox CSV export file." or "Choose a Grimoire backup file." by format, two or more "Upload one file at a time.", a blank `mode` or `previewFingerprint` "can't be blank", and any other invalid value, a repeated or blank `noAccountIds`, or a `noAccountIds` on a `manabox-csv` request "is invalid". A file over the format's file limit but within its body limit MUST produce a preview with `file_too_large`.
- **Preview:** one read-only `REPEATABLE READ` transaction that changes nothing, answering `200`, complete or not, with an envelope of `format`, `mode`, `complete`, `previewFingerprint`, `sourceHash`, and the two format sections `manaBoxCsv` and `grimoireBackup`, exactly one of which, the one `format` names, is an object and the other null.
- **Apply:** one collection mutation serialized with every other mutation of the owner, under the format's mutation kind and retry kind token. Inside it the pipeline SHALL rebuild the preview from the re-uploaded file, hold every print the rebuilt preview names against concurrent removal in ascending id order, and compare the fingerprint, then completeness, before the format writes anything. A print the hold no longer finds or a fingerprint mismatch MUST answer `409` `urn:grimoire:problem:collection-import-stale`; otherwise an incomplete rebuilt preview MUST answer `422` `urn:grimoire:problem:collection-import-incomplete` with that preview envelope as `preview`; each writes nothing. A deadlock SHALL be retried once and a second SHALL answer the collection conflict outcome. A committed apply MUST answer `200` with an envelope of `format` and the two format sections, the named one holding that format's applied counts.
- **Export routes:** `GET /api/v1/collection/export/{format}` for bearer clients under `cards:read` ("Collection Export Contract" of `public-api`), and `GET /app-api/collection/export/{format}` and `GET /app-api/collection/export/{format}/summary` for the Vue application under the authenticated-user policy and Problem Details. The format SHALL be matched during routing before any authorization, as for the import routes, and every check SHALL finish before the first byte. An export SHALL read in one read-only `REPEATABLE READ` transaction, stream the file without holding it whole, flush at least every 1,000 copies or rows, abort the response on any failure after the headers, and end the same way, rolling back and releasing its connection, when a flush does not complete within 60 seconds or the client disconnects. Both transports SHALL send identical bytes for the same collection and instant, with `Content-Type` the format's media type, `Content-Disposition: attachment` with the format's file name, and `Cache-Control: no-store`, and SHALL ignore query parameters.
- **Problems:** every import format SHALL use the same stale and incomplete Problem types.

#### Scenario: Apply a ManaBox CSV by re-uploading it

- **WHEN** an owner previews a ManaBox CSV, then sends the same file to `/app-api/collection/import/manabox-csv/apply` with `mode` `add` and the preview's fingerprint
- **THEN** the apply rebuilds the same fingerprint and adds the copies

#### Scenario: Send a JSON apply body

- **WHEN** an apply request is JSON `{"sourceText": …, "previewFingerprint": …}`
- **THEN** the application answers `400` validation keyed by `file` and writes nothing

#### Scenario: Stale before incomplete for every format

- **WHEN** an apply of either format carries a file with a file-level problem and a fingerprint that matches no preview
- **THEN** the application answers `409` `collection-import-stale` and writes nothing

#### Scenario: One format section in the envelope

- **WHEN** an owner previews a Grimoire backup
- **THEN** the envelope's `format` is `grimoire-backup`, `grimoireBackup` is an object, and `manaBoxCsv` is null

#### Scenario: Same export on both transports

- **WHEN** the same owner exports one format through `/api/v1/collection/export/{format}` and `/app-api/collection/export/{format}` at the same instant
- **THEN** the two bodies are byte-identical

### Requirement: ManaBox CSV Export

The web SHALL export the `manabox-csv` format as a CSV that Grimoire's own ManaBox CSV import reads. It SHALL write every copy of the owner whose game is `mtg`, whose catalog print is not null, whose finish is `nonfoil`, `foil`, or `etched`, and whose condition is one of the six conditions, and SHALL leave out every other copy, counting each once under the first reason that applies: `not_magic`, `no_print`, `unknown_finish`, `unsupported_value` (a stored finish or condition outside the lists). Written copies SHALL be grouped by catalog print, name, set code, collector number, finish, and condition into rows whose `Quantity` is the group's copy count, a group above 5,000 copies split into consecutive rows of at most 5,000; rows SHALL be ordered by name, set code, and collector number (ordinal, null as empty), then print id, finish, and condition.

The header SHALL be exactly `Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price,Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added`. Each row SHALL write the stored name, set code, and collector number (empty when null); `Foil` `normal`, `foil`, or `etched`; the quantity; `Scryfall ID` the lowercase hyphenated print id; `Misprint`, `Altered`, `Signed`, and `Proxy` `false`; `Condition` `mint`, `near_mint`, `excellent`, `good`, `light_played`, or `played` for `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, and `damaged`; `Language` `en`; `Set name` the print's catalog set name, empty when the catalog holds no such print; `Rarity` the print's stored rarity token, empty when the catalog holds no such print or the print has no rarity; `Added` the group's earliest `inserted_at` as a Timestamp; and every other column empty. The file SHALL be UTF-8 with no byte-order mark, every line ending in a line feed, and a field quoted with inner quotes doubled only when it holds a comma, a quote, a carriage return, or a line feed. Notes, timestamps other than `Added`, and copy ids SHALL NOT be written.

#### Scenario: Export a mixed collection as ManaBox CSV

- **WHEN** an owner holds three near-mint foil copies of one print with different notes, a Pokémon copy, an MTG copy with no print, and a copy with finish `unknown`
- **THEN** the file holds one row with `Quantity` 3, `Foil` `foil`, and `Condition` `near_mint`, and the other three copies are left out as `not_magic`, `no_print`, and `unknown_finish`

#### Scenario: Read the export back

- **WHEN** an owner's ManaBox CSV export, whose every copy's print still advertises that copy's finish, is imported as ManaBox CSV into an empty collection on the same catalog
- **THEN** the collection holds, for every row, that many copies with the same print, finish, and condition, and the import reports no file-level issue or warning

#### Scenario: Export a finish the print no longer advertises

- **WHEN** an owner holds an `etched` copy of a print that now advertises only nonfoil and foil, and exports ManaBox CSV
- **THEN** the file holds its row with `Foil` `etched`, and importing the file back skips that row with `finish_unavailable`

#### Scenario: Split a large group

- **WHEN** an owner holds 12,001 identical copies
- **THEN** the file holds rows with `Quantity` 5,000, 5,000, and 2,001, in that order

#### Scenario: Quote a name with a comma

- **WHEN** a written name holds a comma and a quote
- **THEN** its field is enclosed in quotes with the inner quote doubled, and the import reads the name back unchanged

### Requirement: Collection Export Summary

`GET /app-api/collection/export/{format}/summary` SHALL answer, from one read-only transaction and before any download, the format, the owner's copy count, the count the export would write, and the copies it would leave out by reason, listing only reasons with at least one copy in the ManaBox CSV Export order. For `grimoire-backup` every copy SHALL be included and no reason listed. The summary SHALL carry no card content and log no event.

#### Scenario: Summarize a ManaBox export

- **WHEN** an owner with 120 copies, 12 of them Pokémon and 8 MTG copies with no print, asks for the `manabox-csv` summary
- **THEN** it answers 120 copies, 100 included, and left out `not_magic` 12 and `no_print` 8

#### Scenario: Summarize a backup

- **WHEN** the same owner asks for the `grimoire-backup` summary
- **THEN** it answers 120 copies, 120 included, and nothing left out

### Requirement: Collection Changes During A Running Export

An export SHALL hold the owner's collection as of its snapshot, and a change the owner makes while an export of their collection runs SHALL be saved at once, never blocked or delayed by the export, and SHALL NOT appear in that export's file when its commit is not in the export's snapshot. The web SHALL count an owner's export as running from before the export's read transaction begins until its stream has ended, whether the file was written whole, the response was aborted, or the export failed before its headers; every export through `/api/v1/collection/export/{format}` or `/app-api/collection/export/{format}` SHALL count, and the summary route SHALL NOT.

A success answer of `POST /app-api/collection/cards` (`201`), `PATCH /app-api/collection/cards/{id}` (`200`), `DELETE /app-api/collection/cards/{id}` (`204`), `POST /app-api/collection/undo-add` (`200`, when it removed at least one copy), or `POST /app-api/collection/import/{format}/apply` (`200`, when the apply created, updated, deleted, or added at least one copy) SHALL carry the header `X-Grimoire-Collection-Export-Running` with the value `true` when an export of the same owner is running as the answer is built, after the change committed. No other answer SHALL carry it: not any `/api/v1` answer, any refusal or failure, any read, an import preview, an undo that removed no copy, or an apply that changed nothing. The application OpenAPI document SHALL declare the header, not required, on exactly those five success responses, and the public document SHALL NOT declare it.

#### Scenario: Save a change while a backup downloads

- **WHEN** an owner's backup export has begun streaming and the owner deletes a group through `DELETE /app-api/collection/cards/{id}` before the export ends
- **THEN** the delete answers `204` without waiting for the export, carries `X-Grimoire-Collection-Export-Running: true`, and the exported file still holds the deleted copies

#### Scenario: No export running

- **WHEN** an owner with no running export, while another owner's export runs, adds a copy through `POST /app-api/collection/cards`
- **THEN** the answer is `201` with no `X-Grimoire-Collection-Export-Running` header

#### Scenario: Import during an export

- **WHEN** an owner applies a Grimoire backup merge that creates a copy while an export of their collection runs
- **THEN** the apply answers `200` with `X-Grimoire-Collection-Export-Running: true`, and the same apply with nothing to write answers `200` without it

#### Scenario: A script's change is not told

- **WHEN** a bearer client changes a card through `/api/v1/cards` while an export of the same owner runs
- **THEN** the answer carries no `X-Grimoire-Collection-Export-Running` header

#### Scenario: The export ended

- **WHEN** an owner's export has written its last bytes, or was aborted, and the owner then edits a group
- **THEN** the edit's answer carries no `X-Grimoire-Collection-Export-Running` header

### Requirement: Shared ManaBox CSV Contract Fixtures

The repository SHALL keep the ManaBox CSV import's fixtures in `src/contracts/manabox-csv/v1/`, outside every platform's test tree, so that every Grimoire client that imports ManaBox CSV reads the same files. The folder SHALL hold the CSV files, `catalog.json` (the print facts the cases assume: id, Oracle card id, name, face names, set code, collector number, and advertised finishes), `messages.json` (the message of every file-level code, row error, and warning), `name-keys.json` (input and expected key vectors for the name, set code, and collector number keys the import resolves by), and `cases.json` (every case and its expected outcome). Each case SHALL name its file (or a generation rule for a file too large to commit), its platforms, and its catalog, and SHALL state the expected completeness, file-level issue, each row's line, status, resolved print, set code, collector number, finish, condition, and copies, every issue with its severity, code, line, and details, and the totals. Expected outcomes SHALL live only in `cases.json` and `name-keys.json`, never only in test code, and SHALL be recorded from the web's own output. The .NET tests SHALL run every case marked for the web against PostgreSQL, and SHALL fail when the web's messages differ from `messages.json` or its keys differ from `name-keys.json`. A change to a ManaBox import rule SHALL change or add a case in the same change.

#### Scenario: Run the shared cases on the web

- **WHEN** the .NET test suite runs
- **THEN** every `cases.json` case marked for `web` previews with exactly its expected outcome, and the outcomes are the ones the web produced before the fixtures moved

#### Scenario: A message drifts

- **WHEN** a change rewords the web's `finish_unavailable` message without changing `messages.json`
- **THEN** the messages drift test fails

### Requirement: Shared ManaBox Text Rules

When a Grimoire client that is not built on .NET reads or writes a backup file or reads a ManaBox CSV file, it SHALL apply the web's text rules to that file's text exactly, never its platform's own Unicode data or locale rules: the backup's trim set and upper case as "Grimoire Collection Backup Format Version 1" states them; for ManaBox fields, trimming by the same 25-code-point trim set; for ManaBox header names and field values the web compares ignoring case, comparison of each scalar's simple invariant upper case from the shared case table, except that U+017F is left as it is (the web's `OrdinalIgnoreCase` in production's invariant globalization mode); and for print resolution, the web's name, set code, and collector number keys (trim, full lower or upper case per scalar with no final-sigma or locale rule, the spaced `/` and `//` separator rewrite, and ASCII whitespace collapsed). The case mappings SHALL come from the repository's shared case table. A .NET test SHALL fail when the web's `OrdinalIgnoreCase` folds a scalar below U+0250 differently from that rule (a difference at or above U+0250, where the web's own hosts' Unicode data differ, is tolerated and counted, and so is U+019B when only the shared case table folds it, because an ICU older than Unicode 16 lacks its upper case), or when the web's field trimming stops equalling the trim set over the characters its ManaBox parser admits. This requirement covers only reading and writing those files.

#### Scenario: A header uses the long s

- **WHEN** a ManaBox file's header names `Set code` with its `s` written as U+017F
- **THEN** no client matches the column, as the web's `OrdinalIgnoreCase` does not, and the file fails with `unsupported_csv_header`

#### Scenario: A name uses the Kelvin sign

- **WHEN** a ManaBox row resolved by set code and collector number names the card with a Kelvin sign (U+212A) for `K`
- **THEN** every client's name key lower-cases it to `k`, and the name check passes as it does on the web

#### Scenario: The web's compare drifts from the table

- **WHEN** a .NET runtime update changes how `OrdinalIgnoreCase` folds one scalar below U+0250, other than U+019B on a host whose ICU lacks its upper case
- **THEN** the .NET text rules test fails
