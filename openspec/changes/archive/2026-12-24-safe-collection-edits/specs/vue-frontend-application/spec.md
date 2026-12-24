## ADDED Requirements

### Requirement: Collection Edit Confirmation

The collection edit form changes every copy of the entry it was opened for. While that entry holds more than one copy, the form SHALL say so above its fields: "Changes here apply to all {n} copies."

Every save of an edit MUST first read the entry's current copy count and details; when that read fails, nothing is sent and the form says so with its values kept, except that a missing entry or an unavailable collection shows its problem state in the form's place. Saving an edit whose quantity is a whole number of at least one and below that count MUST NOT send at once. It MUST first open a modal confirmation dialog with an accessible name that asks "Remove {r} of {n} copies of {name}?", says how many copies stay, says when the kept copies take details that differ from the entry's current ones and the removed ones are not kept as they were, and says that this cannot be undone. What the dialog says MUST follow the entry's current copy count and details while it is open; when a refreshed count leaves nothing to remove, the dialog closes and nothing is sent. Its confirming button MUST name the number of copies removed. Escape or Keep Editing MUST close it, return focus to the control that had it, keep every value in the form, and send nothing. Any other save MUST send with no dialog. When that read finds that the entry's printing has changed, and the owner has not chosen one in the catalog, nothing is sent: the form shows the new printing, keeps what the owner had typed where the new printing allows it, and says that nothing was saved and why. A number that changes while the dialog is open MUST be announced.

After a save, the success notice MUST state what the edit did beyond changing details: how many copies it removed, and, when the answered copy count is higher than the quantity sent, how many matching copies the owner already had and how many there are in all. An edit that did neither keeps "Card updated successfully."

#### Scenario: Say what an edit covers

- **WHEN** an owner opens the edit form for an entry with three copies, and then for one with a single copy
- **THEN** the first form says "Changes here apply to all 3 copies." and the second says nothing about copies

#### Scenario: Ask before an edit removes copies

- **WHEN** an owner with three near mint copies of Lightning Bolt sets Quantity to 1 and Condition to Damaged and saves
- **THEN** a dialog asks "Remove 2 of 3 copies of Lightning Bolt?", says that 1 copy stays with the details on the form and the other 2 are not kept as they were, and nothing is sent until the owner chooses Remove 2 Copies

#### Scenario: Keep editing

- **WHEN** the owner presses Escape in that dialog
- **THEN** the dialog closes, the form still holds Quantity 1 and Condition Damaged, focus is back on the control that had it, and nothing was sent

#### Scenario: The entry changed in another window

- **WHEN** another window sets an entry's three copies to Damaged while this form holds Near Mint, and the owner sets only Quantity to 1 here and saves
- **THEN** the dialog says that 1 copy stays with the details on the form, not that it stays as it is

#### Scenario: Retry a save whose answer was lost

- **WHEN** an owner changes the condition of two copies so that they join an entry that holds one, the server applies it, the answer is lost, and the owner saves again
- **THEN** the form reads the entry, finds three copies, and asks "Remove 1 of 3 copies of {name}?" before sending anything

#### Scenario: Save after the printing changed elsewhere

- **WHEN** an owner types notes and presses Save after another window has changed the entry's printing
- **THEN** nothing is sent, the notes are still in the form, the new printing shows, and the form says nothing was saved because the printing changed in another window

#### Scenario: Save without a question

- **WHEN** an owner raises the quantity, or changes only the condition, and saves
- **THEN** the save is sent with no dialog

#### Scenario: Say that copies were combined

- **WHEN** an owner changes the condition of two copies so that they match an entry that already holds one, and saves
- **THEN** the success notice says they were combined with 1 matching copy the owner already had, for 3 copies in all

### Requirement: Return To The Collection List

