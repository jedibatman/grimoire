## ADDED Requirements

### Requirement: Offline Catalog Search
The Search tab SHALL search the bundled catalog with no network, by card and face names only, as `catalog-management` "Readiness-Gated Concept Search And Browse" limits the web: type lines, Oracle text, and flavor text MUST NOT match. Search SHALL start at 2 code points of text, MUST accept at most 200, and SHALL match every word of the text as a word prefix, and, when the text has at least 3 code points, SHALL also match names containing the text as a contiguous substring, ignoring case for ASCII letters only, as the web's search does. It SHALL rank an exact name first, then names that start with the text, then other word-prefix matches by full-text rank, then names matched only as a substring, each tier in name order. Results SHALL hold one row per Oracle card, in pages of 50, each with its name, mana cost, type line, print count, and the owner's copies of the card. The search SHALL apply the set, rarity, colour identity, and card type filters of `catalog-management` "Print-Aware Catalog Filtering": set and rarity satisfied by the same print, every selected colour in the colour identity with `C` alone meaning an empty identity, and card types matched as case-insensitive substrings of the type line with the web's top-level type options. A card whose only prints are special prints, by the rule of `catalog-management` "Catalog Card Presentation Semantics", MUST NOT appear in results.

#### Scenario: Search by word prefixes
- **WHEN** the reader types `light bol`
- **THEN** Lightning Bolt appears once, however many prints it has, and its row shows its print count and the owner's copies

#### Scenario: Find a name by a substring inside a word
- **WHEN** the reader types `bolt`
- **THEN** cards with a word starting with `bolt` come first, followed by cards whose names contain `bolt` only inside a word, such as Thunderbolt

#### Scenario: Rules text does not match
- **WHEN** the reader types a word that occurs only in Oracle text
- **THEN** no card is found and the screen says nothing matches

#### Scenario: Combine set and rarity
- **WHEN** a card has a print in the selected set and a print at the selected rarity but no print with both
- **THEN** the card is not a result

#### Scenario: Colorless alone
- **WHEN** the only selected colour is `C`
- **THEN** only cards with an empty colour identity are results, and selecting `C` with `R` gives no results

#### Scenario: Search offline
- **WHEN** the phone has no network
- **THEN** search returns the same results as online

### Requirement: Card Detail On The Phone
Card detail SHALL show the card's name, mana cost, type line, Oracle text of every face, and artist, with mana symbols drawn from the bundled symbol list and no network request. It SHALL list every print of the card, newest release first, each with its set code, collector number, set name, release date, prices, and the owner's copies of that print. Prices SHALL follow the `en-US` rules of `catalog-management` "Catalog Card Presentation Semantics": the USD prices when any exists, otherwise the EUR prices, rounded half up to two decimals. The screen SHALL state one price date, the oldest price date among the prints it shows, and SHALL add that the prices may be out of date when that date is more than 7 days ago. A print Scryfall no longer lists SHALL say so. It MUST NOT show rulings or Comprehensive Rules text.

#### Scenario: Open a card offline
- **WHEN** the reader opens Lightning Bolt with no network
- **THEN** its text and every print with prices show, the price date is the bundled catalog's, and the image shows a placeholder saying it is not downloaded

#### Scenario: Card detail without the user database
- **WHEN** the user database failed to open and the reader opens Lightning Bolt
- **THEN** every print shows its bundled prices, and the screen shows no owned count and offers nothing to add

#### Scenario: Old prices
- **WHEN** the oldest price date among the prints shown is 8 days ago
- **THEN** the screen shows that date and says the prices may be out of date, and at exactly 7 days it shows no warning

#### Scenario: Only EUR prices
- **WHEN** a print has EUR prices and no USD price
- **THEN** its row shows the EUR prices with a `€` prefix

