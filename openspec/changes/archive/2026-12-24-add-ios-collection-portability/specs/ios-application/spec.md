## ADDED Requirements

### Requirement: Phone Backup Export

The iPhone app SHALL export the whole collection as one Grimoire collection backup that meets the `collection-portability` requirements "Grimoire Collection Backup Format Version 1" and "Backup File Identity", with `source` `ios` and `account` the marker the phone follows ("Phone Backup Account Binding"), or null while it follows none. It SHALL read that marker and every copy from one snapshot of the user database, write every id as lowercase text, write the copies sorted by ordinal comparison of that text with every member and explicit nulls, and write every stored value unchanged, including a `catalog_print_id` the bundled catalog cannot resolve. Its bytes SHALL equal the web writer's layout and escaping, except that a code point below U+10000 that the web's .NET Unicode data leaves unassigned, noncharacters aside, is written as itself, which is the same JSON text, so that rewriting the copies of a shared `states/` fixture with that fixture's `exported_at` and `account` gives the fixture's bytes with `"source":"web"` replaced by `"source":"ios"`, and rewriting a phone state fixture (`states/<case>.ios.grimoirebackup`) the same way gives its bytes unchanged. The file SHALL be named `grimoire-YYYY-MM-DD.grimoirebackup` from `exported_at` in UTC and offered through the system's file exporter and a share link. A failed export SHALL leave no partial file. The export SHALL NOT cap the number of copies it writes, as the web's does not, so a collection past the format's import limits exports a file that every import refuses.

#### Scenario: Export a collection

- **WHEN** the owner exports a backup of 1,204 copies
- **THEN** the app writes one version 1 backup with 1,204 copies sorted by id and `source` `ios`, offers it to save or share, and shows "Exported 1,204 copies."

#### Scenario: Match the web's bytes

- **WHEN** the phone writes the copies of a shared `states/` fixture with that fixture's `exported_at` and `account`
- **THEN** the bytes equal the fixture's with only the `source` value changed to `ios`

#### Scenario: Export an unresolved print link

- **WHEN** a copy's `catalog_print_id` names a print the bundled catalog lacks
- **THEN** the exported Copy carries that id unchanged

### Requirement: Phone Backup Import Preview

The iPhone app SHALL read a chosen backup by its content, never its file name, and SHALL apply the `collection-portability` requirements "Backup Format Versioning And Forward Compatibility", "Backup Import Limits", and "Backup Import Validation And Issue Codes", except that it SHALL NOT report `catalog_not_synced`, and it SHALL classify the file's account by "Phone Backup Account Binding". It SHALL check the file's size before reading it into memory. It SHALL show a preview before any change: the backup's source, export date, and copy count; the counts new, updated, unchanged, kept, skipped, and, for replace, will delete; and every row issue as "Copy {n}: {message}". Changing the mode SHALL re-plan at once. A file-level problem SHALL show a problem panel with one action, "Choose Another File", and SHALL NOT be applyable; `row_errors_block_replace` alone SHALL instead show its message above the counts, because a merge of the same file can still be applied. Every case in `src/contracts/collection-backup/v1/cases.json` whose `platforms` include `ios` SHALL produce exactly its expected completeness, file-level issue and details, row actions, restored copy ids, row issues, totals, and followed account on the phone, with any `expect.ios` members replacing the shared ones.

#### Scenario: Refuse a backup from a newer version

- **WHEN** the owner chooses a backup whose `version` is `2`
- **THEN** the app shows "Backup From A Newer Version" with change 2's message, and nothing can be imported

#### Scenario: Read a renamed backup

- **WHEN** the owner chooses a valid backup renamed `collection.json`
- **THEN** the app previews it as a backup

#### Scenario: Refuse an oversized file without loading it

- **WHEN** the owner chooses a file of 67,108,865 bytes
- **THEN** the app reports `file_too_large` from the file's size without reading its contents

#### Scenario: Run the shared cases

- **WHEN** the package tests run
- **THEN** every `ios` case of the shared backup fixtures previews and applies on the phone with exactly its expected outcome and resulting collection

### Requirement: Phone Backup Merge And Replace

