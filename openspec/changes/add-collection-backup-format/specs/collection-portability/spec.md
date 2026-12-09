## ADDED Requirements

### Requirement: Grimoire Collection Backup Format Version 1

A Grimoire collection backup SHALL be one UTF-8 JSON text whose top-level value is an object with `format` (the string `grimoire-collection-backup`), `version` (the integer `1`), `exported_at` (a Timestamp), `source` (1 to 32 characters of `a`–`z`, `0`–`9`, and `-`; Grimoire's writers write `web` or `ios`), and `copies` (an array of 0 to 100,000 Copy objects). A leading byte-order mark SHALL be ignored. Each Copy SHALL hold one physical copy and SHALL have:

- `id`: a hyphenated UUID in either letter case, read as lowercase, not the nil UUID, unique in the file ignoring case;
- `game`: `mtg`, `pokemon`, `lorcana`, `yugioh`, or `other`;
- `name`: a string that is 1 to 255 code points after trimming;
- `set_code` and `collector_number`: a string, or null, read trimmed with blank read as null, the set code then upper-cased, and at most 255 code points after that;
- `catalog_print_id`: a string, or null, read trimmed with blank read as null, and otherwise a hyphenated UUID read as lowercase, non-null only when `game` is `mtg`;
- `finish`: `nonfoil`, `foil`, `etched`, or the stored-only `unknown`;
- `condition`: `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, or `damaged`;
- `notes`: a string, or null, read trimmed with blank read as null, and at most 255 code points after that;
- `inserted_at` and `updated_at`: Timestamps, `updated_at` not earlier than `inserted_at`.

A Timestamp SHALL be exactly `YYYY-MM-DDTHH:MM:SSZ` in ASCII digits, with year `0001` to `9999`, a month and day that exist in the proleptic Gregorian calendar, hour `00` to `23`, and minute and second `00` to `59`. The `version` member SHALL be an integer only when its JSON number token matches `-?[0-9]+` exactly, compared as text, never through a floating-point value. To trim SHALL remove leading and trailing code points in exactly this set: U+0009 to U+000D, U+0020, U+0085, U+00A0, U+1680, U+2000 to U+200A, U+2028, U+2029, U+202F, U+205F, and U+3000. To upper-case SHALL apply the full Unicode 17.0 uppercase mapping with the unconditional multi-character mappings of SpecialCasing and no language-specific or context-dependent mapping. Lengths SHALL count Unicode code points after trimming and upper-casing; `id` is not trimmed. A text member holding U+0000 or an unpaired surrogate SHALL be invalid. A Copy member that may be null MAY be absent and SHALL then read as null. A Copy has no quantity member. Duplicate member names in any object, compared after unescaping, SHALL make the file malformed, and so SHALL more than 64 nested arrays and objects counting the top-level object as depth 1. The `format`, `game`, `finish`, and `condition` tokens SHALL be compared exactly, case-sensitive and untrimmed. Ordering by `id` SHALL mean ordinal order of the lowercase hyphenated text. Grimoire's writers SHALL write every member of every Copy with nulls explicit, members in the order listed here after the top-level members in the order listed here, and `copies` sorted by `id` in ascending lowercase text order; readers SHALL accept any valid JSON whitespace and member order.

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

### Requirement: Backup Format Versioning And Forward Compatibility

The `version` member SHALL name the whole backup contract. A reader built for version N SHALL refuse a file whose `version` is an integer above N as a newer version, and any other value other than a version it supports (a string, a number token that is not an integer such as `2.0` or `1e1`, zero, or a negative) as an unsupported version. A reader SHALL ignore members it does not know, at the top level and in every Copy. Within version 1, a writer MAY add a member only when a version 1 reader that ignores it restores the same copies; a new member that restore depends on, a new `game`, `finish`, or `condition` token, or a changed meaning MUST use a new version. A version 1 reader SHALL therefore treat an unknown token as the member's row error, never ignore it.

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

The repository SHALL keep the backup format's fixtures in `src/contracts/collection-backup/v1/`, outside every platform's test tree, so that every Grimoire platform's tests read the same files. The folder SHALL hold `schema.json` (an informative JSON Schema of version 1), `catalog.json` (the print facts every case assumes: id, Oracle card id, name, set code, collector number, and advertised finishes), `cases.json` (every case and its expected outcome), and backup files under `valid/`, `invalid/`, and `states/`. Each case SHALL name its file (or a generation rule for a file too large to commit), mode, platforms, catalog, the owner's collection before, and another owner's collection before when it needs one, and SHALL state the expected completeness, file-level issue, each row's action, target copy id, and issue codes, the totals, and the owner's and other owner's collections after apply. Expected outcomes SHALL live only in `cases.json`, never only in test code. A case MAY carry `expect.ios`, whose members replace the same-named members of the expected outcome on the iPhone app, for a rule the phone applies differently; a case whose print the catalog lacks SHALL carry it, naming a phone state that keeps the print id as written. The .NET tests SHALL run every case marked for the web against `expect` alone, SHALL check that every file an `expect.ios` names exists, and SHALL fail when `schema.json`'s members, enumerations, or limits differ from the server's format constants.

#### Scenario: Run the shared cases on the web

- **WHEN** the .NET test suite runs
- **THEN** every `cases.json` case marked for `web` previews and applies against PostgreSQL with exactly its expected outcome and resulting collections

#### Scenario: Drift between the schema and the code

- **WHEN** a change adds a finish token to the server's format constants without changing `schema.json`
- **THEN** the contract test fails

### Requirement: Collection Backup Export

The web SHALL export an owner's whole collection as one version 1 backup with `source` `web`, every game included, and no copy of another owner. Each `public.cards` row SHALL become one Copy: `id` and `catalog_print_id` lowercase hyphenated, `game`, `name`, `set_code`, `collector_number`, `finish`, `condition`, and `notes` as stored, and `inserted_at` and `updated_at` as stored in UTC whole seconds; `user_id` and `quantity` SHALL NOT be written. `exported_at` SHALL be the export's read instant in whole seconds. The export SHALL read in one read-only `REPEATABLE READ` transaction ordered by `id` and stream the document, flushing at least every 1,000 copies, so it never holds the whole file in memory. The web writer SHALL write exactly: the top-level members as compact JSON on the first line, ending in `"copies":[`; each Copy as compact JSON with no spaces on its own line, lines separated by `,` and a line feed; then a line holding `]}` and a final line feed. Strings SHALL be escaped exactly as `Utf8JsonWriter` escapes them with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`. Every authorization and availability check SHALL finish before the first byte is sent; a failure after that SHALL abort the response so the received file is not valid JSON. A flush that does not complete within 60 seconds, or a client disconnect, SHALL end the export the same way, roll back its transaction, and release its database connection. The export SHALL ignore query parameters.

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