### Requirement: Card Image Cache
The app SHALL load a card image from the image link the catalog or a refresh gives only when a screen shows it, and SHALL keep downloaded images on disk in its caches folder. When the cache exceeds 300 MB it SHALL delete the least recently used images until at most 240 MB remain. At most 4 images SHALL download at once. A missing or failed image SHALL show a placeholder with the card's name and MUST NOT show an error. Images MUST be shown whole, never cropped, so the artist and copyright line stay visible. Settings SHALL show the cache's size and SHALL let the reader clear it after a confirmation.

#### Scenario: View a card twice
- **WHEN** the reader views a card online and later views it again offline
- **THEN** the second view shows the image from the cache with no request

#### Scenario: The cache passes its cap
- **WHEN** a download brings the cache above 300 MB
- **THEN** the least recently used images are deleted until the cache holds at most 240 MB, and the image just downloaded is kept

#### Scenario: Clear the cache
- **WHEN** the reader clears the image cache and confirms
- **THEN** every cached image is deleted and the collection is unchanged

### Requirement: Progressive Catalog Refresh
When online, the app SHALL refresh print prices, finishes, and image links from Scryfall's `/cards/collection` endpoint with at most 75 print identifiers per request, one request at a time, each starting at least 600 ms after the previous one, with a `User-Agent` naming the app and its version and an `Accept` header of `application/json`. Requests MUST carry only print identifiers and MUST NOT carry any account, contact, or device value. Only prints the bundled catalog holds SHALL be requested. A print SHALL be successfully fetched at most once in 24 hours, or once in 7 days after Scryfall reported it not found. The app SHALL refresh the collection's due prints each time it becomes active, unless the system's Low Data Mode is on, and SHALL refresh a card's due prints when the reader opens that card. On a `429` answer it SHALL wait the `Retry-After` time, or 60 seconds, and retry once; on a server error, timeout, or connection error it SHALL retry after 2, 4, and 8 seconds; after a run stops on either, no run of any kind, including one for an opened card or Refresh Now, SHALL start for 1 hour, and Settings SHALL say when refresh will try again and SHALL disable Refresh Now until then. A run SHALL stop when the app leaves the foreground or the network is lost, and SHALL keep every batch already received. Refresh MUST NOT block any screen, and MUST NOT change any copy. Settings SHALL show the refresh status and offer Refresh Now when a collection print is due and no back-off is pending.

#### Scenario: Refresh a collection
- **WHEN** the app becomes active online with 150 collection prints never refreshed
- **THEN** it sends 2 requests of 75 and 75 identifiers at least 600 ms apart and records the refreshed values for each print

#### Scenario: Refresh at most daily
- **WHEN** the app becomes active again 3 hours after every collection print was refreshed
- **THEN** it sends no request

#### Scenario: Scryfall asks the app to slow down
- **WHEN** a request is answered `429` with `Retry-After: 5`, and the retry is answered `429` again
- **THEN** the app waits 5 seconds before the retry, ends the run, keeps the batches already received, and starts no automatic run for 1 hour

#### Scenario: Back-off covers opened cards and Refresh Now
- **WHEN** a run ended on a second `429` 10 minutes ago and the reader opens a card or looks at Settings
- **THEN** no request is sent for the card, and Refresh Now is disabled with the time refresh will try again

#### Scenario: A copy names a print the catalog lacks
- **WHEN** a collection copy's `catalog_print_id` names no print in the bundled catalog
- **THEN** that id is never sent to Scryfall

#### Scenario: Open a card that is not in the collection
- **WHEN** the reader opens a card online whose prints were never refreshed
- **THEN** the app requests that card's prints ahead of any other due prints

#### Scenario: Leave the app mid-run
- **WHEN** the app leaves the foreground during a run
- **THEN** the run stops, and the next activation requests only the prints still due

