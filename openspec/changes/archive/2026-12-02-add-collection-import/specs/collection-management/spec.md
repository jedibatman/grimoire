## ADDED Requirements

### Requirement: Scanner Export Collection Import

The system SHALL let an authenticated owner add MTG copies to their collection from one uploaded ManaBox CSV export (a collection, binder, or list export). The file MUST be at most 2,097,152 bytes, MUST be valid UTF-8 (a leading byte-order mark is ignored), and MUST hold at most 10,000 data records after its header. It SHALL be read as RFC 4180 CSV with a comma delimiter, double-quote quoting, doubled quotes inside a quoted field, quoted line breaks, and `\r\n`, `\n`, or `\r` record ends; blank records are ignored. The first record is the header. Header names SHALL be matched by name, trimmed and case-insensitively, never by position, and the header MUST contain `Name`, `Set code`, `Collector number`, `Quantity`, `Foil`, and `Scryfall ID`, each once. `Condition`, `Language`, `Misprint`, `Altered`, `Signed`, and `Proxy` are recognized when present; every other column is ignored. The system MUST NOT accept another CSV shape, a text list, or a structured deck format through this import, and MUST NOT fetch a file from a URL.

A file-level problem SHALL make the whole preview not applyable and SHALL be reported with exactly one of these codes, checked in this order: `file_too_large`, `invalid_encoding` (bytes that are not valid UTF-8, or a control character other than tab, carriage return, or line feed), `malformed_csv` (such as an unterminated quoted field), `unsupported_csv_header` (naming every missing or duplicated required column), `too_many_rows`, `empty_import` (no header or no data record), `catalog_not_synced` (the catalog is not generally ready: no completed import with at least one set, judged by the shared catalog readiness observation the deck import uses), `import_too_large` (more than 25,000 copies across importable records), or `no_importable_rows` (every data record was skipped). `catalog_not_synced` affects only import resolution; it does not gate any other collection read or write.

#### Scenario: Read a current ManaBox collection export

- **WHEN** an owner uploads a ManaBox collection export whose header begins with `Binder Name,Binder Type` and includes the `Signed`, `Proxy`, and `Added` columns
- **THEN** the system reads it by header name, ignores the columns it does not use, and previews every data record

#### Scenario: Read an older ManaBox export

- **WHEN** an owner uploads a ManaBox export with the older fifteen-column header that has no binder, `Signed`, `Proxy`, or `Added` column
- **THEN** the system reads it by header name and previews every data record

#### Scenario: Refuse a CSV from another app

- **WHEN** an owner uploads a CSV whose header lacks `Scryfall ID` and `Foil`, such as a Dragon Shield export
- **THEN** the preview reports `unsupported_csv_header` naming the missing columns, resolves no row, and cannot be applied

#### Scenario: Refuse an oversized file

- **WHEN** an owner uploads a file of 2,097,153 bytes or one with 10,001 data records
- **THEN** the preview reports `file_too_large` or `too_many_rows` and cannot be applied

#### Scenario: Import before the catalog is synchronized

- **WHEN** an owner previews a supported export while no catalog import has completed
- **THEN** the preview reports `catalog_not_synced`, resolves no row, and cannot be applied, while the owner's collection list still reads normally

#### Scenario: Every record is skipped

- **WHEN** every data record of a supported export has a row error
- **THEN** the preview lists each record with its error, reports `no_importable_rows`, and cannot be applied

#### Scenario: Read quoted fields

- **WHEN** a record's `Name` field is quoted and contains a comma and a doubled quote
- **THEN** the system reads the name with the comma and one quote character

### Requirement: Collection Import Resolution And Field Mapping

The system SHALL resolve each data record to exactly one local catalog print without fuzzy or first-result matching. When `Scryfall ID` is a hyphenated UUID naming a local print, the record SHALL resolve to that print. Only prints of game `mtg` from provider `scryfall` are candidates, as for a manual create. Otherwise, the record SHALL resolve by `Set code`, compared trimmed and uppercased, and `Collector number`, compared trimmed and case-insensitively with leading `#` characters removed, only when exactly one local print has that pair and that print's card name or one of its face names equals `Name`, compared case-insensitively with whitespace collapsed and spaced `/` or `//` separators treated alike. A record that carried a `Scryfall ID` the catalog does not hold and resolved by set and collector number SHALL carry the warning `scryfall_id_not_in_catalog`.

The system SHALL map the record's fields as follows:

