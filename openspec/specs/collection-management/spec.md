# collection-management Specification

## Purpose
TBD - created by archiving change baseline-grimoire-current-capabilities. Update Purpose after archive.
## Requirements
### Requirement: Owner-Scoped Collection Boundary

The system SHALL associate every physical collection copy with exactly one canonical owner. Collection reads and mutations MUST be scoped to the authenticated owner and MUST NOT reveal or mutate another owner's copies. The one exception is a backup import's insert whose copy id another owner already holds: the importing owner's later exports MAY show the fresh id written instead, and a later preview of the same file MAY plan that row `create` again, as the `collection-portability` requirement "Backup Account Marker And Copy Ids" allows; the import never changes the other owner's copy.

#### Scenario: List an owner's collection

- **WHEN** an authenticated owner requests their collection
- **THEN** the system returns only groups formed from that owner's physical copies

#### Scenario: Address another owner's copy

- **WHEN** an owner attempts to read, update, or delete a physical-copy identifier owned by someone else
- **THEN** the system returns no collection group for that identifier and leaves the other owner's copies unchanged

### Requirement: Per-Copy Persistence And Exact Grouping

The system SHALL represent each owned physical copy separately and SHALL persist every newly created physical-copy record with a per-record quantity of one. Collection reads SHALL group copies only when their persisted `game`, `name`, `set_code`, `collector_number`, `catalog_print_id`, `finish`, `condition`, and `notes` values are all equal.

#### Scenario: Create several identical copies

- **WHEN** an owner successfully creates a collection entry with quantity three
- **THEN** the system persists three separately identifiable physical copies, each with per-record quantity one, and returns one group with a copy count of three

#### Scenario: Keep materially different copies separate

- **WHEN** two copies differ in any grouping field, including finish, condition, or notes
- **THEN** the system returns them in separate collection groups

#### Scenario: Address a group through one of its physical copies

- **WHEN** an owner requests a persisted physical-copy identifier
- **THEN** the system returns the complete matching group and retains the requested physical-copy identifier as the group's representative identifier

#### Scenario: Report grouped quantity

- **WHEN** the system returns a grouped collection summary
- **THEN** its copy count and compatibility quantity both equal the number of physical copies in the group

### Requirement: Catalog-Backed MTG Identity

The system SHALL require a valid catalog print reference for newly created or updated MTG collection identity. A valid catalog print reference MUST determine the stored game, card name, set code, and collector number, regardless of conflicting caller-supplied identity values. The one exception is a copy written by the backup import of the `collection-portability` capability, which restores a copy as its backup holds it: an MTG copy whose backup names no print, or a print the catalog does not hold, is restored with no catalog print and its own name, set code, and collector number, as a catalog replacement leaves such a copy. When a restored copy's print resolves, the print still determines its stored identity.

#### Scenario: Create an MTG group from a catalog print

- **WHEN** an owner creates a group with a valid catalog print reference and conflicting supplied identity text
- **THEN** the system stores game `mtg` and the catalog print's canonical name, set code, and collector number

#### Scenario: Submit an MTG identity without a catalog print

- **WHEN** an owner submits an MTG entry without a valid catalog print reference
- **THEN** validation fails and no collection copies are created or changed

#### Scenario: Submit an unknown catalog print

- **WHEN** an owner submits a catalog print reference that does not resolve to a known print
- **THEN** validation fails and no collection copies are created or changed

#### Scenario: Restore an unlinked MTG copy from a backup

- **WHEN** the backup import restores an MTG copy whose backup has a null `catalog_print_id`
- **THEN** the copy is stored with no catalog print and the backup's name, set code, and collector number

### Requirement: Manual Non-MTG Identity

The system SHALL support manually identified collection entries for games `pokemon`, `lorcana`, `yugioh`, and `other`. A manual non-MTG entry MUST have a non-blank card name and MAY omit set code, collector number, and catalog print reference.

#### Scenario: Create a manual non-MTG entry

- **WHEN** an owner submits an allowed non-MTG game and a non-blank card name without a catalog print reference
- **THEN** the system accepts the manual identity when all other collection fields are valid

#### Scenario: Submit a manual entry without a name

- **WHEN** an owner submits a non-MTG entry whose name is blank
- **THEN** validation fails and no collection copies are created or changed

### Requirement: Collection Field Normalization And Validation