### Requirement: Refreshed Print Values
The app SHALL keep refreshed print values in its own database table, never in the bundled catalog. A refreshed value SHALL apply only when it was fetched after the bundled catalog's source date; then the print's six prices, its finishes, and its image links SHALL be the refreshed ones, including a refreshed absent price, and the print's price date SHALL be the fetch date. Otherwise every value SHALL be the bundled catalog's. A print's name, set code, collector number, and Oracle card SHALL always come from the bundled catalog. When Scryfall reports a print not found, the app SHALL keep the print's bundled values, SHALL say that Scryfall no longer lists it, and MUST NOT change any copy's print reference. The app MUST NOT clear a copy's `catalog_print_id` because its catalog lacks that print; such a copy SHALL keep the identifier, SHALL be valued `missing_price`, and SHALL show that its print is not in this catalog, with an optional way to choose a printing.

#### Scenario: A refreshed price overrides the build price
- **WHEN** the bundled catalog prices a print at `$1.00` and a refresh after the catalog's source date returns `$1.40`
- **THEN** the print, the copies' groups, and the collection's value use `$1.40`, dated the refresh day

#### Scenario: A newer build retires an older refresh
- **WHEN** a new build's catalog has a source date later than a print's last refresh
- **THEN** the print uses the new catalog's values until it is refreshed again

#### Scenario: Scryfall no longer lists a print
- **WHEN** a refresh reports a collection print not found
- **THEN** its copies keep their print reference and value from the bundled catalog, and the print says Scryfall no longer lists it

#### Scenario: A copy's print is not in this catalog
- **WHEN** a copy's `catalog_print_id` names no print in the bundled catalog
- **THEN** the copy keeps that identifier, its group is valued `missing_price`, and the group offers to choose a printing

### Requirement: Phone Collection Grouping And Order
The phone SHALL group copies by the rule of `collection-management` "Per-Copy Persistence And Exact Grouping": copies group only when `game`, `name`, `set_code`, `collector_number`, `catalog_print_id`, `finish`, `condition`, and `notes` are all equal. A group SHALL be identified by its lowest copy identifier in lower-case text order, as `collection-management` "Deterministic Representative Copy And Group Resizing" requires. The Name order and the Highest Value order SHALL be those of `collection-management` "Collection Aggregates And Ordering". The phone SHALL also offer Recently Added, which orders groups by their newest copy's `inserted_at`, newest first, with ties in the Name order.

#### Scenario: Copies that differ only in notes
- **WHEN** two copies of one print differ only in notes
- **THEN** the collection shows two groups

#### Scenario: Sort by value
- **WHEN** the reader sorts by Highest Value
- **THEN** priced groups come first by estimated value, highest first, then unpriced groups, with ties ordered by the web's name-and-identity key: the lower-cased name, set code, collector number, finish, and condition, then notes, present before absent and lower-cased, with strings compared by UTF-8 bytes and a missing set code or collector number compared as empty

#### Scenario: Sort by Recently Added
- **WHEN** the reader adds a copy to an existing three-copy group and sorts by Recently Added
- **THEN** that group is first

### Requirement: Phone Collection Valuation And Totals
The phone SHALL value groups by the rule of `collection-management` "Finish-Aware And Condition-Aware Valuation", using the refreshed print values when they apply: `nonfoil` uses the USD price; `foil` the foil price, else the USD price; `etched` the etched price, else the foil price, else the USD price; and the estimate SHALL be the unit price times the copy count times the condition multiplier: `mint` 1.10, `near_mint` 1.00, `light_played` 0.85, `moderately_played` 0.70, `heavily_played` 0.50, and `damaged` 0.30, computed in exact decimals and rounded half up to cents only for display. A group SHALL be `missing_finish` when its finish is `unknown` and it has a print, and `missing_price` when it has no print in this catalog or no price after fallback. The Collection screen SHALL show the total value of priced groups only, the copy count, and the group count for the whole collection whatever the search or filters, with the number of groups that have no price and the oldest price date among priced groups.

#### Scenario: Value a foil group with a fallback
- **WHEN** a three-copy Light Played foil group's print has no foil price and a USD price of `$1.20`
- **THEN** the group's unit price is `$1.20` and its estimate is `$3.06`