- **Quantity:** a decimal integer from 1 to 5,000, which becomes that many physical copies.
- **Finish:** `Foil` value `normal` or blank maps to `nonfoil`, `foil` to `foil`, and `etched` to `etched`, compared trimmed and case-insensitively. The mapped finish MUST satisfy the resolved print's finish availability as for any new entry.
- **Condition:** an absent `Condition` column or a blank value maps to `near_mint`. Values compare trimmed and case-insensitively: `mint` maps to `mint`, `near_mint` to `near_mint`, `excellent` to `light_played`, `good` to `moderately_played`, `light_played` to `heavily_played`, and `played` and `poor` to `damaged`.
- **Notes:** none; imported copies have no notes.
- **Unrecorded attributes:** on an importable record, a `Language` other than blank or `en` SHALL add the warning `language_not_recorded`, and a `Misprint`, `Altered`, `Signed`, or `Proxy` value of `true` SHALL add the warning `attribute_not_recorded` naming each such attribute. Neither changes the stored copy; a skipped record carries only its error.

A record SHALL be skipped, with exactly one of these error codes, when it has a field count other than the header's (`malformed_row`), an invalid quantity (`invalid_quantity`), an unrecognized `Foil` value (`invalid_finish`), an unrecognized `Condition` value (`invalid_condition`), no resolvable print (`print_not_found`), more than one local print for its set-and-collector pair (`ambiguous_print`), a single set-and-collector match whose card name differs from `Name` (`print_name_mismatch`), or a finish the print does not offer (`finish_unavailable`). Errors SHALL be checked in that order and the first one found reported.

#### Scenario: Resolve by Scryfall ID

- **WHEN** a record's `Scryfall ID` names a local print
- **THEN** the record resolves to that print, and the stored copies take that print's canonical name, set code, and collector number

#### Scenario: Resolve a foreign printing by set and collector number

- **WHEN** a record has `Language` `de`, a `Scryfall ID` the catalog does not hold, and a set code, collector number, and English name matching one local print
- **THEN** the record resolves to that local print with the warnings `scryfall_id_not_in_catalog` and `language_not_recorded`

#### Scenario: Refuse a mismatched set-and-collector match

- **WHEN** a record without a local `Scryfall ID` names a set code and collector number whose only local print is a different card
- **THEN** the record is skipped with `print_name_mismatch`

#### Scenario: Map a Cardmarket grade

- **WHEN** a record has `Condition` `excellent` and `Foil` `foil` for a print that offers foil
- **THEN** the record maps to condition `light_played` and finish `foil`

#### Scenario: Refuse an unavailable finish

- **WHEN** a record has `Foil` `etched` for a print that advertises only nonfoil and foil
- **THEN** the record is skipped with `finish_unavailable`

#### Scenario: Warn about unrecorded attributes

- **WHEN** a record has `Signed` `true` and `Proxy` `true`
- **THEN** the record is importable and carries `attribute_not_recorded` naming `Signed` and `Proxy`

### Requirement: Client-Held Collection Import Preview And Verified Apply

The server SHALL hold no import preview between requests. A preview MUST run in one read-only `REPEATABLE READ` transaction and MUST NOT change the collection. A preview response MUST carry the decoded source text (null when the file is not valid UTF-8), the lowercase SHA-256 hex of the newline-normalized source bytes, every data record's line number, its row status (`importable` or `skipped`), resolved print with its canonical name, set code, and collector number, mapped finish, mapped condition, and copies, every issue with its severity, code, line number, and message, the totals (rows read, importable rows, skipped rows, copies to add, and distinct import groups by print, finish, and condition), a preview fingerprint, and completeness. A preview SHALL be complete only when it has no file-level problem and at least one importable record; skipped records alone MUST NOT block completion. The preview fingerprint SHALL be a SHA-256 over a canonical text of the source hash, completeness, every record's line number, status, resolved print, the print's canonical name, set code, and collector number, finish, condition, and copies, and every issue's severity, code, and line number.

