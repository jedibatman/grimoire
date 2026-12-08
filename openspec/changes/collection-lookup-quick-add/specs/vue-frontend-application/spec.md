## ADDED Requirements

### Requirement: Collection List Search

The collection list SHALL offer a labelled search field, "Search Your Collection", with the hint "Matches card names, set codes, and notes.", that keeps its text in the URL as `q` with a history replace 300 milliseconds after the last keystroke, or at once on Enter, and sends it to the list route. The summary tiles SHALL describe the whole collection while a search is active. The status line SHALL read "{n} of {total} groups match “{q}”, {order}." while groups match, "No groups match “{q}”." when none do, and "Search text can be at most 200 characters." for a longer `q`, in which case the view MUST send no list request. A collection with groups but no match SHALL show a "No Matching Cards" panel with a "Clear Search" button that removes `q` and focuses the field; an empty collection keeps its empty state. Text that matches in a group's name, set code, or notes SHALL be marked. The unsearched list MUST share its cached answer with Home.

#### Scenario: Search the collection

- **WHEN** an owner with 412 groups types `bolt` in the search field and three groups match
- **THEN** the URL becomes `/cards?q=bolt` by replace, the list shows the three groups with `bolt` marked, the status line reads "3 of 412 groups match “bolt”, by name.", and the tiles show the whole collection

#### Scenario: Open a searched address

- **WHEN** an owner opens `/cards?q=%20m10%20`
- **THEN** the field holds `m10`, the list request carries `q=m10`, and the URL is `/cards?q=m10`

#### Scenario: Clear a search with no match

- **WHEN** a search matches no group and the owner presses Clear Search
- **THEN** `q` leaves the URL, every group shows, and focus is in the search field

### Requirement: Catalog Owned Counts

For a signed-in user, each catalog list result with a display print SHALL show the owner's copies of that Oracle card, and each print row of a catalog detail page and its featured print SHALL show the owner's copies of that print. A held count SHALL read "Owned: {n}" and link to `/cards?q={name}`, with the accessible name "Owned: {n}, {name} in your collection"; a count of zero SHALL read "Not Owned" as text. The counts SHALL be read through the owned count route in requests of at most 50 Oracle cards, so that one catalog list page sends one request, and SHALL be refreshed after any collection change. While a count loads, when its read fails, and while the collection is unavailable, nothing MUST be shown in its place. The count on a print row MUST sit outside the row's link. A signed-out visitor sees no count.

#### Scenario: Show counts on catalog results

- **WHEN** a signed-in owner holding 5 copies of Lightning Bolt searches the catalog for `bolt`
- **THEN** the Lightning Bolt result shows "Owned: 5" linking to `/cards?q=Lightning+Bolt`, a result the owner does not hold shows "Not Owned", and one owned count request was sent for the page

#### Scenario: Show nothing when the count is unknown

- **WHEN** the owned count route answers the collection-unavailable outcome
- **THEN** no result and no print row shows a count or "Not Owned"

#### Scenario: Show counts per print

- **WHEN** an owner holding 4 copies of one print and 1 of another opens that card's detail page
- **THEN** those print rows show "Owned: 4" and "Owned: 1", every other print row shows "Not Owned", and following a row's link still opens that print

### Requirement: Add One From Catalog Detail

Beside each count on a catalog detail page, for a signed-in user, the application SHALL offer a secondary "Add One" button, named "Add One {SET} #{number}", that adds one copy of that print with its default finish, Near Mint, and no notes, without a dialog. On success it SHALL raise one success notice "Added 1 {name} ({SET} #{number}). You now own {n}." with Undo, where `{n}` is the answer's print copy count, replacing any earlier Add One notice. Undo SHALL send the add's copy identifiers to the undo route and report "Removed the copy of {name} ({SET} #{number})." or that the copy is no longer in the collection as a success, or that the copy was changed and kept or could not be removed as a failure. A failed add SHALL raise a failure notice naming the print. The add-print dialog SHALL remain.

