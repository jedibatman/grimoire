## MODIFIED Requirements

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