The iPhone app SHALL apply a backup in merge or replace mode by the `collection-portability` requirements "Backup Import Restore Rules", "Backup Import Merge Mode", and "Backup Import Replace Mode", looking up each row by its own copy id only, except that a merge of another account's file matches no stored copy ("Phone Backup Account Binding") and that a print its catalog lacks is kept, as "Phone Backup Keeps Unresolved Print Links" says. It SHALL write restored copies with the file's timestamps exactly. The preview SHALL hold a digest of every copy (every member, ordered by lowercase id text), computed as the web computes the collection digest inside its preview fingerprint, over the copies it was planned against. An apply SHALL run in one user-database write transaction that re-reads the collection, the followed account, and the catalog refresh overlay through that transaction, recomputes the digest, rebuilds the plan from the same file, mode, catalog facts, and preview clock reading, and compares both with the preview before any write; a different digest or a different plan MUST write nothing and show the new plan as a fresh preview with "Your collection or its card details changed since the preview. Check the new preview, then import again." Replace MUST NOT be applyable while any row has an error, and MUST delete exactly the copies whose ids no row names. Replace SHALL always ask "Replace Your Collection?", naming the copies it deletes and changes, before it applies.

#### Scenario: Merge a newer copy

- **WHEN** a backup row's `updated_at` is later than the phone's copy with the same id and its condition differs
- **THEN** the preview counts it as updated, and the apply writes the row's condition and both of its timestamps

#### Scenario: The collection changes before apply

- **WHEN** a copy changes between the preview and the apply
- **THEN** the apply writes nothing and shows a fresh preview with the changed-collection notice

#### Scenario: A change that leaves the plan equal

- **WHEN** a merge is previewed and, before the apply, the owner edits the notes of a copy the backup does not name
- **THEN** the digest differs, so the apply writes nothing and shows a fresh preview

#### Scenario: Replace a collection

- **WHEN** the phone holds copies A, B, and C, and the owner confirms a replace with a backup holding a changed A and a new D
- **THEN** the phone holds exactly A and D, equal to the backup

### Requirement: Phone Backup Account Binding

The iPhone app has no account, so it SHALL follow at most one account marker ("Backup Account Marker And Copy Ids" in `collection-portability`), kept in its user database, and SHALL write it as `account` in every backup, or null while it follows none. It SHALL classify a file as `same` when the file's marker is the followed one, or when the phone follows none and the file has a marker; `none` when the file has no marker; and `other` when the file has a marker and the phone follows a different one. A merge of a `same` or `none` file SHALL match copies by id. A merge of an `other` file SHALL use none of the file's ids: every valid row SHALL be created under a fresh random version 4 id, matching no stored copy, and the followed account SHALL NOT change. A replace SHALL match by id whatever the marker.

A committed merge that creates or updates a copy from a file with a marker, on a phone that follows none, SHALL make the phone follow that marker. A committed replace SHALL make the phone follow the file's marker, or none when the file has none, even when no copy changes. Nothing else SHALL change the followed account. It SHALL be written in the apply's own transaction, after the safety backup is verified, so a stale or failed apply changes nothing, unless the database's commit itself failed, and an apply SHALL be stale when the followed account changed since the preview.

Before anything is written, the preview SHALL say when the import will make the phone start following an account, follow a different one, or stop following one, and when a merge will add every copy as new. The replace confirmation SHALL say again that the phone will follow a different account or none. A merge of an `other` file SHALL ask "Add Copies From Another Account?" before it applies, and Cancel SHALL write nothing. The phone SHALL NOT offer the web's choice for a file naming no account.

#### Scenario: Export the followed account

- **WHEN** a phone that follows an account exports a backup, and a phone that follows none exports one
- **THEN** the first file's `account` is that marker and the second's is null

#### Scenario: The first web backup

- **WHEN** a phone that follows no account previews a merge of a web backup and imports it
- **THEN** the preview said the phone will start following that account, its copies keep the file's ids, and the phone's next export carries the marker

#### Scenario: Merge another account's backup

- **WHEN** a phone that follows one account merges a backup from another whose first copy has the id of a copy on the phone
- **THEN** the app asks first, every copy in the file is added under a new id, no copy on the phone changes, and the phone follows the same account as before

#### Scenario: Replace with another account's backup

- **WHEN** a phone that follows one account replaces its collection with another account's backup
- **THEN** the preview and the confirmation said the phone will follow the backup's account, the collection equals the file, ids included, and the phone follows that account

