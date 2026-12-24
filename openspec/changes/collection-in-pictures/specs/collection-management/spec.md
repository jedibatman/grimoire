## ADDED Requirements

### Requirement: Collection List Entries

`GET /app-api/collection/cards` SHALL answer the owner's collection as entries, each made from one or more groups. The parameter `by` SHALL choose the entry: `printing`, the default, makes one entry per catalog print, and `card` one per Oracle card. A group with no known catalog print joins only other such groups: for `printing`, those that share its game, name, set code, and collector number, and for `card`, those that share its game and name, with text compared lower-cased by the invariant culture. So the whole collection makes as many `card` entries as `different_cards` counts. Any other `by` value selects `printing`; the last value wins.

An entry MUST be made only from the groups that match the search and the filters, and its counts and value MUST cover only those. An entry SHALL carry:

- **Lead group:** `id`, a copy identifier of its lead group. For `printing`, the lead group is the one with the most copies. For `card`, it is the group with the most copies within the entry's lead printing, which is the printing with the most copies, then the higher value, then the default order. Ties between groups go to the default order.
- **Printing shown:** `catalog_print_id`, `oracle_card_id`, `game`, `name`, `set_code`, `collector_number`, `rarity`, and `image_uri`, all of the lead group's printing, with `null` for what a group without a catalog print does not have.
- **Counts:** `printing_count`, `group_count`, `copy_count`, and `finish_counts`, the copies of each finish held.
- **Value:** `estimated_value_usd` with its display text, the sum over the priced groups, `null` when none is priced; and `unpriced_copy_count`, the copies in groups without a value.
- **Notes:** `notes`, the distinct notes of its groups, in the default order.

The name order SHALL follow each entry's first group in the default order. The value order SHALL place entries with a value from highest to lowest and entries without one last, with ties in the name order. `meta` SHALL also carry `by`, `total_entries` (the entries the whole collection makes for that `by`), and `sets` (each set code held in the whole collection, with its catalog name and symbol address when known, and its copy count, by name). `meta.stats` and `meta.pricing` SHALL describe the whole collection whatever is asked. The answer is whole: it has no pages.

`/api/v1/cards` MUST ignore `by` and every filter, and its answer is unchanged.

#### Scenario: List one entry per printing

- **WHEN** an owner holds two nonfoil and one foil copy of Gleaming Splendor HOB 15 and one foil copy of HOB 239, and lists with no parameters
- **THEN** the answer holds two entries: HOB 15 with 3 copies, 2 groups, and the value of all three, and HOB 239 with 1 copy

#### Scenario: List one entry per card

- **WHEN** the same owner lists with `by=card`
- **THEN** the answer holds one Gleaming Splendor entry with 4 copies, 3 groups, and 2 printings, showing HOB 15, the printing with the most copies

#### Scenario: Break a tie between printings

- **WHEN** an owner holds one copy each of two printings of a card, priced at $2 and $20, and lists with `by=card`
- **THEN** the entry shows the $20 printing

#### Scenario: Add up a partly priced entry

- **WHEN** an entry has two copies worth $3 each and one copy with no price
- **THEN** its value is $6 and its `unpriced_copy_count` is 1

#### Scenario: List cards added by hand

- **WHEN** an owner holds a manual Pokemon card named `Abra` in two conditions, once spelled `abra`, with the same set code and number
- **THEN** they make one entry, with no print, image, or rarity

#### Scenario: Leave the public list alone

- **WHEN** a bearer client lists `/api/v1/cards?by=card&colors=U`
- **THEN** the answer holds every group of the owner in the default order, as without the parameters

### Requirement: Collection List Filters

`GET /app-api/collection/cards` SHALL accept the filters `sets`, `rarities`, `colors`, `types`, and `finishes`, each repeatable and also accepted with a `[]` suffix, trimmed, with blanks and repeats dropped. Values of one filter, except `colors`, widen it: a group matches when any of them fits. Different filters, and the search, narrow each other: a group MUST fit all of them.

- **`sets`** compares the group's set code, ignoring case.
- **`finishes`** compares the group's finish with `unknown`, `nonfoil`, `foil`, or `etched`.
- **`rarities`** compares the print's rarity, ignoring case.
- **`colors`** and **`types`** MUST follow the catalog list's color and type rules on the group's Oracle card: every chosen color is in its color identity, `C` alone means no color, `C` with another color fits nothing, and its type line contains any chosen type. The catalog list leaves some cards out altogether, such as art cards and memorabilia; the collection list MUST NOT, because the owner holds them.

A group with no catalog print fits no `rarities`, `colors`, or `types` filter. An unknown value, one the database cannot store included, fits nothing and is not an error. Each filter MUST take at most 100 values of at most 64 code points each after trimming; more answers `400` validation naming the parameter. The collection gate MUST run before any filter is read.

#### Scenario: Filter by color

- **WHEN** an owner holding a blue card, a blue and black card, and a red card lists with `colors=U`
- **THEN** the answer holds the first two, and with `colors=U&colors=B` only the second

#### Scenario: Count only what matches

- **WHEN** an owner with two nonfoil copies and one foil copy of one printing lists with `finishes=foil`
- **THEN** the entry has 1 copy and that copy's value, and `meta.stats.total_copies` still counts all three

#### Scenario: Combine filters and search

- **WHEN** an owner lists with `sets=lea&sets=m10&rarities=common&q=bolt`
- **THEN** the answer holds only groups from either set that are common and match `bolt`

