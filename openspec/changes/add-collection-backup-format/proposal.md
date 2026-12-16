## Why

The Repository Owner wants one lossless backup format that both the web app and the planned iPhone app read and write, so a collection can move between them and be restored without losing a copy, a note, or a timestamp (decision 4 of the iPhone app decisions, 12/8/2026). Today the web has no collection export at all, and its one import, the ManaBox CSV import, can only add copies: it cannot update a copy it already holds or make the collection match a file.

On 12/16/2026 the owner redirected the web side: one Import And Export page instead of separate import and backup pages, one server pipeline per direction that every file type plugs into as a provider, the ManaBox CSV import moved onto it, and a ManaBox CSV export beside the backup export (design, Owner Decisions D-A to D-D).

This is change 2 of the iPhone app program. Changes 3 and 4 (`add-ios-catalog-and-collection`, `add-ios-collection-portability`) consume the format, its shared fixtures, and the import rules this change defines; the 12/16/2026 revision changes none of those.

**Status: drafted 12/8/2026; plan review closed after five rounds with no further material findings (design, Review Record); approved by the Repository Owner 12/8/2026 (design, Owner Approval). `collection-lookup-quick-add` archived 12/9/2026 (design, Decision 12); this change was claimed 12/16/2026 and builds on `change/add-collection-backup-format/a`. Plan revised 12/16/2026 for the owner's import and export providers (Revisions 1 and 2, approved 12/16/2026); groups 2 to 5 are built. Revision 3 (12/16/2026) records the owner's group 5 approval and adds the export-in-progress notice it asked for (design, Owner Approval and Decision 21); it awaits independent review before group 6 starts.**

## What Changes

- **A new capability, `collection-portability`.** It defines Grimoire collection backup format version 1 exactly: a JSON document (`format`, `version`, `exported_at`, `source`, `copies[]`) whose copies carry the eleven stored copy fields; the versioning and forward-compatibility rule; the file extension `.grimoirebackup`, the media type `application/vnd.grimoire.collection-backup+json`, and the exported type identifier `app.grimoire.collection-backup` the iPhone app declares; and the limits (64 MiB, 100,000 copies, the web's 255-character text bounds).
- **Shared fixtures.** `src/contracts/collection-backup/v1/` holds a JSON Schema, a small catalog fact file, valid and invalid backup files, before-and-after collection states, and `cases.json`, which states every case's expected outcome. The .NET tests read it now; the Swift tests of change 4 read the same files.
- **Import and export providers.** One import pipeline and one export pipeline on the server; each file type is a provider with its own id, file types, limits, and modes. Two formats: `manabox-csv` (import mode `add`) and `grimoire-backup` (import modes `merge` and `replace`). The pipelines own the session or scope checks, request protection, the collection gate, body limits, multipart reading, the read-only preview, the verified apply under one collection mutation (print hold, stale, then incomplete), the export snapshot and stream, and the Problem types; providers parse, plan, describe their preview section, and write.
- **Routes, parameterized by format:** `POST /app-api/collection/import/{format}/preview` and `/apply`, `GET /app-api/collection/export/{format}` and `/summary`, and the bearer `GET /api/v1/collection/export/{format}` (`cards:read`). Unknown formats get the fallback's `404`.
- **The ManaBox CSV import moves.** Its routes become `/app-api/collection/import/manabox-csv/**`; its apply re-uploads the file as multipart with `mode` `add` and the fingerprint, replacing the JSON `sourceText` body; its preview answers the common envelope without `sourceText`. Its file rules, resolution, mapping, issues, fingerprint, diagnostics, and fixtures do not change.
- **Grimoire backup export and import** as designed, now as providers: merge creates by copy id and updates only when the file's `updated_at` is later, never deleting; replace makes the collection equal the file after a preview and a confirmation that names the copies to delete. It settles copy ids another account already uses (a per-owner derived id, never a refusal that would reveal the other account), prints missing from the catalog, the preview fingerprint over the owner's collection too, and every file and row issue code.
- **ManaBox CSV export.** The owner's Magic copies with a catalog print, grouped by print, finish, and condition into rows with a `Quantity`, in the ManaBox list export's columns, readable by Grimoire's own ManaBox import. Non-Magic copies, print-less copies, `unknown` finishes, and off-list values are left out and counted by reason in a summary the page shows before the download.
- **Changes during an export.** An export holds the collection as of its snapshot; a change made meanwhile is saved at once, never blocked. The server counts each owner's running exports in the web process, and a browser change answered while one runs carries `X-Grimoire-Collection-Export-Running: true`, so the website shows one notice, in the tab that made the change, saying the change is not in the running export (the owner's group 5 decision, 12/16/2026).
- **One Import And Export page** at `/cards/import-export`, with `/cards/import` redirecting to it, replaces the Import page and the planned Backup And Restore page; the list's Import tile becomes one Import And Export tile.
- **`collection-management` deltas.** The CSV import stays add-only and moves its transport; the restore path is exempt from the create-time rules that would otherwise refuse a lossless restore (an MTG copy without a print, the stored-only `unknown` finish, a finish the print no longer offers, and timestamps written as the file holds them).
- **`public-api`, `modern-dotnet-platform`, `vue-frontend-application`, and `delivery-and-operability` deltas** for the routes, the page, and diagnostic events `1750`–`1754` (`1755`–`1759` reserved).
- **Docs.** `README.md`, `docs/architecture.md`, `docs/operations/operations.md`, and `AGENTS.md` (the new `src/contracts` folder) change with the code.