#### Scenario: Replace with a backup naming no account

- **WHEN** a phone that follows an account replaces its collection with a backup whose `account` is null
- **THEN** the preview and the confirmation said it will stop following its account, and afterwards it follows none

#### Scenario: Return with the safety backup

- **WHEN** a replace moved the phone to another account, and the owner then replaces with that replace's safety backup
- **THEN** the collection and the followed account are those from before the first replace

#### Scenario: The account changes before apply

- **WHEN** the followed account changes between a preview and its apply
- **THEN** the apply writes nothing and shows a fresh preview

### Requirement: Phone Backup Keeps Unresolved Print Links

The iPhone app MUST NOT clear a `catalog_print_id` because its own catalog lacks that print. When a backup row names a print id that neither the bundled catalog nor the refresh overlay resolves, the import SHALL carry the warning `print_not_in_catalog` and SHALL write the copy with that id exactly as read (lowercase) and the row's own name, set code, and collector number. Such a copy SHALL be valued as missing a price and shown as not in this catalog, and a later export SHALL write the id unchanged. A row that has no print and would update a stored copy that has one SHALL carry the warning `print_link_removed` naming the stored print id, and SHALL be written as the row says.

#### Scenario: Import a print newer than the phone's catalog

- **WHEN** a web backup row names a print released after the phone's catalog was built
- **THEN** the preview shows `print_not_in_catalog`, the stored copy keeps that print id, and the copy shows "Print Not In This Catalog" with no price

#### Scenario: Round-trip the link

- **WHEN** the owner imports that backup and then exports a backup from the phone
- **THEN** the exported Copy carries the same print id

#### Scenario: Warn before a file clears a link

- **WHEN** a merge row with a later `updated_at` and no print matches a phone copy that has a print
- **THEN** the preview shows `print_link_removed` for that row before anything is written

### Requirement: Safety Backup Before Replace

Before a replace writes anything, the iPhone app SHALL save the current collection as a version 1 backup with `source` `ios`, and `account` the marker the phone follows before the replace, in the app's Documents folder under `Safety Backups/`, named `grimoire-safety-<UTC yyyyMMddTHHmmssZ>.grimoirebackup`, inside the replace's write transaction. It SHALL create the file without overwriting an existing one, adding a numeric suffix when the name is taken. It SHALL read the saved file back and confirm that it has no file-level issue, no row error, the same `account`, and copies equal, member for member, to the current copies before any copy changes. If the save or the check fails, the replace MUST write nothing and SHALL show "Nothing Was Replaced". After a committed replace the app SHALL keep the newest 5 safety backups and delete older ones. The Documents folder SHALL be visible in the Files app.

#### Scenario: Replace saves the old collection first

- **WHEN** the owner confirms a replace of a 300-copy collection
- **THEN** a safety backup with those 300 copies exists in Files › On My iPhone › Grimoire › Safety Backups before any copy changes

#### Scenario: The safety backup cannot be written

- **WHEN** the phone cannot write the safety backup
- **THEN** no copy changes and the app shows "Nothing Was Replaced"

### Requirement: Phone ManaBox CSV Import

The iPhone app SHALL import a ManaBox CSV export by the `collection-management` requirements "Scanner Export Collection Import" and "Collection Import Resolution And Field Mapping" and the `collection-portability` requirement "ManaBox CSV Import Rules For Every Client": the same limits, header matching, file-level codes, row errors, and warnings in the same order, the same print resolution and field mapping, the text rules of the `collection-portability` requirement "Shared ManaBox Text Rules", and the web's messages, except that it SHALL NOT report `catalog_not_synced`. It SHALL show a preview with rows read, rows to import, rows skipped, copies to add, and groups, and every issue as "Line {n}: {message}" followed by the issue's details, such as the missing columns, filterable to all, skipped, or warning rows. The apply SHALL rebuild the preview and compare it before adding, and SHALL add every importable row's copies in one transaction through the collection's add path, with no notes and both timestamps set to the import's instant. The import SHALL only add copies. Every case in `src/contracts/manabox-csv/v1/cases.json` whose `platforms` include `ios` SHALL produce exactly its expected outcome on the phone.

#### Scenario: Map a Cardmarket grade

