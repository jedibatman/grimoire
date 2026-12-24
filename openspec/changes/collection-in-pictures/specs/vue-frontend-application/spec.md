## ADDED Requirements

### Requirement: Collection In Pictures

The collection list SHALL show the owner's cards as pictures, one entry per printing, and SHALL let the owner switch between Printings and Cards, one entry per card whatever its printing, and between Grid and List. Each switch SHALL show its current choice, work by keyboard, and take effect at once; the four combinations SHALL be remembered in the browser for the next visit and MUST NOT appear in the address. The default is Printings in a Grid.

- **Head:** the page SHALL open with its heading, one line of totals ("{copies} copies · {cards} different cards · {value}", with the singular for one), and one filled Add button. The totals line SHALL leave out the value when nothing is priced. Stale or missing prices SHALL be stated in one line under the totals. The statistics tiles, the analytics panel, and the add tiles are gone.
- **Entry:** an entry SHALL show its picture, its copy count, its name, its set code and collector number (or, in Cards with more than one printing, "{n} printings"), its value, and the finishes held. When every copy has one finish it names the finish; otherwise it gives the copies of each, such as "2 nonfoil · 1 foil". An entry with no value SHALL read "No price"; one with some copies unpriced SHALL add "{n} not priced". Foil and etched copies MUST be told apart from nonfoil by words, not by color or a symbol alone. An entry of a card with several printings SHALL look like a stack, for decoration only.
- **Picture:** pictures SHALL load lazily, only from the address the API gives when it is an `https` address, with no referrer, in a box of fixed proportions so that nothing moves when they arrive. An entry with no picture, or whose picture fails to load, SHALL show a panel with its name in the same box. An entry of cards added by hand SHALL also be marked "Manual".
- **Open:** the picture and name SHALL be one link, named by the card, its set, and its number, to the card page of the entry's lead group.
- **Edit:** each entry SHALL have one plain pencil control, "Edit {name}". It opens the edit form when the entry is one group, and the card page otherwise. The list MUST offer no control that deletes.
- **Grid:** the grid SHALL show three entries a row at 390 CSS pixels and six at 1440, and MUST NOT scroll sideways at any width from 320. The List shows the same entries as rows with a small picture and the set's symbol and name.
- **Parts:** the page SHALL render 120 entries at first and 120 more each time the owner nears the end, with a "Show More" button that does the same and a line that says "Showing {n} of {total}." Adding entries MUST NOT move focus or the scroll position, except that when Show More had focus and leaves because every entry shows, focus moves to the first entry it added. A new search, filter, order, or switch between Printings and Cards starts again at 120; a switch between Grid and List keeps the number shown.

#### Scenario: Open the collection

- **WHEN** an owner with 4,528 printings opens `/cards` for the first time
- **THEN** a grid of pictures shows the first 120 printings by name, the page has one filled button, Add, and no control deletes anything

#### Scenario: Switch to cards and come back later

- **WHEN** the owner chooses Cards and List, leaves, and opens `/cards` again in the same browser
- **THEN** the list shows one row per card, the address is `/cards`, and Local Storage holds `grimoire:collection-view` set to `cards-list`

#### Scenario: Read an entry held in two finishes

- **WHEN** a printing is held twice in nonfoil and once in foil
- **THEN** its entry shows 3 copies, "2 nonfoil · 1 foil", and the value of all three followed by "total"

#### Scenario: Edit from the grid

- **WHEN** an owner selects the pencil of an entry with one group, and then of an entry with two
- **THEN** the first opens that group's edit form and the second the card page, where each group has its own pencil

#### Scenario: A picture does not load

- **WHEN** a picture's address answers an error, or the card was added by hand
- **THEN** the entry shows a panel of the same size with the card's name, and its link still opens the card page

#### Scenario: Scroll through a long list

- **WHEN** the owner scrolls near the end of the first 120 entries, or presses Show More
- **THEN** 240 entries show, the line reads "Showing 240 of 4,528.", and neither focus nor the scroll position moves

#### Scenario: Check the grid for accessibility

- **WHEN** Playwright renders the grid and the list at 390 and 1440 pixels in light and dark schemes
- **THEN** nothing scrolls horizontally and axe reports no serious or critical finding

### Requirement: Collection List Filter Controls