#### Scenario: Add one copy and undo it

- **WHEN** an owner holding 4 copies of Lightning Bolt M10 #146 presses its Add One, then Undo
- **THEN** the notice reads "Added 1 Lightning Bolt (M10 #146). You now own 5.", the row shows "Owned: 5", and after Undo the copy is gone, the row shows "Owned: 4", and a notice reads "Removed the copy of Lightning Bolt (M10 #146)."

#### Scenario: Keep a copy changed before Undo

- **WHEN** an owner presses Add One, edits the new copy in another tab, and then presses Undo
- **THEN** the copy stays and a failure notice says it was changed after it was added, so it was kept

#### Scenario: Offer Undo for the last Add One only

- **WHEN** an owner presses Add One on two print rows in turn
- **THEN** one notice with Undo shows, and it removes the second print's copy

### Requirement: Quick Add Page

The collection SHALL offer a Quick Add page at `/cards/quick-add`, linked from the collection list's add tiles, with Finish (Print Default or Foil), Condition (default Near Mint), and Set (default Any Set) settings kept in the URL, a "Card Name" combobox, and an "Added This Visit" log. From 2 characters the combobox SHALL list up to 8 catalog cards, limited to the Set setting, each with a print, its print count, and the owner's copies of the card as "Owned: {n}" or "Not Owned". Enter or "Add One" SHALL add one copy of the active option's print with the settings, keep focus in the field with its text selected, announce the result, and put the add at the top of the log as "{name} · {SET} #{number} · {Finish} · {Condition}" with "Now {n} owned" and Undo. Right Arrow or "Other Prints" SHALL list the card's prints, limited to the Set setting, for the same choice; Shift+Enter or "Full Form" SHALL open the catalog's add-print dialog for the active print, at `/catalog/mtg/cards/{oracleCardId}?add_print=true&catalog_print_id={printId}&acquisition_context=single_card`, with the print's own defaults. A Foil setting for a print with no foil finish MUST add nothing and say "{SET} #{number} has no foil finish. Choose another print, or set Finish to Print Default." The first option SHALL become active when results for the current text arrive; Enter while those results are pending SHALL wait for them and then add the first option, and Enter MUST never add an option from earlier text. Undo on a log row SHALL behave as Undo after Add One and mark the row "Removed", "Kept: changed since it was added", or "Already removed". The page MUST raise no notice for a successful add, MUST work by keyboard alone, and MUST keep one filled action.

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

### Requirement: Shared Extension Slots

The application SHALL declare three array-valued extension slots in shared code: `catalogResultExtrasSlotKey` with the props `oracleCardId`, `name`, and `displayPrintId`, rendered in each catalog list result that has a display print; `catalogPrintExtrasSlotKey` with the props `printId`, `oracleCardId`, and `name`, rendered beside each catalog detail print row, outside its link, and on the featured print; and `collectionCardActionsSlotKey` with the props `groupId`, `catalogPrintId`, `oracleCardId`, and `name`, rendered in the collection detail page's action row. Each view SHALL render the slot's components in order and nothing when the list is empty. The catalog feature MUST NOT import the collection feature or any other feature that fills a slot.

#### Scenario: Render the catalog with no providers

- **WHEN** the catalog list and a catalog detail page render with every slot list empty
- **THEN** no owned count, no Add One, and no empty wrapper element appears, and the pages are the same as before this requirement

#### Scenario: Render a provider outside the print row's link

- **WHEN** a provider fills `catalogPrintExtrasSlotKey`
- **THEN** its component renders once per print row and once on the featured print, and no rendered control is inside an `a` element of the row


## MODIFIED Requirements

### Requirement: Collection Experience