The system SHALL trim card names and collector numbers, uppercase set codes, and normalize blank notes and blank catalog print references to no value. On creation, it SHALL default an omitted game to `mtg` and an omitted condition to `near_mint`. It MUST require an explicitly supplied positive integer quantity and one of the finishes `nonfoil`, `foil`, or `etched` for a new entry, and any supplied condition MUST be one of `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, or `damaged`. A copy restored by the backup import of the `collection-portability` capability is not a creation in this sense: it applies the same trimming, upper-casing, blank normalization, and condition list, carries no quantity (each restored copy is one record), requires every member its backup format requires instead of these defaults, and may keep the finish `unknown`.

#### Scenario: Apply creation defaults

- **WHEN** an owner creates an otherwise valid catalog-backed entry with quantity and finish but omits game and condition
- **THEN** the system stores game `mtg` and condition `near_mint`

#### Scenario: Omit a required creation field

- **WHEN** an owner creates an entry without an explicitly supplied quantity or finish
- **THEN** validation fails and no collection copies are created

#### Scenario: Normalize accepted identity values

- **WHEN** an owner submits otherwise valid identity values with surrounding whitespace, a lowercase set code, and blank optional text
- **THEN** the system stores trimmed identity text, an uppercase set code, and no value for blank notes or catalog print reference

#### Scenario: Submit a non-positive quantity

- **WHEN** an owner submits a quantity that is zero or negative
- **THEN** validation fails and no collection copies are created or changed

#### Scenario: Submit an unsupported condition or finish

- **WHEN** an owner submits a condition or finish outside the supported values
- **THEN** validation fails and no collection copies are created or changed

#### Scenario: Normalize a restored copy

- **WHEN** the backup import restores a copy whose set code is ` sta ` and whose notes are blank
- **THEN** the copy is stored with set code `STA` and no notes

### Requirement: Atomic Partial Group Mutation

The system SHALL treat supplied update fields as a partial group mutation, preserving omitted mutable fields except identity fields canonically derived when a newly selected catalog print replaces them. A successful update MUST apply the resulting identity and collection fields to the entire originally addressed group, resize its separately persisted copies to the requested positive quantity, and preserve the addressed physical-copy identifier. Creation and update MUST be atomic so that validation or persistence failure leaves the prior collection state unchanged.

#### Scenario: Change only a group's quantity

- **WHEN** an owner updates a group by supplying only a new positive quantity
- **THEN** the system preserves the group's omitted identity, finish, condition, and notes while adding or removing physical copies to match the new quantity

#### Scenario: Change a grouping field

- **WHEN** an owner successfully changes a grouping field for an existing group
- **THEN** the system applies the changed field to every physical copy in the originally addressed group and subsequent reads regroup copies by the resulting exact identity

#### Scenario: Reject an invalid partial update

- **WHEN** any supplied update value fails collection validation
- **THEN** the system leaves all physical copies in the originally addressed group unchanged

### Requirement: Whole-Group Deletion

The system SHALL interpret deletion through a physical-copy identifier on the delete routes (`DELETE /api/v1/cards/{id}` and `DELETE /app-api/collection/cards/{id}`) as deletion of the complete matching group for that owner. Exact add undo is not a delete route: it removes only the listed copies ("Exact Add Undo").

#### Scenario: Delete an owned group

- **WHEN** an owner deletes a physical-copy identifier in one of their groups
- **THEN** the system removes every physical copy with that group's exact grouping identity

#### Scenario: Delete an absent group

- **WHEN** an owner deletes an identifier that does not resolve within their collection
- **THEN** the system reports that no group was found and leaves the collection unchanged

#### Scenario: Undo leaves the rest of the group

- **WHEN** an owner holding three copies in one group adds one more of the same identity and undoes that add
- **THEN** only the added copy is removed and the group holds three copies

### Requirement: Finish-Aware And Condition-Aware Valuation

The system SHALL derive a catalog-backed group's base USD unit price from its finish: `nonfoil` uses the regular USD price, `foil` uses the foil price with regular-price fallback, and `etched` uses the etched price with foil-price then regular-price fallback. It SHALL estimate group value as base unit price multiplied by copy count and by the condition multiplier: `mint` 1.10, `near_mint` 1.00, `light_played` 0.85, `moderately_played` 0.70, `heavily_played` 0.50, and `damaged` 0.30.

#### Scenario: Value a priced group

- **WHEN** a catalog-backed group has an applicable finish price, a supported condition, and one or more copies
- **THEN** the system marks the group `priced` and reports its base unit price and calculated group value

#### Scenario: Apply finish-price fallback

- **WHEN** the selected foil or etched price is absent and a defined fallback price is available
- **THEN** the system uses the first available fallback in the finish-specific order

#### Scenario: Value a catalog-backed group with unknown finish

- **WHEN** an existing catalog-backed group is stored with finish `unknown`
- **THEN** the system marks the group `missing_finish` and reports no unit or estimated value

#### Scenario: Value a group without an applicable catalog price

- **WHEN** a group has no catalog print, no applicable price after fallback, or no condition multiplier
- **THEN** the system marks the group `missing_price` and reports no unit or estimated value

### Requirement: Collection Aggregates And Ordering

The system SHALL report total physical copies, unique exact-identity groups (`unique_cards`), different cards (`different_cards`), priced groups, groups missing finish, groups missing price, and total USD value. Different cards MUST count each card once whatever its print, finish, condition, or notes: groups whose catalog print is known count once per Oracle card, and every other group counts once per game and card name, compared lower-cased by the invariant culture. Total USD value MUST sum only priced group estimates. The default collection order SHALL be case-insensitive name followed by set code, collector number, finish, condition, and notes with absent notes last; an explicit value order SHALL place available estimated values from highest to lowest and unavailable values last, with ties ordered by the same name, set code, collector number, finish, condition, and notes key.

#### Scenario: Summarize a mixed collection

- **WHEN** an owner's collection contains priced and unpriced groups with multiple physical copies
- **THEN** aggregate counts reflect groups and physical copies separately, and total USD value includes only the priced group estimates

#### Scenario: Count different cards

- **WHEN** an owner holds one Oracle card in two prints, one of them in foil and nonfoil, and holds a manual Pokemon card named `Abra` in two conditions, once spelled `abra`
- **THEN** the summary reports five groups as `unique_cards` and two cards as `different_cards`

#### Scenario: Keep the count when a condition is corrected

- **WHEN** an owner changes a group's condition so that it joins another group of the same print
- **THEN** `unique_cards` falls by one and `different_cards` does not change

#### Scenario: Use default collection ordering

- **WHEN** an owner requests the collection without an explicit value order
- **THEN** the system orders groups by name, set code, collector number, finish, condition, and notes

#### Scenario: Order collection by value

- **WHEN** an owner requests highest-value ordering
- **THEN** the system returns priced groups by descending estimated value, unavailable values last, and ties ordered by the name-and-identity key

### Requirement: Authenticated Collection Maintenance Journeys

The browser experience SHALL allow an authenticated owner to list, view, create, edit, and delete their collection groups. It SHALL provide exact catalog-print selection for MTG entries and manual identity entry for supported non-MTG games. From the catalog it SHALL offer single-card and pack add contexts, an opened-set selection for pack adds, an add-print dialog on catalog detail pages, and a re-identification flow that returns an MTG group without a catalog print to the catalog to select its print. Deleting a group SHALL require a confirmation. The confirmation SHALL name the number of copies to be deleted, save and add another SHALL be offered only in the add-print dialog and SHALL keep every catalog filter except the search text and page, and replacing the print while editing an existing group SHALL keep the group's quantity, condition, and notes.

#### Scenario: Add an MTG print to the collection

- **WHEN** an authenticated owner selects an exact MTG catalog print
- **THEN** the browser locks identity to that print and allows the owner to choose quantity, a print-compatible finish, condition, and notes before saving

#### Scenario: Add a manual non-MTG card

- **WHEN** an authenticated owner chooses a supported non-MTG game
- **THEN** the browser allows manual name, optional set and collector details, quantity, finish, condition, and notes before saving

#### Scenario: Change the selected MTG print before saving

- **WHEN** an owner changes the add-print dialog's print (its `catalog_print_id` URL value) while creating a collection entry
- **THEN** the browser resets quantity to one, selects the new print's default compatible finish, resets condition to `near_mint`, and clears notes

#### Scenario: Change the print of an existing group

- **WHEN** an owner replaces the catalog print while editing an existing group
- **THEN** the browser keeps quantity, condition, and notes, keeps the finish when the new print offers it, and otherwise selects the new print's default compatible finish

#### Scenario: Add a print from a catalog detail page

- **WHEN** an authenticated owner chooses to add a print from a catalog detail page
- **THEN** the browser opens an add-print dialog locked to that print and, after saving, closes it and stays on the catalog page

#### Scenario: Add pack cards from an opened set

- **WHEN** an owner in the pack add context chooses an opened set and saves a print with save and add another
- **THEN** the browser returns to the catalog list in the pack context with the opened set kept

#### Scenario: Keep catalog filters after save and add another

- **WHEN** an owner in the pack add context saves a print from the add-print dialog with save and add another while other catalog filters, a search text, and a page are set
- **THEN** the browser returns to the catalog list in the pack context with the opened set and the other filters kept, and without the search text and page

#### Scenario: Pack add before choosing a set

- **WHEN** an owner is in the pack add context without an opened set
- **THEN** the catalog list withholds results and prompts the owner to choose the opened set

#### Scenario: Re-identify an MTG group without a catalog print

- **WHEN** an owner edits an MTG group that has no catalog print
- **THEN** the browser sends the owner to the catalog with a re-identification banner, and selecting a print returns to the edit form locked to that print

#### Scenario: Delete a collection group

- **WHEN** an owner deletes a group from the collection list
- **THEN** the browser asks for confirmation, and only a confirmation deletes the whole group

#### Scenario: Name the copy count when deleting

- **WHEN** an owner deletes a three-copy group from the collection list
- **THEN** the confirmation names the three copies to be deleted

### Requirement: Deterministic Representative Copy And Group Resizing

The system SHALL choose a group's representative copy and resize a group deterministically. A grouped list SHALL identify each group by its lowest copy identifier in lowercase text order. A single-group read SHALL keep the requested copy identifier. A create SHALL return the resulting group, including copies that already shared the new identity, under the lowest identifier among the copies it inserted. An update SHALL order the addressed group's copies by insertion time and then identifier, keep the addressed copy plus the oldest other copies up to the requested quantity, delete the surplus copies, insert new copies for any increase, write the resulting fields to every kept copy, and return the group under the addressed identifier. Copy timestamps SHALL be truncated to whole seconds.

#### Scenario: Reduce a group's quantity

- **WHEN** an owner updates a five-copy group through one of its newer copies with quantity two
- **THEN** the addressed copy and the oldest other copy remain, the three other copies are deleted, and the response identifies the group by the addressed copy

#### Scenario: Create into an existing identity

- **WHEN** an owner creates two copies whose grouping fields match an existing three-copy group
- **THEN** the response reports a five-copy group identified by the lower of the two inserted copy identifiers

#### Scenario: List groups by representative

- **WHEN** an owner lists a group whose copies have several identifiers
- **THEN** the group's identifier is the lowest of them in lowercase text order

### Requirement: Catalog Replacement Keeps Collection Copies

A collection copy's catalog reference SHALL be declared into the catalog print table with `ON DELETE SET NULL`. When catalog replacement removes a referenced print, the system SHALL keep every affected copy with its identifier, stored name, set code, collector number, finish, condition, notes, and timestamps, and SHALL set only its catalog reference to no value. Affected copies SHALL then group apart from copies still linked to a print and SHALL be valued `missing_price`. An update of such an MTG group SHALL require a valid catalog print before it is saved.

#### Scenario: Replace the catalog without a referenced print

- **WHEN** a catalog replacement omits a print that an owner's copies reference
- **THEN** the replacement completes, the copies keep their rows and stored identity with no catalog reference, and the group is valued `missing_price`

#### Scenario: Repair an unlinked MTG group

- **WHEN** an owner updates an MTG group whose print was removed without supplying a valid catalog print
- **THEN** the update fails with the catalog reference validation error and the group is unchanged

### Requirement: Catalog Finish Availability And Unknown Finish

For a catalog-backed MTG entry whose print declares at least one available finish, the system SHALL accept only the declared `nonfoil`, `foil`, or `etched` finishes. When all three finish-availability flags for a print are false, the system SHALL accept any of those three concrete finishes. The system MUST reject `unknown` for new entries and changes from a known finish, while allowing an existing group stored with finish `unknown` to retain that value during other updates. The browser labels the `unknown` finish "Unknown" and offers it only on the edit form of an existing group stored with finish `unknown`. The backup import of the `collection-portability` capability is the one exception: it restores a copy's finish exactly as its backup holds it, `unknown` included, and keeps a concrete finish its print does not advertise, reporting that with the `finish_not_offered` warning instead of refusing the copy.

#### Scenario: Select an advertised catalog finish

- **WHEN** an owner submits a concrete finish advertised by the selected catalog print
- **THEN** the system accepts that finish when the remaining fields are valid

#### Scenario: Select an unavailable catalog finish

- **WHEN** a catalog print advertises one or more finishes and the owner submits a different concrete finish
- **THEN** validation fails and no collection copies are created or changed

#### Scenario: Use a concrete finish when availability is unknown

- **WHEN** all finish-availability flags for a catalog print are false and the owner submits `nonfoil`, `foil`, or `etched`
- **THEN** the system accepts the concrete finish when the remaining fields are valid

#### Scenario: Retain an unknown finish

- **WHEN** an existing group is stored with finish `unknown` and an owner submits an otherwise valid update without changing that finish
- **THEN** the system permits the update and retains finish `unknown`

#### Scenario: Introduce an unknown finish

- **WHEN** an owner creates a new group with finish `unknown` or changes a known finish to `unknown`
- **THEN** validation fails and no collection copies are created or changed

#### Scenario: Restore a stored-only unknown finish

- **WHEN** the backup import restores a copy whose backup holds finish `unknown`
- **THEN** the copy is stored with finish `unknown` and is valued `missing_finish`

#### Scenario: Restore a finish the print no longer offers

- **WHEN** the backup import restores an `etched` copy of a print that advertises only nonfoil and foil
- **THEN** the copy is stored as `etched` and its preview row carries `finish_not_offered`

### Requirement: Serialized Group Mutation

Every collection create, update, delete, and exact add undo SHALL run in one database transaction serialized with every other mutation of the same owner. An undo locks the caller's listed copies instead of an addressed copy's group, and references no catalog print. Inside the transaction the system SHALL hold any referenced catalog print against concurrent removal before it locks any collection row, then re-read and lock the addressed copy and its whole group, re-verify them, validate the resulting state, write, and commit. A deadlock detected by the database, or a re-verification that finds a referenced print no longer held, SHALL roll the mutation back and retry it once, and a second failure of either kind SHALL answer a collection conflict and write nothing. An addressed copy that no longer exists SHALL produce the not-found outcome. A catalog print removed before the reference is held SHALL produce the catalog reference validation error, never a server error. Any failure before commit MUST leave the owner's collection unchanged, and post-commit notifications MUST NOT undo a committed mutation.

#### Scenario: Concurrent updates of one group

- **WHEN** two updates of the same group commit concurrently
- **THEN** the resulting group equals applying the two updates one after the other, with no lost or duplicated copies

#### Scenario: Update races delete

- **WHEN** an update of a group and a delete of the same group run concurrently
- **THEN** either the delete removes the updated group or the update reports not found, and no orphaned copy remains

#### Scenario: Parallel identical creates

- **WHEN** fifty identical single-copy creates for one owner run in parallel
- **THEN** the owner's group holds exactly fifty more copies

#### Scenario: Create races catalog replacement

- **WHEN** a create referencing a print runs while a catalog replacement removes that print
- **THEN** either the create commits first and the replacement unlinks its copies, or the create fails with the catalog reference validation error, and neither side reports a server error

#### Scenario: Update races catalog replacement

- **WHEN** an update moves a group to another print while a catalog replacement removes both the group's current print and the new one
- **THEN** either the update commits and the replacement then unlinks the group; or the update fails with the catalog reference validation error; or, for a replacement that removes the prints in more than one statement, the database chooses the replacement as the deadlock victim, the replacement fails, and the group is left unchanged by it. The import finalize removes every print in one statement and cannot produce that deadlock. A single deadlock that aborts the update is retried once, and neither side reports a server error

#### Scenario: Deadlock retry exhausted

- **WHEN** an owner's mutation is chosen as the deadlock victim again on its single retry
- **THEN** the request answers the `409` collection conflict outcome, not a server error, and the owner's collection is unchanged

#### Scenario: Fault partway through a mutation

- **WHEN** a mutation fails after some of its write statements
- **THEN** the owner's collection is unchanged

#### Scenario: Undo races an update of the same copy

- **WHEN** an undo of a copy and an update of that copy's group run concurrently
- **THEN** either the undo removes the copy and the update then answers not found or leaves the group without it, or the update commits first and the undo keeps the copy and counts it as changed; no copy is both reported updated and deleted

### Requirement: Collection Input Bounds

Collection validation SHALL reject, as field validation errors, input the database cannot store or that would otherwise produce a server or transport error. `name`, `set_code`, `collector_number`, and `notes` longer than 255 characters SHALL fail with `should be at most 255 character(s)`. A `catalog_print_id` that is not a hyphenated UUID SHALL fail with `is invalid`. A `quantity` greater than 5,000 SHALL fail with `must be less than or equal to 5000`.

#### Scenario: Submit overlong notes

- **WHEN** an owner submits notes of 256 characters
- **THEN** the request fails validation on `notes` and nothing is written

#### Scenario: Submit a malformed print reference

- **WHEN** an owner submits a `catalog_print_id` that is not a UUID
- **THEN** the request fails validation on `catalog_print_id` with `is invalid`

#### Scenario: Submit an excessive quantity

- **WHEN** an owner creates or updates a group with quantity 5,001
- **THEN** the request fails validation on `quantity` and nothing is written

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

The server SHALL hold no import preview between requests. A preview MUST run in one read-only `REPEATABLE READ` transaction and MUST NOT change the collection. A preview response MUST be the collection import pipeline's envelope (`collection-portability` "Collection Import And Export Pipeline") for format `manabox-csv` and mode `add`, carrying as `sourceHash` the lowercase SHA-256 hex of the newline-normalized source bytes, and, in its `manaBoxCsv` section, every data record's line number, its row status (`importable` or `skipped`), resolved print with its canonical name, set code, and collector number, mapped finish, mapped condition, and copies, every issue with its severity, code, line number, and message, the totals (rows read, importable rows, skipped rows, copies to add, and distinct import groups by print, finish, and condition); the envelope carries the preview fingerprint and completeness. A preview MUST NOT return the source text; the client keeps the file it chose. A preview SHALL be complete only when it has no file-level problem and at least one importable record; skipped records alone MUST NOT block completion. The preview fingerprint SHALL be a SHA-256 over a canonical text of the source hash, completeness, every record's line number, status, resolved print, the print's canonical name, set code, and collector number, finish, condition, and copies, and every issue's severity, code, and line number.

An apply request MUST carry the same file again, the mode `add`, and the preview fingerprint, and MUST NOT be trusted for any print identifier. The apply SHALL run as one collection mutation serialized with every other mutation of the same owner. Inside its transaction, after taking the owner's serialization, the system SHALL re-parse and re-resolve the re-uploaded file against the current catalog, rebuild the preview, hold every resolved print against concurrent removal in ascending identifier order before it touches any collection row, and compare the rebuilt preview's fingerprint, all before any write. A fingerprint mismatch, or a resolved print the hold no longer finds, MUST answer stale; otherwise a rebuilt preview that is incomplete MUST answer incomplete; each writes nothing. The system SHALL then insert, for every importable record, one physical-copy record per copy with quantity one, the resolved print's identity, the mapped finish and condition, and no notes, so that the copies group with existing matching copies by the normal grouping rule. The ManaBox CSV import SHALL only add copies: it never updates or deletes a copy, and applying the same file twice adds its copies twice. Updating and deleting copies from a file belong only to the backup import of the `collection-portability` capability. A catalog print removed after resolution SHALL roll the apply back and answer stale. A deadlock SHALL be retried once, and a second deadlock SHALL answer the collection conflict outcome and write nothing. A committed apply SHALL answer the copies added, the groups touched, and the rows skipped, and SHALL notify mutation observers once with the create kind.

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

- **WHEN** an apply request carries a preview fingerprint that does not match the preview rebuilt from its file
- **THEN** the apply answers stale and the collection is unchanged

#### Scenario: Apply the same file twice

- **WHEN** the owner applies a complete preview, then previews and applies the same file again
- **THEN** both applies succeed and the collection holds the imported copies twice

#### Scenario: Apply an incomplete preview

- **WHEN** an apply request carries a file with a file-level problem and the fingerprint of that file's preview
- **THEN** the apply answers incomplete and writes nothing

#### Scenario: Collection unavailable during import

- **WHEN** an owner previews or applies an import while the collection gate fails
- **THEN** the route answers the collection-unavailable outcome and writes nothing

#### Scenario: The CSV import never updates

- **WHEN** an owner imports a ManaBox CSV whose record matches a print, finish, and condition they already hold with other notes
- **THEN** the import adds new copies and leaves every existing copy unchanged

#### Scenario: The preview omits the source text

- **WHEN** an owner previews a supported export
- **THEN** the envelope carries `sourceHash`, `previewFingerprint`, `complete`, and the `manaBoxCsv` section, and no `sourceText` member

### Requirement: Collection Import Browser Transport

The import SHALL be the `manabox-csv` format of the collection import pipeline of the `collection-portability` capability, served only through `POST /app-api/collection/import/manabox-csv/preview` and `POST /app-api/collection/import/manabox-csv/apply`, each of which takes a `multipart/form-data` body with exactly one `file` part and one `mode` part whose value is `add`, the apply also one `previewFingerprint` part, both under the authenticated-user policy, the application request protection on unsafe methods, and Problem Details failures. `POST /app-api/collection/import/preview` and `POST /app-api/collection/import/apply` SHALL NOT be served. Because no public `/api/v1` resource mirrors them, every request member, response member, Problem extension member, and validation field key MUST be camelCase; enumerated values stay lowercase snake_case tokens.

- A preview MUST answer `200` with the preview envelope, complete or not, including when the file has a file-level problem.
- A committed apply MUST answer `200` with the applied envelope whose `manaBoxCsv` section holds `copiesAdded`, `groupsTouched`, and `rowsSkipped`.
- A stale apply MUST answer `409` with `urn:grimoire:problem:collection-import-stale`. Staleness is judged before completeness.
- An incomplete apply MUST answer `422` with `urn:grimoire:problem:collection-import-incomplete`, carrying the rebuilt preview envelope as the `preview` extension member.
- A missing or malformed request member, such as no `file` part, more than one `file` part, a `mode` other than `add`, or a blank `previewFingerprint`, MUST answer `400` with `urn:grimoire:problem:validation` and camelCase field keys.
- A preview or apply body over 2,162,688 bytes MUST answer `413` with `urn:grimoire:problem:payload-too-large`. A file over the 2,097,152-byte import limit but within the body limit MUST instead produce a preview with `file_too_large`.
- The collection-unavailable and collection-conflict outcomes MUST answer as they do for other collection mutations.

#### Scenario: Call the import with a bearer token

- **WHEN** a caller with a valid bearer token and no browser session calls either import route
- **THEN** the application answers `401` Problem Details without reading or writing collection data

#### Scenario: Apply a forged and incomplete request

- **WHEN** an apply carries a file with a file-level problem and a fingerprint that matches no preview
- **THEN** the application answers `409` `collection-import-stale` and writes nothing

#### Scenario: Upload an oversized file within the body limit

- **WHEN** the owner uploads a 2,100,000-byte file for preview
- **THEN** the application answers `200` with a preview that reports `file_too_large` instead of `413`

#### Scenario: Call the moved routes' old addresses

- **WHEN** a signed-in owner sends `POST /app-api/collection/import/preview` or `POST /app-api/collection/import/apply`
- **THEN** the application answers the `/app-api` fallback's `404` and reads no collection data

#### Scenario: Send a JSON apply

- **WHEN** an apply request is JSON with `sourceText` and `previewFingerprint`
- **THEN** the application answers `400` validation keyed by `file` and writes nothing

### Requirement: Collection Search

The browser collection list route `GET /app-api/collection/cards` SHALL accept a search parameter `q`. The last value wins; it is trimmed, and blank or absent means no filter. With a non-blank `q`, the answer's `data` SHALL hold only the owner's groups whose card name, set code, or notes contain `q`, comparing both sides lower-cased by the invariant culture, in the requested sort. `meta.stats` and `meta.pricing` SHALL describe the whole collection either way. The answer's shape MUST be the same with and without `q`, and MUST NOT echo `q`; without a non-blank `q`, the answer MUST hold every group. A `q` longer than 200 Unicode code points after trimming MUST answer `400` validation naming `q` with "should be at most 200 character(s)". The collection gate MUST run before `q` is read. `/api/v1/cards` MUST ignore `q`.

#### Scenario: Search by part of a name

- **WHEN** an owner holding Lightning Bolt, Bolt Bend, and Counterspell lists with `q=BOLT`
- **THEN** the answer holds the Lightning Bolt and Bolt Bend groups only, and `meta.stats.unique_cards` and `meta.stats.different_cards` count all three

#### Scenario: Search by set code or notes

- **WHEN** an owner lists with `q=m10`, and then with `q=binder 3`
- **THEN** the first answer holds every group whose set code contains `m10` in any case, and the second every group whose notes contain `binder 3`

#### Scenario: Keep the unsearched answer unchanged

- **WHEN** an owner lists with no `q`, or with `q` of only spaces
- **THEN** the answer holds every group

#### Scenario: Refuse search text that is too long

- **WHEN** an owner lists with a `q` of 201 code points
- **THEN** the route answers `400` validation with `{"q": ["should be at most 200 character(s)"]}`

#### Scenario: Ignore search on the public API

- **WHEN** a bearer client lists `/api/v1/cards?q=bolt`
- **THEN** the answer holds every group of the owner, as without `q`

### Requirement: Owned Count Lookup

The application SHALL serve `GET /app-api/collection/owned-counts` to the Vue application only, under the authenticated-user policy and Problem Details, behind the collection gate. Its parameter `oracle_card_ids` SHALL hold 1 to 50 comma-separated hyphenated UUIDs in any letter case; the last value wins. It MUST answer `400` validation under `oracle_card_ids` with "can't be blank" when it is absent or blank, "should have at most 50 item(s)" for more than 50 identifiers counted before duplicates are removed, and "is invalid" for any identifier that is not a hyphenated UUID. Otherwise it SHALL answer `200` with one entry per distinct identifier, in request order: the identifier lower-cased, `copies` (the signed-in owner's copies whose catalog print belongs to that Oracle card, in any finish and condition, never counting a print-less copy), and `prints` (each such print the owner holds with its `copies`, sorted by the print identifier's text). An identifier the owner holds nothing of, or that names no Oracle card, MUST answer `copies` `0` and an empty `prints`. The route MUST count only the caller's copies.

#### Scenario: Count copies per card and per print

- **WHEN** an owner holding three nonfoil and one foil copy of one Lightning Bolt print and one copy of another print asks for Lightning Bolt and Counterspell
- **THEN** Lightning Bolt answers `copies` 5 with two prints of 4 and 1, and Counterspell answers `copies` 0 with no prints

#### Scenario: Refuse too many identifiers

- **WHEN** the request names 51 identifiers
- **THEN** the route answers `400` validation with `{"oracle_card_ids": ["should have at most 50 item(s)"]}`

#### Scenario: Refuse a malformed identifier

- **WHEN** the request names `abc` among valid identifiers
- **THEN** the route answers `400` validation naming `oracle_card_ids` with "is invalid"

#### Scenario: Count only the caller's copies

- **WHEN** another owner holds copies of a card and the caller holds none
- **THEN** the caller's answer for that card is `copies` 0

#### Scenario: Answer an unavailable collection

- **WHEN** the collection shape row is missing
- **THEN** the route answers the collection-unavailable outcome

### Requirement: Added Copy Identifiers On Browser Create

The browser create `POST /app-api/collection/cards` SHALL answer `201` with `data`, the created group's card representation (the same representation the public create answers under `data`), `added_copy_ids`, the identifiers of the copies this create inserted, lower-case and sorted by their text with an ordinal comparison, and `print_copy_count`, the owner's copies of the group's catalog print after the create in any finish and condition, counted in the create's transaction, or `null` when the group has no catalog print. The public create's answer MUST NOT change.

#### Scenario: Report the copies a create inserted

- **WHEN** an owner holding two copies of a print adds three more of it in another condition through the browser create
- **THEN** the answer's `added_copy_ids` holds the three new copy identifiers and no older one, and `print_copy_count` is 5

#### Scenario: Report no print count for a print-less copy

- **WHEN** an owner adds a copy with no catalog print through the browser create
- **THEN** `print_copy_count` is `null` and `added_copy_ids` holds one identifier

### Requirement: Exact Add Undo

The application SHALL serve `POST /app-api/collection/undo-add` to the Vue application only, under the authenticated-user policy, the application request protection, and Problem Details, behind the collection gate. Its body SHALL be `{"copy_ids": […]}` with 1 to 5000 hyphenated UUIDs; it MUST answer `400` validation under `copy_ids` with "can't be blank" when the list is absent, `null`, or empty, "is invalid" for a member that is not a hyphenated UUID string, a body that is not a JSON object, malformed JSON, or a content type other than JSON, and "should have at most 5000 item(s)" for more than 5000 members, and a body over 262,144 bytes MUST answer `413` payload too large. The undo SHALL run as a collection mutation under the owner's lock and delete each listed copy that belongs to the caller and has not been edited since it was inserted, and SHALL answer `200` with `removed_copies`, `changed_copies` (listed copies of the caller edited since their insert, which it MUST keep), and `missing_copies` (listed identifiers that name no copy of the caller, including another owner's copy, which it MUST NOT touch). Every statement that changes a copy SHALL set its `updated_at` later than its `inserted_at`, so a collection update records every copy it keeps as edited, even when it commits within the same second as that copy's insert. The one exception is the backup import of the `collection-portability` capability, which writes a restored copy's `inserted_at` and `updated_at` exactly as its backup holds them; a restored copy whose backup shows it unedited is unedited, and the undo treats it so. A copy whose catalog print a catalog replacement removed is not edited by that removal, so the undo SHALL still remove it. The undo MUST answer `409` collection conflict when its retry is exhausted, and MUST notify the mutation observers of a delete only when it removed at least one copy.

#### Scenario: Undo an add

- **WHEN** an owner adds two copies and sends their `added_copy_ids` to the undo route
- **THEN** both copies are gone, the answer is `removed_copies` 2, `changed_copies` 0, `missing_copies` 0, and every other copy of the owner is unchanged

#### Scenario: Keep a copy edited after the add

- **WHEN** an owner adds one copy, changes its condition at once, and then sends its identifier to the undo route
- **THEN** the copy stays, with the new condition, and the answer is `changed_copies` 1

#### Scenario: Never touch another owner's copy

- **WHEN** an owner sends the identifier of another owner's copy
- **THEN** that copy stays and the answer is `missing_copies` 1

#### Scenario: Undo twice

- **WHEN** an owner sends the same identifiers a second time
- **THEN** nothing is deleted and the answer counts them as missing

#### Scenario: Undo a copy whose print was replaced

- **WHEN** an owner adds a copy, a catalog import then removes its print so that the copy's `catalog_print_id` is cleared, and the owner sends its identifier to the undo route
- **THEN** the copy is deleted and the answer is `removed_copies` 1

#### Scenario: Refuse an oversized body

- **WHEN** the undo body is larger than 262,144 bytes
- **THEN** the route answers `413` payload too large and nothing is deleted

#### Scenario: Refuse a malformed body

- **WHEN** the undo body is not valid JSON, or is sent as `text/plain`
- **THEN** the route answers `400` validation with `{"copy_ids": ["is invalid"]}` and nothing is deleted

#### Scenario: Refuse an empty list

- **WHEN** the body is `{"copy_ids": []}`
- **THEN** the route answers `400` validation with `{"copy_ids": ["can't be blank"]}`

#### Scenario: A restore writes the backup's timestamps

- **WHEN** the backup import updates a copy to a backup row whose `inserted_at` and `updated_at` are equal
- **THEN** the stored copy's two timestamps are equal, and no other statement leaves a changed copy so