The collection list SHALL offer one Filters button that shows how many filter values are active and opens a modal dialog, "Filters", with Color, Type, Set, Rarity, and Finish. Choices SHALL apply as they are made, fetching once 300 milliseconds after the last one, and SHALL be kept in the address as `colors[]`, `types[]`, `sets[]`, `rarities[]`, and `finishes[]` by history replace. Each color SHALL show its mana symbol beside its name, in the dialog and on the control that removes it. The dialog SHALL say that a card must have every chosen color, and SHALL offer only the sets the owner holds, with a field to find one by name or code. Its closing button SHALL say how many printings or cards match. Escape and that button close it and return focus to the Filters button. Each active value SHALL also show under the search field as a control that removes it, followed by "Clear Filters". Removing one MUST leave focus on the next one, else the previous one, else the Filters button.

#### Scenario: Filter to blue cards

- **WHEN** an owner opens Filters, chooses Blue, and closes the dialog
- **THEN** the URL is `/cards?colors[]=U`, only printings of cards with blue in their color identity show, the status line reads "1,113 of 4,528 printings match your filters, by name.", and a "Blue" control under the search field removes the filter

#### Scenario: Open a filtered address

- **WHEN** an owner opens `/cards?sets[]=hob&finishes[]=foil&finishes[]=shiny`
- **THEN** the URL becomes the canonical one with `HOB` and `foil` only, and only foil copies from that set are listed and counted

#### Scenario: Clear filters with no match

- **WHEN** the filters match nothing and the owner presses Clear Filters
- **THEN** the filters leave the URL, the search stays, and focus is on the Filters button

### Requirement: Collection Add Menu

The Add button on the collection list SHALL open and close a list of links, in this order: Quick Add, Single Card, Pack, By Hand, and Import And Export, each with one line that says what it is for. It is a disclosure button with an expanded state, not an ARIA menu. Escape SHALL close it and return focus to the button, and it SHALL also close on a press outside it, when focus leaves it, and when the page changes.

#### Scenario: Add from a pack

- **WHEN** an owner presses Add and selects Pack
- **THEN** the catalog opens in the pack context and `collection_add_context_selected` is submitted once for `collection_index`

#### Scenario: Close the menu by keyboard

- **WHEN** the menu is open and the owner presses Escape
- **THEN** it closes and focus is on Add

### Requirement: Collection Card Page

The card page SHALL show the card's picture, name, set, and collector number; under the heading "Pictured", the group it was opened for; and under "Other Copies", when there are any, every other group of the same card. Each group SHALL show its finish, condition, copy count, notes when it has them, the price of one copy, and, for more than one copy, the value of all of them with the count it covers, such as "$61.20 for 2". A group with no price SHALL say "No price". Each group SHALL have a pencil control, named with its finish, condition, and set, that opens its edit form, and each other group's name SHALL be a link to its own card page.

Deleting SHALL be offered only here, for the pictured group, as "Delete These Copies", behind a confirmation that names the copy count and, when the owner holds other copies of the card, says which finish, condition, and printing go and that the others stay. What other features add to the page's actions stays beside Catalog Details. After a save or a cancel, a pencil on this page SHALL lead to the card page of the group it edited. Following Other Copies, editing any group shown here, and moving between these pages with browser Back and Forward MUST all keep the way back to the list the owner came from.

#### Scenario: See every copy with its price

- **WHEN** an owner opens the page of a card held as two nonfoil copies at $30.60, one foil copy at $33.89, and one foil copy of another printing at $93.15
- **THEN** Pictured reads "$30.60 each" and "$61.20 for 2", and Other Copies lists the other two, each with its own set, finish, price, and pencil

#### Scenario: Delete one kind of copy

- **WHEN** the owner chooses Delete These Copies and confirms
- **THEN** only the pictured group's copies are deleted, and the list shows with focus on that printing's entry, which still holds the foil copy

#### Scenario: Edit another copy from the card page

- **WHEN** an owner opens a card from a searched list, selects the pencil of the foil copy under Other Copies, and saves, or cancels
- **THEN** the foil copy's card page shows, and Back To Collection opens the searched list with focus on that copy's entry

#### Scenario: Look at another copy and go back

- **WHEN** an owner opens a card from a searched list, follows a link in Other Copies, and then Back To Collection
- **THEN** the searched list shows with focus on the entry for the copy they last looked at, or, if the search does not show it, on the page heading

## MODIFIED Requirements

