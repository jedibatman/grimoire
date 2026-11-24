## Why

The app has no decks: no deck tables, no `Decks` feature beyond the pure parser and report calculator, and no deck routes. Umbrella task 5.5 adds deck management and text import to the app, browser-only, with no bearer `/api/v1` deck API. The old app's deck behavior, readable at the `phoenix-final` tag, describes what to build; it is a behavior reference, not an oracle, so bugs are fixed and every deliberate difference is listed in the design's Behavior Changes table. This change also closes four baseline known gaps (`deck-unenforced-apply-token`, `deck-unknown-mode-fallback`, `deck-cross-table-concurrency`, and `deck-cross-store-move`) and gives the owner's deck data its one way in, through the one-time import tool.

The plan was re-scoped on 2026-11-24 to the owner's current direction (design "Re-scope (2026-11-24)"): no parity harness, no adoption of existing tables, no migration-era naming, and an import table group instead.

## What Changes

- **Deck persistence the app creates and owns:**
  - an exact deck shape manifest, version 1, covering `decks`, `deck_entries`, `deck_commanders`, `mtg_banlist_snapshots`, and `mtg_banlist_entries`, with the catalog foreign keys and their delete actions;
  - a `migrate` step at order 800, after the catalog and collection shape steps, that creates the five tables on a database with none of them or verifies them exactly, and records a `decks` shape row;
  - web-role grants with fact checks: full row access on the three deck tables and only `SELECT` on the two banlist tables, with an exact exception for the Commander playtesting rules shape step (order 900), which grants the banlist `INSERT`;
  - a feature-local deck-unavailable state, like Catalog and Collection, that never holds the application readiness gate.
- **A `Decks` feature** with deck CRUD, entry and commander editing, the text-import parser (already built), exact catalog resolution through new published Catalog contracts, the non-mutating preview, the three apply modes, create-with-import, Commander validation over `Grimoire.GameRules`, and a read-only banlist reader. Banlist writing and ingestion, the ruleset tables, and every operator command belong to `migrate-commander-playtesting`.
- **Published contracts** that `migrate-commander-playtesting` consumes: a construction reader with Commander deck summaries, a Commander validation contract with an explicit-input form, and a Commander banlist reader.
- **A hardened import:**
  - every construction mutation locks the deck row first, so writers to one deck serialize;
  - the preview is client-held: apply resends the source, rebuilds the preview inside the transaction, and rejects a changed deck or preview fingerprint as stale, so the apply token is enforced;
  - an unknown or aliased mode is rejected instead of falling back to merge-add;
  - mutations lock the deck, then the referenced catalog rows in identifier order, and retry a deadlock with a catalog replacement once before answering stale or conflict.
- **The browser contract** `/app-api/decks/**`: session-protected, camelCase, Problem Details. No `/api/v1` deck operation.
- **The Vue `decks` feature** at `/decks`, `/decks/new`, `/decks/:id`, and `/decks/:id/edit`: the list, the metadata forms with optional create-time import, and the workspace with its canvas, catalog search, entry and commander controls, the paste-or-upload import panel, the ownership-and-value report, and a "Playtest" link by path for Commander decks. A 120 KiB lazy `decks` bundle budget and accessibility coverage.
- **Deck diagnostics** in event block 1800–1899.
- **One-time import:** a `decks` table group (`decks`, `deck_entries`, `deck_commanders`) and a `banlists` table group (`mtg_banlist_snapshots`, `mtg_banlist_entries`) join the import tool's table map, which is already on `main`. The tool learns to restore the owner's kept backup again for these later groups, and to give rows whose catalog or user parent has since left the destination the same outcome a catalog refresh would (dropped, or the reference set to null), reported and verified. A rehearsal follows, then the owner's run, right after deck persistence lands and before the deck UI reaches the owner.
- **Cleanup of the existing pure core:** delete the parser comparison harness, turn its corpus results into an app-owned expectation fixture, rename `DeckImportElixirText`, and rewrite comments and corpus paths in canonical terms, so the temporary naming exemption can go at archive.

## Capabilities

### New Capabilities

<!-- None. Every enduring outcome lands in the four capabilities below. -->

### Modified Capabilities

- `deck-management-and-import`: adds construction serialization, the client-held preview and verified apply, the browser transport and its ownership boundary, the Commander validation contract with its construction reader and explicit-input form, the Commander banlist reader, deck rows across catalog replacement, the workspace report, and legality withheld while the catalog data predates a card; modifies "Non-Mutating Complete Import Preview" and "Transactional Stale-Safe Bulk Apply Modes", whose server-held preview and mode normalization no longer describe the app.
- `modern-dotnet-platform`: adds the `Decks` feature's persistence ownership (manifest v1, the 800 step, the `decks` shape row, grants, the feature-local availability gate) and the Catalog and Collection contracts it consumes.
- `vue-frontend-application`: adds the deck workspace experience and modifies the bundle-budget requirement to add the `decks` group.
- `delivery-and-operability`: adds deck diagnostics and their redaction rules.

## Impact

- **Backend:**
  - **`Features/Decks`:** owns persistence, the import pipeline, construction validation, the banlist reader, the report, and the `/app-api/decks/**` transport. The parser and report calculator already exist.
  - **`Features/Catalog`:** gains two published contracts for Decks in new files only: exact import resolution, and deck card facts mirroring `Grimoire.GameRules`' `CatalogCardFacts` without referencing the library, which withhold legalities the catalog data has not caught up with.
  - **`Features/Collection`:** consumed through its existing `ICollectionOwnedCopyCounts`.
  - **`Infrastructure/Persistence`:** `MigrationStepOrder.DeckShape = 800` (and `RulesShape = 900` if playtesting has not added it), and a `PrivilegeFactsFor` default member on `IMigrationStep`, so a step's facts can depend on which step orders are registered.
- **Dependencies:** no new package. `Grimoire.Server` gains a project reference to `Grimoire.GameRules`, used only by `Features/Decks`, and the `Dockerfile` restores and copies it.
- **Frontend:** a `decks` feature with four routes, a header link, the shared card presentation in `src/shared/cards/`, and a `decks` bundle group.
- **Data:** five tables created in the app database's `public` schema. The owner's deck and banlist rows arrive once through `tools/data-import/`. The web role only reads the two banlist tables until the playtesting rules shape step adds its `INSERT`.
- **Tooling:** `scripts/target/deck-parity/**` and the parser comparison test are deleted; a deck client joins `scripts/perf/decks/`; `tools/data-import/` gains the two groups, a second restore of a cleaned run's kept dump, and the shape's delete actions for parents missing from the destination.
- **Validation:** behavior tests ported from the old app's deck tests, a concurrency suite, a catalog-replacement proof, shape create, verify, and refusal tests, performance budgets, and browser accessibility. No comparison against the old app.
- **Documentation:** `README.md`, `docs/architecture.md`, `docs/development/development.md`, and `docs/operations/operations.md`.
- **Unchanged:** the public `/api/v1` surface.
