## Why

The Repository Owner wants one lossless backup format that both the web app and the planned iPhone app read and write, so a collection can move between them and be restored without losing a copy, a note, or a timestamp (decision 4 of the iPhone app decisions, 12/8/2026). Today the web has no collection export at all, and its one import, the ManaBox CSV import, can only add copies: it cannot update a copy it already holds or make the collection match a file.

This is change 2 of the iPhone app program. Changes 3 and 4 (`add-ios-catalog-and-collection`, `add-ios-collection-portability`) consume the format, its shared fixtures, and the import rules this change defines.

**Status: drafted 12/8/2026; plan review closed after five rounds with no further material findings (design, Review Record); approved by the Repository Owner 12/8/2026 (design, Owner Approval). `collection-lookup-quick-add` archived 12/9/2026 (design, Decision 12); this change was claimed 12/16/2026 and builds on `change/add-collection-backup-format/a`.**

## What Changes

- **A new capability, `collection-portability`.** It defines Grimoire collection backup format version 1 exactly: a JSON document (`format`, `version`, `exported_at`, `source`, `copies[]`) whose copies carry the eleven stored copy fields; the versioning and forward-compatibility rule; the file extension `.grimoirebackup`, the media type `application/vnd.grimoire.collection-backup+json`, and the exported type identifier `app.grimoire.collection-backup` the iPhone app declares; and the limits (64 MiB, 100,000 copies, the web's 255-character text bounds).
- **Shared fixtures.** `src/contracts/collection-backup/v1/` holds a JSON Schema, a small catalog fact file, valid and invalid backup files, before-and-after collection states, and `cases.json`, which states every case's expected outcome. The .NET tests read it now; the Swift tests of change 4 read the same files.
- **Web export.** `GET /api/v1/collection/backup` (bearer, `cards:read`) and `GET /app-api/collection/backup` (browser session) stream the owner's whole collection as one backup file. A Backup And Restore page at `/cards/backup` offers Download Backup.
- **Web import.** `POST /app-api/collection/backup/preview` and `/apply`, previewed first and verified on apply like the CSV import, in two modes:
  - **Merge** creates copies by copy id and updates a copy only when the file's `updated_at` is later; it never deletes.
  - **Replace** makes the collection equal the file, deleting every copy the file does not hold, after a preview and a confirmation that names the number of copies to delete.
  It settles copy ids another account already uses (a per-owner derived id, never a refusal that would reveal the other account), prints missing from the catalog (restored without a print, as catalog replacement leaves them), the preview fingerprint (it also covers the owner's current collection), and every file and row issue code.
- **`collection-management` deltas.** The CSV import stays add-only; the new restore path is exempt from the create-time rules that would otherwise refuse a lossless restore (an MTG copy without a print, the stored-only `unknown` finish, a finish the print no longer offers, and timestamps written as the file holds them).
- **`public-api`, `modern-dotnet-platform`, `vue-frontend-application`, and `delivery-and-operability` deltas** for the new routes, the browser page, and diagnostic events `1750`–`1759`.
- **Docs.** `README.md`, `docs/architecture.md`, `docs/operations/operations.md`, and `AGENTS.md` (the new `src/contracts` folder) change with the code.

## Capabilities

### New Capabilities

- `collection-portability`: Grimoire collection backup format version 1, its file identity and limits, the shared fixtures, the web export, the web backup import in merge and replace modes with its preview and verified apply, and the ManaBox CSV rules by reference for every Grimoire client.

### Modified Capabilities

- `collection-management`: "Catalog-Backed MTG Identity", "Collection Field Normalization And Validation", "Catalog Finish Availability And Unknown Finish", "Client-Held Collection Import Preview And Verified Apply", and "Exact Add Undo" (added by `collection-lookup-quick-add`) each name the backup restore as their one exception; the CSV import stays add-only.
- `public-api`: "Bounded Public REST Surface" and "JSON Envelopes and Error Outcomes" change; gains "Collection Backup Export Contract".
- `modern-dotnet-platform`: gains "Collection Backup Routes".
- `vue-frontend-application`: "Collection Experience" changes; gains "Collection Backup Page".
- `delivery-and-operability`: gains "Collection Backup Diagnostics".

## Impact

- **Backend:** a new `Internal/Backup` area in the Collection feature, a new endpoints file, and registrations in `CollectionModule.cs`; one new reader of the owner's copies for export and the collection digest; no table, column, migration, or Catalog contract change. It reuses `ICatalogPrintLookup.ResolveForImportAsync` and `ICatalogImportResolver.LockReferencesAsync`.
- **Frontend:** a lazy `/cards/backup` route in the collection feature, a Backup action on `/cards`, adapter functions in `src/frontend/src/api/collection.ts`, and two new Problem kinds.
- **Contracts:** both OpenAPI documents and the generated browser schema are regenerated.
- **Fixtures:** a new top-level source folder, `src/contracts/`, for files more than one platform reads.
- **Unchanged:** the ManaBox CSV import and its routes, `public.cards`, the analytics product events, the separate recognition lab repository, and the `grimoire-app` project's data.