### Requirement: Bounded Frontend Payload And Browser Storage
The production frontend build SHALL keep initial JavaScript at or below 250 KiB gzip, the lazy catalog route group at or below 150 KiB gzip, the lazy accounts route group at or below 60 KiB gzip, the lazy `admin` route group at or below 60 KiB gzip, the lazy `collection` route group at or below 60 KiB gzip, the lazy `decks` route group at or below 120 KiB gzip, the lazy `analytics` route group at or below 60 KiB gzip, the lazy `playtest` route group at or below 80 KiB gzip, and the lazy `glossary` route group at or below 40 KiB gzip, excluding images. The browser application MUST NOT place tokens, passwords, client secrets, or session material in Local Storage, Session Storage, IndexedDB, or URLs, and MUST NOT place a playtest session handle in Local Storage, IndexedDB, or URLs. The only permitted persistent browser-storage entries are two Local Storage preferences: the theme `grimoire:theme`, holding `light` or `dark`, which system mode removes; and the collection list's view `grimoire:collection-view`, holding `printings-list`, `cards-grid`, or `cards-list`, which the default view removes. The only permitted Session Storage entry is `grimoire:playtest`, holding JSON with exactly a deck identifier and a playtest session handle; the handle is an owner-bound lookup key, not a credential or session material.

#### Scenario: Check release bundle budgets
- **WHEN** the production bundle report is evaluated in validation
- **THEN** initial, catalog, accounts, admin, collection, decks, analytics, playtest, and glossary JavaScript remain within their gzip budgets, and every emitted deck, analytics, playtest, and glossary chunk belongs to a budgeted group

#### Scenario: Inspect browser storage
- **WHEN** any release browser test completes
- **THEN** Local Storage holds at most the `grimoire:theme` and `grimoire:collection-view` entries, each with a permitted value, Session Storage holds at most the `grimoire:playtest` entry with exactly a deck identifier and a session handle, IndexedDB is empty, storage and the current URL contain no identity secret or token material, and the URL contains no playtest session handle

### Requirement: Collection Experience

The Vue application SHALL provide a lazily loaded `collection` feature at `/cards`, `/cards/new`, `/cards/import-export`, `/cards/quick-add`, `/cards/:id`, and `/cards/:id/edit`, each carrying `requiresSession` route meta, with `/cards/import` kept only as a redirect to `/cards/import-export`, and SHALL read and write collection data only through the generated-client adapter for `/app-api/collection/cards/**`, `/app-api/collection/import/**`, `/app-api/collection/export/{format}/summary`, `/app-api/collection/owned-counts`, and `/app-api/collection/undo-add`. Each download from `/app-api/collection/export/{format}` SHALL be a plain link whose address the adapter supplies from the generated schema, so the browser's own request downloads it.

- **States:** the list MUST render loading, results, empty, value-sorted, filtered, and unexpected-error states, and the detail and form MUST render a not-found state in place for a missing or foreign card, including when a save answers not found; a delete that answers not found counts as deleted, and its notice says the card was already deleted. A collection-unavailable answer MUST render an unavailable state, and a collection-conflict answer MUST keep the user's input and show a retry message. The shared Problem classifier MUST classify the collection-unavailable Problem with its collection state and the collection-conflict Problem as their own kinds.
- **Forms:** the form and the add-print dialog MUST mark invalid fields with `aria-invalid` and `aria-describedby`, MUST show a form-level error summary that lists every error, including errors with no visible field, and MUST register with the shared unsaved-work registry while they hold unsaved changes, so that a session or user change reports unsaved work. The sort and add-context controls MUST expose their current state.
- **Dialogs:** delete confirmation and the add-print dialog MUST be modal dialogs with an accessible name, close on Escape or Cancel, and return focus to the control that opened them. After a confirmed delete on the card page, the application MUST return to the list the card was opened from, with focus on the same entry when it still holds copies, else on the next entry, else the previous one, else the page heading, and the outcome MUST be announced.
- **URL state:** collection URL parameters MUST be normalized: `acquisition_context` to `single_card` or `pack` (and `manual` on `/cards/new`), `return_to` to `show` or `index`, `return_to_card_id` and `catalog_print_id` to hyphenated UUIDs, `add_print` to `true` or `1`, `game` to `pokemon`, `lorcana`, `yugioh`, or `other`, `sort` to `value_desc`, `q` on `/cards` to its trimmed non-blank text, `sets[]`, `rarities[]`, `colors[]`, `types[]`, and `finishes[]` on `/cards` to their distinct trimmed values in the case the catalog list uses, with only known colors and finishes kept, and on `/cards/quick-add` `finish` to `foil`, `condition` to a condition other than `near_mint`, and `set` to an upper-cased code of 1 to 32 letters or digits. Any other value MUST be dropped. `catalog_print_id` MUST also name a print shown on the current catalog detail page. The catalog's canonical-URL handling and its links MUST preserve the normalized collection context parameters, links MUST NOT carry `add_print` or `catalog_print_id`, so following a link never reopens the add-print dialog, and the catalog list MUST make no search request in the pack context until an opened set is chosen.
- **Catalog composition:** the collection controls embedded in catalog pages (the add contexts, the opened-set selector, the re-identification banner, the print action with its add-print dialog, the owned counts, and Add One) MUST reach the catalog views through typed extension slots declared in shared code and filled by the application layer. The catalog feature MUST NOT import the collection feature, and the catalog views MUST render no collection control when no slot is filled. Slot components MUST load lazily: the collection feature's `index.ts`, holding only route records, loader functions, and its feature manifest, is the only collection module in the initial JavaScript. The pure collection URL-context functions the catalog needs synchronously MUST live in shared code, not in the collection feature.
- **Import:** the collection list's Add menu MUST end with one Import And Export link that opens `/cards/import-export`, which "Collection Import And Export Page" governs; it MUST offer no separate Import or backup link. For the ManaBox CSV file type, that page's import MUST accept one `.csv` file chosen through a labeled file control, MUST state that nothing is saved until the owner selects Save, and MUST render uploading, file-refused (listing every file-level issue), and preview states. The preview MUST show the totals (rows read, rows to import, rows skipped, copies to add, groups), every issue with its line number, and the rows in pages of 100 with each row's resolved print, finish, condition, copies, and status. A preview with skipped rows MUST name how many rows Save will skip. A held preview MUST register with the shared unsaved-work registry. Choosing another file MUST discard the held preview. Save MUST send only the held file, the mode `add`, and the preview fingerprint; a stale answer MUST discard the preview and ask the owner to upload the file again; success MUST announce the copies added and return to `/cards`.
- **Updates:** the views MUST NOT receive push updates. They refetch after the user's own mutations and when the window regains focus.

