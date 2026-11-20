## Why

The target can sign users in, read the whole catalog, and (once `migrate-catalog-ingestion-operations` lands) own and refresh the catalog tables, but it has no collection. Phoenix still owns the per-copy `cards` table, the grouped collection reads and writes, the six `/api/v1/cards` operations, the `/cards` LiveViews, and the collection controls embedded in the catalog pages. Umbrella task 5.3 moves all of that to the target on isolated target data. It also inherits three handoffs: the catalog-embedded collection controls and the display-locale reuse from `migrate-catalog-read-api`; the `cards.catalog_print_id` foreign key with `ON DELETE SET NULL`, and a re-proof of catalog replacement against collection rows, from `migrate-catalog-ingestion-operations`; and implementation acceptance of gate G5 (the `/api/v1` PUT and PATCH contract), which blocks target collection acceptance.

## What Changes

- Make `public.cards` target-owned:
  - an exact collection shape manifest (`CollectionShape.v1.json`) that matches the Phoenix shape column for column, with both foreign keys (`user_id` cascading from `users`, `catalog_print_id` set null from `catalog_prints`) and no target additions;
  - a `migrate` step after the catalog shape step that creates the table on a database that lacks it, or verifies the Phoenix shape on an adopted one, and stamps a `collection` row in `grimoire_platform.target_shape_versions`;
  - web-role DML on `cards`, registered as an adopted table, with the fact check extended.
- Add a `Collection` feature that ports per-copy persistence, exact grouping, catalog-backed MTG identity, manual non-MTG identity, normalization and validation, finish availability including the legacy `unknown` finish, partial group mutation, whole-group deletion, finish- and condition-aware valuation, aggregates, and both orderings. Every mutation runs in one transaction serialized per owner, holds its catalog print against concurrent removal before it locks any collection row, and retries once on a deadlock with catalog replacement.
- Add two transports over one collection service:
  - the six `/api/v1/cards` operations for bearer clients with `cards:read` or `cards:write`, with PATCH and PUT as documented partial merges and split create and update schemas (closing G5's implementation acceptance);
  - session-protected `/app-api/collection/cards/**` for the Vue application, adding the aggregates, the pricing freshness caption, and print context the browser needs.
- Add the Vue collection feature at the Phoenix paths (`/cards`, `/cards/new`, `/cards/:id`, `/cards/:id/edit`), and the catalog-embedded collection controls: the single-card and pack add contexts, the opened-set selector, the add-print dialog with "Save and add another", the re-identification banner, and the `acquisition_context`, `add_print`, `catalog_print_id`, `return_to`, and `return_to_card_id` URL parameters. The two features stay decoupled through app-layer composition.
- Reuse the Catalog display-locale contract for the collection display fields, and publish three small Catalog contracts the collection needs: print lookup and locking, display formatting, and pricing freshness.
- Publish three Collection contracts: a grouped reader and a post-commit mutation observer for `migrate-analytics`, and `ICollectionOwnedCopyCounts` for the `migrate-decks-and-import` report, which answers unavailable (shown as unknown ownership) while the collection is unavailable.
- Move the shared `ManaSymbols` and `SetBadge` components to `src/shared/cards/`, because this child lands before decks and both render them.
- Re-prove catalog replacement against collection rows on the target import path, and prove differential parity against Phoenix with a mutation corpus.
- Fix Phoenix defects deliberately rather than copying them, including unserialized group mutations, a print deleted between validation and insert, malformed print references answered as `400`, overlong text answered as `500`, unbounded quantities, and several browser crashes and unvalidated URL parameters.
- Hand the post-mutation analytics snapshot, the collection product events, and the collection-index analytics panel to `migrate-analytics` through a published post-commit mutation seam.

## Capabilities

### New Capabilities

<!-- None. Every enduring outcome lands in capabilities the umbrella assigns to this child, plus the three named below. -->

### Modified Capabilities

- `collection-management`: adds deterministic representative and resizing rules, catalog-replacement survival of copies, target-serialized group mutation, and target input bounds; modifies the browser journeys to cover the catalog-embedded add, pack, and re-identification flows.
- `public-api`: adds the target collection wire contract: check order, body and media-type outcomes, identifier rule, casting, the `503` unavailable outcome, and the documented PUT and PATCH operations with split schemas.
- `modern-dotnet-platform`: adds the `Collection` feature, its two transports and published contracts (including the owned-copy count contract), and the target-owned `cards` table with its shape manifest, migration step, gating, and grants; modifies the persistence-ownership requirement's closed context list from four to five, rebased on the synced main spec at the start of apply. The umbrella row for this child gains this capability in the planning commit.
- `vue-frontend-application`: adds the collection experience and the catalog-embedded collection controls, and modifies the bundle-budget requirement to add the lazy `collection` route group, rebased on the then-current main spec at the start of apply (`migrate-decks-and-import` rebases its own budget delta later, at its task 8.1). The umbrella row for this child gains this capability in the planning commit.
- `delivery-and-operability`: adds collection diagnostics. The umbrella row for this child gains this capability in the planning commit.

## Impact

- **Backend:**
  - **`Features/Collection`:** new; owns the `cards` mapping, the shape step, the collection rules, the mutation service, and both transports, and publishes `ICollectionReader`, `ICollectionMutationObserver`, and `ICollectionOwnedCopyCounts`.
  - **`Features/Catalog`:** gains published contracts for print lookup and locking, display formatting, and pricing freshness, and promotes its Elixir-compatible case mapping to a contract. No catalog behavior changes.
  - **`Features/Accounts`:** `PublicApiFailures` gains a `422` field-error writer.
  - **`Infrastructure/Persistence`:** gains the `CollectionShape = 750` step order and the fact-check entries.
- **Dependencies:** none, backend or frontend.
- **Frontend:** a `collection` feature with four routes, typed extension slots in `src/shared` that the catalog views render and the app layer fills, `ManaSymbols` and `SetBadge` moved to `src/shared/cards/`, and a `collection` bundle group.
- **Data:** `public.cards` on target and test databases only. The preserved database is never written. A read-only inventory of its `cards` table (names, owner, and counts only) runs under the Repository Owner's standing read approval; on 2026-11-20 the container was stopped, so it moved to an apply-time task.
- **Validation:** a collection differential against Phoenix on a disposable parity database, contract and IDOR matrices, concurrency and failure-injection tests, the catalog replacement re-proof, accessibility matrix rows, and a performance run.
- **Documentation:** `README.md`, `docs/architecture.md` (routes, pipelines, and auth boundary), `docs/development/target-development.md`, and `docs/operations/target-operations.md`.
- **Unchanged:** the Phoenix code and the canonical runtime.