- **WHEN** a row has `Condition` `excellent` and `Foil` `foil` for a print that offers foil
- **THEN** the preview maps it to condition Light Played and finish Foil, as the web does

#### Scenario: Skip a row with a wrong finish

- **WHEN** a row has `Foil` `etched` for a print that offers only nonfoil and foil
- **THEN** the row is skipped with "Line {n}: This printing does not come in this finish."

#### Scenario: Import adds only

- **WHEN** the owner imports the same ManaBox file twice
- **THEN** the collection holds its copies twice, and no existing copy changed

### Requirement: Backup File Type And File Handling

The iPhone app SHALL export the type `app.grimoire.collection-backup`, conforming to `public.json`, with the file extension `grimoirebackup` and the media type `application/vnd.grimoire.collection-backup+json`, and SHALL declare itself the owner of that type. It SHALL choose backup files with `.grimoirebackup` or `.json` and ManaBox files with `.csv` or plain text through the system file importer, reading each inside its security scope. A backup opened with Grimoire from Files, AirDrop, or the share sheet SHALL open its import preview over the current tab, reading the file in place inside its security scope when the system grants one, and SHALL never change or delete the opened file, with one exception: the app keeps only its newest five safety backups, and opening one of them SHALL NOT protect it, so a later replace may delete an opened safety backup whether or not it was imported. A chosen or opened file that is not on the iPhone yet SHALL be downloaded first, and closing the preview SHALL stop the download. A backup opened while an import is being saved SHALL wait until that import's sheet has closed.

#### Scenario: Open a backup sent by AirDrop

- **WHEN** the owner AirDrops `grimoire-2026-12-08.grimoirebackup` from a Mac and opens it with Grimoire
- **THEN** the app shows the Import Backup preview for that file, with nothing imported yet

#### Scenario: Open a backup that is still in iCloud

- **WHEN** the owner opens a backup in iCloud Drive that the iPhone has not downloaded
- **THEN** the app shows "Downloading the file…" and then the file's preview, or "This File Couldn't Be Downloaded" with Try Again when the download fails

#### Scenario: The type is declared

- **WHEN** the system looks up `app.grimoire.collection-backup`
- **THEN** it conforms to `public.json` and its preferred file extension is `grimoirebackup`

### Requirement: Import And Export Screen

The iPhone app SHALL offer one Import And Export screen, reached from a Data section in Settings, from the Collection toolbar's menu, and, while the collection is empty, from its Import Cards button, with three sections: Backup (Export Backup, Import Backup, and, after an export, Share Backup), ManaBox (Import ManaBox CSV), and For The Recognition Lab (Export Usage Log, and the exports other changes add there). While a task runs, its row SHALL keep its label and a status line SHALL say what it is doing. For a backup's export, preview, and import, the status line SHALL count the copies done out of the total, except that a replace with no copy to write SHALL say only that it is saving. For a ManaBox file it SHALL hold no progress count. When the catalog cannot be opened, the import rows SHALL be disabled. While an export runs, every other row that opens something SHALL be disabled. An export that could not be saved SHALL be shown as a failure, never as a success. Every import SHALL show its preview before anything changes, and SHALL show the result as a toast, which the toast of a form that the import closed ("Imports And Open Forms") MAY replace.

#### Scenario: Reach the screen

- **WHEN** the owner opens Settings and taps Import And Export, chooses Import And Export from the Collection toolbar's menu, or taps Import Cards on an empty collection
- **THEN** the Import And Export screen shows its three sections

#### Scenario: Progress on a large import

- **WHEN** a 10,000-row backup is being read
- **THEN** the Import Backup row keeps its label and the status line reads "Reading 3,500 of 10,000 copies" as it advances

#### Scenario: Status of a ManaBox import

- **WHEN** a ManaBox file is being read, and then its 8 copies are being saved
- **THEN** the Import ManaBox CSV row keeps its label and the status line reads "Reading the file…", then "Saving 8 copies…"

### Requirement: Imports And Open Forms

