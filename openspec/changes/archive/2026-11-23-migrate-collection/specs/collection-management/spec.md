## ADDED Requirements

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

## MODIFIED Requirements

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
