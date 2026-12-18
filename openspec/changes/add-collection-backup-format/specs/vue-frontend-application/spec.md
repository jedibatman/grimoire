## MODIFIED Requirements

### Requirement: Collection Experience

The Vue application SHALL provide a lazily loaded `collection` feature at `/cards`, `/cards/new`, `/cards/import-export`, `/cards/quick-add`, `/cards/:id`, and `/cards/:id/edit`, each carrying `requiresSession` route meta, with `/cards/import` kept only as a redirect to `/cards/import-export`, and SHALL read and write collection data only through the generated-client adapter for `/app-api/collection/cards/**`, `/app-api/collection/import/**`, `/app-api/collection/export/{format}/summary`, `/app-api/collection/owned-counts`, and `/app-api/collection/undo-add`. Each download from `/app-api/collection/export/{format}` SHALL be a plain link whose address the adapter supplies from the generated schema, so the browser's own request downloads it.

- **States:** the list MUST render loading, results, empty, value-sorted, and unexpected-error states, and the detail and form MUST render a not-found state in place for a missing or foreign card, including when a save or delete answers not found. A collection-unavailable answer MUST render an unavailable state, and a collection-conflict answer MUST keep the user's input and show a retry message. The shared Problem classifier MUST classify the collection-unavailable Problem with its collection state and the collection-conflict Problem as their own kinds.
- **Forms:** the form and the add-print dialog MUST mark invalid fields with `aria-invalid` and `aria-describedby`, MUST show a form-level error summary that lists every error, including errors with no visible field, and MUST register with the shared unsaved-work registry while they hold unsaved changes, so that a session or user change reports unsaved work. The sort and add-context controls MUST expose their current state.
- **Dialogs:** delete confirmation and the add-print dialog MUST be modal dialogs with an accessible name, close on Escape or Cancel, and return focus to the control that opened them. After a confirmed delete removes that control, focus MUST move to the next row, else the previous row, else the list heading, and the outcome MUST be announced.
- **URL state:** collection URL parameters MUST be normalized: `acquisition_context` to `single_card` or `pack` (and `manual` on `/cards/new`), `return_to` to `show` or `index`, `return_to_card_id` and `catalog_print_id` to hyphenated UUIDs, `add_print` to `true` or `1`, `game` to `pokemon`, `lorcana`, `yugioh`, or `other`, `sort` to `value_desc`, `q` on `/cards` to its trimmed non-blank text, and on `/cards/quick-add` `finish` to `foil`, `condition` to a condition other than `near_mint`, and `set` to an upper-cased code of 1 to 32 letters or digits. Any other value MUST be dropped. `catalog_print_id` MUST also name a print shown on the current catalog detail page. The catalog's canonical-URL handling and its links MUST preserve the normalized collection context parameters, links MUST NOT carry `add_print` or `catalog_print_id`, so following a link never reopens the add-print dialog, and the catalog list MUST make no search request in the pack context until an opened set is chosen.
- **Catalog composition:** the collection controls embedded in catalog pages (the add contexts, the opened-set selector, the re-identification banner, the print action with its add-print dialog, the owned counts, and Add One) MUST reach the catalog views through typed extension slots declared in shared code and filled by the application layer. The catalog feature MUST NOT import the collection feature, and the catalog views MUST render no collection control when no slot is filled. Slot components MUST load lazily: the collection feature's `index.ts`, holding only route records, loader functions, and its feature manifest, is the only collection module in the initial JavaScript. The pure collection URL-context functions the catalog needs synchronously MUST live in shared code, not in the collection feature.
- **Import:** the collection list's "Add cards" region MUST end with one Import And Export link that opens `/cards/import-export`, which "Collection Import And Export Page" governs; it MUST offer no separate Import or backup link. For the ManaBox CSV file type, that page's import MUST accept one `.csv` file chosen through a labeled file control, MUST state that nothing is saved until the owner selects Save, and MUST render uploading, file-refused (listing every file-level issue), and preview states. The preview MUST show the totals (rows read, rows to import, rows skipped, copies to add, groups), every issue with its line number, and the rows in pages of 100 with each row's resolved print, finish, condition, copies, and status. A preview with skipped rows MUST name how many rows Save will skip. A held preview MUST register with the shared unsaved-work registry. Choosing another file MUST discard the held preview. Save MUST send only the held file, the mode `add`, and the preview fingerprint; a stale answer MUST discard the preview and ask the owner to upload the file again; success MUST announce the copies added and return to `/cards`.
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

- **WHEN** a signed-in owner chooses a supported ManaBox CSV on `/cards/import-export` with ManaBox CSV selected
- **THEN** the view shows the totals, the issues, and the first page of rows, states that nothing has been saved, and saves nothing until the owner selects Save

#### Scenario: Save a stale import preview

- **WHEN** the owner selects Save and the server answers that the preview is stale
- **THEN** the view discards the preview, leaves the collection unchanged, and asks the owner to upload the file again

