# collection-management Specification

## Purpose
TBD - created by archiving change baseline-grimoire-current-capabilities. Update Purpose after archive.
## Requirements
### Requirement: Owner-Scoped Collection Boundary

The system SHALL associate every physical collection copy with exactly one canonical owner. Collection reads and mutations MUST be scoped to the authenticated owner and MUST NOT reveal or mutate another owner's copies.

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

The system SHALL require a valid catalog print reference for newly created or updated MTG collection identity. A valid catalog print reference MUST determine the stored game, card name, set code, and collector number, regardless of conflicting caller-supplied identity values.

#### Scenario: Create an MTG group from a catalog print

- **WHEN** an owner creates a group with a valid catalog print reference and conflicting supplied identity text
- **THEN** the system stores game `mtg` and the catalog print's canonical name, set code, and collector number

#### Scenario: Submit an MTG identity without a catalog print

- **WHEN** an owner submits an MTG entry without a valid catalog print reference
- **THEN** validation fails and no collection copies are created or changed

#### Scenario: Submit an unknown catalog print

- **WHEN** an owner submits a catalog print reference that does not resolve to a known print
- **THEN** validation fails and no collection copies are created or changed

### Requirement: Manual Non-MTG Identity

The system SHALL support manually identified collection entries for games `pokemon`, `lorcana`, `yugioh`, and `other`. A manual non-MTG entry MUST have a non-blank card name and MAY omit set code, collector number, and catalog print reference.

#### Scenario: Create a manual non-MTG entry

- **WHEN** an owner submits an allowed non-MTG game and a non-blank card name without a catalog print reference
- **THEN** the system accepts the manual identity when all other collection fields are valid

#### Scenario: Submit a manual entry without a name

- **WHEN** an owner submits a non-MTG entry whose name is blank
- **THEN** validation fails and no collection copies are created or changed

### Requirement: Collection Field Normalization And Validation

