## Why

Adding cards to the collection today means finding each print in the catalog and saving it by hand, one group at a time. Phone scanner apps already solve the hard part: they identify the exact printing from the camera and export the result. ManaBox, the most common one, exports every collection, binder, and list as a CSV whose `Scryfall ID` column is exactly Grimoire's catalog print identifier. An import of that file turns an evening of catalog searches into one upload and one confirmation.

This is "Option Zero" from the card-recognition exploration (2026-12-01): before Grimoire builds any image recognition of its own, it should accept the output of a scanner that already exists, and any later recognition work has to beat this import on exact-printing accuracy and seconds per card.

**Status: drafted 2026-12-01; plan review closed after two rounds with no further material findings (recorded in the design). The Repository Owner approved the plan on 2026-12-01 with the default for each open choice.** Kind: feature. Its behavior is independent of the active rules-engine changes (`switch-bundles-to-compiled-cards`, `report-engine-coverage`, `add-mechanic-glossary`), but their write sets overlap (catalog, tests, frontend, OpenAPI, stack script, docs). Design Decision 15 runs them at the same time under a file-level ownership split, which the owner approved on 2026-12-01 in place of the drafted this-change-first order.

Owner choices, resolved on 2026-12-01 to the defaults (design Decisions 5, 7, and 15):

1. **Condition mapping.** ManaBox uses Cardmarket's seven grades; Grimoire uses six US grades. Option A (drafted default) maps by scale. Option B maps by name. Design Decision 5 has both full tables. The preview shows the mapped condition on every row either way.
2. **Rows that cannot be imported.** Option A (drafted default): the import skips them, and the owner confirms the exact skipped set before saving. Option B: the deck import's rule, where any row error blocks the whole file. Design Decision 7 has the trade-offs.
3. **Order against the rules-engine changes.** Drafted: this change first. Revised 2026-12-01: both run at the same time under a file-level ownership split (design Decision 15).

## What Changes

- **One supported file shape.** A ManaBox CSV export (collection, binder, or list), read by header name, not position, so the columns ManaBox has added over time (`Signed`, `Proxy`, `Added`, the binder columns) do not break it. Other CSV shapes, text lists, and other apps' exports are refused with a clear message.
- **Exact print identity.** A row resolves by its `Scryfall ID` when the catalog has that print. Otherwise it resolves by `Set code` plus `Collector number`, and then only when the print's card name equals the row's `Name`. No fuzzy matching and no first-result guessing.
- **Field mapping.** `Foil` maps to `nonfoil`, `foil`, or `etched` and must satisfy the print's finish availability. `Condition` maps through the chosen table. `Quantity` becomes that many physical copies. Language, misprint, altered, signed, proxy, purchase price, and binder are not recorded; a row that carries a non-English language or a true flag gets a warning saying so.
- **Preview, then save.** Uploading builds a non-mutating preview: every row's resolved print, finish, condition, copies, and issues, plus totals. Nothing is saved until the owner confirms. Saving re-reads the file, re-resolves it against the current catalog, and refuses as stale if the result differs from what the owner saw.
- **Additive only.** The import adds copies, grouped with matching existing copies by the normal grouping rule. It never deletes or replaces. Importing the same file twice adds the copies twice, and the preview says so.
- **Routes.** `POST /app-api/collection/import/preview` (multipart, one `file` part) and `POST /app-api/collection/import/apply` (JSON) under the authenticated-user policy and the application request protection. No `/api/v1` route.
- **Catalog contract.** `ICatalogPrintLookup` gains a set-based resolution of many prints by identifier and by set, collector number, and name. The reference hold reuses the existing `ICatalogImportResolver.LockReferencesAsync`, so an import of up to 10,000 rows runs a bounded number of catalog queries.
- **Vue.** An "Import" action on the collection list opens `/cards/import`: choose a file, review the preview (totals, issues, and the rows, paged), and save.
- **Diagnostics.** One collection event per import preview and apply, with counts and timings and no card content.

Non-goals: image recognition; text-list, Delver Lens, Dragon Shield, or TCGplayer formats (each can follow as its own change once the owner uses it); recording language or the other unrecorded attributes; replacing or syncing an existing collection; a bearer `/api/v1` import route; duplicate-import detection.

## Capabilities

### New Capabilities

<!-- None. The import is collection behavior. -->

### Modified Capabilities

- `collection-management`: adds "Scanner Export Collection Import", "Collection Import Resolution And Field Mapping", "Client-Held Collection Import Preview And Verified Apply", and "Collection Import Browser Transport".
- `modern-dotnet-platform`: modifies "Collection Feature And Collection Table" (the `/app-api/collection/import/**` routes, the set-based print contract, and the import's catalog-readiness carve-out from the gate).
- `vue-frontend-application`: modifies "Collection Experience" (the `/cards/import` route and its states).
- `delivery-and-operability`: modifies "Collection Diagnostics" (import events).

## Impact

- **Backend:** `Features/Collection/Internal/**` gains `Import/` (CSV reader, ManaBox header mapping, resolution, preview builder, fingerprint, writer) and two endpoints in `Http/`, and its private mutation runner is generalized so an import can commit through it. `Features/Catalog/Contracts/ICatalogPrintLookup.cs` and its implementation gain the set-based lookup and hold. `Infrastructure/Diagnostics` gains the import event in the collection block.
- **Data and schema:** none. No table, column, shape version, grant, or extension changes; imported copies are ordinary `public.cards` rows.
- **Dependencies:** none. The CSV reader is a small RFC 4180 reader in the feature, not a package.
- **Identity:** no new scope, policy, client, or role.
- **Generated contracts:** the browser OpenAPI document and `src/frontend/src/api/generated/schema.ts`. The public `/api/v1` document does not change.
- **Frontend:** `src/frontend/src/features/collection/**` (import view, adapter calls in `src/frontend/src/api/`), Vitest suites, Playwright journeys and accessibility matrix entries, inside the 60 KiB gzip collection budget.
- **Stack script:** `scripts/stack/stack.mjs` and its test add the two routes to the anonymous route checks.
- **Tests:** `tests/Grimoire.Server.Tests`, `tests/Grimoire.Server.IntegrationTests`, with ManaBox CSV fixtures under `tests/Fixtures/collection/`.
- **Documentation:** `README.md`, `docs/architecture.md`, `docs/development/development.md`, and the import events and states in `docs/operations/operations.md`.