#### Scenario: Agree with the catalog

- **WHEN** the same `colors` and `types` values filter the catalog list and a collection that holds one print of every card the catalog list can show
- **THEN** both answer the same Oracle cards

#### Scenario: Keep cards the catalog list leaves out

- **WHEN** an owner holds a blue memorabilia card, which the catalog list never shows, and lists with `colors=U`
- **THEN** the answer holds it

#### Scenario: Refuse too many values

- **WHEN** an owner lists with 101 different `sets` values
- **THEN** the route answers `400` validation naming `sets`

### Requirement: Collection Card With Its Other Copies

The browser item route `GET /app-api/collection/cards/{id}` SHALL add to its `print` the print's `image_uri`, `rarity`, and `icon_svg_uri`, and SHALL carry `other_groups`: every other group of the owner that belongs to the same card, in the default order, each with its card representation, `image_uri`, and `set_name`. Groups belong to the same card when their catalog prints share an Oracle card, or when neither has a catalog print and they share game and name, lower-cased by the invariant culture. The public item route's answer is unchanged, and `data` stays identical on both transports.

#### Scenario: Read a card held three ways

- **WHEN** an owner reads the nonfoil group of a card they also hold in foil and in another printing
- **THEN** `data` is the nonfoil group and `other_groups` holds the other two

#### Scenario: Keep other owners' copies out

- **WHEN** another owner holds the same card
- **THEN** none of that owner's groups appear in `other_groups`

## MODIFIED Requirements

### Requirement: Collection Aggregates And Ordering

The system SHALL report total physical copies, unique exact-identity groups (`unique_cards`), different cards (`different_cards`), priced groups, groups missing finish, groups missing price, and total USD value. Different cards MUST count each card once whatever its print, finish, condition, or notes: groups whose catalog print is known count once per Oracle card, and every other group counts once per game and card name, compared lower-cased by the invariant culture. Total USD value MUST sum only priced group estimates. The default collection order SHALL be case-insensitive name followed by set code, collector number, finish, condition, and notes with absent notes last; an explicit value order SHALL place available estimated values from highest to lowest and unavailable values last, with ties ordered by the same name, set code, collector number, finish, condition, and notes key. The browser list orders entries, not groups, by the rule "Collection List Entries" gives; the public list's order is unchanged.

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
- **THEN** the system returns priced entries by descending estimated value, unavailable values last, and ties ordered by the name-and-identity key

### Requirement: Collection Search

The browser collection list route `GET /app-api/collection/cards` SHALL accept a search parameter `q`. The last value wins; it is trimmed, and blank or absent means no filter. With a non-blank `q`, only the owner's groups whose card name, set code, or notes contain `q`, comparing both sides lower-cased by the invariant culture, match, and the answer's `data` SHALL hold only the entries ("Collection List Entries") made from matching groups, in the requested sort. `meta.stats` and `meta.pricing` SHALL describe the whole collection either way. The answer's shape MUST be the same with and without `q`, and MUST NOT echo `q`; without a non-blank `q`, every group matches the search. A `q` longer than 200 Unicode code points after trimming MUST answer `400` validation naming `q` with "should be at most 200 character(s)". The collection gate MUST run before `q` is read. `/api/v1/cards` MUST ignore `q`.

#### Scenario: Search by part of a name

- **WHEN** an owner holding Lightning Bolt, Bolt Bend, and Counterspell lists with `q=BOLT`
- **THEN** the answer holds the Lightning Bolt and Bolt Bend entries only, and `meta.stats.unique_cards` and `meta.stats.different_cards` count all three

#### Scenario: Search by set code or notes

- **WHEN** an owner lists with `q=m10`, and then with `q=binder 3`
- **THEN** the first answer's entries hold every group whose set code contains `m10` in any case, and the second's every group whose notes contain `binder 3`

#### Scenario: Keep the unsearched answer unchanged

- **WHEN** an owner lists with no `q`, or with `q` of only spaces
- **THEN** the answer's entries hold every group

#### Scenario: Refuse search text that is too long

- **WHEN** an owner lists with a `q` of 201 code points
- **THEN** the route answers `400` validation with `{"q": ["should be at most 200 character(s)"]}`

#### Scenario: Ignore search on the public API

- **WHEN** a bearer client lists `/api/v1/cards?q=bolt`
- **THEN** the answer holds every group of the owner, as without `q`

### Requirement: Authenticated Collection Maintenance Journeys

The browser experience SHALL allow an authenticated owner to list, view, create, edit, and delete their collection groups. It SHALL provide exact catalog-print selection for MTG entries and manual identity entry for supported non-MTG games. From the catalog it SHALL offer single-card and pack add contexts, an opened-set selection for pack adds, an add-print dialog on catalog detail pages, and a re-identification flow that returns an MTG group without a catalog print to the catalog to select its print. Deleting a group SHALL be offered on its card page and not on the collection list, and SHALL require a confirmation. The confirmation SHALL name the number of copies to be deleted, save and add another SHALL be offered only in the add-print dialog and SHALL keep every catalog filter except the search text and page, and replacing the print while editing an existing group SHALL keep the group's quantity, condition, and notes.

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

- **WHEN** an owner deletes a group from its card page
- **THEN** the browser asks for confirmation, and only a confirmation deletes the whole group

#### Scenario: Name the copy count when deleting

- **WHEN** an owner deletes a three-copy group from its card page
- **THEN** the confirmation names the three copies to be deleted
