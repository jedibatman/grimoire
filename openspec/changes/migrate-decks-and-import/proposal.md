## Why

Phoenix still owns every deck: the deck list and metadata forms, the `/decks/:id` workspace, entry and commander editing, the text import with its preview and three apply modes, Commander construction validation, and the Commander banlist tables it reads. The target has no deck tables, no deck feature, and no deck routes. Umbrella task 5.5 moves all of that to the target on isolated target data, browser-only, with no bearer `/api/v1` deck API. It also inherits the `migrate-catalog-ingestion-operations` foreign-key handoff and four baseline known gaps (`deck-unenforced-apply-token`, `deck-unknown-mode-fallback`, `deck-cross-table-concurrency`, and `deck-cross-store-move`).

## What Changes

- Make the deck tables target-owned and the Commander banlist tables target-readable:
  - an exact deck shape manifest (v1) covering `decks`, `deck_entries`, `deck_commanders`, `mtg_banlist_snapshots`, and `mtg_banlist_entries`, including the handed-off catalog foreign keys with Phoenix's delete actions;
  - a `migrate` step at order 800, after the catalog shape step, that creates them on a database with none of the five tables or verifies the Phoenix shape on an adopted one;
  - a `decks` row in `grimoire_platform.target_shape_versions`, and web-role grants with fact checks: full row access on the three deck tables and only `SELECT` on the two banlist tables, with an exact exception for the ruleset and banlist grants of `migrate-commander-playtesting` once its rules shape step (order 900) is registered;
  - a feature-local deck-unavailable state, like Catalog and collection, that never holds the application readiness gate.
- Add a `Decks` feature with deck CRUD, entry and commander editing, the text-import parser, exact catalog resolution through new published Catalog contracts, the non-mutating preview, the three apply modes, create-with-import, Commander construction validation, and a read-only Commander banlist reader. Banlist writing and ingestion, the ruleset tables, and every operator command belong to `migrate-commander-playtesting` (Repository Owner decision, 2026-11-20).
- Publish the contracts `migrate-commander-playtesting` consumes (handoff revision, 2026-11-21, design Decision 4): a construction reader with the fields Phoenix's playtest adapter hashes and the owner's Commander deck summaries, a Commander validation contract with an explicit-input form, and a Commander banlist reader.
- Harden the import deliberately rather than copying Phoenix:
  - every construction mutation locks the deck row first, so concurrent writers serialize per deck, and an adversarial multi-connection suite proves stale-safety;
  - the preview is client-held: apply resends the source, re-parses and re-resolves inside the transaction, and rejects a changed deck fingerprint or preview fingerprint as stale, so the apply token is enforced;
  - an unknown or aliased apply mode is rejected instead of falling back to merge-add;
  - construction mutations lock the deck, then the referenced catalog rows in identifier order, and retry a deadlock with a catalog replacement once before answering stale.
- Add the session-protected browser contract `/app-api/decks/**` with camelCase fields, because no public resource mirrors it, and Problem Details. No `/api/v1` deck operation is added.
- Add the Vue `decks` feature at `/decks`, `/decks/new`, `/decks/:id`, and `/decks/:id/edit`: the list, the metadata forms with optional create-time import, and the workspace with its canvas, catalog search, entry and commander controls, the paste-or-upload import panel, and a "Playtest" link by path for Commander decks. It gets a 120 KiB lazy bundle budget, by modifying the bundle-budget requirement, drafted against the text ingestion and collection leave behind and rebased before archive, and accessibility coverage.
- Port the workspace canvas and its ownership, value, curve, color, and legality report (Repository Owner decision OD-2), reading owned quantities through collection's `ICollectionOwnedCopyCounts` and showing ownership as unknown until it is available.
- Add deck diagnostics in event block 1800–1899.

## Capabilities

### New Capabilities

<!-- None. Every enduring outcome lands in the umbrella-assigned capability plus the three named below. -->

### Modified Capabilities

- `deck-management-and-import`: adds target requirements for construction serialization, the client-held preview and verified apply, the browser transport and its ownership boundary, the published construction reader and Commander validation contract with its explicit-input form, the published Commander banlist reader, deck rows across catalog replacement, and the workspace report. The baseline requirements are stack-neutral and stay as written.
- `modern-dotnet-platform`: adds the `Decks` feature's persistence ownership (the v1 manifest, the 800 step, the `decks` shape row, grants, and the feature-local availability gate) and the Catalog and Collection contracts it consumes. The umbrella row for this child gains this capability in the planning commit.
- `vue-frontend-application`: adds the deck workspace experience and modifies the bundle-budget requirement to add the `decks` group. The umbrella row for this child gains this capability in the planning commit.
- `delivery-and-operability`: adds deck diagnostics and their redaction rules. The umbrella row for this child gains this capability in the planning commit.

## Impact

- **Backend:**
  - **`Features/Decks`:** new; owns persistence, the import pipeline, construction validation, the banlist reader, the report, and the `/app-api/decks/**` transport.
  - **`Features/Catalog`:** gains two published contracts for Decks in new files only: exact import resolution, and deck card facts mirroring the rules kernel's `CatalogCardFacts` record without referencing the library.
  - **`Features/Collection`:** consumed through an owned-copy count contract that `migrate-collection` publishes.
  - **`Infrastructure/Persistence`:** gains the `DeckShape = 800` order constant, the grants, and the fact-check entries.
- **Dependencies:** no new package, backend or frontend. `Grimoire.Server` gains a project reference to the in-repo `Grimoire.GameRules` library from `port-mtg-rules-kernel`, used only by the `Decks` feature, and `Dockerfile.target` restores and copies it.
- **Frontend:** a `decks` feature with four routes, a header link, the shared card presentation that `migrate-collection` moves to `src/shared/cards/`, and a `decks` bundle group.
- **Data:** five tables created or adopted in the target database's `public` schema; the web role only reads the two banlist tables until `migrate-commander-playtesting` adds its insert grant. `mtg_rulesets` and `mtg_rule_entries` stay unadopted. Nothing writes the preserved database.
- **Sequencing:** Slice 3 waits for the rules kernel's Slice 2 commit and ingestion's Slice 3 commit. The change archives after `migrate-catalog-ingestion-operations` and `migrate-collection`. Shared generated files follow the umbrella one-editor-at-a-time rule.
- **Validation:** a differential parity harness against Phoenix for the parser, resolution, preview, apply, validation, and report; an adversarial concurrency suite; a catalog-replacement re-proof against deck and banlist rows; shape create, adopt, and refusal tests against a Phoenix-migrated database; performance budgets; and browser accessibility.
- **Documentation:** `README.md`, `docs/architecture.md`, `docs/development/target-development.md`, and `docs/operations/target-operations.md`.
- **Unchanged:** the Phoenix code and the public `/api/v1` surface.