#### Scenario: Open the collection signed out

- **WHEN** an anonymous visitor opens `/cards`
- **THEN** the application sends the visitor to sign-in with the return path kept

#### Scenario: Open an empty collection

- **WHEN** a signed-in owner with no collection groups opens `/cards`
- **THEN** the list renders an empty state offering the add actions

#### Scenario: Open another owner's card

- **WHEN** a signed-in owner opens `/cards/:id` for a card they do not own
- **THEN** the view renders the not-found state in place

#### Scenario: Unsupported collection URL value

- **WHEN** a catalog list URL carries `acquisition_context=PACK`
- **THEN** the application drops the parameter and shows the single-card context

#### Scenario: Keep the re-identification context on the catalog

- **WHEN** an owner arrives at the catalog list with `return_to_card_id`, `acquisition_context=pack`, and an opened set, and then opens a card's detail page
- **THEN** the list shows the re-identification banner, the detail page's URL keeps both parameters, and its print action returns to the edit form for that group

#### Scenario: Confirm a delete

- **WHEN** an owner confirms deleting a group from its card page
- **THEN** the dialog closes, the list the card was opened from shows, focus is on the same entry when it still holds copies, or else the next, or else the previous, or else the page heading, and the deletion is announced

#### Scenario: Close the add-print dialog

- **WHEN** an owner presses Escape in the add-print dialog
- **THEN** the dialog closes, the `add_print` and `catalog_print_id` parameters leave the URL, and focus returns to the print action

#### Scenario: Preview an import before saving

- **WHEN** a signed-in owner chooses a supported ManaBox CSV on `/cards/import-export` with ManaBox CSV selected
- **THEN** the view shows the totals, the issues, and the first page of rows, states that nothing has been saved, and saves nothing until the owner selects Save

#### Scenario: Save a stale import preview

- **WHEN** the owner selects Save and the server answers that the preview is stale
- **THEN** the view discards the preview, leaves the collection unchanged, and asks the owner to upload the file again

#### Scenario: Refused import file

- **WHEN** the owner chooses a CSV whose header is not a ManaBox export
- **THEN** the view renders the file-refused state naming the missing columns and offers to choose another file

#### Scenario: Open import and export from the list

- **WHEN** a signed-in owner opens the Add menu on `/cards` and selects Import And Export
- **THEN** the application opens `/cards/import-export`

#### Scenario: Follow an old import link

- **WHEN** a signed-in owner opens `/cards/import`
- **THEN** the application replaces the address with `/cards/import-export` and shows the Import And Export page

### Requirement: Collection List Search

The collection list SHALL offer a labelled search field, "Search Your Collection", with the hint "Matches card names, set codes, and notes.", that keeps its text in the URL as `q` with a history replace 300 milliseconds after the last keystroke, or at once on Enter, and sends it to the list route. The line of totals SHALL describe the whole collection while a search or a filter is active.