## Capabilities

### New Capabilities

- `collection-portability`: Grimoire collection backup format version 1, its file identity and limits, the shared fixtures, the import and export pipeline with its format providers and routes, the backup export, the backup import in merge and replace modes with its preview and verified apply, changes made during a running export, the ManaBox CSV export, and the ManaBox CSV rules by reference for every Grimoire client.

### Modified Capabilities

- `collection-management`: "Catalog-Backed MTG Identity", "Collection Field Normalization And Validation", "Catalog Finish Availability And Unknown Finish", and "Exact Add Undo" each name the backup restore as their one exception; "Client-Held Collection Import Preview And Verified Apply" and "Collection Import Browser Transport" move the CSV import onto the pipeline's routes, multipart apply, and envelope; the CSV import stays add-only.
- `public-api`: "Bounded Public REST Surface" and "JSON Envelopes and Error Outcomes" change; gains "Collection Export Contract".
- `modern-dotnet-platform`: gains "Collection Import And Export Routes".
- `vue-frontend-application`: "Collection Experience" changes; gains "Collection Import And Export Page" and "Collection Export In Progress Notice".
- `delivery-and-operability`: gains "Collection Export And Backup Import Diagnostics".

## Impact

- **Backend:** new `Internal/Portability` (the pipelines, provider contracts, registry, route constraints, and the ManaBox CSV export) and `Internal/Backup` areas in the Collection feature; the ManaBox CSV import in `Internal/Import` becomes a provider and `CollectionImportService.cs` is replaced; new export endpoints; registrations in `CollectionModule.cs`. No table, column, or migration change. One Catalog contract read is added, `ICatalogPrintLookup.GetExportLabelsAsync`, so the ManaBox CSV export can fill `Set name` and `Rarity`. It reuses `ICatalogPrintLookup.ResolveForImportAsync` and `ICatalogImportResolver.LockReferencesAsync`.
- **Frontend:** a lazy `/cards/import-export` page and a `/cards/import` redirect in the collection feature, replacing `CollectionImportView.vue`; one Import And Export tile on `/cards`; Home's empty-state link; the export-in-progress notice, raised by the shell from a signal in the adapter; adapter functions in `src/frontend/src/api/collection.ts`; the import Problem kinds read the new envelope.
- **Contracts:** both OpenAPI documents and the generated browser schema are regenerated; the browser import routes move.
- **Fixtures:** a new top-level source folder, `src/contracts/`, for files more than one platform reads; one golden ManaBox CSV export under `tests/Fixtures/collection/manabox/`.
- **Unchanged:** the ManaBox CSV import's rules, outcomes, and diagnostics; `public.cards`; the analytics product events; the separate recognition lab repository; and the `grimoire-app` project's data.