The system SHALL trim card names and collector numbers, uppercase set codes, and normalize blank notes and blank catalog print references to no value. On creation, it SHALL default an omitted game to `mtg` and an omitted condition to `near_mint`. It MUST require an explicitly supplied positive integer quantity and one of the finishes `nonfoil`, `foil`, or `etched` for a new entry, and any supplied condition MUST be one of `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, or `damaged`.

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

### Requirement: Catalog Finish Availability And Legacy Unknown Finish

For a catalog-backed MTG entry whose print declares at least one available finish, the system SHALL accept only the declared `nonfoil`, `foil`, or `etched` finishes. When all three finish-availability flags for a print are false, the system SHALL accept any of those three concrete finishes. The system MUST reject `unknown` for new entries and changes from a known finish, while allowing an existing legacy group already stored with `unknown` to retain that value during other updates.

#### Scenario: Select an advertised catalog finish

- **WHEN** an owner submits a concrete finish advertised by the selected catalog print
- **THEN** the system accepts that finish when the remaining fields are valid

#### Scenario: Select an unavailable catalog finish

- **WHEN** a catalog print advertises one or more finishes and the owner submits a different concrete finish
- **THEN** validation fails and no collection copies are created or changed

#### Scenario: Use a concrete finish when availability is unknown

- **WHEN** all finish-availability flags for a catalog print are false and the owner submits `nonfoil`, `foil`, or `etched`
- **THEN** the system accepts the concrete finish when the remaining fields are valid

#### Scenario: Retain a legacy unknown finish

- **WHEN** an existing legacy group already has finish `unknown` and an owner submits an otherwise valid update without changing that finish
- **THEN** the system permits the update and retains finish `unknown`

#### Scenario: Introduce an unknown finish

- **WHEN** an owner creates a new group with finish `unknown` or changes a known finish to `unknown`
- **THEN** validation fails and no collection copies are created or changed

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

The system SHALL interpret deletion through a physical-copy identifier as deletion of the complete matching group for that owner.

#### Scenario: Delete an owned group

- **WHEN** an owner deletes a physical-copy identifier in one of their groups
- **THEN** the system removes every physical copy with that group's exact grouping identity

#### Scenario: Delete an absent group

- **WHEN** an owner deletes an identifier that does not resolve within their collection
- **THEN** the system reports that no group was found and leaves the collection unchanged

### Requirement: Finish-Aware And Condition-Aware Valuation

The system SHALL derive a catalog-backed group's base USD unit price from its finish: `nonfoil` uses the regular USD price, `foil` uses the foil price with regular-price fallback, and `etched` uses the etched price with foil-price then regular-price fallback. It SHALL estimate group value as base unit price multiplied by copy count and by the condition multiplier: `mint` 1.10, `near_mint` 1.00, `light_played` 0.85, `moderately_played` 0.70, `heavily_played` 0.50, and `damaged` 0.30.

#### Scenario: Value a priced group

- **WHEN** a catalog-backed group has an applicable finish price, a supported condition, and one or more copies
- **THEN** the system marks the group `priced` and reports its base unit price and calculated group value

#### Scenario: Apply finish-price fallback

- **WHEN** the selected foil or etched price is absent and a defined fallback price is available
- **THEN** the system uses the first available fallback in the finish-specific order

#### Scenario: Value a catalog-backed group with unknown finish

- **WHEN** a catalog-backed legacy group has finish `unknown`
- **THEN** the system marks the group `missing_finish` and reports no unit or estimated value

#### Scenario: Value a group without an applicable catalog price

- **WHEN** a group has no catalog print, no applicable price after fallback, or no condition multiplier
- **THEN** the system marks the group `missing_price` and reports no unit or estimated value

### Requirement: Collection Aggregates And Ordering

The system SHALL report total physical copies, unique exact-identity groups, priced groups, groups missing finish, groups missing price, and total USD value. Total USD value MUST sum only priced group estimates. The default collection order SHALL be case-insensitive name followed by set code, collector number, finish, condition, and notes with absent notes last; an explicit value order SHALL place available estimated values from highest to lowest and unavailable values last, with ties ordered by the same name, set code, collector number, finish, condition, and notes key.

#### Scenario: Summarize a mixed collection

- **WHEN** an owner's collection contains priced and unpriced groups with multiple physical copies
- **THEN** aggregate counts reflect groups and physical copies separately, and total USD value includes only the priced group estimates

#### Scenario: Use default collection ordering

- **WHEN** an owner requests the collection without an explicit value order
- **THEN** the system orders groups by name, set code, collector number, finish, condition, and notes

#### Scenario: Order collection by value

- **WHEN** an owner requests highest-value ordering
- **THEN** the system returns priced groups by descending estimated value, unavailable values last, and ties ordered by the name-and-identity key

### Requirement: Authenticated Collection Maintenance Journeys

The browser experience SHALL allow an authenticated owner to list, view, create, edit, and delete their collection groups. It SHALL provide exact catalog-print selection for MTG entries and manual identity entry for supported non-MTG games. From the catalog it SHALL offer single-card and pack add contexts, an opened-set selection for pack adds, an add-print dialog on catalog detail pages, and a re-identification flow that returns an MTG group without a catalog print to the catalog to select its print. Deleting a group SHALL require a confirmation. On the target application, the confirmation SHALL name the number of copies to be deleted, save and add another SHALL be offered only in the add-print dialog and SHALL keep every catalog filter except the search text and page, and replacing the print while editing an existing group SHALL keep the group's quantity, condition, and notes.

#### Scenario: Add an MTG print to the collection

- **WHEN** an authenticated owner selects an exact MTG catalog print
- **THEN** the browser locks identity to that print and allows the owner to choose quantity, a print-compatible finish, condition, and notes before saving

#### Scenario: Add a manual non-MTG card

- **WHEN** an authenticated owner chooses a supported non-MTG game
- **THEN** the browser allows manual name, optional set and collector details, quantity, finish, condition, and notes before saving

#### Scenario: Change the selected MTG print before saving

- **WHEN** an owner changes the add-print dialog's print (its `catalog_print_id` URL value) while creating a collection entry
- **THEN** the browser resets quantity to one, selects the new print's default compatible finish, resets condition to `near_mint`, and clears notes

#### Scenario: Change the print of an existing group on the target

- **WHEN** an owner of the target application replaces the catalog print while editing an existing group
- **THEN** the browser keeps quantity, condition, and notes, keeps the finish when the new print offers it, and otherwise selects the new print's default compatible finish

#### Scenario: Add a print from a catalog detail page

- **WHEN** an authenticated owner chooses to add a print from a catalog detail page
- **THEN** the browser opens an add-print dialog locked to that print and, after saving, closes it and stays on the catalog page

#### Scenario: Add pack cards from an opened set

- **WHEN** an owner in the pack add context chooses an opened set and saves a print with save and add another
- **THEN** the browser returns to the catalog list in the pack context with the opened set kept

#### Scenario: Keep catalog filters after save and add another on the target

- **WHEN** an owner of the target application in the pack add context saves a print from the add-print dialog with save and add another while other catalog filters, a search text, and a page are set
- **THEN** the browser returns to the catalog list in the pack context with the opened set and the other filters kept, and without the search text and page

#### Scenario: Pack add before choosing a set

- **WHEN** an owner is in the pack add context without an opened set
- **THEN** the catalog list withholds results and prompts the owner to choose the opened set

#### Scenario: Re-identify a legacy MTG group

- **WHEN** an owner edits an MTG group that has no catalog print
- **THEN** the browser sends the owner to the catalog with a re-identification banner, and selecting a print returns to the edit form locked to that print

#### Scenario: Delete a collection group

- **WHEN** an owner deletes a group from the collection list
- **THEN** the browser asks for confirmation, and only a confirmation deletes the whole group

#### Scenario: Name the copy count when deleting on the target

- **WHEN** an owner of the target application deletes a three-copy group from the collection list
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

On the target application, a collection copy's catalog reference SHALL be declared into the catalog print table with `ON DELETE SET NULL`, as in the reference application. When catalog replacement removes a referenced print, the system SHALL keep every affected copy with its identifier, stored name, set code, collector number, finish, condition, notes, and timestamps, and SHALL set only its catalog reference to no value. Affected copies SHALL then group apart from copies still linked to a print and SHALL be valued `missing_price`. An update of such an MTG group SHALL require a valid catalog print before it is saved.

#### Scenario: Replace the catalog without a referenced print

- **WHEN** a target catalog replacement omits a print that an owner's copies reference
- **THEN** the replacement completes, the copies keep their rows and stored identity with no catalog reference, and the group is valued `missing_price`

#### Scenario: Repair an unlinked MTG group

- **WHEN** an owner updates an MTG group whose print was removed without supplying a valid catalog print
- **THEN** the update fails with the catalog reference validation error and the group is unchanged

### Requirement: Target Serialized Group Mutation

On the target application, every collection create, update, and delete SHALL run in one database transaction serialized with every other mutation of the same owner. Inside the transaction the system SHALL hold any referenced catalog print against concurrent removal before it locks any collection row, then re-read and lock the addressed copy and its whole group, re-verify them, validate the resulting state, write, and commit. A deadlock detected by the database, or a re-verification that finds a referenced print no longer held, SHALL roll the mutation back and retry it once, and a second failure of either kind SHALL answer a collection conflict and write nothing. An addressed copy that no longer exists SHALL produce the not-found outcome. A catalog print removed before the reference is held SHALL produce the catalog reference validation error, never a server error. Any failure before commit MUST leave the owner's collection unchanged, and post-commit notifications MUST NOT undo a committed mutation.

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

### Requirement: Target Collection Input Bounds

On the target application, collection validation SHALL reject input the database cannot store or the reference application answers with a server or transport error, as field validation errors. `name`, `set_code`, `collector_number`, and `notes` longer than 255 characters SHALL fail with `should be at most 255 character(s)`. A `catalog_print_id` that is not a hyphenated UUID SHALL fail with `is invalid`. A `quantity` greater than 5,000 SHALL fail with `must be less than or equal to 5000`.

#### Scenario: Submit overlong notes

- **WHEN** an owner submits notes of 256 characters
- **THEN** the request fails validation on `notes` and nothing is written

#### Scenario: Submit a malformed print reference

- **WHEN** an owner submits a `catalog_print_id` that is not a UUID
- **THEN** the request fails validation on `catalog_print_id` with `is invalid`

#### Scenario: Submit an excessive quantity

- **WHEN** an owner creates or updates a group with quantity 5,001
- **THEN** the request fails validation on `quantity` and nothing is written