When an owner opens an entry's card page or edit form from the collection list, the application SHALL return them to the same list. Saving or cancelling an edit that returns to the list, and Back To Collection on the card page, MUST open `/cards` with the search and sort the list had. Once the list has loaded, focus MUST move to the link of the entry they left, scrolled into view, found by its identifier or, when a save combined it with another entry, by its saved details. If the list no longer shows that entry, focus stays on the page heading. If the owner has already moved focus elsewhere, or changed the search or order, it MUST NOT be moved. An edit answered after the owner has left its form MUST NOT navigate; a saved edit's notice still shows.

The place is held in memory, for the signed-in owner and that one card only. It MUST NOT appear in the address or be stored in the browser, and opening the collection any other way, browser Back and Forward included, MUST show the list its address names, treat focus and scroll as any page change does, and forget the place. The pack context's cancel, and an edit opened from the card page, which returns there, are unchanged.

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

- **WHEN** a saved edit makes the entry match another one, so the list shows one entry under the other's identifier
- **THEN** focus is on that one entry's link

#### Scenario: Use browser Back after a return

- **WHEN** an owner returns from an edit to the searched list, opens another entry's card page, and uses browser Back
- **THEN** the searched list opens with the browser's own scroll position, and focus is not moved to the second entry's link

#### Scenario: Open the collection afresh

- **WHEN** an owner leaves a searched list for a card page and then selects Collection in the primary links
- **THEN** the browser is at `/cards` with no search, and focus is on the page heading

### Requirement: Plain Collection Wording

On the collection, Home, catalog list, and analytics pages, visible text and accessible names SHALL call a set of matching copies, which these specifications call a group, an entry, and SHALL NOT use the words premium, snapshot-backed, server-side, persisted, API-backed, internal account, Oracle-card, catalog-backed, acquisition context, or fallback. The collection summary and Home SHALL label `different_cards` "Different cards" (Title Case on Home) and MUST NOT present `unique_cards` as a number of cards. Counts of copies, cards, entries, and rows on those pages SHALL use a thousands separator. The card page MUST NOT show record or print identifiers. An entry added by hand SHALL be marked "Manual", and an entry with a catalog print SHALL carry no such mark. The administrator console's tier names are unchanged.

#### Scenario: Read the collection summary

- **WHEN** an owner with 11,718 copies in 5,552 entries of 3,958 different cards opens `/cards`
- **THEN** the tiles read 11,718 for total copies and 3,958 for different cards, and the status line reads "Showing 5,552 entries, by name."

#### Scenario: Read a card page

- **WHEN** an owner opens the card page of an entry with a catalog print
- **THEN** the page shows no identifier and no source mark

#### Scenario: Read the export summary

- **WHEN** an owner with 11,718 copies opens the export section for a Grimoire backup
- **THEN** it reads "11,718 copies go into this file."

#### Scenario: Finish a ManaBox import

- **WHEN** an owner saves an import that adds 5 copies to 2 entries and skips 1 row
- **THEN** the notice reads "Imported 5 copies into 2 entries and skipped 1 row."

## MODIFIED Requirements

### Requirement: Collection List Search

The collection list SHALL offer a labelled search field, "Search Your Collection", with the hint "Matches card names, set codes, and notes.", that keeps its text in the URL as `q` with a history replace 300 milliseconds after the last keystroke, or at once on Enter, and sends it to the list route. The summary tiles SHALL describe the whole collection while a search is active. The status line SHALL call a group an entry and read "{n} of {total} entries match “{q}”, {order}." while groups match ("1 of 1 entry matches “{q}”, {order}." when the collection has one), "No entries match “{q}”." when none do, and "Search text can be at most 200 characters." for a longer `q`, in which case the view MUST send no list request. A collection with groups but no match SHALL show a "No Matching Cards" panel with a "Clear Search" button that removes `q` and focuses the field; an empty collection keeps its empty state. Text that matches in a group's name, set code, or notes SHALL be marked. The unsearched list MUST share its cached answer with Home.

#### Scenario: Search the collection