#### Scenario: Value a group with an unknown finish
- **WHEN** a group stored with finish `unknown` has a print
- **THEN** it is `missing_finish`, shows no price, and adds nothing to the total

#### Scenario: Totals ignore the search
- **WHEN** the reader searches the collection
- **THEN** the value, copy, and group tiles still describe the whole collection

### Requirement: Phone Collection Search And Filters
The Collection screen SHALL search groups by card name, set code, or notes, ignoring case, as `collection-management` "Collection Search" does on the web, with the text trimmed and then cut to at most 200 code points, and SHALL say how many groups of the whole collection match. It SHALL filter groups by finish, condition, and price (all, priced, or no price), show each active filter as a removable chip, and show a no-match state with Clear Search when groups exist but none match.

#### Scenario: Search by set code
- **WHEN** the reader types `m10`
- **THEN** every group whose set code contains `M10` shows, and the status says how many of all groups match

#### Scenario: Filter to unpriced groups
- **WHEN** the reader chooses No Price
- **THEN** only `missing_price` and `missing_finish` groups show

### Requirement: Phone Collection Changes
The phone SHALL let the reader edit a group, edit one copy, delete a group, and delete one copy, each in one transaction that leaves every copy unchanged when it fails. A group edit SHALL apply `collection-management` "Atomic Partial Group Mutation" and "Deterministic Representative Copy And Group Resizing": the changed fields apply to every copy of the group, and a new copy count keeps the addressed copy and the oldest other copies, deletes the rest, and adds copies for an increase. A copy edit SHALL change that copy alone. Every change SHALL apply `collection-management` "Catalog-Backed MTG Identity", "Collection Field Normalization And Validation", "Catalog Finish Availability And Unknown Finish", and "Collection Input Bounds", with the finishes of the print's refreshed values when they apply. An MTG group with no print MUST be given a valid print before an edit saves, as the web requires, except while the catalog is unavailable. A group whose print id is not in this catalog SHALL allow changes to condition, notes, and copies that keep its print id and finish as written, SHALL refuse a finish change that does not come with a new valid print, and SHALL allow choosing a valid print. While the catalog is unavailable, every group, including an MTG group with no print, SHALL allow changes to condition, notes, and copies that keep its print id (or its absence) and finish as written, and SHALL refuse a print or finish change. A new print SHALL keep the finish when the print offers it and otherwise take the print's default finish. Every write that changes a copy SHALL set its `updated_at` to the later of now and its `inserted_at` plus one second. Deleting a group or a copy SHALL ask for a confirmation that names the number of copies.

#### Scenario: Reduce a group
- **WHEN** the reader lowers a five-copy group to two copies from its detail
- **THEN** the addressed copy and the oldest other copy remain and three copies are deleted

#### Scenario: Edit a group whose print is not in this catalog
- **WHEN** the reader changes the condition of a group whose print id the catalog lacks
- **THEN** the change saves and every copy keeps its print id and finish, while a finish change on that group is refused unless it comes with a new valid print

#### Scenario: Edit while the catalog is unavailable
- **WHEN** the catalog failed to open and the reader changes the notes of an MTG group with no print
- **THEN** the change saves, while choosing a print for any group is refused

#### Scenario: Edit one copy
- **WHEN** the reader changes one copy of a three-copy group to Light Played
- **THEN** that copy forms its own group and the other two keep their group

#### Scenario: Refuse a finish the print does not offer
- **WHEN** the reader sets Foil on a print that offers only nonfoil
- **THEN** the edit is refused and no copy changes

#### Scenario: Edit in the same second as the add
- **WHEN** a copy is edited in the same second it was added
- **THEN** its `updated_at` is one second after its `inserted_at`

#### Scenario: Cancel a delete
- **WHEN** the reader deletes a three-copy group and cancels the confirmation
- **THEN** every copy stays