The Vue application SHALL provide a lazily loaded `collection` feature at `/cards`, `/cards/new`, `/cards/import`, `/cards/quick-add`, `/cards/:id`, and `/cards/:id/edit`, each carrying `requiresSession` route meta, and SHALL read and write collection data only through the generated-client adapter for `/app-api/collection/cards/**`, `/app-api/collection/import/**`, `/app-api/collection/owned-counts`, and `/app-api/collection/undo-add`.

- **States:** the list MUST render loading, results, empty, value-sorted, and unexpected-error states, and the detail and form MUST render a not-found state in place for a missing or foreign card, including when a save or delete answers not found. A collection-unavailable answer MUST render an unavailable state, and a collection-conflict answer MUST keep the user's input and show a retry message. The shared Problem classifier MUST classify the collection-unavailable Problem with its collection state and the collection-conflict Problem as their own kinds.
- **Forms:** the form and the add-print dialog MUST mark invalid fields with `aria-invalid` and `aria-describedby`, MUST show a form-level error summary that lists every error, including errors with no visible field, and MUST register with the shared unsaved-work registry while they hold unsaved changes, so that a session or user change reports unsaved work. The sort and add-context controls MUST expose their current state.
- **Dialogs:** delete confirmation and the add-print dialog MUST be modal dialogs with an accessible name, close on Escape or Cancel, and return focus to the control that opened them. After a confirmed delete removes that control, focus MUST move to the next row, else the previous row, else the list heading, and the outcome MUST be announced.
- **URL state:** collection URL parameters MUST be normalized: `acquisition_context` to `single_card` or `pack` (and `manual` on `/cards/new`), `return_to` to `show` or `index`, `return_to_card_id` and `catalog_print_id` to hyphenated UUIDs, `add_print` to `true` or `1`, `game` to `pokemon`, `lorcana`, `yugioh`, or `other`, `sort` to `value_desc`, `q` on `/cards` to its trimmed non-blank text, and on `/cards/quick-add` `finish` to `foil`, `condition` to a condition other than `near_mint`, and `set` to an upper-cased code of 1 to 32 letters or digits. Any other value MUST be dropped. `catalog_print_id` MUST also name a print shown on the current catalog detail page. The catalog's canonical-URL handling and its links MUST preserve the normalized collection context parameters, links MUST NOT carry `add_print` or `catalog_print_id`, so following a link never reopens the add-print dialog, and the catalog list MUST make no search request in the pack context until an opened set is chosen.
- **Catalog composition:** the collection controls embedded in catalog pages (the add contexts, the opened-set selector, the re-identification banner, the print action with its add-print dialog, the owned counts, and Add One) MUST reach the catalog views through typed extension slots declared in shared code and filled by the application layer. The catalog feature MUST NOT import the collection feature, and the catalog views MUST render no collection control when no slot is filled. Slot components MUST load lazily: the collection feature's `index.ts`, holding only route records, loader functions, and its feature manifest, is the only collection module in the initial JavaScript. The pure collection URL-context functions the catalog needs synchronously MUST live in shared code, not in the collection feature.
- **Import:** the collection list MUST offer an Import action that opens `/cards/import`. The import view MUST accept one `.csv` file chosen through a labelled file control, MUST state that nothing is saved until the owner selects Save, and MUST render uploading, file-refused (listing every file-level issue), and preview states. The preview MUST show the totals (rows read, rows to import, rows skipped, copies to add, groups), every issue with its line number, and the rows in pages of 100 with each row's resolved print, finish, condition, copies, and status. A preview with skipped rows MUST name how many rows Save will skip. A held preview MUST register with the shared unsaved-work registry. Choosing another file MUST discard the held preview. Save MUST send only the held preview's source text and preview fingerprint; a stale answer MUST discard the preview and ask the owner to upload the file again; success MUST announce the copies added and return to `/cards`.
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

- **WHEN** an owner confirms deleting a group from the collection list
- **THEN** the dialog closes before the list refreshes, focus moves to the next row, or else the previous row, or else the list heading, and the deletion is announced