The status line SHALL count in the unit the owner chose, printings or cards ("printing" or "card" for one), with `{order}` either "by name" or "highest value first":

- with neither a search nor a filter: "{n} printings, {order}.";
- with a search: "{n} of {total} printings match “{q}”, {order}.";
- with filters: "{n} of {total} printings match your filters, {order}.";
- with both: "{n} of {total} printings match “{q}” and your filters, {order}.";
- with no match: "No printings match “{q}”.", "No printings match your filters.", or "No printings match “{q}” and your filters.";
- for a `q` over 200 characters: "Search text can be at most 200 characters.", in which case the view MUST send no list request.

The verb SHALL agree with `{total}`. A collection with copies but no match SHALL show a "No Matching Cards" panel with "Clear Search" while there is a search, which removes `q` and focuses the field, and "Clear Filters" while there are filters, which removes them and focuses the Filters button; an empty collection keeps its empty state. Text that matches in an entry's name, set code, or notes SHALL be marked, and notes SHALL show in an entry only when they match the search. The unsearched, unfiltered list MUST share its cached answer with Home.

#### Scenario: Search the collection

- **WHEN** an owner with 412 printings types `bolt` in the search field and three printings match
- **THEN** the URL becomes `/cards?q=bolt` by replace, the list shows the three printings with `bolt` marked, the status line reads "3 of 412 printings match “bolt”, by name.", and the line of totals still shows the whole collection

#### Scenario: Open a searched address

- **WHEN** an owner opens `/cards?q=%20m10%20`
- **THEN** the field holds `m10`, the list request carries `q=m10`, and the URL is `/cards?q=m10`

#### Scenario: Clear a search with no match

- **WHEN** a search matches nothing and the owner presses Clear Search
- **THEN** `q` leaves the URL, every printing shows, and focus is in the search field

### Requirement: Return To The Collection List

When an owner opens an entry's card page or edit form from the collection list, the application SHALL return them to the same list. Saving or cancelling an edit that returns to the list, and Back To Collection on the card page, MUST open `/cards` with the search, filters, and sort the list had. Once the list has loaded, focus MUST move to the link of the entry they left, scrolled into view, with as many entries shown as that takes. The entry is the one that holds the printing they left, or the printing a save moved the copies to, or, when the list shows cards, that Oracle card; an entry with no catalog print is found by its game, name, set code, and collector number, or by game and name. If the list no longer shows that entry, focus stays on the page heading. If the owner has already moved focus elsewhere, or changed the search, a filter, the order, or the view, it MUST NOT be moved. An edit answered after the owner has left its form MUST NOT navigate; a saved edit's notice still shows.

The place is held in memory, for the signed-in owner and that one card only: every copy its card page shows, whatever the printing, leads back to it, and the entry to focus is the one for the copy the owner looked at or edited last. It MUST NOT appear in the address or be stored in the browser, and opening the collection any other way, browser Back and Forward included, MUST show the list its address names, treat focus and scroll as any page change does, and forget the place. Browser Back to the list MUST show as many entries as it showed when the owner left, so the browser's own scroll position fits. The pack context's cancel, and an edit opened from the card page, which returns there, are unchanged.

#### Scenario: Save an edit from a search

- **WHEN** an owner searches the collection for `bolt`, sorted by highest value, opens Edit on the third result, changes its notes, and saves
- **THEN** the browser is at `/cards?q=bolt&sort=value_desc`, and focus is on that entry's link, in view

#### Scenario: Cancel an edit

- **WHEN** the owner cancels instead
- **THEN** the browser is at the same address with focus on the same link

#### Scenario: Return by way of the card page

- **WHEN** an owner opens a result's card page, edits it, saves, and follows Back To Collection
- **THEN** the browser is at the searched list with focus on that entry's link

#### Scenario: Return after copies were combined

- **WHEN** a saved edit makes copies join others of the same printing
- **THEN** focus is on that printing's entry

#### Scenario: Use browser Back after a return

- **WHEN** an owner returns from an edit to the searched list, opens another entry's card page, and uses browser Back
- **THEN** the searched list opens with the browser's own scroll position, and focus is not moved to the second entry's link

#### Scenario: Open the collection afresh

- **WHEN** an owner leaves a searched list for a card page and then selects Collection in the primary links
- **THEN** the browser is at `/cards` with no search, and focus is on the page heading

#### Scenario: Return far down the list

- **WHEN** an owner has scrolled to the 700th printing, opens it, and follows Back To Collection
- **THEN** that printing is shown, in view, with focus on its link