### Requirement: Phone Copy Add Path
Every surface of the app that adds copies (search, quick add, the collection, scanning, and ManaBox import) SHALL add them through one collection service that applies `collection-management` "Catalog-Backed MTG Identity", "Collection Field Normalization And Validation", "Catalog Finish Availability And Unknown Finish", and "Collection Input Bounds", stores each copy with `inserted_at` equal to `updated_at` in whole seconds, and returns the identifiers it inserted. An add SHALL take 1 to 5,000 copies of one identity; a batch SHALL take at most 25,000 copies in one transaction, adding all or none. A finish SHALL be the print's default finish (the first it offers of nonfoil, foil, and etched, or nonfoil when it declares none), an exact finish that MUST be refused when the print does not offer it, or a preferred finish that falls back to the print's default and reports the fallback. An add of the same identity as an existing copy SHALL copy all eight grouping fields of that copy and MUST be refused when that copy's finish is `unknown` or its MTG print is absent or not in this catalog. Every add MUST be refused while the catalog is unavailable. Each add SHALL carry its source, one of `search`, `quick_add`, `collection`, `scan`, or `import` (ManaBox import). Restoring a backup is not an add: it keeps copy identifiers and timestamps from the file and SHALL follow the phone's backup requirements instead.

#### Scenario: Add with a preferred finish the print lacks
- **WHEN** a scan adds a copy with preferred finish Foil of a print that offers only nonfoil
- **THEN** one nonfoil copy is saved and the result reports the fallback

#### Scenario: A batch with one bad identity
- **WHEN** a ManaBox import batch holds one print identifier the catalog lacks
- **THEN** the batch is refused and no copy is added

### Requirement: Phone Owned Counts And Add One
The phone SHALL show the owner's copies of each Oracle card on search results and Quick Add options, and of each print on card detail, as "Owned: {n}" or "Not Owned", counting only copies whose print is in this catalog, as `collection-management` "Owned Count Lookup" counts on the web. While a count is not yet known it MUST show nothing. Each print row of card detail SHALL offer Add One, which adds one copy of that print in its default finish, Near Mint, with no notes, and SHALL show "Added 1 {name} ({SET} #{number}). You now own {n}." with Undo, replacing any earlier Add One notice. Group detail SHALL offer Add One More, which adds one copy with the group's exact identity and offers Undo the same way.

#### Scenario: Add one copy from card detail
- **WHEN** the reader holding 4 copies of Lightning Bolt M10 #146 presses its Add One
- **THEN** the notice reads "Added 1 Lightning Bolt (M10 #146). You now own 5." and the row shows "Owned: 5"

#### Scenario: Only the last Add One can be undone from a notice
- **WHEN** the reader presses Add One on two print rows in turn
- **THEN** one notice shows, and its Undo removes the second print's copy

### Requirement: Phone Quick Add
The phone SHALL offer Quick Add from the Collection screen, mirroring the web's "Quick Add Page": Finish (Print Default or Foil), Condition (Near Mint by default), and Set (Any Set) settings that stay until changed; a Card Name field that from 2 code points lists up to 8 cards limited to the set, each with a print, its print count, and the owner's copies; Return or Add One adds one copy of the option's print with the settings and keeps the field focused with its text selected; Other Prints lists the card's prints in the set; and Full Form opens the full add form for the print. Return while results for the current text are pending SHALL wait for them and add their first option, and MUST NEVER add an option from earlier text. A Foil setting on a print without a foil finish MUST add nothing and SHALL say "{SET} #{number} has no foil finish. Choose another print, or set Finish to Print Default." Each add SHALL appear at the top of an Added This Visit list with Undo, and a successful add MUST NOT raise a notice.

#### Scenario: Add cards in a loop
- **WHEN** the reader types `counter` and presses Return, then types `bolt` and presses Return
- **THEN** one copy of each card's shown print is saved in Near Mint with its default finish, and the list shows the Lightning Bolt add above the Counterspell add

#### Scenario: Return before results arrive
- **WHEN** the reader types `bolt` after `counter` and presses Return while the `bolt` results are pending
- **THEN** the first `bolt` option is added and no Counterspell copy is added

