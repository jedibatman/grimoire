## MODIFIED Requirements

### Requirement: Owner-Scoped Collection Boundary

The system SHALL associate every physical collection copy with exactly one canonical owner. Collection reads and mutations MUST be scoped to the authenticated owner and MUST NOT reveal or mutate another owner's copies. The one exception is a backup import's insert whose copy id another owner already holds: the importing owner's later exports MAY show the fresh id written instead, and a later preview of the same file MAY plan that row `create` again, as the `collection-portability` requirement "Backup Account Marker And Copy Ids" allows; the import never changes the other owner's copy.

#### Scenario: List an owner's collection

- **WHEN** an authenticated owner requests their collection
- **THEN** the system returns only groups formed from that owner's physical copies

#### Scenario: Address another owner's copy

- **WHEN** an owner attempts to read, update, or delete a physical-copy identifier owned by someone else
- **THEN** the system returns no collection group for that identifier and leaves the other owner's copies unchanged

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