An import that commits while an Edit Group form, an Edit Copy form, a Choose Printing sheet, or a Delete Group confirmation is open SHALL NOT be undone by it, and none of them SHALL change or delete a copy it was not shown for. Saving a form SHALL send only the fields the owner changed since it opened. Saving a form, choosing a printing, or confirming a delete when the copies it would change, or their print, are no longer exactly those it was shown for SHALL change and delete nothing, and the app SHALL say so. After a refused save the form SHALL stay open, SHALL show the group's current copy count and the current values of the fields the owner did not change, and SHALL keep the values the owner changed, except a finish its printing does not offer. When the group, or the copy being edited, is no longer in the collection, the form, sheet, or confirmation SHALL close and the app SHALL say why.

#### Scenario: A merge adds copies under an open form

- **WHEN** Edit Group is open on a group of 4 copies with a typed note, a merge adds 10 copies to that group, and the owner saves
- **THEN** the group keeps its 14 copies, nothing is saved, and the form stays open with the note and shows 14 copies

#### Scenario: Save again after checking

- **WHEN** the owner then saves that form again without changing Copies
- **THEN** all 14 copies have the note

#### Scenario: An untouched field

- **WHEN** an import changes the note of a group whose Edit Group form is open, its copies stay the same, and the owner changes only the condition and saves
- **THEN** the condition is saved and the imported note stays

#### Scenario: A printing chosen after the copy moved

- **WHEN** Choose Printing is open on a copy with no print, a merge gives that copy a print whose group already holds 10 copies, and the owner chooses another printing
- **THEN** no copy changes, and the app says that the group changed

#### Scenario: The group is gone

- **WHEN** a replace deletes every copy of a group whose Edit Group form is open
- **THEN** the form and the group screen close, and the app says that the card is no longer in the collection

#### Scenario: A delete confirmed for fewer copies

- **WHEN** the confirmation names 4 copies, an import adds 10 to the group, and the owner confirms
- **THEN** no copy is deleted, and the app says that the group changed

### Requirement: Portability Usage Events

The app SHALL record these events:

| Event | Recorded When | Payload |
| --- | --- | --- |
| `import_previewed` | A backup or ManaBox preview is shown, including after a mode change or a stale apply | `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `complete` bool; `item_count` int; `file_issue` token: `none`, `file_too_large`, `invalid_encoding`, `malformed_json`, `unsupported_format`, `newer_version`, `unsupported_version`, `invalid_document`, `too_many_copies`, `duplicate_copy_id`, `no_importable_copies`, `row_errors_block_replace`, `malformed_csv`, `unsupported_csv_header`, `too_many_rows`, `empty_import`, `import_too_large`, `no_importable_rows` |
| `import_done` | An import's apply commits | `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `created_count` int; `updated_count` int; `deleted_count` int; `skipped_count` int; `safety_backup` bool; `elapsed_ms` int |
| `import_stale` | An apply finds the collection, the followed account, or the catalog changed since its preview and writes nothing | `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add` |
| `import_cancelled` | The reader closes a preview without importing | `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `complete` bool |
| `import_failed` | An apply's safety backup or write fails and nothing is written, unless the database's commit itself failed | `kind` token: `backup`, `manabox_csv`; `mode` token: `merge`, `replace`, `add`; `stage` token: `safety_backup`, `write` |

`item_count` SHALL be the copies read for a backup and the rows read for a ManaBox file, and a ManaBox import SHALL use `mode` `add`. `skipped_count` SHALL be the number the preview shows as skipped: copies for a backup, rows for a ManaBox file. `elapsed_ms` SHALL run from the start of the apply until it answers. `stage` SHALL be `safety_backup` when the safety backup could not be saved and `write` for every other failure of an apply, a failed read included. A backup export SHALL record `export_done` with `kind` `backup` and `item_count` the copies written. A committed ManaBox import SHALL record one `copy_added` with `source` `import`. A backup import SHALL NOT record `copy_added`, `copy_edited`, or `copy_deleted`. No payload SHALL hold a card name, note, file name, or copy or print id.

#### Scenario: Replace a collection

- **WHEN** the owner previews a replace, confirms it, and it commits with 2 copies created and 40 deleted
- **THEN** the log holds `import_previewed` with `kind` `backup`, `mode` `replace`, and `file_issue` `none`, then `import_done` with `created_count` 2, `deleted_count` 40, and `safety_backup` true

#### Scenario: Close a refused preview

- **WHEN** the owner chooses a JSON file that is not a backup and closes the panel
- **THEN** the log holds `import_previewed` with `complete` false and `file_issue` `unsupported_format`, then `import_cancelled`
