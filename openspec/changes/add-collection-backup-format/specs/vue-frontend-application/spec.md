## MODIFIED Requirements

### Requirement: Collection Experience

The Vue application SHALL provide a lazily loaded `collection` feature at `/cards`, `/cards/new`, `/cards/import`, `/cards/quick-add`, `/cards/backup`, `/cards/:id`, and `/cards/:id/edit`, each carrying `requiresSession` route meta, and SHALL read and write collection data only through the generated-client adapter for `/app-api/collection/cards/**`, `/app-api/collection/import/**`, `/app-api/collection/owned-counts`, `/app-api/collection/undo-add`, `/app-api/collection/backup/preview`, and `/app-api/collection/backup/apply`. The backup download `/app-api/collection/backup` SHALL be a plain link whose address the adapter supplies from the generated schema, so the browser's own request downloads it.

- **States:** the list MUST render loading, results, empty, value-sorted, and unexpected-error states, and the detail and form MUST render a not-found state in place for a missing or foreign card, including when a save or delete answers not found. A collection-unavailable answer MUST render an unavailable state, and a collection-conflict answer MUST keep the user's input and show a retry message. The shared Problem classifier MUST classify the collection-unavailable Problem with its collection state and the collection-conflict Problem as their own kinds.
- **Forms:** the form and the add-print dialog MUST mark invalid fields with `aria-invalid` and `aria-describedby`, MUST show a form-level error summary that lists every error, including errors with no visible field, and MUST register with the shared unsaved-work registry while they hold unsaved changes, so that a session or user change reports unsaved work. The sort and add-context controls MUST expose their current state.
- **Dialogs:** delete confirmation and the add-print dialog MUST be modal dialogs with an accessible name, close on Escape or Cancel, and return focus to the control that opened them. After a confirmed delete removes that control, focus MUST move to the next row, else the previous row, else the list heading, and the outcome MUST be announced.
- **URL state:** collection URL parameters MUST be normalized: `acquisition_context` to `single_card` or `pack` (and `manual` on `/cards/new`), `return_to` to `show` or `index`, `return_to_card_id` and `catalog_print_id` to hyphenated UUIDs, `add_print` to `true` or `1`, `game` to `pokemon`, `lorcana`, `yugioh`, or `other`, `sort` to `value_desc`, `q` on `/cards` to its trimmed non-blank text, and on `/cards/quick-add` `finish` to `foil`, `condition` to a condition other than `near_mint`, and `set` to an upper-cased code of 1 to 32 letters or digits. Any other value MUST be dropped. `catalog_print_id` MUST also name a print shown on the current catalog detail page. The catalog's canonical-URL handling and its links MUST preserve the normalized collection context parameters, links MUST NOT carry `add_print` or `catalog_print_id`, so following a link never reopens the add-print dialog, and the catalog list MUST make no search request in the pack context until an opened set is chosen.
- **Catalog composition:** the collection controls embedded in catalog pages (the add contexts, the opened-set selector, the re-identification banner, the print action with its add-print dialog, the owned counts, and Add One) MUST reach the catalog views through typed extension slots declared in shared code and filled by the application layer. The catalog feature MUST NOT import the collection feature, and the catalog views MUST render no collection control when no slot is filled. Slot components MUST load lazily: the collection feature's `index.ts`, holding only route records, loader functions, and its feature manifest, is the only collection module in the initial JavaScript. The pure collection URL-context functions the catalog needs synchronously MUST live in shared code, not in the collection feature.
- **Import:** the collection list MUST offer an Import action that opens `/cards/import`. The import view MUST accept one `.csv` file chosen through a labelled file control, MUST state that nothing is saved until the owner selects Save, and MUST render uploading, file-refused (listing every file-level issue), and preview states. The preview MUST show the totals (rows read, rows to import, rows skipped, copies to add, groups), every issue with its line number, and the rows in pages of 100 with each row's resolved print, finish, condition, copies, and status. A preview with skipped rows MUST name how many rows Save will skip. A held preview MUST register with the shared unsaved-work registry. Choosing another file MUST discard the held preview. Save MUST send only the held preview's source text and preview fingerprint; a stale answer MUST discard the preview and ask the owner to upload the file again; success MUST announce the copies added and return to `/cards`.
- **Backup:** the collection list's "Add cards" region MUST end with a Backup And Restore link, after Import, that opens `/cards/backup`, which "Collection Backup Page" governs.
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

#### Scenario: Open backup and restore from the list

- **WHEN** a signed-in owner selects Backup And Restore on `/cards`
- **THEN** the application opens `/cards/backup`

## ADDED Requirements

### Requirement: Collection Backup Page

The collection feature SHALL serve `/cards/backup`, titled Backup And Restore, with two sections.

- **Download:** a Download A Backup section MUST offer a Download Backup link whose address is the browser export route, taken from the generated-client adapter, so the browser saves the file the server names without the page holding it in memory.
- **Restore:** a Restore From A Backup section MUST state that nothing changes until the owner selects Save, MUST offer a labelled file control accepting `.grimoirebackup` and `.json` files and a labelled mode choice of Merge (the default) and Replace, each with a one-line description of its effect (Merge's saying that copies deleted since the backup come back), and MUST preview a chosen file at once in the chosen mode. Changing the mode while a preview is held MUST preview the same file again in the new mode. The view MUST render uploading, file-refused (naming the file-level issue and its message), preview, saving, stale, and saved states. The preview MUST show the nonzero totals, the issues with their copy index and code and the issue counts, and the change groups in pages of 100 with Previous Changes and Next Changes buttons and a line naming the shown range, with a note when either list was truncated. A held preview MUST register with the shared unsaved-work registry, and choosing another file MUST discard it.
- **Save:** Save MUST appear only for a complete preview, labelled Merge Into Collection or Replace Collection, and MUST send only the held file, the mode, and the preview fingerprint. A replace whose preview deletes copies MUST first open a modal confirmation dialog with an accessible name that names the number of copies it deletes; Escape or Cancel MUST close it, return focus to Save, and send nothing. A stale answer MUST discard the preview and ask the owner to choose the file again; an incomplete answer MUST render its rebuilt preview; success MUST announce the counts and return to `/cards`.
- **States:** the page MUST render the collection-unavailable state and branch on the Problem `type` for the backup stale and backup incomplete Problems, which the shared Problem classifier MUST classify as their own kinds.

#### Scenario: Download a backup

- **WHEN** a signed-in owner selects Download Backup
- **THEN** the browser saves a `.grimoirebackup` file holding the owner's collection

#### Scenario: Preview a merge before saving

- **WHEN** a signed-in owner chooses a valid backup with Merge selected
- **THEN** the page shows the totals and the change groups, states that nothing has changed, and changes nothing until the owner selects Merge Into Collection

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