An apply request MUST carry the source text and the preview fingerprint, and MUST NOT be trusted for any print identifier. The apply SHALL run as one collection mutation serialized with every other mutation of the same owner. Inside its transaction, after taking the owner's serialization, the system SHALL re-parse and re-resolve the source text against the current catalog, rebuild the preview, hold every resolved print against concurrent removal in ascending identifier order before it touches any collection row, and compare the rebuilt preview's fingerprint, all before any write. A fingerprint mismatch, or a resolved print the hold no longer finds, MUST answer stale; otherwise a rebuilt preview that is incomplete MUST answer incomplete; each writes nothing. The system SHALL then insert, for every importable record, one physical-copy record per copy with quantity one, the resolved print's identity, the mapped finish and condition, and no notes, so that the copies group with existing matching copies by the normal grouping rule. The import SHALL only add copies. A catalog print removed after resolution SHALL roll the apply back and answer stale. A deadlock SHALL be retried once, and a second deadlock SHALL answer the collection conflict outcome and write nothing. A committed apply SHALL answer the copies added, the groups touched, and the rows skipped, and SHALL notify mutation observers once with the create kind.

#### Scenario: Preview leaves the collection unchanged

- **WHEN** an owner previews a supported export with 80 importable records and 3 skipped records
- **THEN** the response lists all 83 records with their statuses and issues, reports the totals, is complete, and the owner's collection is unchanged

#### Scenario: Apply a fresh preview

- **WHEN** the owner applies a complete preview whose fingerprint equals the preview rebuilt at apply time
- **THEN** one transaction adds every importable record's copies, skips the skipped records, and answers the copies added, groups touched, and rows skipped

#### Scenario: Imported copies join an existing group

- **WHEN** the owner already holds two near-mint nonfoil copies of a print with no notes and imports a record adding three near-mint nonfoil copies of that print
- **THEN** the collection shows one group of five copies

#### Scenario: Catalog changes between preview and apply

- **WHEN** a catalog import replaces the catalog after a complete preview so that a record now resolves differently or no longer resolves
- **THEN** the rebuilt fingerprint differs, the apply answers stale, and the collection is unchanged

#### Scenario: Forged apply

- **WHEN** an apply request carries a preview fingerprint that does not match the preview rebuilt from its source text
- **THEN** the apply answers stale and the collection is unchanged

#### Scenario: Apply the same file twice

- **WHEN** the owner applies a complete preview, then previews and applies the same file again
- **THEN** both applies succeed and the collection holds the imported copies twice

#### Scenario: Apply an incomplete preview

- **WHEN** an apply request carries the source text of a file with a file-level problem
- **THEN** the apply answers incomplete and writes nothing

#### Scenario: Collection unavailable during import

- **WHEN** an owner previews or applies an import while the collection gate fails
- **THEN** the route answers the collection-unavailable outcome and writes nothing

### Requirement: Collection Import Browser Transport

The import SHALL be served only through `POST /app-api/collection/import/preview`, which takes a `multipart/form-data` body with exactly one `file` part, and `POST /app-api/collection/import/apply`, which takes a JSON body with `sourceText` and `previewFingerprint`, both under the authenticated-user policy, the application request protection on unsafe methods, and Problem Details failures. Because no public `/api/v1` resource mirrors them, every request member, response member, Problem extension member, and validation field key MUST be camelCase; enumerated values stay lowercase snake_case tokens.

- A preview MUST answer `200` with the preview, complete or not, including when the file has a file-level problem.
- A committed apply MUST answer `200` with `copiesAdded`, `groupsTouched`, and `rowsSkipped`.
- A stale apply MUST answer `409` with `urn:grimoire:problem:collection-import-stale`. Staleness is judged before completeness.
- An incomplete apply MUST answer `422` with `urn:grimoire:problem:collection-import-incomplete`, carrying the rebuilt preview as the `preview` extension member.
- A missing or malformed request member, such as no `file` part, more than one `file` part, or a blank `sourceText`, MUST answer `400` with `urn:grimoire:problem:validation` and camelCase field keys.
- A preview body over 2,162,688 bytes or an apply body over 4,718,592 bytes MUST answer `413` with `urn:grimoire:problem:payload-too-large`. A file over the 2,097,152-byte import limit but within the body limit MUST instead produce a preview with `file_too_large`.
- The collection-unavailable and collection-conflict outcomes MUST answer as they do for other collection mutations.

#### Scenario: Call the import with a bearer token

- **WHEN** a caller with a valid bearer token and no browser session calls either import route
- **THEN** the application answers `401` Problem Details without reading or writing collection data

#### Scenario: Apply a forged and incomplete request

- **WHEN** an apply carries the source text of a file with a file-level problem and a fingerprint that matches no preview
- **THEN** the application answers `409` `collection-import-stale` and writes nothing

#### Scenario: Upload an oversized file within the body limit

- **WHEN** the owner uploads a 2,100,000-byte file for preview
- **THEN** the application answers `200` with a preview that reports `file_too_large` instead of `413`