- **WHEN** an owner with 412 groups types `bolt` in the search field and three groups match
- **THEN** the URL becomes `/cards?q=bolt` by replace, the list shows the three groups with `bolt` marked, the status line reads "3 of 412 entries match “bolt”, by name.", and the tiles show the whole collection

#### Scenario: Open a searched address

- **WHEN** an owner opens `/cards?q=%20m10%20`
- **THEN** the field holds `m10`, the list request carries `q=m10`, and the URL is `/cards?q=m10`

#### Scenario: Clear a search with no match

- **WHEN** a search matches no group and the owner presses Clear Search
- **THEN** `q` leaves the URL, every group shows, and focus is in the search field

### Requirement: Signed-In Home
The home route `/` SHALL show a signed-in user a start page, and a signed-out visitor the introduction page it shows today. Until the session status is known, and while it is a problem, the route SHALL show the introduction page without a sign-in action. The document title SHALL be "Home · Grimoire" in every state.

The start page SHALL have the heading "Home" and show, in this order:

- **Actions:** an "Add Cards" link, the page's one filled action, to the catalog's single-card add flow (`/catalog/mtg/cards?acquisition_context=single_card`), and a "New Deck" link to `/decks/new`.
- **Collection totals:** the owner's total copies, different cards (`different_cards`), and collection value as text, each with a Title Case label, read from the collection list's statistics, and a link to `/cards`. A collection with no priced cards SHALL show a dash for the value. An empty collection SHALL instead show a "No Cards Yet" state that says how to add cards and links to the import page.
- **Your decks:** under the heading "Your Decks", up to five of the owner's decks in the order the deck list read returns them, each a link to its workspace at `/decks/:id` with its format and update date, and a link to `/decks`. An owner with no decks SHALL instead see a "No Decks Yet" state that says to create one.

The start page MUST read through the app-owned API adapter with the same query keys the collection list and the deck list use, so that a list opened after Home, or Home opened after a list, shows the cached answer at once with no loading state and revalidates it in the background. It MUST NOT call an endpoint the collection and deck lists do not already call, and it MUST NOT refetch only because the window regained focus. Each of the two sections SHALL have its own loading, problem-with-retry, and empty states (except a problem a second read cannot mend, which links to the full page and offers no retry), a problem in one MUST NOT hide the other or the actions, and loading and problems SHALL be announced through one status line. The page SHALL meet "Accessible Responsive Baseline".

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

### Requirement: Analytics Dashboard Experience

The Vue application SHALL provide the analytics dashboard at `/analytics` in a lazy `analytics` route group whose route carries `requiresSession` and `requiresAnalytics` route meta.

- **Denial:** an anonymous visitor MUST be sent to sign-in with the return path preserved. A signed-in user whose session status reports no analytics capability MUST be redirected to `/cards` with the announced message "Analytics is not enabled for your account yet. Ask an administrator to turn it on." without a dashboard request. A `403` from the dashboard MUST invalidate the cached session status and apply the same redirect.
- **Load failure:** a `503` or unexpected error MUST redirect to `/cards` with the announced message "Analytics could not be loaded right now. Try again from your collection page."
- **Content:** the page SHALL be titled "Analytics" and SHALL show the latest value with its pricing caption and, when prices changed after capture, the valuation-freshness line; the snapshot window; pricing coverage; today's snapshot status as this load's outcome (`Captured now`, `Refreshed now`, or `Already current`); the history table newest first, whose count of exact-identity groups is headed "Entries"; the movers and losers tables with their empty messages; the concentration table; and a link back to the collection.
- **Accessibility:** every table SHALL have a caption and header cells, a delta SHALL convey its sign in text and not by color alone, and the page SHALL pass the accessibility matrix in light, dark, and system color schemes.
- **Navigation:** the header SHALL show an "Analytics" link only while the session status reports the analytics capability.
- The page MUST NOT render a chart library or receive push updates.

#### Scenario: Open the dashboard as a premium user

- **WHEN** a premium user follows the header link
- **THEN** the dashboard loads, announces today's snapshot status, and shows the history, movement, and concentration tables

