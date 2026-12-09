## ADDED Requirements

### Requirement: Collection Search

The browser collection list route `GET /app-api/collection/cards` SHALL accept a search parameter `q`. The last value wins; it is trimmed, and blank or absent means no filter. With a non-blank `q`, the answer's `data` SHALL hold only the owner's groups whose card name, set code, or notes contain `q`, comparing both sides lower-cased by the invariant culture, in the requested sort. `meta.stats` and `meta.pricing` SHALL describe the whole collection either way. The answer's shape MUST NOT change and MUST NOT echo `q`; without a non-blank `q`, the answer MUST be the same as before this requirement. A `q` longer than 200 Unicode code points after trimming MUST answer `400` validation naming `q` with "should be at most 200 character(s)". The collection gate MUST run before `q` is read. `/api/v1/cards` MUST ignore `q`.

#### Scenario: Search by part of a name

- **WHEN** an owner holding Lightning Bolt, Bolt Bend, and Counterspell lists with `q=BOLT`
- **THEN** the answer holds the Lightning Bolt and Bolt Bend groups only, and `meta.stats.unique_cards` counts all three groups

#### Scenario: Search by set code or notes

- **WHEN** an owner lists with `q=m10`, and then with `q=binder 3`
- **THEN** the first answer holds every group whose set code contains `m10` in any case, and the second every group whose notes contain `binder 3`

#### Scenario: Keep the unsearched answer unchanged

- **WHEN** an owner lists with no `q`, or with `q` of only spaces
- **THEN** the answer holds every group, as it did before this requirement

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

The application SHALL serve `POST /app-api/collection/undo-add` to the Vue application only, under the authenticated-user policy, the application request protection, and Problem Details, behind the collection gate. Its body SHALL be `{"copy_ids": […]}` with 1 to 5000 hyphenated UUIDs; it MUST answer `400` validation under `copy_ids` with "can't be blank" when the list is absent, `null`, or empty, "is invalid" for a member that is not a hyphenated UUID string, a body that is not a JSON object, malformed JSON, or a content type other than JSON, and "should have at most 5000 item(s)" for more than 5000 members, and a body over 262,144 bytes MUST answer `413` payload too large. The undo SHALL run as a collection mutation under the owner's lock and delete each listed copy that belongs to the caller and has not been edited since it was inserted, and SHALL answer `200` with `removed_copies`, `changed_copies` (listed copies of the caller edited since their insert, which it MUST keep), and `missing_copies` (listed identifiers that name no copy of the caller, including another owner's copy, which it MUST NOT touch). Every statement that changes a copy SHALL set its `updated_at` later than its `inserted_at`, so a collection update records every copy it keeps as edited, even when it commits within the same second as that copy's insert. A copy whose catalog print a catalog replacement removed is not edited by that removal, so the undo SHALL still remove it. The undo MUST answer `409` collection conflict when its retry is exhausted, and MUST notify the mutation observers of a delete only when it removed at least one copy.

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

## MODIFIED Requirements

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