#### Scenario: Close the add-print dialog

- **WHEN** an owner presses Escape in the add-print dialog
- **THEN** the dialog closes, the `add_print` and `catalog_print_id` parameters leave the URL, and focus returns to the print action

#### Scenario: Preview an import before saving

- **WHEN** a signed-in owner chooses a supported ManaBox CSV on `/cards/import`
- **THEN** the view shows the totals, the issues, and the first page of rows, states that nothing has been saved, and saves nothing until the owner selects Save

#### Scenario: Save a stale import preview

- **WHEN** the owner selects Save and the server answers that the preview is stale
- **THEN** the view discards the preview, leaves the collection unchanged, and asks the owner to upload the file again

#### Scenario: Refused import file

- **WHEN** the owner chooses a CSV whose header is not a ManaBox export
- **THEN** the view renders the file-refused state naming the missing columns and offers to choose another file

### Requirement: Feature-Owned Frontend Registration
Each frontend feature SHALL declare its routes and its navigation entries in its own `src/features/<name>/index.ts`, through one exported `feature` manifest, and the app layer SHALL collect every manifest by pattern with Vite's `import.meta.glob`, so that adding, removing, or changing a feature's routes or navigation entries edits no file outside that feature. Every route component in a manifest SHALL be an `import()` loader. Navigation entries SHALL carry a label, a named route, a visibility (`signedIn`, `analytics`, or `administrator`), a placement (`primary` for the primary links or `menu` for the account menu), and a numeric order within that placement; the shell SHALL render each placement's entries by order, then by route name. The shell SHALL declare its own account menu links, such as the API documentation link, as ordered items in the same list, so that no entry's position depends on a fixed order value in the shell. A route MAY name the navigation entry it belongs under as its section, by that entry's route name. A manifest MAY declare extensions: for each shared extension slot, a list of components, each an `import()` loader with a numeric order. The app layer SHALL collect every manifest's extensions per slot, ordered by order and then by feature directory, and the shell SHALL provide each slot as that list, empty when no feature fills it. The collector SHALL sort manifests by feature directory name, and the frontend unit tests SHALL fail when two features declare the same route name or route path, when a navigation entry names no declared route, when a navigation entry has no valid placement or visibility, when a route's section names no navigation entry, when an extension names an unknown slot or has no loader or numeric order, when a manifest is missing or malformed, or when a feature directory has no `index.ts`.

Each feature with its own lazy route group SHALL declare its gzip budget group in `src/features/<name>/budget.json`, which the bundle budget check SHALL read by pattern; the default route's feature (`home`), which the check counts with the initial JavaScript, has no group. The budget values themselves remain governed by "Bounded Frontend Payload And Browser Storage".

Feature code SHALL reach the server through app-owned API adapter modules under `src/api/`, imported either as `@/api` or as `@/api/<module>`, and SHALL NOT import `src/api/generated/**` or the transport client module. Every `src/features/*/index.ts`, selected by pattern rather than by a list of named files, SHALL contain only type imports, `import()` loaders, and static value imports from an allowlist, kept in the lint configuration, of modules the application already loads initially; any other static value import or re-export SHALL fail lint, and a frontend test SHALL fail when an allowlisted module is not reachable by static imports from `src/main.ts`.

#### Scenario: Add a feature without touching the app layer
- **WHEN** a change adds `src/features/imports/` with an `index.ts` exporting a `feature` manifest with one route and one navigation entry, and a `budget.json`
- **THEN** the route resolves, the entry appears in its placement for its visibility, and the budget check covers its chunks, without any edit to `router.ts`, `AppShell.vue`, `src/api/index.ts`, or the budget script

#### Scenario: Two features claim the same route
- **WHEN** two manifests declare the same route name or the same path
- **THEN** the frontend unit tests fail and name both features