#### Scenario: Open the dashboard for the first time today

- **WHEN** a premium user whose latest snapshot is from yesterday opens the dashboard
- **THEN** today's snapshot status reads "Captured now"

#### Scenario: Open the dashboard as a free user

- **WHEN** a free-tier user navigates directly to `/analytics`
- **THEN** no dashboard request is sent, the browser is at `/cards`, and the denial message is announced

#### Scenario: Lose the capability while signed in

- **WHEN** a user's tier is changed to free and the cached session status still reports the capability
- **THEN** the dashboard's `403` invalidates the session status, the browser is at `/cards`, and the denial message is announced

#### Scenario: Show a single-snapshot dashboard

- **WHEN** a premium user with one snapshot opens the dashboard
- **THEN** the movers and losers tables show their empty messages and the page passes the accessibility matrix

### Requirement: Analytics Entry And Product Instrumentation Experience

The collection index SHALL show an "Analytics" panel: for a user whose session status reports the analytics capability, a message that analytics are available and an "Open analytics" link; otherwise a message that analytics are locked for the account and a non-interactive "Locked for this account" label. The Vue application SHALL submit product events, fire and forget, at these moments:

- entering the collection index (`value_surface_engaged`, `collection_overview`), choosing the highest-value sort (`highest_value_sort` with sort `value_desc`), and choosing an add-context tile (`collection_add_context_selected` on `collection_index`);
- entering a card's detail page (`value_surface_engaged`, `card_detail`, with the card identifier);
- a successful create from the card form (`collection_card_created` on `card_form`) or from the catalog detail add-print dialog (`collection_card_created` on `catalog_show`), and a successful edit (`repeat_maintenance_saved` on `card_form`), each with the response's group copy count as the quantity and the page's normalized acquisition context when its URL carries one;
- a successful Add One from a catalog detail page (`collection_card_created` on `catalog_show` with `saveMode` `add_one`, the page's acquisition context when its URL carries one) or from Quick Add (`collection_card_created` on `quick_add` with `saveMode` `add_one`), each with the response's group copy count as the quantity and the print's identifier, and an Undo of either that removed at least one copy (`collection_add_undone` on the same surface and with the same acquisition context as the add);
- changing the catalog add context to a known value (`collection_add_context_selected` on `catalog_index` from `catalog_index`) and selecting a pack set (`pack_set_selected` with its set code).

The device class SHALL be `mobile` below 640 CSS pixels, `tablet` below 1024, `desktop` otherwise, and `unknown` when no width is available. A failed event submission MUST NOT block, change, or announce anything on the page, and MUST NOT be retried or stored in the browser. Query-string changes on the same route, including a collection search, MUST NOT resubmit an entry event. A search and opening Quick Add submit no event.

#### Scenario: Show the panel to an entitled user

- **WHEN** a premium user opens `/cards`
- **THEN** the panel shows the available message and an "Open analytics" link

#### Scenario: Show the panel to a free user

- **WHEN** a free-tier user opens `/cards`
- **THEN** the panel shows the locked message and "Locked for this account" with no link to `/analytics`

#### Scenario: Submit events at their moments

- **WHEN** a user opens `/cards`, sorts by highest value, and creates a card from the card form on a 700-pixel-wide viewport
- **THEN** a request spy records `value_surface_engaged` three times (entering `/cards`, choosing the highest-value sort, and returning to `/cards` after the save) and `collection_card_created` once, each with device class `tablet`

#### Scenario: Submit an Add One and its Undo

- **WHEN** a user presses Add One on a catalog print row and then Undo in the notice, and the undo removes the copy
- **THEN** a request spy records `collection_card_created` on `catalog_show` with `saveMode` `add_one`, then `collection_add_undone` on `catalog_show`

#### Scenario: Survive a failed event submission

- **WHEN** the events route answers `503`
- **THEN** the page behaves and announces exactly as it does when the route answers `204`