#### Scenario: Refused import file

- **WHEN** the owner chooses a CSV whose header is not a ManaBox export
- **THEN** the view renders the file-refused state naming the missing columns and offers to choose another file

#### Scenario: Open import and export from the list

- **WHEN** a signed-in owner selects the Import And Export tile on `/cards`
- **THEN** the application opens `/cards/import-export`

#### Scenario: Follow an old import link

- **WHEN** a signed-in owner opens `/cards/import`
- **THEN** the application replaces the address with `/cards/import-export` and shows the Import And Export page

## ADDED Requirements

### Requirement: Collection Import And Export Page

The collection feature SHALL serve `/cards/import-export`, titled Import And Export, with an Import From A File section and an Export To A File section, each offering a labeled choice of file type: ManaBox CSV and Grimoire backup. The import choice SHALL default to ManaBox CSV and the export choice to Grimoire backup.

- **Import, shared:** the section MUST state that nothing changes until the owner selects Save, MUST offer one labeled file control whose accepted types follow the chosen file type, and MUST preview a chosen file at once. Changing the file type MUST discard any held preview and empty the file control. A held preview MUST register with the shared unsaved-work registry, and choosing another file MUST discard it. Save MUST send only the held file, the mode, and the preview fingerprint. The page MUST branch on the Problem `type` for the import stale and import incomplete Problems, which the shared Problem classifier MUST classify as their own kinds, and render an incomplete answer's rebuilt preview by its `format`.
- **Import, ManaBox CSV:** the section MUST offer no mode choice, send mode `add`, and behave as "Collection Experience" describes for import.
- **Import, Grimoire backup:** the section MUST offer a labeled mode choice of Merge (the default) and Replace, each with a one-line description of its effect (Merge's saying that copies deleted since the backup come back). Changing the mode while a preview is held MUST preview the same file again in the new mode. The view MUST render uploading, file-refused (naming the file-level issue and its message), preview, saving, stale, and saved states. The preview MUST show the nonzero totals, the issues with their copy index and code and the issue counts, and the change groups in pages of 100 with Previous Changes and Next Changes buttons and a line naming the shown range, with a note when either list was truncated. Save MUST appear only for a complete preview, labeled Merge Into Collection or Replace Collection. A replace whose preview deletes copies MUST first open a modal confirmation dialog with an accessible name that names the number of copies it deletes; Escape or Cancel MUST close it, return focus to Save, and send nothing. When a complete preview's document names another account (`account` `other`), the preview MUST say, before Save, that the backup came from another Grimoire account and that its copies will be added as new copies: for Merge, also that merging it again will add them again and that Replace makes the collection match an older backup of the owner's own; for Replace, also, when the preview deletes copies, that every copy now in the collection will be deleted. When that backup's `source` is `ios`, the note MUST also say that replacing the iPhone's collection with a backup exported here keeps the iPhone in step with this account. The replace dialog for such a backup MUST say that it deletes all of the collection's copies, naming the count, with a singular form for one copy. The file-refused state and an incomplete preview MUST NOT show the note. Save on such a complete preview that adds copies MUST NOT send at once: it MUST first open a modal confirmation dialog with an accessible name, which for a Replace that deletes copies is the replace dialog with that text and otherwise asks whether to add the backup's copies as new copies, naming how many; Escape or Cancel MUST close it, return focus to Save, and send nothing. While the held preview's document names no account (`account` `none`), the section MUST offer, below the mode choice, a labeled choice of "Match copies by ID" (the default) and "Add every copy as new", each with a one-line description of its effect; changing it MUST preview the same file again; choosing another file or file type MUST reset it to the default; Save MUST send it. With "Add every copy as new" chosen, a complete preview MUST say that every copy in the backup will be added as a new copy (for Merge, that merging it again will add them again; for Replace, when the preview deletes copies, that every copy now in the collection will be deleted), and the replace dialog MUST say that it deletes all of the collection's copies. A preview whose document names the owner's account or another account MUST NOT offer the choice. A stale answer MUST discard the preview and ask the owner to choose the file again; success MUST announce the counts and return to `/cards`.
- **Export:** the section MUST show, for the chosen file type, how many copies the file will hold and, when any are left out, how many and why, from the export summary, and MUST offer a download link labeled Download Backup or Download ManaBox CSV whose address is that format's browser export route, taken from the generated-client adapter, so the browser saves the file the server names without the page holding it in memory. The link MUST work while the summary loads or after it fails.
- **States:** the page MUST render the collection-unavailable state.

#### Scenario: Download a backup

- **WHEN** a signed-in owner keeps Grimoire backup selected under Export To A File and selects Download Backup
- **THEN** the browser saves a `.grimoirebackup` file holding the owner's collection

#### Scenario: See what a ManaBox CSV leaves out

- **WHEN** an owner with 12 Pokémon copies chooses ManaBox CSV under Export To A File
- **THEN** the page states how many copies go into the file and that 12 copies are left out as not Magic cards, and offers Download ManaBox CSV

#### Scenario: Preview a merge before saving

- **WHEN** a signed-in owner chooses Grimoire backup under Import From A File and a valid backup with Merge selected
- **THEN** the page shows the totals and the change groups, states that nothing has changed, and changes nothing until the owner selects Merge Into Collection

#### Scenario: Preview another account's backup

- **WHEN** a signed-in owner chooses, with Merge selected, a backup whose preview names another account
- **THEN** the page states that the backup came from another Grimoire account, that its copies will be added as new copies, and that merging it again will add them again

#### Scenario: Confirm before merging another account's backup

- **WHEN** a signed-in owner previews, with Merge selected, another account's backup that adds 3 copies, and selects Merge Into Collection
- **THEN** a dialog asks whether to add the backup's 3 copies as new copies, and nothing is sent until the owner confirms

#### Scenario: Cancel adding another account's backup

- **WHEN** a signed-in owner previews, with Merge selected, another account's backup, selects Merge Into Collection, and presses Escape in the dialog that opens
- **THEN** the dialog closes, focus returns to Merge Into Collection, and nothing is sent

#### Scenario: Add a backup naming no account as new

- **WHEN** a signed-in owner chooses, with Merge selected, a backup whose preview names no account, and selects "Add every copy as new"
- **THEN** the page previews the same file again, states that every copy in the backup will be added as a new copy and that merging it again will add them again, and Save sends that choice

#### Scenario: No choice for an account-named backup

- **WHEN** a signed-in owner chooses a backup whose preview names their own account or another account
- **THEN** the page offers no choice about matching copies by ID

#### Scenario: Replace with another account's backup

- **WHEN** a signed-in owner with one copy chooses, with Replace selected, a backup whose preview names another account, and selects Replace Collection
- **THEN** the preview states that the backup's copies will be added as new copies and that every copy now in the collection will be deleted, and the dialog says that it deletes the 1 copy in the collection and adds the backup's copies as new copies

#### Scenario: Switch to replace after a preview

- **WHEN** the owner switches the mode to Replace while a merge preview is held
- **THEN** the page previews the same file as a replace and shows the copies it would delete

#### Scenario: Cancel a destructive replace

- **WHEN** the owner selects Replace Collection on a preview that deletes 12 copies and then presses Escape in the dialog that names the 12 copies
- **THEN** the dialog closes, focus returns to Replace Collection, and nothing is sent

#### Scenario: Save a stale backup preview

- **WHEN** the owner selects Save and the server answers that the backup preview is stale
- **THEN** the page discards the preview, leaves the collection unchanged, and asks the owner to choose the file again

#### Scenario: Refuse a newer backup

- **WHEN** the owner chooses a backup whose version is 2
- **THEN** the page renders the file-refused state with the message to update Grimoire

#### Scenario: Switch the import file type

- **WHEN** the owner holds a ManaBox CSV preview and switches Import from to Grimoire backup
- **THEN** the page discards the preview, empties the file control, and selects Merge

### Requirement: Collection Export In Progress Notice

The Vue application SHALL tell the owner, in the tab that made a collection change, when the change was saved while an export of their collection was running. The generated-client adapter SHALL signal once for each `2xx` answer of the collection create, update, delete, undo, and import apply calls whose `X-Grimoire-Collection-Export-Running` header is exactly `true`, and no other answer SHALL signal. For each signal, no sooner than the next animation frame after the answer arrived and then after the current task, so that a notice the change raises in the same task is rendered first, the shell SHALL raise one warning action notice with the text "This change was saved, but it won't be in the export of your collection that is running now. Export again after that export finishes to include it.", which MUST be spoken through the shell's polite live region, MUST stay until dismissed, and MUST replace, not repeat, a showing notice of the same kind. The change itself, its own notice or message, and any navigation after it MUST be unaffected, and the notice MUST be shown on every page that can make a collection change, including the Import And Export page.

#### Scenario: Delete during an export

- **WHEN** an owner deletes a group from `/cards` and the delete's answer carries `X-Grimoire-Collection-Export-Running: true`
- **THEN** the list shows the deletion as usual, and the Notices region also shows the export notice as a warning, which is announced and stays until dismissed

#### Scenario: Save a card that redirects

- **WHEN** an owner saves the card form and the answer carries the export-running header
- **THEN** the application returns to `/cards` as usual and the export notice is still showing there

#### Scenario: Several changes during one export

- **WHEN** an owner makes three changes during one export, each answer carrying the header
- **THEN** one export notice shows, not three

#### Scenario: No export running

- **WHEN** a change's answer has no export-running header
- **THEN** no export notice appears

#### Scenario: Check the export notice for accessibility

- **WHEN** Playwright shows the export notice after a fresh user's delete on `/cards`, at 390 and 1440 pixels in each of the matrix's three color schemes
- **THEN** axe reports no serious or critical finding, the notice's stripe is the warning color, and its Dismiss button is reachable by keyboard