#### Scenario: Keep the navigation order stable
- **WHEN** two navigation entries in one placement share an order value
- **THEN** the shell renders them by route name, and the rendered order is the same on every build

#### Scenario: Refuse an entry without a placement
- **WHEN** a manifest declares a navigation entry whose placement is missing or is neither `primary` nor `menu`
- **THEN** the frontend unit tests fail and name the feature

#### Scenario: Fill a slot from two features
- **WHEN** two manifests each declare an extension for `catalogResultExtras`, with orders 20 and 10
- **THEN** the slot's list holds the order-10 component first and the order-20 component second, without any edit to `AppShell.vue`

#### Scenario: Refuse an extension for an unknown slot
- **WHEN** a manifest declares an extension for a slot that is not one of the shared extension slots
- **THEN** the frontend unit tests fail and name the feature

#### Scenario: Refuse a section that names no entry
- **WHEN** a route names a section that is not the route name of any navigation entry
- **THEN** the frontend unit tests fail and name the feature and the route

#### Scenario: An entrypoint pulls its own feature into the initial bundle
- **WHEN** any `src/features/*/index.ts`, including one added by a new feature, statically imports or re-exports a value from its own feature or from a module outside the allowlist, such as `@/shared/cards`
- **THEN** lint fails with the entrypoint message

#### Scenario: A feature imports the generated schema
- **WHEN** a feature module imports `@/api/generated/schema` or the transport client module
- **THEN** lint fails with the API boundary message

### Requirement: Deck Card Undo
Removing a card from a deck and changing a card's copies SHALL each raise a notice with Undo for that change, and only the last such change offers it. Undo MUST restore the removed entry's section, card, print, and copies, or the earlier copies, through the existing deck API, and MUST report its result in a notice. Undo MUST NOT be offered for an entry without a catalog card, after the deck canvas leaves the screen, or after the signed-in user changes. No other deck action offers Undo; outside decks, only an Add One from the catalog or from Quick Add offers it ("Add One From Catalog Detail", "Quick Add Page").

#### Scenario: Undo a removal
- **WHEN** an owner removes a card from a deck and presses Undo in the notice
- **THEN** the deck again holds that card in the same section with the same print and copies, and a success notice says it was restored

#### Scenario: Undo a copies change
- **WHEN** an owner adds one copy of a card twice and presses Undo
- **THEN** one notice with Undo was showing, and the card returns to the copies it had before the second change

#### Scenario: Offer Undo for the last change only
- **WHEN** an owner removes one card and then removes another
- **THEN** one notice with Undo shows, and it restores the second card

#### Scenario: Report an Undo that fails
- **WHEN** the reversing request answers a conflict, a validation problem, or an unexpected problem
- **THEN** one failure notice says the change could not be undone and names how to do it by hand, the deck shows its current contents after a conflict, and no second conflict notice is shown

#### Scenario: Withdraw Undo after another deck change
- **WHEN** a notice with Undo shows and the owner then adds a card from search or changes the commander
- **THEN** the notice with Undo is no longer shown

#### Scenario: Offer no Undo without a catalog card
- **WHEN** an owner removes a deck entry whose catalog card is no longer available
- **THEN** the removal notice has no Undo and leaves by itself

#### Scenario: Withdraw Undo when the user changes
- **WHEN** a notice with Undo shows and the signed-in user then changes
- **THEN** the notice with Undo is no longer shown

#### Scenario: Withdraw Undo when the deck leaves the screen
- **WHEN** an owner removes a card and then opens another page before pressing Undo
- **THEN** the notice with Undo is no longer shown

### Requirement: Analytics Entry And Product Instrumentation Experience

The collection index SHALL show a "Premium analytics" panel: for a user whose session status reports the analytics capability, a message that analytics are available and an "Open analytics" link; otherwise a message that analytics are locked for the account and a non-interactive "Locked for this account" label. The Vue application SHALL submit product events, fire and forget, at these moments:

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