#### Scenario: Refuse foil
- **WHEN** Finish is Foil and the reader adds a print with only a nonfoil finish
- **THEN** nothing is saved and the screen says the print has no foil finish

### Requirement: Phone Exact Add Undo
Undo after Add One, Add One More, or a Quick Add SHALL remove exactly the copies that add inserted, as `collection-management` "Exact Add Undo" does on the web: in one transaction it SHALL delete each listed copy whose `updated_at` equals its `inserted_at`, keep and count as changed each listed copy edited since, and count as missing each listed identifier that names no copy. It MUST NOT remove any other copy. A copy whose print is not in this catalog SHALL still be removed when untouched. The app SHALL report the outcome as "Removed", "Kept: changed since it was added", or "Already removed" in Quick Add, and with the web's notice sentences elsewhere. The full Add To Collection form SHALL NOT offer Undo.

#### Scenario: Undo an add
- **WHEN** the reader adds one copy to a three-copy group with Add One More and presses Undo
- **THEN** only the added copy is removed and the group holds three copies

#### Scenario: Keep a copy edited after the add
- **WHEN** the reader adds a copy, changes its condition, and presses Undo on the add
- **THEN** the copy stays with the new condition and the app says it was changed after it was added, so it was kept

#### Scenario: Undo twice
- **WHEN** the reader presses Undo on a Quick Add row whose copy was already deleted
- **THEN** nothing is deleted and the row reads "Already removed"