### Requirement: Plain Collection Wording

On the collection, Home, catalog list, and analytics pages, visible text and accessible names SHALL call a set of matching copies, which these specifications call a group, an entry, except that the collection list counts printings or cards, and SHALL NOT use the words premium, snapshot-backed, server-side, persisted, API-backed, internal account, Oracle-card, catalog-backed, acquisition context, or fallback. The collection summary and Home SHALL label `different_cards` "Different cards" (Title Case on Home) and MUST NOT present `unique_cards` as a number of cards. Counts of copies, cards, entries, and rows on those pages SHALL use a thousands separator. The card page MUST NOT show record or print identifiers. A card added by hand SHALL be marked "Manual", and one with a catalog print SHALL carry no such mark. A value that covers more than one copy SHALL be followed by "total" in the collection list, and by the number of copies it covers on the card page. The administrator console's tier names are unchanged.

#### Scenario: Read the collection summary

- **WHEN** an owner with 11,718 copies in 4,528 printings of 3,958 different cards opens `/cards`
- **THEN** the line of totals reads "11,718 copies · 3,958 different cards" and the collection's value, and the status line reads "4,528 printings, by name."

#### Scenario: Tell a total from a price

- **WHEN** the list shows one printing held once, worth $1,553.93, and one held four times, worth $583.32 together
- **THEN** the first reads "$1,553.93" and the second "$583.32 total"

#### Scenario: Read a card page

- **WHEN** an owner opens the card page of an entry with a catalog print
- **THEN** the page shows no identifier and no source mark

#### Scenario: Read the export summary

- **WHEN** an owner with 11,718 copies opens the export section for a Grimoire backup
- **THEN** it reads "11,718 copies go into this file."

#### Scenario: Finish a ManaBox import

- **WHEN** an owner saves an import that adds 5 copies to 2 entries and skips 1 row
- **THEN** the notice reads "Imported 5 copies into 2 entries and skipped 1 row."

### Requirement: Analytics Entry And Product Instrumentation Experience

The primary links lead to Analytics ("Application Navigation"); the collection index SHALL show no analytics panel, link, or locked message. The Vue application SHALL submit product events, fire and forget, at these moments:

- entering the collection index (`value_surface_engaged`, `collection_overview`), choosing the highest-value sort (`highest_value_sort` with sort `value_desc`), and choosing Single Card, Pack, or By Hand in its Add menu (`collection_add_context_selected` on `collection_index`);
- entering a card's detail page (`value_surface_engaged`, `card_detail`, with the card identifier);
- a successful create from the card form (`collection_card_created` on `card_form`) or from the catalog detail add-print dialog (`collection_card_created` on `catalog_show`), and a successful edit (`repeat_maintenance_saved` on `card_form`), each with the response's group copy count as the quantity and the page's normalized acquisition context when its URL carries one;
- a successful Add One from a catalog detail page (`collection_card_created` on `catalog_show` with `saveMode` `add_one`, the page's acquisition context when its URL carries one) or from Quick Add (`collection_card_created` on `quick_add` with `saveMode` `add_one`), each with the response's group copy count as the quantity and the print's identifier, and an Undo of either that removed at least one copy (`collection_add_undone` on the same surface and with the same acquisition context as the add);
- changing the catalog add context to a known value (`collection_add_context_selected` on `catalog_index` from `catalog_index`) and selecting a pack set (`pack_set_selected` with its set code).

The device class SHALL be `mobile` below 640 CSS pixels, `tablet` below 1024, `desktop` otherwise, and `unknown` when no width is available. A failed event submission MUST NOT block, change, or announce anything on the page, and MUST NOT be retried or stored in the browser. Query-string changes on the same route, including a collection search or filter, MUST NOT resubmit an entry event. A search, a filter, a change of view, and opening Quick Add submit no event.

#### Scenario: Keep analytics off the collection page

- **WHEN** a user with the analytics capability, and then one without it, opens `/cards`
- **THEN** the page itself holds no analytics panel, link, or message, and only the first user's primary links include Analytics

#### Scenario: Submit events at their moments

- **WHEN** a user opens `/cards`, sorts by highest value, and creates a card from the card form on a 700-pixel-wide viewport
- **THEN** a request spy records `value_surface_engaged` three times (entering `/cards`, choosing the highest-value sort, and returning to `/cards` after the save) and `collection_card_created` once, each with device class `tablet`

#### Scenario: Submit an Add One and its Undo

- **WHEN** a user presses Add One on a catalog print row and then Undo in the notice, and the undo removes the copy
- **THEN** a request spy records `collection_card_created` on `catalog_show` with `saveMode` `add_one`, then `collection_add_undone` on `catalog_show`

#### Scenario: Survive a failed event submission

- **WHEN** the events route answers `503`
- **THEN** the page behaves and announces exactly as it does when the route answers `204`

### Requirement: Quick Add Page

The collection SHALL offer a Quick Add page at `/cards/quick-add`, linked from the collection list's Add menu, with Finish (Print Default or Foil), Condition (default Near Mint), and Set (default Any Set) settings kept in the URL, a "Card Name" combobox, and an "Added This Visit" log. From 2 characters the combobox SHALL list up to 8 catalog cards, limited to the Set setting, each with a print, its print count, and the owner's copies of the card as "Owned: {n}" or "Not Owned". Enter or "Add One" SHALL add one copy of the active option's print with the settings, keep focus in the field with its text selected, announce the result, and put the add at the top of the log as "{name} · {SET} #{number} · {Finish} · {Condition}" with "Now {n} owned" and Undo. Right Arrow or "Other Prints" SHALL list the card's prints, limited to the Set setting, for the same choice; Shift+Enter or "Full Form" SHALL open the catalog's add-print dialog for the active print, at `/catalog/mtg/cards/{oracleCardId}?add_print=true&catalog_print_id={printId}&acquisition_context=single_card`, with the print's own defaults. A Foil setting for a print with no foil finish MUST add nothing and say "{SET} #{number} has no foil finish. Choose another print, or set Finish to Print Default." The first option SHALL become active when results for the current text arrive; Enter while those results are pending SHALL wait for them and then add the first option, and Enter MUST never add an option from earlier text. Undo on a log row SHALL behave as Undo after Add One and mark the row "Removed", "Kept: changed since it was added", or "Already removed". The page MUST raise no notice for a successful add, MUST work by keyboard alone, and MUST keep one filled action.

#### Scenario: Add cards in a keyboard loop

- **WHEN** an owner on `/cards/quick-add` types `counter` and presses Enter, then types `bolt` and presses Enter
- **THEN** one copy of each card's shown print is saved in Near Mint with its print default finish, focus is in the Card Name field after each add, and the log lists the Lightning Bolt add above the Counterspell add

#### Scenario: Keep the settings in the address

- **WHEN** an owner sets Finish to Foil, Condition to Light Played, and Set to MH2, and reloads the page
- **THEN** the URL is `/cards/quick-add?finish=foil&condition=light_played&set=MH2`, the settings are still chosen, and the combobox lists only MH2 prints

#### Scenario: Refuse a foil add for a print without foil

- **WHEN** the Finish setting is Foil and the owner presses Enter on a print with only a nonfoil finish
- **THEN** nothing is saved and the page says the print has no foil finish

#### Scenario: Undo a log row

- **WHEN** an owner presses Undo on a log row whose copy is untouched
- **THEN** the copy is removed, the row reads "Removed", and focus is in the Card Name field

#### Scenario: Press Enter before the results arrive

- **WHEN** an owner types `bolt` after `counter` and presses Enter while the results for `bolt` are still pending
- **THEN** the page waits for them and adds the first `bolt` option, and no Counterspell copy is added

#### Scenario: Open the add dialog for the chosen print

- **WHEN** an owner presses Shift+Enter on the Lightning Bolt M10 #146 option
- **THEN** the catalog page for Lightning Bolt opens with the add-print dialog for M10 #146 and the single-card context, and nothing is saved until the owner saves the dialog

#### Scenario: Pick another print

- **WHEN** an owner presses Right Arrow on an option and then Enter on the second print listed
- **THEN** one copy of that second print is saved

### Requirement: Visible Outcome Notices
The Vue application SHALL show an action notice for each outcome or failure that the page the reader lands on does not state: a collection card saved, deleted, or imported; a deck created, updated, or deleted; a deck card or commander added, changed, or removed; a sign-out; an emailed-link sign-in that returns to a page in the application; and a redirect that refuses or fails. A progress message MUST reach the live region only, and a message the view shows MUST NOT also raise a notice.

#### Scenario: Show a delete
- **WHEN** an owner confirms deleting a group from its card page
- **THEN** a success notice shows the same text the live region speaks, such as "Deleted 1 copy of Wastes."

#### Scenario: Show why an administrator route redirected
- **WHEN** a signed-in non-administrator opens `/admin`
- **THEN** the browser is at `/`, and a failure notice reading "You do not have access to that page." is shown there until dismissed

#### Scenario: Show an outcome after a save redirects
- **WHEN** an owner saves a collection import, creates a deck, or signs out
- **THEN** the page the application moves to shows a success notice for that outcome

#### Scenario: Show an emailed-link sign-in
- **WHEN** a reader confirms an emailed sign-in link whose return path is a page in the application
- **THEN** that page shows a success notice reading "You are signed in."

#### Scenario: Show a failure with no home on the page
- **WHEN** a deck change answers a conflict, or a sign-out does not complete
- **THEN** a failure notice states it and stays until dismissed

#### Scenario: Keep progress out of the stack
- **WHEN** the application says "Signing out…", "Checking your session…", or another progress message
- **THEN** the live region speaks it and no notice is shown

#### Scenario: Do not repeat a message the page shows
- **WHEN** a view shows its own message for an outcome, such as the deck import panel's "Import saved" notice or a playtest table message
- **THEN** no action notice is raised for it

### Requirement: Signed-In Home
The home route `/` SHALL show a signed-in user a start page, and a signed-out visitor the introduction page it shows today. Until the session status is known, and while it is a problem, the route SHALL show the introduction page without a sign-in action. The document title SHALL be "Home · Grimoire" in every state.

The start page SHALL have the heading "Home" and show, in this order:

- **Actions:** an "Add Cards" link, the page's one filled action, to the catalog's single-card add flow (`/catalog/mtg/cards?acquisition_context=single_card`), and a "New Deck" link to `/decks/new`.
- **Collection totals:** the owner's total copies, different cards (`different_cards`), and collection value as text, each with a Title Case label, read from the collection list's statistics, and a link to `/cards`. A collection with no priced cards SHALL show a dash for the value. An empty collection SHALL instead show a "No Cards Yet" state that says how to add cards and links to the import page.
- **Your decks:** under the heading "Your Decks", up to five of the owner's decks in the order the deck list read returns them, each a link to its workspace at `/decks/:id` with its format and update date, and a link to `/decks`. An owner with no decks SHALL instead see a "No Decks Yet" state that says to create one.

The start page MUST read through the app-owned API adapter with the same query keys the collection list, in the owner's remembered view and the name order, and the deck list use, so that a list opened after Home, or Home opened after a list, shows the cached answer at once with no loading state and revalidates it in the background. It MUST NOT call an endpoint the collection and deck lists do not already call, and it MUST NOT refetch only because the window regained focus. Each of the two sections SHALL have its own loading, problem-with-retry, and empty states (except a problem a second read cannot mend, which links to the full page and offers no retry), a problem in one MUST NOT hide the other or the actions, and loading and problems SHALL be announced through one status line. The page SHALL meet "Accessible Responsive Baseline".

#### Scenario: Read the start page
- **WHEN** a signed-in owner with cards and seven decks opens `/`
- **THEN** the page shows the heading "Home", the "Add Cards" and "New Deck" links, the three collection totals, and the first five decks the deck list read returned, each linking to its workspace

#### Scenario: Return to a deck
- **WHEN** the owner selects a deck under Your Decks
- **THEN** the browser is at that deck's workspace

#### Scenario: Start with an empty account
- **WHEN** a signed-in owner with no cards and no decks opens `/`
- **THEN** the page shows "No Cards Yet" with a link to import cards, "No Decks Yet", and still offers "Add Cards" and "New Deck"

#### Scenario: Keep one filled action
- **WHEN** the start page renders in any state
- **THEN** "Add Cards" is the only filled button on the page

#### Scenario: Share the lists' cached reads
- **WHEN** a signed-in owner opens `/`, waits for the decks to show, and selects "Decks" in the primary links
- **THEN** the deck list shows its decks at once, with no loading status line, while it revalidates in the background

#### Scenario: One section fails
- **WHEN** the collection read answers a problem while the deck read succeeds
- **THEN** the totals section names the problem and offers a keyboard-operable retry, and the decks and both actions are still shown

#### Scenario: A problem a retry cannot mend
- **WHEN** the collection read answers that the collection is unavailable
- **THEN** the totals section names the problem and links to `/cards`, with no retry, and the decks and both actions are still shown

#### Scenario: Visit signed out
- **WHEN** a signed-out visitor opens `/`
- **THEN** the page shows the introduction heading "Build from the cards you own." with "Access Your Account" and "Explore The API Docs", and no collection or deck request is made

#### Scenario: Check the start page for accessibility
- **WHEN** Playwright renders the start page with data and with an empty account at 390 and 1440 pixels in light and dark schemes
- **THEN** nothing scrolls horizontally and axe reports no serious or critical finding