- **WHEN** an owner exports a backup, then edits, deletes, and adds copies, then replaces with that backup against the same catalog and exports again
- **THEN** the two files are byte-identical apart from `exported_at`

#### Scenario: Round trip into another database

- **WHEN** an owner's backup replaces the empty collection of an owner on another database with the same catalog, and that owner exports
- **THEN** the two files are byte-identical apart from `exported_at`

#### Scenario: Round trip into another account on the same database

- **WHEN** an owner's backup replaces another account's collection on the same database while the first owner keeps their copies, and that account exports
- **THEN** the second file equals the first, apart from `exported_at`, after each id in the first is replaced by its derived id for that account and the copies are sorted again by the new ids

### Requirement: Backup Import Validation And Issue Codes

A backup import SHALL check the file before its rows, in this order, and report only the first file-level issue found: `file_too_large`, `invalid_encoding`, `malformed_json` (not one JSON value, trailing content, or a duplicate member name), `unsupported_format` (no top-level object or wrong `format`), `newer_version`, `unsupported_version`, `invalid_document` (`exported_at`, `source`, or `copies` absent or invalid), `too_many_copies`, `duplicate_copy_id` (two valid ids equal ignoring case, or, on the web, one valid id equal to an id in another copy's derived chain for the importing owner), `catalog_not_synced` (the catalog is not generally ready, observed as the CSV import observes it), then, for merge, `no_importable_copies` (no copies, or every copy has a row error), and for replace, `row_errors_block_replace` (any copy has a row error). After any of the first nine, no row SHALL be evaluated.

Each element of `copies` SHALL be one row, identified by its zero-based index and, when readable, its copy id. A row SHALL be skipped with exactly one error, the first of: `invalid_copy`, `invalid_id`, `invalid_game`, `invalid_name`, `invalid_set_code`, `invalid_collector_number`, `invalid_print_id`, `print_game_mismatch`, `invalid_finish`, `invalid_condition`, `invalid_notes`, `invalid_timestamp`. A valid row SHALL carry, in this order, any of the warnings `print_not_in_catalog` (its print is not an MTG Scryfall print in the catalog), `identity_from_catalog` (its print resolves and the print's canonical name, set code, or collector number differs from the row's, naming the differing members in the order `name`, `set_code`, `collector_number`), `finish_not_offered` (its print resolves and advertises at least one finish but not the row's concrete finish), `future_timestamp` (`updated_at` more than 24 hours after the server's clock), `same_time_differs` (merge, defined there), and `print_link_removed` (an `update` would write no print over a stored copy that has one, naming the stored print). A warning SHALL never skip a row.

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

A backup import SHALL write each importable row as a restore, not as a create or update under the collection's create rules. The written copy SHALL take: the restored copy id; the importing owner; the row's `game`; the print's canonical name, set code, and collector number when the print resolves, else the row's normalized values; the resolved print, else, on the web, no print (the iPhone app instead keeps an unresolved print id as written, by the `ios-application` requirement "Phone Backup Keeps Unresolved Print Links"); the row's `finish` and `condition` as written, including `unknown` and a finish the print does not advertise; the row's normalized notes; quantity one; and the row's `inserted_at` and `updated_at` exactly. Restored copies SHALL group with other copies by the normal grouping rule. The import SHALL compare a row with a stored copy using the values it would write.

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

In merge mode, a backup import SHALL, for each importable row, find the owner's copy with the row's id, else the owner's copy with each id of the row's derived chain, in order (Copy Identity Across Owners), and then:

- with no such copy, `create` it;
- when the stored `updated_at` is strictly earlier than the row's, `update` the copy to the row's values;
- when they are equal, keep the stored copy as `unchanged`, adding `same_time_differs` when any other member differs;
- when the stored `updated_at` is later, keep the stored copy as `kept_newer`.

Merge MUST NOT delete any copy. A skipped row SHALL be skipped only, and the other rows SHALL still apply.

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

- **WHEN** an owner merges a backup, then previews the same file again, and no other account holds all nine derived-chain ids of any of its rows
- **THEN** every row is `unchanged` and applying writes nothing

### Requirement: Backup Import Replace Mode

In replace mode, a backup import SHALL make the owner's collection equal the file: each row's target copy SHALL be created when absent, updated when any member differs (timestamps included), and left `unchanged` when every member is equal; and every copy of the owner that is not a row's target SHALL be deleted. A replace preview with any row error MUST NOT be complete (`row_errors_block_replace`), so a skipped row can never become a deletion. A file with no copies SHALL be a complete replace that deletes every copy of the owner.

#### Scenario: Replace a collection

- **WHEN** an owner holding copies A, B, and C replaces with a file holding a changed A and a new D
- **THEN** the preview shows A `update`, D `create`, and two copies to delete, and the apply leaves exactly A and D, equal to the file

#### Scenario: Refuse a replace with a bad row

- **WHEN** a replace preview's file has one row with `invalid_finish`
- **THEN** the preview reports `row_errors_block_replace` and cannot be applied

#### Scenario: Replace twice with one file

- **WHEN** an owner replaces with a file, then previews a replace with the same file, and no other account holds all nine derived-chain ids of any of its rows
- **THEN** every row is `unchanged` and nothing is deleted

#### Scenario: Replace with an empty backup

- **WHEN** an owner with five copies previews a replace with a backup holding no copies
- **THEN** the preview is complete with five copies to delete

### Requirement: Backup Import Copy Identity Across Owners

A backup import's preview, apply answer, and error answers MUST NOT reveal whether another owner holds a copy id: each SHALL be the same whether or not one does. Every read and update SHALL carry the importing owner's predicate, and an insert MAY conflict on another owner's id. A row's derived id SHALL be the UUID version 5 with namespace `7960c602-fd6f-4abf-b58b-19c373d9f467` and name the UTF-8 text `<owner id>/<row id>`, both lowercase hyphenated. A row's derived chain SHALL be its derived id followed by the UUIDs version 5 in the same namespace named `<owner id>/<row id>/<n>` for `n` from 1 to 8. A row SHALL find the owner's copy by its id, then by each derived-chain id in order. A created row SHALL be written under its own id when no copy holds it, otherwise under the first derived-chain id no copy holds, and when all nine are held, under a new random version 4 id; a conflict MUST NOT fail the apply. The preview SHALL show a created row as `create` whether or not another owner holds its id. The written id MAY show in the importing owner's later exports.

#### Scenario: Import another account's backup

- **WHEN** an owner merges a backup whose copy ids another owner's copies hold
- **THEN** the preview shows each as `create`, the apply writes them under their derived ids, and the other owner's copies are unchanged

#### Scenario: Merge that backup again

- **WHEN** the owner merges the same backup a second time
- **THEN** every row finds the owner's copy by its derived id and is `unchanged`

#### Scenario: A planted derived id

- **WHEN** another account holds a row's id and that row's derived id for the importing owner
- **THEN** the apply succeeds, writes the copy under the first numbered derived-chain id, answers the same counts as if no id were held, and a repeat merge finds that copy as `unchanged`

#### Scenario: Every derived-chain id planted

- **WHEN** another account holds a row's id and all nine of its derived-chain ids for the importing owner
- **THEN** the apply succeeds and writes the copy under a random version 4 id, and a later merge of the same file shows that row as `create` again

### Requirement: Backup Import Preview And Verified Apply

The server SHALL hold no backup preview between requests. A preview SHALL run in one read-only `REPEATABLE READ` transaction and MUST NOT change the collection. It SHALL answer the mode, completeness, the source hash (lowercase SHA-256 hex of the file's bytes as received), a preview fingerprint, the document header, the totals (copies read, to create, to update, unchanged, kept newer, skipped, to delete), every issue's count by severity and code, the first 1,000 issues by row index, and the first 2,000 change groups (created, updated, and deleted copies grouped by action and the eight grouping fields, with their copy counts), each list with a truncation flag. The fingerprint SHALL be a SHA-256 over a canonical text of the mode, the source hash, a digest of every copy of the owner (every member, ordered by id), completeness, every row's index, copy id, action, target id, resolved print, written name, set code, collector number, finish, and condition, and every issue's severity, code, and row index.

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

The backup import SHALL be served only through `POST /app-api/collection/backup/preview` and `POST /app-api/collection/backup/apply`, under the authenticated-user policy, the application request protection, the collection gate, and Problem Details, with no bearer transport. Each SHALL take a `multipart/form-data` body with exactly one `file` part and one `mode` part (`merge` or `replace`); the apply SHALL also take `previewFingerprint`, 64 lowercase hex characters. Members, Problem extension members, and validation keys SHALL be camelCase, and enumerated values snake_case.

- A preview MUST answer `200` with the preview, complete or not.
- A committed apply MUST answer `200` with `copiesCreated`, `copiesUpdated`, `copiesDeleted`, `copiesUnchanged`, `copiesKeptNewer`, and `copiesSkipped`.
- A stale apply MUST answer `409` with `urn:grimoire:problem:collection-backup-stale`, judged before completeness.
- An incomplete apply MUST answer `422` with `urn:grimoire:problem:collection-backup-incomplete` and the rebuilt preview as the `preview` member.
- A missing, repeated, or invalid `file`, `mode`, or `previewFingerprint` MUST answer `400` `urn:grimoire:problem:validation` keyed by that member.
- A body over 67,174,400 bytes MUST answer `413` `urn:grimoire:problem:payload-too-large`; a file over 67,108,864 bytes within that limit MUST produce a preview with `file_too_large`.
- The collection-unavailable and collection-conflict outcomes MUST answer as for other collection mutations.

#### Scenario: Call the backup import with a bearer token

- **WHEN** a caller with a valid bearer token and no browser session calls either backup import route
- **THEN** the application answers `401` Problem Details without reading or writing collection data

#### Scenario: Apply without a mode

- **WHEN** an apply request has a `file` and a `previewFingerprint` but no `mode`
- **THEN** the application answers `400` validation keyed by `mode` and writes nothing

#### Scenario: Apply a stale and incomplete request

- **WHEN** an apply carries a file with a file-level problem and a fingerprint that matches no preview
- **THEN** the application answers `409` `collection-backup-stale` and writes nothing

### Requirement: ManaBox CSV Import Rules For Every Client

Every Grimoire client that imports a ManaBox CSV export SHALL apply the rules of the `collection-management` requirements "Scanner Export Collection Import" and "Collection Import Resolution And Field Mapping": the same file limits, header matching, file-level codes, print resolution, field mapping, row errors, and warnings, in the same order. A ManaBox CSV import SHALL only add copies; updating and deleting copies belong to the backup import alone.

#### Scenario: One mapping on every client

- **WHEN** a ManaBox row has `Condition` `excellent` and `Foil` `foil` for a print that offers foil
- **THEN** every Grimoire client maps it to condition `light_played` and finish `foil`, as the web does
