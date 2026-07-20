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

The browser experience SHALL allow an authenticated owner to list, view, create, edit, and delete their collection groups. It SHALL provide exact catalog-print selection for MTG entries and manual identity entry for supported non-MTG games.

#### Scenario: Add an MTG print to the collection

- **WHEN** an authenticated owner selects an exact MTG catalog print
- **THEN** the browser locks identity to that print and allows the owner to choose quantity, a print-compatible finish, condition, and notes before saving

#### Scenario: Add a manual non-MTG card

- **WHEN** an authenticated owner chooses a supported non-MTG game
- **THEN** the browser allows manual name, optional set and collector details, quantity, finish, condition, and notes before saving

#### Scenario: Change the selected MTG print before saving

- **WHEN** an owner replaces the selected catalog print in the collection form
- **THEN** the browser resets quantity to one, selects the new print's default compatible finish, resets condition to `near_mint`, and clears notes