### Requirement: Web Text Case Table For The Phone
The repository SHALL keep, in `src/contracts/text/case-v1.json`, every Unicode scalar value whose full or simple lower case (the web's `TextCaseMapping.Downcase` and `Rune.ToLowerInvariant`) or full or simple upper case (`TextCaseMapping.Upcase` and `Rune.ToUpperInvariant`) differs from itself, with those mappings. The table SHALL be written by the web's code in .NET's invariant globalization mode, as production runs, since production loads no ICU. A .NET test SHALL fail, on any host, when a scalar that both the file and the host map has a different mapping, or when any of `TextCaseMapping`'s own overrides (U+0130's lower case, its SpecialCasing upper-case entries, and U+0131's upper case) differs; a scalar that only one side maps SHALL be tolerated when it is at or above U+0250, or when it is U+017F's upper case, because a host that loads ICU maps letters that invariant mode does not; any other one-sided scalar below U+0250 SHALL fail the test. The phone's collection, catalog, and import code (name order, search, set codes, ManaBox keys) SHALL lower-case and upper-case text from this table, generated into its Swift source with a drift check that runs without Xcode, and MUST NOT use its system's Unicode case data. Code that mirrors the recognition lab's own casing is outside this rule.

#### Scenario: The web's mapping changes
- **WHEN** a change alters `TextCaseMapping.Downcase` for U+0130, or the mapping of a code point that both the table and the host map, without rewriting the table
- **THEN** the .NET table test fails

#### Scenario: A newer host ICU
- **WHEN** the test runs on a host whose ICU maps U+A7CB, or upper-cases U+017F to `S`, and the table, written in invariant mode, does not
- **THEN** the test passes and reports the tolerated code points, while a one-sided entry for any other code point below U+0250 fails it

#### Scenario: The generated Swift drifts
- **WHEN** the table changes and the generated Swift table is not regenerated
- **THEN** the script check in `pnpm test:scripts` fails

#### Scenario: Name order lower-cases as the web does
- **WHEN** the phone orders a group whose name holds `İ` (U+0130)
- **THEN** it compares `i̇`, as the web's `Downcase` gives, whatever Unicode version the phone's system has

### Requirement: Collection And Search Tabs
The Collection tab SHALL replace its placeholder with the collection: value, copy, and unique-card tiles, search, sort, filters, one row per group with no image, group detail, edit and delete, Quick Add, and loading, empty, no-match, and error states. The Search tab SHALL replace its placeholder with catalog search, recently viewed cards when idle, card detail, the full Add To Collection form, and an enlarged image viewer. When the catalog cannot be opened, the Collection tab SHALL keep listing, editing, deleting, and undoing with every group unpriced and SHALL say the catalog could not be opened, and the Search tab SHALL say the same; when the collection store cannot be opened, the Collection tab SHALL say so and the Search tab SHALL keep searching. Both SHALL work with no network, support Dynamic Type and VoiceOver, keep touch targets of at least 44 points, name the card in each swipe action's accessible name, and offer one filled action per screen. An action notice SHALL appear above the tab bar with at most one action; a notice with Undo SHALL stay until dismissed, replaced, or its screen is left, and others SHALL leave after 5 seconds.

#### Scenario: Open an empty collection
- **WHEN** the reader with no copies opens the Collection tab
- **THEN** it says there are no cards yet and offers a way to add them

#### Scenario: The catalog cannot be opened
- **WHEN** the bundled catalog fails to open
- **THEN** the Collection tab lists every group with no price and says the catalog could not be opened, and adds are refused

#### Scenario: Use the app without a network
- **WHEN** the phone has no network
- **THEN** the collection, search, card detail, adds, edits, deletes, and Undo all work, and only images not yet cached and refresh wait

### Requirement: Collection Usage Events
The app SHALL record these events, with no card name, search text, set code, note, or identifier in any payload:

| Event | Recorded When | Payload |
| --- | --- | --- |
| `catalog_search` | Results for a settled search text or filter change are shown | `surface` token: `search`, `quick_add`; `result_count` int; `query_length` int; `filter_count` int; `substring_matches` int; `duration_ms` int |
| `card_viewed` | Card detail opens | `source` token: `search`, `collection`, `quick_add`, `scan`; `print_count` int; `online` bool |
| `copy_added` | An add commits | `source` token: `search`, `quick_add`, `collection`, `scan`, `import`; `count` int; `finish` token: `nonfoil`, `foil`, `etched`; `condition` token: `mint`, `near_mint`, `light_played`, `moderately_played`, `heavily_played`, `damaged`; `finish_fell_back` bool |
| `copy_edited` | A group or copy edit commits | `scope` token: `group`, `copy`; `source` token: `collection`, `scan`; `copy_count` int; `quantity_delta` int; `print_changed` bool; `finish_changed` bool; `condition_changed` bool; `notes_changed` bool |
| `copy_deleted` | A group or copy delete commits | `scope` token: `group`, `copy`; `source` token: `collection`, `scan`; `copy_count` int |
| `undo` | An Undo answers | `source` token: `search`, `quick_add`, `collection`, `scan`; `removed` int; `changed` int; `missing` int |
| `collection_view_changed` | The collection's sort or filters change, or its search settles | `sort` token: `name`, `value`, `recent`; `filter_count` int; `searching` bool; `group_count` int |
| `refresh_done` | A refresh run ends | `trigger` token: `schedule`, `manual`, `view`; `outcome` token: `completed`, `offline`, `rate_limited`, `failed`, `interrupted`; `requested` int; `updated` int; `not_found` int; `batches` int; `duration_ms` int |
| `image_cache_cleared` | The reader clears the image cache | `removed_mb` int |

Search and collection events SHALL be recorded once per settled result, never per keystroke.

#### Scenario: Add one copy from card detail
- **WHEN** the reader presses Add One on a print row
- **THEN** one `copy_added` event is stored with `source` `search`, `count` 1, the print's default finish, `condition` `near_mint`, and `finish_fell_back` false

#### Scenario: Type a search
- **WHEN** the reader types `bolt` one letter at a time and the results settle
- **THEN** one `catalog_search` event is stored with `query_length` 4 and no search text

#### Scenario: A refresh run ends
- **WHEN** a schedule run requests 150 prints in 2 batches and completes
- **THEN** one `refresh_done` event is stored with `trigger` `schedule`, `outcome` `completed`, `requested` 150, and `batches` 2
