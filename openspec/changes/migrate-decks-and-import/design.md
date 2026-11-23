## Context

`migrate-decks-and-import` is umbrella child 5.5 (`openspec/changes/modernize-grimoire-platform/`, Decision 2, Decision 6, Decision 7, and task 5.5). It builds on the archived `bootstrap-dotnet-platform`, `establish-dotnet-identity`, and `migrate-catalog-read-api` children, and on the active `migrate-catalog-ingestion-operations`, which makes the catalog tables target-owned.

**What exists today:**

- **Target:**
  - **Features:** `Accounts`, `Catalog`, and `Operations`. There is no `Decks` feature, deck table, deck route, or `/decks` Vue route.
  - **Persistence:** `migrate` runs feature steps by `TargetMigrationStepOrder`: identity shape 300, identity migrations 400, credentials 500, clients 600, Operations 650, and, once the ingestion child's Slice 3 lands, the catalog shape step 700 with the `grimoire_platform.target_shape_versions` record. Grants and the post-grant fact check follow.
  - **Diagnostic blocks:** 1000 requests, 1100 lifecycle, 1200 migration, 1300 legacy inspection, 1400s Accounts, 1500–1599 catalog operations, 1600–1699 jobs, and 1900 process failure.
  - **Browser conventions:** `/app-api` is session-protected, camelCase, antiforgery-protected on unsafe methods, and fails with Problem Details. Validation failures answer `400` `urn:grimoire:problem:validation`. Oversized bodies answer `413` `urn:grimoire:problem:payload-too-large`.
  - **Frontend:** features under `src/features/*` may not import one another (the `boundaries/dependencies` lint rule). Lazy groups have gzip budgets in `scripts/check-bundle-budgets.mjs`. `src/shared/unsavedWork.ts` already guards unsaved work.
- **Phoenix reference** (frozen, read only):
  - **Context and schemas:** `src/lib/grimoire/decks.ex` and `decks/{deck,entry,commander,import,report,commander_validation_report}.ex`.
  - **Resolution:** `Grimoire.Catalog.resolve_mtg_import_cards/1` in `src/lib/grimoire/catalog.ex`, one query set per row.
  - **Banlists:** `src/lib/grimoire/mtg.ex` (`ingest_banlist_snapshot/2`, `latest_banlist_snapshot/1`) and `mtg/{banlist_snapshot,banlist_entry,card_snapshot_adapter}.ex`. Ingestion has no Mix task, route, or LiveView; it is callable only from code. Migration `20260601121000_create_mtg_rulesets_and_banlists` creates both banlist tables beside the ruleset tables.
  - **Readiness:** import resolution gates on the general `Catalog.catalog_ready?/0` (`catalog.ex`, `resolve_mtg_import_cards/1`): any successful MTG import with at least one set. Only Commander validation uses `mtg_commander_catalog_ready?/0`, the full-catalog selection.
  - **Report display print:** `fetch_deck_report/2` passes each Oracle card's `featured_print_id` print as the fallback, and `Decks.Report` prefers the entry's preloaded exact print preference over it (`entry_display_print/2`; test "fetch_deck_report/2 prefers entry print preferences over featured prints").
  - **Browser:** `src/lib/grimoire_web/live/deck_live/{index,form,show}.ex` in the authenticated `live_session`, routes `/decks`, `/decks/new`, `/decks/:id`, and `/decks/:id/edit`. `show.ex` also hosts the playtester panel.
  - **Tests:** `src/test/grimoire/{decks_test,deck_import_test}.exs`, `src/test/grimoire/mtg/banlists_test.exs`, and `src/test/grimoire_web/live/deck_live_test.exs`.
  - **Migrations:** `20260401002000_create_decks_and_deck_entries`, `20260601121000_create_mtg_rulesets_and_banlists`, `20260601122000_create_deck_commanders`, and `20260602170000_add_deck_card_print_preferences`.
  - **Apply concurrency:** apply takes `LOCK TABLE deck_entries, deck_commanders IN SHARE ROW EXCLUSIVE MODE` and `FOR UPDATE` on the deck, then compares an Erlang-term fingerprint. Manual entry and commander mutations take no deck lock.
  - **Unbaselined browser behavior:** the workspace canvas (three view modes, five groupings, a card context menu) and the "Ownership and value" report (`Decks.Report`). `Decks.Simulation` has no caller outside its own tests. The Commander validation report has no browser surface; only playtest readiness calls it.
- **Handed-over obligations:**
  - **Umbrella task 5.5:** target deck and import UI behavior, stale-safe transactional modes, deterministic fixtures, and isolation on target data, with no bearer `/api/v1` deck API.
  - **Catalog-ingestion handoff (2026-11-18):** declare `deck_entries.catalog_print_id` and `deck_commanders.catalog_print_id` with `ON DELETE SET NULL`, `deck_entries.oracle_card_id` and `deck_commanders.oracle_card_id` with `ON DELETE CASCADE`, and `mtg_banlist_entries.oracle_card_id` with `ON DELETE SET NULL`, as Phoenix does, and re-prove catalog replacement against their rows.
  - **Baseline known gaps** (`capability-evidence.json`): `deck-unenforced-apply-token`, `deck-unknown-mode-fallback`, `deck-cross-table-concurrency`, and `deck-cross-store-move`.
  - **Rules-kernel draft handoff** (the `port-mtg-rules-kernel` draft, not yet approved): consume `Grimoire.GameRules` for `CatalogCardSnapshot` normalization from a Catalog-published `CatalogCardFacts` projection and for `CapabilityBundle.Build`, never reimplement them, wait for that child's task 3.6 commit (its Slice 3 integration commit, which lands lane C) for the capability-warning work, and add the first `Grimoire.Server` reference and the `Dockerfile.target` restore and copy lines. That draft also plans the architecture rule that only `Decks` and `Playtesting` may reference the library.

**Discovery.** One read-only pass on 2026-11-20 covered the umbrella, the governance spec, the ingestion and catalog-read exemplars, the main specs, the Phoenix deck, import, banlist, and LiveView code and tests, and the current target backend, frontend, and tests. A read-only catalog query of the preserved database was attempted during plan review on 2026-11-20, but its container was not running, so nothing read or wrote it; the banlist table shape comes from the Phoenix migration instead, and task 3.1 proves it against a Phoenix-migrated database.

## Goals / Non-Goals

**Goals:**

- Move deck CRUD, entry and commander editing, the text import with preview and the three modes, Commander validation, and read access to the banlist tables onto the target, matching the normative specs and Phoenix's observed behavior, with every intentional difference named.
- Make the deck and banlist tables target-owned through a creation path and an adoption path, with the handed-off foreign keys.
- Close the four baseline known gaps with executable proof.
- Serve decks through the browser contract only, and prove differential parity, isolation, concurrency, accessibility, and performance on isolated target data.

**Non-Goals:**

- **A bearer `/api/v1` deck, import, or banlist API.** That needs a separately approved versioned product and API change.
- **Playtesting:** the playtester panel, sessions, readiness, `mtg_rulesets`/`mtg_rule_entries`, banlist writing and ingestion, and every rules or banlist operator command belong to `migrate-commander-playtesting` (Decision 7).
- **Rules kernel work:** the capability bundle and card capability classification belong to `port-mtg-rules-kernel`.
- **Collection tables and their contract implementation:** they belong to `migrate-collection`.
- **New import formats:** CSV, MTGO `.dek`, URL fetch, exact-print editing, and tags stay intentionally deferred, as the umbrella records.
- **`Decks.Simulation`:** it has no browser or product caller, so it is not ported.
- **The preserved canonical database:** reading, writing, or adopting it belongs to `cut-over-and-retire-phoenix`.

## Decisions

### 1. Capabilities, handoffs, and runtime scope

This child modifies the umbrella-assigned `deck-management-and-import`, and also `modern-dotnet-platform`, `vue-frontend-application`, and `delivery-and-operability`:

- **Why `modern-dotnet-platform`:** a new feature owns five adopted tables, a migration step, a shape-version row, grants, a feature-local availability gate, and cross-feature contracts. That is platform persistence ownership, as it was for Catalog and Operations.
- **Why `vue-frontend-application`:** the deck workspace is a new route group with its own experience and bundle budget.
- **Why `delivery-and-operability`:** decks add a diagnostic block with redaction rules.
- **Why no `public-api` delta:** the bounded public surface stays exactly as it is. A contract test proves "Enumerate the public REST operations" still holds.
- **Why no `identity-and-access`, `collection-management`, `catalog-management`, or `mtg-rules-capabilities` delta:** ownership scoping already lives in `deck-management-and-import`; the Catalog and Collection contracts this child consumes are platform contracts; and the banlist scenarios in `mtg-rules-capabilities` are stack-neutral, so this child proves its two reader scenarios without rewording them and leaves the ingestion scenarios to 5.7 (Decision 7).
- **ADDED deltas, plus one MODIFIED budget.** `migrate-catalog-ingestion-operations` modifies or renames the persistence, topology, readiness, diagnostics, and bundle-budget requirements, and `migrate-collection` modifies the budget too. Every other delta is ADDED beside them, so no two active changes rewrite one requirement. The exceptions are `vue-frontend-application` "Bounded Frontend Payload And Browser Storage", which this change MODIFIES like collection does, and the archive-time context-count delta named below. Decks starts apply before ingestion and collection archive, so a rebase onto the main spec then would drop the `admin` and `collection` budgets. The delta is therefore drafted now against the text ingestion and collection will leave behind, and rebased only in task 8.1, after both archive. Task 8.1 also adds a named MODIFIED delta of `modern-dotnet-platform` "Explicit Target Persistence and Identity Inspection Ownership": once collection syncs "five separately owned contexts", `DecksDbContext` makes six, so the delta changes the count to six and adds `DecksDbContext` from the then-current text. Task 8.1 does the same for any other synced requirement that enumerates a closed list (modes, shapes, or diagnostic blocks) omitting Decks.
- **Scoped to the target:** every target-only requirement is written "on the target application", so the frozen Phoenix reference stays conformant. The workspace report requirement is stack-neutral, because Phoenix already behaves that way.
- **Budget groups across siblings (2026-11-21).** The decks, `migrate-analytics`, and `migrate-commander-playtesting` drafts each MODIFY the budget requirement, and each omits the others' groups: this draft omits `analytics` and `playtest`. Whichever child archives later rebases its budget delta onto the union of every route group then synced. Playtesting archives after this change, so it carries `decks` forward; analytics' order relative to this change is not fixed, so task 8.1 includes `analytics` when it has archived first.

**Umbrella edits (orchestrator decision, 2026-11-20), applied in the planning commit:**

| Umbrella location | Edit |
| --- | --- |
| Decision 2 child row | capabilities become `deck-management-and-import`, `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability`; prerequisites add the catalog shape step of `migrate-catalog-ingestion-operations` and, for the report's ownership section only, the `migrate-collection` owned-copy contract |
| Decision 2 dependency DAG | add edges from ingestion/operations to decks/import (catalog tables) and from collection to decks/import (owned counts, report only) |
| Task 5.5 | append the capability list and Decision 2 below as a dated note |
| Task 5.3 | append the collection handoff below |
| Task 5.7 | append the playtesting handoff below |
| Task 6.2 | append the cutover handoff below |

**Handoffs, appended to the umbrella in the planning commit:**

| To | Handoff |
| --- | --- |
| `migrate-collection` (5.3) | publish an owner-scoped Collection contract that counts the caller's collection copies per Oracle card through their catalog prints, batched over a set of Oracle card identifiers, for the deck report |
| `migrate-commander-playtesting` (5.7) | consume the Decks construction reader with its Commander deck summaries, the Commander validation contract with its explicit-input form, and the Commander banlist reader (Decision 4, "Playtesting handoff"); decide where the playtester appears relative to `/decks/:id` (it chose the sibling route `/decks/:id/playtest`, linked from the workspace by path); own `mtg_rulesets`, `mtg_rule_entries`, and the banlist tables' write and ingestion seams, with a rules-ingest command over the rules kernel's pure parser (owner decision, Decision 7); add the web role's banlist `INSERT` in the one grant list of its rules shape step at order 900, which this change's fact check requires exactly once that step is registered (Decision 3); and take over the banlist table shape, if it wants it, through its own change |
| `cut-over-and-retire-phoenix` (6.2) | adopt the canonical deck and banlist tables through this child's deck shape step, which requires the migration role to own the five tables and to own or hold `REFERENCES` on `users`, `catalog_oracle_cards`, and `catalog_prints`; and expect the Decision 8 collision to block a catalog replacement until the named recovery runs |

### 2. Dependencies and sequencing without blocking

| Dependency | What Decks needs | How the plan avoids blocking |
| --- | --- | --- |
| `migrate-catalog-ingestion-operations` Slice 3 | target-owned `catalog_oracle_cards` and `catalog_prints` for the foreign keys; `CatalogDbContext` for the new Catalog contracts | Slice 2 (parser and validation logic) is pure and starts right after plan approval. Slice 3 starts once ingestion's Slice 3 commit lands |
| `migrate-catalog-ingestion-operations` Slice 4 | the target import engine and `catalog-bootstrap`, for the catalog-replacement re-proof and the parity catalogs | only task 7.1 and the parity runs in 7.2 wait for it; everything else proceeds |
| `migrate-collection` | the owned-copy count contract `ICollectionOwnedCopyCounts` (owner decision OD-2) | the report resolves the contract optionally: without an implementation, or when it reports the collection unavailable, ownership fields are null on the wire and the workspace shows ownership as unknown. Only Slice 6 and the archive wait for it |
| `port-mtg-rules-kernel` task 2.6 commit (Slice 2) | the frozen `CatalogCardFacts` record in `Grimoire.GameRules.Snapshots` | Slice 3 starts only after it, because `ICatalogDeckCards` is derived field for field from that record (Decision 4) |
| `port-mtg-rules-kernel` task 3.6 commit (Slice 3 integration, landing lane C) | `CardSnapshotNormalizer` and `CapabilityBundle` in `Grimoire.GameRules` | only Commander validation (Slice 4 lane C) and the archive wait. Phoenix has no browser surface for the report, and its one consumer, playtesting, waits for the rules kernel anyway, so no deck route waits |
| `migrate-commander-playtesting` | nothing at run time; it consumes Decks and later owns the banlist writer | its handoff (Decision 4) is part of this plan, reviewed in task 1.6 and frozen in task 4.1; its grants wait for this change's task 3.4; until 5.7 lands, banlist rows come only from fixture SQL or cutover adoption |

**Archive order (orchestrator decision, 2026-11-20).** This change archives after `migrate-catalog-ingestion-operations`, because its shape step and foreign keys need the synced catalog persistence, and after `migrate-collection`, because the ownership report depends on `ICollectionOwnedCopyCounts`.

**Shared generated files (umbrella rule, orchestrator decision, 2026-11-20).** Both OpenAPI documents, `schema.ts`, `scripts/check-bundle-budgets.mjs`, `TargetDiagnosticEvents*.cs`, `PlatformPersistenceContracts.cs`, the e2e harness (including `e2e/support/fixtures.ts`), `src/api/problem.ts`, `src/api/index.ts`, and `CatalogModule.cs` are edited by one active child at a time, and each slice that touches one rebases it on the current branch tip first. This child's orchestrator follows that rule in tasks 2.1, 3.4, 4.5, and 5.1.

### 3. Deck shape manifest and adopt-or-create

**Manifest v1.** One exact manifest (`DeckShape.v1.json`) under `Features/Decks/Internal/Persistence/` covers five tables with every Phoenix column, type, nullability, default, primary key, foreign key and delete action, check, and index:

| Table | Notes |
| --- | --- |
| `decks` | `user_id` → `users` cascade; indexes on `user_id`, `(user_id, updated_at)`, `(user_id, name)` |
| `deck_entries` | `deck_id` cascade; `oracle_card_id` → `catalog_oracle_cards` cascade; `catalog_print_id` → `catalog_prints` set null; checks `quantity > 0` and the three sections; partial unique indexes `(deck_id, section, oracle_card_id) WHERE catalog_print_id IS NULL` and `(deck_id, section, oracle_card_id, catalog_print_id) WHERE catalog_print_id IS NOT NULL` |
| `deck_commanders` | `deck_id` cascade; `oracle_card_id` cascade; `catalog_print_id` set null; unique `commander_designation_id`, `(deck_id, position)`, `(deck_id, oracle_card_id)`; checks `position >= 0` and the four roles |
| `mtg_banlist_snapshots` | unique `(format, source_sha256)`; source-kind and status checks |
| `mtg_banlist_entries` | `banlist_snapshot_id` cascade; `oracle_card_id` → `catalog_oracle_cards` set null; restriction-kind and resolution-status checks |

The target adds nothing to the Phoenix shape. `mtg_rulesets` and `mtg_rule_entries` are not part of it. The two banlist tables stay in this manifest because Commander validation must read them before `migrate-commander-playtesting` exists (Decision 7); that child may take the banlist shape over through its own change.

**Step.** `DeckShapeStep` (`ITargetMigrationStep`, order `TargetMigrationStepOrder.DeckShape = 800`, a constant added to `PlatformPersistenceContracts.cs`) runs after the catalog shape step at 700, because its foreign keys reference catalog tables, and leaves 750 free for `migrate-collection`. It does one of two things:

- **Create:** on a database with none of the five tables, created or adopted, it creates v1 and stamps the `decks` shape row with origin `created`.
- **Verify:** otherwise it verifies v1 exactly. On an `adopted` database whose tables match, it stamps origin `adopted`.

A partial set, or any mismatch, refuses with the object class and changes nothing. There is no upgrade path, because v1 equals the Phoenix shape.

**Preflight.** Read-only and run with the other preflights. When any of the five tables exists, the migration role must own all five. The migration role must own, or hold `REFERENCES` on, `users`, `catalog_oracle_cards`, and `catalog_prints`. Either failure refuses with `ownership`. On an Adopt run every deck refusal happens in preflight, before identity stamps the marker. Proofs run against a clean database and a database built by Phoenix's own migrations, which `mix ecto.migrate` runs as the non-superuser migration role on a disposable cluster, with rows written there through Phoenix's `Decks` and `Mtg` functions.

**Grants and facts.** The five tables become `TargetAdoptedTable` registrations. The web role gets `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the three deck tables, and only `SELECT` on the two banlist tables, because nothing in this change writes them (least privilege). The fact check forbids `UPDATE` or `DELETE` on either banlist table and `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the five. **Playtesting exception (handoff revision, 2026-11-21).** While no `Playtesting` rules shape step is registered, the check also forbids `INSERT` on either banlist table and any privilege on `mtg_rulesets` or `mtg_rule_entries`. From the registration of `migrate-commander-playtesting`'s rules shape step at order 900 onward, it requires exactly that step's one grant list of four entries: `SELECT` and `INSERT` on `mtg_rulesets`, `SELECT` and `INSERT` on `mtg_rule_entries`, `INSERT` on `mtg_banlist_snapshots`, and `INSERT` on `mtg_banlist_entries`. That step, not this child, grants the banlist `INSERT`; this child's grant list stays `SELECT` only on the banlist tables. The check detects the registration without referencing Playtesting: it looks for a registered `ITargetMigrationStep` whose `Order` equals `TargetMigrationStepOrder.RulesShape`. Whichever of this child and playtesting lands first adds `RulesShape = 900` to `PlatformPersistenceContracts.cs` beside `DeckShape`, and the other reuses it. Task 3.4 builds the check with this exception and a test for each side of it, so playtesting's task 2.5 can register its step without editing this child's facts.

**Feature-local availability.** Like Catalog and collection, Decks gates itself and leaves `/health/ready` alone. Deck reads and writes require:

- the target-database marker to match the current server and database, as `AGENTS.md` requires;
- the `decks` shape row to name v1;
- the `catalog` shape row to name the catalog manifest version the running code expects, because the deck tables reference catalog tables and the workspace reads card facts.

Otherwise every `/app-api/decks/**` operation and both published contracts answer the deck-unavailable outcome: `503` `urn:grimoire:problem:decks-unavailable` with a `decksState` of `absent` or `incompatible` on the browser transport, and an unavailable result in process. The application readiness gate does not wait on the deck shape. Catalog *readiness* (a completed import) does not gate deck CRUD, matching Phoenix: decks and the workspace still render, and an import preview reports `catalog_not_synced` (Decision 6).

### 4. Feature structure and contracts

`Features/Decks` contains `Contracts/`, `Internal/Persistence`, `Internal/Import/Parsing`, `Internal/Import/Preview`, `Internal/Construction`, `Internal/Validation`, `Internal/Banlists` (the reader only), `Internal/Reporting`, and `Internal/Http`.

**Consumed contracts:**

| Contract | Owner | Purpose |
| --- | --- | --- |
| current user, `AuthenticatedUser` policy | Accounts | owner identity |
| `ICatalogReadiness` | Catalog (exists) | `GeneralReady` gates import resolution; `CommanderReady` feeds Commander validation |
| `ICatalogImportResolver` | Catalog (new, this child) | batched exact resolution of parsed rows: name, face name, and complete print hint, nonspecial cards only, with candidates and warnings; a port of `resolve_mtg_import_cards`. Its apply overload also takes `FOR KEY SHARE` on given Oracle card and print rows (Decision 6) |
| `ICatalogDeckCards` | Catalog (new, this child) | for a set of Oracle card and print identifiers: one card-facts record per Oracle card whose members mirror, field for field, the rules kernel's Slice 2 `CatalogCardFacts` record (including keywords, power, toughness, loyalty, defense, and face names), plus display presentation (image links, set and collector number), the Oracle card's featured print, and each requested print with its USD price anchor |
| `ICollectionOwnedCopyCounts` | Collection (handed off to 5.3) | owned copy counts per Oracle card |

The two Catalog contracts live in new files only (`Features/Catalog/Contracts/DeckCatalog*.cs` and `Features/Catalog/Internal/DeckSupport/**`), written by this child's Lane K after the ingestion child's Slice 3 lands. The orchestrator adds their one-line registration to `CatalogModule.cs`. Decks never queries catalog or collection tables.

**Published contracts:** `IDeckConstructionReader` (owner-scoped constructions with their content fingerprint, and the caller's Commander deck summaries), `IDeckCommanderValidation` (the baseline report, in a default and an explicit-input form), and `IDeckCommanderBanlistReader` (the latest completed snapshot with its entries). Playtesting consumes all three. This change publishes nothing else; a later change may add a published seam through its own delta.

**Playtesting handoff (revision, 2026-11-21).** `migrate-commander-playtesting` plan review (its Round 1) found that "confirm with the decks owner" left the contracts it needs unfrozen, so they are added here as an explicit revision, reviewed in task 1.6 before task 4.1 freezes them. Playtesting never reads `DecksDbContext`.

| # | Item | Detail | Why |
| --- | --- | --- | --- |
| 1 | construction reader fields | per owned deck: identifier, name, format, `inserted_at`, and `updated_at` at second precision, and the content fingerprint; per entry: identifier, section, Oracle card identifier, exact print identifier or none, and quantity; per commander: identifier, position, role, designation identifier, Oracle card identifier, exact print identifier or none, and `inserted_at` | Phoenix's playtest adapter hashes `deck_id`, `format`, `updated_at`, the commander rows (Oracle card, print, designation, role, position), and the positive-quantity mainboard rows (Oracle card, print, section, quantity), and sorts by position, `inserted_at`, Oracle name, and identifiers (`playtest_adapter.ex` 228–290). The Oracle name comes from `ICatalogDeckCards` |
| 2 | Commander deck summaries | the caller's Commander-format decks (identifier, name, format, `inserted_at`, `updated_at`), ordered by PostgreSQL `lower(name)` then `inserted_at`, both ascending | `list_playtest_opponent_candidates/3` (`decks.ex` 85–102); Playtesting drops the active deck itself, as Phoenix's default `exclude_active?` does |
| 3 | `IDeckCommanderBanlistReader` | the latest completed snapshot for a format (identifier, format, source kind, URI, version, SHA-256, effective date, status, ingestion time, and both counts) with its entries (Oracle card identifier, source and normalized name, restriction kind, condition text, category, resolution status, and notes) ordered by `normalized_name` then `source_name` | the playtest banlist manifest and readiness facts use these fields (`playtest_adapter.ex` 94–126, `playtest_readiness.ex` 316–341), and `list_banlist_entries/1` orders them so (`mtg.ex` 148–154) |
| 4 | explicit-input validation | `IDeckCommanderValidation` gains a form taking a construction from item 1, its `CatalogCardFacts`, an optional banlist snapshot from item 3, and the Commander-ready flag, reading nothing | Phoenix readiness calls `CommanderValidationReport.build/2` with `banlist_snapshot: nil` and its own `catalog_ready?` (`playtest_readiness.ex` 81–85) and adds ban blockers itself; the default call-time form would double the ban errors and could see another snapshot or flag than the session bundle. **So the requirement "Target Commander Validation Contract" is modified** (its call-time reads stay the default), rather than the overload dropped |
| 5 | Playtest link | a Commander deck's workspace shows a "Playtest" `RouterLink` to the path string `/decks/{id}/playtest`, only once that path resolves to a registered route (Decision 12) | the playtester is a sibling route in its own feature, and features cannot import each other |
| 6 | fact-check exception | Decision 3's exception requiring exactly Playtesting's four-entry grant list once a step at `TargetMigrationStepOrder.RulesShape` is registered | Playtesting's grants would otherwise fail this child's fact check |

**Card snapshots for validation** (commander eligibility, Basic Land, color identity, legalities) come from `Grimoire.GameRules`: `Decks/Internal/Validation` maps each `ICatalogDeckCards` facts record one to one onto the library's `CatalogCardFacts` and normalizes it with `CardSnapshotNormalizer`, as the rules-kernel draft requires. Because the Catalog record is derived from the kernel's Slice 2 record, the mapping is total and a mapping test fails when the kernel record gains a member Catalog does not supply. Catalog does not reference the library; the mapping lives in Decks, the only server feature besides Playtesting allowed to reference it.

### 5. Construction CRUD and serialization

- **Lock first.** Every construction mutation opens a `READ COMMITTED` transaction, runs `SELECT … FROM decks WHERE id = @id AND user_id = @user FOR UPDATE`, answers `deck-not-found` when that returns nothing, and only then reads or writes children. This replaces Phoenix's table locks with a per-deck lock and extends it to manual mutations, which closes `deck-cross-table-concurrency`.
- **Entries:** an add-or-update replaces the quantity of the key (section, Oracle card, exact print) through the matching partial-index `ON CONFLICT`. A zero quantity removes. Adding an Oracle card designated as a commander in that deck is a `400` on `oracleCardId`.
- **Commanders:** designate appends at the next position (max plus one, or zero), creates a new designation identity, and deletes every normal entry for that Oracle card in the same transaction. A duplicate is a `400`. Removal never creates an entry.
- **Metadata:** name trimmed and at most 120 characters, format one of the thirteen tokens with `commander` as default, notes trimmed and at most 1,000 characters. Lengths count grapheme clusters (`StringInfo` text elements), as Ecto's `validate_length/3` does (`deck.ex`, around 73–74), not UTF-16 code units; Indic conjuncts are the one sanctioned difference (Decision 13).
- **Manual entry identity:** `PUT /entries` with an exact print whose Oracle card differs from `oracleCardId` is a `400` on `catalogPrintId`. Phoenix's changeset does not check this (`entry.ex`, around 66–71), but its UI never sends a mismatch; the target refuses it because the browser contract accepts client identifiers (Decision 13).
- **Timestamps:** `decks.updated_at` changes only on metadata updates, as in Phoenix, so list order matches. Every `inserted_at` and `updated_at` written to `decks`, `deck_entries`, or `deck_commanders` comes from the injected `TimeProvider` and is truncated to whole seconds in .NET before writing, as `migrate-collection` does: the columns are `timestamp(0)`, which would round, while Ecto truncates. `updated_at` is a published construction-reader field and a playtest fingerprint input (Decision 4, item 1), so a rounded value would differ from Phoenix's by a second.
- **Fingerprint:** SHA-256 over a canonical UTF-8 text of the sorted entry tuples and the sorted commander tuples, both named in the spec.
- **Lock order against catalog replacement.** A catalog replacement locks an Oracle card row to delete it and then cascades into `deck_entries` and `deck_commanders`. A deck mutation that deletes child rows and then inserts rows referencing Oracle cards takes the opposite order, so the two can deadlock. Every construction mutation that writes a row referencing a catalog row (entry add or update, commander designation, import apply, create-with-import) therefore locks in one order:
  1. the deck row, `FOR UPDATE`;
  2. through the Catalog resolver's apply overload, on the mutation's own connection and transaction, `FOR KEY SHARE` on every Oracle card and print row that the mutation will reference or that the deck's current entries and commanders reference, in ascending identifier order; a referenced row that no longer exists answers stale (apply) or a validation failure (manual mutation), as a late `23503` would;
  3. then the deletes, then the inserts and updates.

  Step 2 makes a concurrent replacement wait for the deck mutation, or the mutation wait for the replacement, before any deck child row is locked. It cannot fully remove the cycle, because the replacement deletes Oracle cards in its own order.
- **Deadlock retry.** A PostgreSQL `40P01` (deadlock detected) in a construction mutation rolls back and retries the whole mutation once in a new transaction, from step 1 and, for an apply, with a full rebuild of the preview. An exhausted retry (a second `40P01`) writes nothing and answers `409`: `urn:grimoire:problem:deck-import-stale` for apply and create-with-import, whose client must preview again, and `urn:grimoire:problem:deck-conflict` for a manual mutation, matching collection's `409` collection-conflict Problem. If the replacement is the deadlock victim instead, the ingestion child's failed-import path applies and the operator reruns the import. A multi-connection test drives a replacement-shaped transaction against an apply with the fault-point seam and proves no hang, one retry, a committed or stale outcome with the deck fully applied or unchanged, and the stale mapping when the retry also deadlocks.

### 6. Import pipeline

**Parser.** A pure port of `Grimoire.Decks.Import.parse_text/1` and the upload extension check: the bullet, quantity, `x`, and name grammar, both print-hint shapes, foil and caret adornments, trailing bracketed categories, section headers and their comment prefixes, ignored metadata and sections, the blank-line reset, and CSV and DEK detection. A URL line has no special handling; it is an ordinary `invalid_line`. Issue codes, messages, line numbers, and ordering match Phoenix exactly; the parity corpus enforces it. Pinned details (`src/lib/grimoire/decks/import.ex`):

- **Bytes first.** The parser takes raw bytes, as `parse_text/1` does. It checks the 128,000-byte limit on the raw input before anything else (`input_too_large`), then decodes strictly with `UTF8Encoding(false, true)`; invalid UTF-8 yields Phoenix's `invalid_encoding` issue ("Deck import text must be UTF-8.") as an incomplete preview, never a transport failure, and the response's `sourceText` is null because the bytes are not text. Only then are newlines normalized.
- **BOM per line.** A leading U+FEFF is stripped from each line before trimming, as `strip_bom/1` does inside `parse_line/6`, not once from the whole text.
- **Line count.** Lines are split on `\n` keeping empties, so a trailing newline counts as one more (empty) line; 1,000 lines plus a trailing newline is 1,001 and yields `too_many_lines`.
- **ASCII classes.** Phoenix's card-line regex has no `u` flag, so `\d` and `\s` match ASCII only; NBSP and full-width digits do not match. The port uses `RegexOptions.ECMAScript` (or explicit `[0-9]` and `[ \t\n\v\f\r]` classes) on every ported pattern without `u`, and Unicode classes only where Phoenix has `u`.
- **DEK sniffing** lowercases the first 2,000 grapheme clusters (`String.slice/3`), ported with `StringInfo` text elements, not UTF-16 code units; Indic conjuncts are the one sanctioned difference (Decision 13).
- **Unbounded quantities.** Phoenix's `Integer.parse/1` is unbounded (around 284), so `parse_text/1` returns a valid row for 2,147,483,648 or a 30-digit quantity. The target parser matches it: quantities are `BigInteger`, and the parser never raises a quantity issue, so parser parity stays at zero differences. The bound is checked in preview assembly instead (below).
- **`set_without_collector`** is a parser warning on the row, and becomes a warning issue through the row-warning step below.

**Resolution.** `ICatalogImportResolver` resolves all rows of a preview with set-based queries: one for complete print hints, one for names and face names, then Phoenix's in-memory decisions per row. Pinned details (`src/lib/grimoire/catalog.ex`):

- **Two name normalizations.** The SQL name path compares `regexp_replace(lower(name), '\s+', ' ', 'g')` of the Oracle name and of each face name against the import name (around lines 2216–2221). The Elixir path (`normalize_import_card_name/1`, around 2290–2297) trims, lowercases, rewrites ` / ` or ` // ` with surrounding whitespace to ` // ` (Unicode-aware), and collapses ASCII whitespace; it normalizes the import name for both paths and checks hint candidates' Oracle and face names (around 2184). The port reproduces both exactly, including PostgreSQL's `lower` and `\s` semantics on the SQL side.
- **Two special predicates.** The print-hint path rejects prints with `special_print?/1` (around 2036–2046: special set types, art-series layout or set name, and special layouts missing gameplay metadata). The name path filters Oracle cards with `exclude_special_oracle_cards/1` (around 2096–2103: payload `layout` not `art_series` and `set_type` not `art_series` or `memorabilia`). They differ, and the port keeps both.
- **Candidates are unordered.** Ambiguity candidates come from `Repo.all` without `ORDER BY` (around 2224); the target returns them in Oracle-name then identifier order, and the parity harness sorts them before comparing.
- **Print choice.** Among a hint's prints for the one matching Oracle card, the chosen print sorts by set code, the natural-sort key of the collector number (digit runs as integers, other runs as text, around 2349–2360), then identifier (around 2265). More than one matching print adds `multiple_prints_same_oracle` to the resolved row's warnings only.
- **Hint matching** compares `upper(set_code)` and `lower(collector_number)`, so collector-number case does not matter.

Resolution gates on general readiness, as Phoenix's `resolve_mtg_import_cards/1` gates on `catalog_ready?/0`: when `ICatalogReadiness` reports `GeneralReady` false, or the catalog state is not `available`, resolution yields Phoenix's `catalog_not_synced` issue and no resolved row. Commander readiness never gates an import.

**Preview.** Preview takes no deck lock and runs in one read-only `REPEATABLE READ` transaction, so the deck read, the deck fingerprint, and catalog resolution see one snapshot. It checks owner scope, then assembles issues exactly as `preview_import/3` does (`src/lib/grimoire/decks.ex`, around 455–475 and 600–775):

- **Order:** the empty-import issue when present (it is prepended), then parser issues, row-warning issues from the parser's row warnings, resolution issues, the target-only `quantity_too_large` issues, and the integrity issues.
- **Quantity bound (target only).** `deck_entries.quantity` is `integer`, and Phoenix's merge-add sums without a cap (around 933), so an oversized quantity crashes its apply. It applies to entry rows only; commander rows store no quantity, and Phoenix ignores their quantity (`unique_import_commanders/1`, around 874). After resolution, the target groups resolved entry rows as the mode will and emits one `quantity_too_large` error per offending key when a row quantity, a grouped import quantity, or, in `merge_add`, the sum with the existing entry exceeds 2,147,483,647. The issue carries the line number of the key's first contributing line. It needs resolved rows, the deck, and the mode, which is why it is not a parser issue. It is a Decision 13 difference, and the preview harness normalizes it by name.
- **Any parse error skips resolution.** If the parse has any error, no row is resolved and no resolution issue is added, so the preview has no resolved rows (around 612–613).
- **No parsed rows.** With no rows, Phoenix copies the parse errors into the resolution issues, so each appears twice (around 606–609 with 467–470). The target emits each once (Decision 13, because a doubled message is a defect a user sees, and the fix changes no completeness, mode, or apply outcome); the harness drops Phoenix's second copy before comparing.
- **Two integrity issues only.** `commander_import_not_supported` (a commander row in a non-Commander deck) and `commander_entry_duplicate`: an Oracle card in the union of current and imported entries that is also in the union of current and imported commanders, in every mode (around 697–762). That union check is what keeps cross-store replacement unsupported. Each is prepended, so `commander_entry_duplicate` precedes `commander_import_not_supported`, and `empty_import`, added only when there are no rows and no error, comes first. The duplicate's Oracle card identifiers come from an unordered set and are sorted before comparison.
- **`multiple_prints_same_oracle`** stays on the resolved row and never becomes an issue.
- **Completeness** is at least one resolved row and no error issue. The touched-section set is unordered in Phoenix (around 846) and sorted before comparison.

The response carries every field that the spec's "Target Client-Held Import Preview And Verified Apply" lists, including both fingerprints and the decoded source text.

- **Paste:** `POST /app-api/decks/{id}/import/preview` with JSON `{mode, text}`; the text's UTF-8 bytes go to the parser.
- **File:** `POST /app-api/decks/{id}/import/preview-file`, multipart with `mode` and exactly one `file`; its raw bytes go to the parser. Upload outcomes, each tested, use Phoenix's messages (`deck_live/show.ex`, around 2215–2255):
  - **Extension:** accepted only when the case-folded extension is one of `DeckImport.supported_upload_extensions()` (`.txt`, `.dec`, `.deck`, `.list`). Phoenix uses `Path.extname/1`, which gives no extension for a file named exactly `.txt`, while .NET's `Path.GetExtension` gives `.txt`; the target ports Phoenix's rule. A rejected name (including `.csv`, `.dek`, no extension, and `.txt` alone) is a `400` on `file` with "Upload a .txt, .dec, .deck, or .list deck-list file."
  - **Count:** zero `file` parts is a `400` on `file` with "Choose a .txt, .dec, .deck, or .list deck-list file."; two or more is a `400` on `file` with "Upload one deck-list file at a time."
  - **Encoding:** invalid UTF-8 is not an upload failure; it previews incomplete with `invalid_encoding` and a null `sourceText`, as Phoenix's parser does.

**Apply** (`POST /app-api/decks/{id}/import/apply`, JSON `{mode, text, deckFingerprint, previewFingerprint}`), in a `READ COMMITTED` transaction: lock the deck, compare the deck fingerprint, rebuild the preview from `text` and `mode`, compare the preview fingerprint, require completeness, take the Decision 5 `FOR KEY SHARE` catalog locks, then run the mode exactly as Phoenix does:

- **`merge_add`:** grouped rows add quantities to matching keys or insert; commanders not already designated append in order.
- **`replace_touched_sections`:** delete and recreate only entry sections that have resolved rows, and replace the commander list only when resolved commander rows exist.
- **`replace_all`:** delete all entries and commanders and insert the grouped import.

A `23503` foreign-key violation (a catalog row removed after resolution) rolls back and answers stale, and a `40P01` follows the Decision 5 retry. This enforces the preview token, closing `deck-unenforced-apply-token`.

**Modes.** Exactly `merge_add`, `replace_touched_sections`, or `replace_all`, required on preview and apply. Absent, unknown, or alias values are `400` on `mode`, closing `deck-unknown-mode-fallback` (Phoenix defaults an absent or unknown mode to `merge_add`, `decks.ex` around 460). Cross-store replacement stays unsupported through the `commander_entry_duplicate` union check above, as the baseline scenario requires, closing `deck-cross-store-move` by deliberate preservation.

**Create-with-import.** `POST /app-api/decks` with optional `importText`. Blank text creates only the deck. Otherwise one transaction inserts the deck, locks it, previews in `replace_all` (Phoenix's create mode), and applies, or rolls back and answers `422` `deck-import-incomplete` with the preview.

### 7. Banlist read access

**Owner decision (Repository Owner, 2026-11-20).** `migrate-commander-playtesting` (5.7) owns the ruleset and banlist tables and a rules-ingest command, using the rules kernel's pure parser.

**Orchestrator reconciliation (2026-11-20).** Commander validation in this child must read banlists before 5.7 exists, so:

- **This child keeps the read side.** The deck manifest still creates or adopts and verifies the two banlist tables' shape (Decision 3), with the handed-off `mtg_banlist_entries.oracle_card_id` foreign key, and the web role gets only `SELECT` on them until 5.7 registers its rules shape step (Decision 3's exception). That also closes the least-privilege finding against the earlier `INSERT` and `UPDATE` grants. The reader is published as `IDeckCommanderBanlistReader` (Decision 4, item 3).
- **5.7 owns everything else.** The banlist write and ingestion seams, the ruleset tables, and every operator command belong to 5.7. Its rules shape step grants the banlist `INSERT` in the same grant list as its ruleset privileges, and this child's fact check accepts exactly that list once the step is registered (Decision 3). 5.7 may take over the banlist shape through its own change. No deck-owned banlist ingestion service exists.
- **Reader:** latest completed snapshot for a format, ordered by effective date descending with nulls last, then `ingested_at` descending, exactly as Phoenix; same-second ties stay unordered, as the baseline records. No snapshot yields the baseline banlist-snapshot warning.
- **Rows before 5.7:** integration tests and e2e fixtures load banlist rows through fixture SQL run by the migration role; cutover adopts canonical rows through the verify path. The `mtg-rules-capabilities` ingestion scenarios ("Banlist names have different resolution outcomes" and "Banlist source provenance changes while entries remain the same") move to 5.7's scenario map; this child proves the two reader scenarios on undated snapshots.

### 8. Deck rows across catalog replacement

The re-proof runs the ingestion child's import engine against a target database holding deck, commander, and banlist rows that reference prints and Oracle cards the replacement removes. Expected outcomes are in the spec: cascade for entries and commanders by Oracle card, set null for exact prints and banlist entries.

**Collision.** If a deck has both an exact-print entry for print X and a no-print entry for the same deck, section, and Oracle card, the set-null action collides with the partial unique index. Phoenix fails the same way. The target keeps parity (Repository Owner decision OD-3, 2026-11-20): the whole import rolls back, the audit is `failed` with a bounded error naming `deck_entries_deck_id_section_oracle_card_id_index`, and `docs/operations/target-operations.md` documents the recovery (remove or merge one of the two entries, then rerun the import). A dedicated test proves the failure and the unchanged rows.

### 9. Commander validation

A port of `CommanderValidationReport.build/2` behind `IDeckCommanderValidation`, in two forms: the default form reads the construction, the latest completed Commander snapshot, and `CommanderReady` at call time, as `validate_commander_deck/2` does; the explicit-input form (Decision 4, item 4) takes them from the caller and reads nothing. Both run the same checks: format, count, generic Partner pairing, 100-card size, empty sideboard, command-zone separation, eligibility and missing catalog data, singleton with the Basic Land exception, color identity and Basic Land production, Commander legality with the empty-map warning, resolved card-specific bans, the category and conditional banlist limits, and the readiness warnings. Error and warning codes and facts match Phoenix.

Card snapshots and capability-support warnings come from `Grimoire.GameRules` (Decision 4), built with the same bundle version Phoenix uses (`initial-capabilities-v1` with initial capabilities). `CapabilityBundle.Build` takes an explicit `builtAt` Elixir `DateTime` term; validation passes the request time from the injected `TimeProvider`, converted once per report with `ElixirDateTime.FromDateTimeOffset(TimeProvider.GetUtcNow(), 6)`, which is what Phoenix's default `DateTime.utc_now()` yields. The report exposes only the bundle version, so `builtAt` never reaches the output or a parity comparison. Readiness facts use `ICatalogReadiness.CommanderReady`, as Phoenix uses `mtg_commander_catalog_ready?/0`. The construction checks themselves are Decks code. No browser route exposes the report, as in Phoenix.

### 10. Workspace report

A port of `Decks.Report.build/2` (Repository Owner decision OD-2, 2026-11-20: port the canvas and the full "Ownership and value" report): allocation by Oracle card in section-priority order, display print and USD price anchor, owned and missing values, the unpriced counters, curve buckets, color totals, and legality counts, with Phoenix's rounding and ordering.

- **Display print.** Each entry's display print is its exact print preference when it has one, otherwise the Oracle card's featured print (`featured_print_id`); the price anchor is that print's `price_usd`. Plan review claimed Phoenix never uses the exact print here; the code says otherwise (`Decks.Report.entry_display_print/2` matches the preloaded `catalog_print` first, and the Phoenix test "fetch_deck_report/2 prefers entry print preferences over featured prints" asserts the exact print's price), so the target keeps that behavior and the parity corpus includes that test's case.
- **Ownership.** Owned counts come from `ICollectionOwnedCopyCounts` (Decision 2). While it is unregistered or reports the collection unavailable, every ownership field is null on the wire and the browser shows ownership as unknown; value, curve, color, and legality still render.

### 11. Browser transport

The routes, Problem types, and status codes are in the spec's "Target Deck Browser Transport". Further choices:

- **Workspace shape:** `{deck, deckFingerprint, catalogState, entries, commanders, report}`. Entries and commanders carry their card presentation from `ICatalogDeckCards` and their identifiers. Every construction mutation returns it, so the Vue Query cache is set from the response.
- **JSON casing convention (cross-draft orchestrator decision, 2026-11-20).** A browser `/app-api` route that mirrors a public `/api/v1` resource uses the public wire shape (snake_case), as collection does; a browser-only resource uses camelCase. Decks has no public API, so every deck field name, request member, Problem extension member, and validation field key is camelCase.
- **Wire tokens:** formats, sections, roles, modes, issue severities, and issue codes are lowercase snake_case tokens, as in Phoenix; they are values, not field names.
- **Unavailable and conflict:** Decision 3's `503` `decks-unavailable` with `decksState`, and Decision 5's `409` `deck-conflict`.
- **Body limits:** 512 KiB on JSON and multipart deck operations (`RequestSizeLimit`), so a 128,000-byte list survives JSON escaping and the server can answer the baseline size issue itself.
- **Catalog search for adding cards** uses the existing `/app-api/catalog/mtg/cards` through the API adapter. No deck-specific search endpoint is added.
- **Documents:** the application OpenAPI document gains the deck operations; the public document is unchanged, and a contract test asserts that.

### 12. Vue deck feature

- **Routes:** a lazy `decks` feature with `/decks`, `/decks/new`, `/decks/:id`, and `/decks/:id/edit`, all `requiresSession`, and a "Decks" header link.
- **Shared presentation:** `migrate-collection` moves `ManaSymbols.vue` and `SetBadge.vue` to `src/shared/cards/`, and Decks consumes them there, because features cannot import one another. Only if collection's move has not landed when Slice 5 starts does this child's orchestrator make the same mechanical move, with catalog tests unchanged, and collection then rebases on it.
- **State:** TanStack Query owns the deck list and workspace; mutations write the returned workspace into the cache. Router query owns `view` (`stacks`, `grid`, `list`) and `group` (`role`, `type`, `mana_value`, `color_identity`, `section`); an invalid value is dropped from the URL and the default applies. Both names join `allowedSearchParameters` in `src/frontend/e2e/support/fixtures.ts`. The client-held preview, the search form, and the open card menu are component-local. No new dependency.
- **Card actions:** Phoenix's right-click context menu becomes a menu button per card with keyboard operation and focus return.
- **Playtest link (handoff item 5):** a Commander deck's workspace shows a "Playtest" `RouterLink` to the path string `/decks/{id}/playtest`. The route belongs to `migrate-commander-playtesting`'s `playtest` feature, which may land after this child's Slice 5. The link therefore renders only when `router.resolve(path)` matches a route other than the catch-all `not-found`, so it never leads to a not-found page; this is a route lookup, not a feature import. Lane V adds it in Slice 5 with a unit test for both cases; the journey that follows it belongs to the playtesting child.
- **Focus after confirm.** Cancel and Escape return focus to the opener. After a confirmed deck deletion, entry removal, or commander removal, the opener is gone, so focus moves through `useFocusRecovery` (`src/shared/focusRecovery.ts`) to a named fallback (the next row or card, else the previous one, else the list or section heading) and a polite live region announces the outcome.
- **Import panel:** paste or file, mode selector defaulting to `merge_add` as in Phoenix, preview rendering, Save Changes only when complete, the stale and incomplete branches by Problem `type`, and `unsavedWork` registration while a preview is pending. Changing the mode, text, or file after a preview discards the held preview and shows Phoenix's "Import the selected save mode again." for a mode change.
- **Problem kinds.** `src/frontend/src/api/problem.ts` is a closed classifier: a `503` counts only with `catalogState`, and `409`, `413`, and `422` fall to `unexpected`. The orchestrator adds these kinds and their `problemTypes` URNs in `problem.ts` and any export in `src/api/index.ts`, under the shared-generated-files rule while this change is the active child:

  | Kind | Problem type | Payload | UI state |
  | --- | --- | --- | --- |
  | `decks-unavailable` | `urn:grimoire:problem:decks-unavailable` (`503`) | `decksState` | deck-unavailable panel on every deck route |
  | `deck-import-stale` | `…:deck-import-stale` (`409`) | none | discard the preview, keep the construction, announce "import the deck list again" |
  | `deck-conflict` | `…:deck-conflict` (`409`) | none | keep the construction, refetch the workspace, announce a retry message |
  | `deck-import-incomplete` | `…:deck-import-incomplete` (`422`) | the preview extension member, kept intact | render the incomplete preview in place (import panel or new-deck form) |
  | `deck-item-not-found` | `…:deck-item-not-found` (`404`) | none | refetch the workspace and announce that the card is no longer in the deck |
  | `payload-too-large` | the existing type (`413`) | none | an input error on the paste field or file control |

  `deck-not-found` maps to the existing `not-found` kind. Classifier unit tests cover each row.
- **Budget:** a `decks` group of 122,880 bytes gzip in `check-bundle-budgets.mjs`, stated in the MODIFIED budget requirement (Decision 1).
- **Unavailable:** a `decks-unavailable` Problem renders a deck-unavailable state on every deck route; ownership unknown renders as "Ownership unknown" in the report.
- **Fixtures:** e2e uses the ingestion child's `available` server with its v3 catalog fixture plus a deck supplement, `tests/Fixtures/decks/deck-catalog.supplement.sql`, adding the legendary creatures, partners, and basic lands the journeys need, loaded by the migration role after the v3 fixture.

### 13. Deliberate fixes and sanctioned differences

| Item | Phoenix | Target |
| --- | --- | --- |
| Concurrency | table locks during apply only; manual mutations unlocked | per-deck `FOR UPDATE` in every construction mutation, proven by a multi-connection suite |
| Preview holding | LiveView process state | client-held; apply resends the source and both fingerprints |
| Apply token | emitted, never checked | preview fingerprint enforced after rebuilding the preview |
| Catalog change between preview and apply | apply uses the held rows; a removed row fails the insert | rebuilt preview detects it as stale; a late foreign-key violation also answers stale |
| Unknown or alias mode | normalized, unknown to `merge_add` | `400` on `mode` |
| Fingerprints | `:erlang.term_to_binary` hashes | canonical-text SHA-256, opaque, never compared across runtimes |
| Resolution | queries per row | set-based, identical outcomes |
| Deadlock against catalog replacement | possible; the transaction fails | fixed lock order, one bounded retry, then stale or conflict |
| Deck tables missing or mismatched | Ecto errors | feature-local `503` `decks-unavailable`; application readiness unaffected |
| Banlist writes | `ingest_banlist_snapshot/2` from code | none in this child; 5.7 owns the writer, and the web role holds only `SELECT` |
| Cross-user or malformed identifier | redirect to `/decks` with a flash | in-place not-found state |
| Card context menu | right-click positioned menu | keyboard-operable menu button |
| Oversized upload | LiveView upload error | incomplete preview with the size issue; `413` only beyond 512 KiB |
| Absent mode | defaults to `merge_add` | `400` on `mode` |
| Mode changed between preview and apply | `preview_mode_mismatch`, "Import the selected save mode again." | the mode is in the preview fingerprint, so apply answers `409` stale; the browser discards the held preview on a mode change and shows Phoenix's message |
| Incomplete and stale preview | incompleteness is checked before staleness | the deck fingerprint, then the rebuilt preview fingerprint, then completeness, so a preview that is both answers `409` stale |
| Quantity beyond `integer` | unbounded parse; the apply crashes on the column or the merge sum | same unbounded parse; preview assembly adds a `quantity_too_large` error on the first contributing line after the resolution issues, so the preview is incomplete and nothing applies |
| Very long internal whitespace on a card line | the card-line regex hits Erlang's PCRE match limit once the line's total internal whitespace is large enough (one run of roughly 4,000–5,000 characters, or many shorter runs that add up, such as twenty runs of 1,000) and reports `invalid_line`; the print-hint pattern is quadratic (about 7.6 s at 120,000 characters) | the same patterns on a linear-time engine parse the line as a row; the parity corpus stops at a 3,000-character run, where both agree, and a unit test pins the target on a 127,000-space line |
| Grapheme clusters across an Indic conjunct | Elixir 1.19.5 segments by Unicode 17.0.0, where a consonant, a virama (or a virama with ZWJ), and the next consonant form one cluster (rule GB9c), as in `क्ष` | .NET `StringInfo` splits such a conjunct into two text elements, so on text dense with conjuncts the DEK sniff's 2,000-cluster window covers less text and the name and notes limits are reached sooner; accepted as harmless, and the parity corpus has no conjunct near those limits |
| Parse errors with no rows | each parse error listed twice | each listed once |
| Manual entry print of another Oracle card | stored | `400` on `catalogPrintId` |
| Invalid UTF-8 `sourceText` | the raw bytes | null |
| `Decks.Simulation` | read model without a caller | not ported |

Everything else matches Phoenix, including create-time `replace_all`, the default `merge_add` in the panel, list ordering, `updated_at` semantics, the unsupported cross-store move, and the catalog-replacement collision.

### 14. Diagnostics

Block 1800–1899, reserved by the orchestrator in `TargetDiagnosticEvents*.cs` in Slice 2, leaving 1700–1799 for `migrate-collection`. Sub-blocks: 1800–1819 persistence, shape, and feature availability; 1820–1849 construction, including deadlock retries; 1850–1879 import; 1880–1899 unused by this change. Fields and redaction are in the spec. Request logs keep the existing route-template-only rule, so deck names and identifiers never appear.

### 15. Evidence

| Evidence | Pass condition |
| --- | --- |
| Parser parity | `scripts/target/deck-parity/reference.exs` runs Phoenix's `Decks.Import.parse_text/1` through `mix run` over `tests/Fixtures/decks/import-corpus/**`, the target parser runs over the same corpus, and `compare.mjs` compares normalized rows, issues, ignored lines, touched sections, and validity: zero differences. The corpus is stored as raw bytes and covers every grammar scenario, every Phoenix parser test case, and generated edges: a BOM at the start and on a later line, invalid UTF-8, CRLF, exactly 128,000 bytes and one more, exactly 1,000 lines with and without a trailing newline, NBSP and full-width digits in the quantity and separators, quantities of 2,147,483,647 and 2,147,483,648 and a 30-digit quantity, every header form, adornment compositions, CSV, DEK (including multi-code-point graphemes around the 2,000th), and URL lines |
| Resolution parity | `scripts/target/deck-parity/reference.exs` also runs `Catalog.resolve_mtg_import_cards/1` over `tests/Fixtures/decks/resolution-corpus.json` on the Phoenix parity database, and the target resolver runs the same rows on the target database. The corpus covers Oracle names, face names, split and double-faced names with `/` and `//` spacing variants, case and whitespace variants, ambiguous names, art-series and memorabilia cards on both the name path and the hint path, a hint whose name disagrees, collector-number case, duplicate prints of one Oracle card, an unresolved name, and one 1,000-row list. Statuses, Oracle and print identifiers, warnings, messages, and candidates (sorted by identifier on both sides) show zero differences |
| Preview and apply parity | on the same UTC day, a disposable Phoenix parity database (`mix ecto.migrate` as the migration role, then `mix catalog.bootstrap mtg`) and a disposable target database (`pnpm target:catalog-bootstrap`) run the scenario corpus `tests/Fixtures/decks/apply-scenarios.json`: each starting construction, import text, and mode in all three modes, with commanders, exact prints, duplicates, an empty header, the cross-store rejection, and a Commander header on a non-Commander deck. Phoenix runs through `Decks` functions; the target runs every case through both `/import/preview` (JSON text) and `/import/preview-file` (multipart bytes) in an integration host, and applies through `/import/apply`. Normalized previews (statuses, Oracle and print identifiers, issues, summary, completeness, with unordered sets and candidate lists sorted) and resulting constructions (sections, identifiers, quantities, commander roles and order) show zero differences outside the Decision 13 list, whose rows `compare.mjs` normalizes by name |
| Validation parity | runs on its own pair of disposable databases, a Phoenix one built by `mix ecto.migrate` as the migration role and a target one built by `migrate`, which hold only the fixture catalog, never the bootstrapped seed. Phoenix validation reads global state, the latest completed Commander banlist snapshot and Commander readiness (`decks.ex`, around 509–516), and the seed's full selection can never be not Commander-ready, while fixture names such as "Island" or "Sol Ring" would become ambiguous beside it. Because this pair holds no seed, fixture cards keep their real names, which Phoenix's authored-capability case needs to recognize Sol Ring and Counterspell (`decks_test.exs`, around 431–502). `tests/Fixtures/decks/parity-fixture.sql`, loaded by the migration role into both, holds fixed identifiers and timestamps for users, catalog rows with real card names, collection copies, decks, entries, and commanders. `tests/Fixtures/decks/validation-scenarios.json` assigns each baseline validation scenario and each Phoenix `decks_test.exs` validation case to one phase. Phases run in this order, and before each one a phase SQL file in `tests/Fixtures/decks/validation-phases/` replaces both databases' `catalog_imports` rows and banlist snapshots and entries: (1) no Commander snapshot, (2) a completed Commander snapshot, (3) a full-catalog selection as the latest successful import, and (4) a partial selection as the latest successful import. Each phase file states both its import and banlist state, and the target integration host restarts between phases so no readiness value is cached across them. `reference.exs`, run with `mix run --no-start` as in `scripts/target/catalog-parity/README.md` and starting only `Grimoire.Repo`, calls `Decks.validate_commander_deck/2` for each; the target calls `IDeckCommanderValidation` in an integration host. Status, error and warning codes (capability warnings included), targets, and facts match, with `banlist_snapshot_id` compared as the fixture's fixed identifier and any generated identifier replaced by its fixture key |
| Report parity | the same fixture database pair, in the full-selection phase, and runner call `Decks.fetch_deck_report/2` and the target report for allocation, exact-print and featured-print pricing, unpriced, curve, color (including an absent `color_identity` key, which counts as colorless, and a null value, which counts as color-unavailable), and legality cases: identical numbers (Slice 6). Allocation breaks ties by `inserted_at` then the entry's identifier (`report.ex`, around 285–291). `Enum.sort_by/2` compares the `DateTime` structs as maps, field by field in key order (day, hour, microsecond, minute, month, second, then year), not chronologically; the target ports that order exactly (Slice 2 lane W), so it is not a sanctioned difference; the fixture's fixed, distinct timestamps and fixed identifiers make that order identical on both sides, and outside the fixture same-second ties fall to identifiers on both runtimes, so no sanctioned difference is needed |
| Concurrency | multi-connection PostgreSQL 16 tests with a test-only fault-point seam: each spec serialization scenario, plus apply against commander add, against deck delete, and against metadata update, create-with-import against a parallel list read, and Decision 5's apply against a replacement-shaped Oracle card delete (one retry; a second deadlock answers stale). Each asserts final construction, fingerprints, and that no partial apply was ever visible to a reader |
| Catalog replacement | Decision 8's three cases on the ingestion child's engine |
| Shape | create on clean and on adopted identity-only databases, verify on a Phoenix-migrated database with rows, every refusal class, ownership, the 800 order after 700, grants (banlist `SELECT` only), and facts |
| Availability | a missing or mismatched `decks` or `catalog` shape row answers `503` `decks-unavailable` on every deck operation and contract while `/health/ready` stays unchanged |
| Banlist reader | the two `mtg-rules-capabilities` undated-snapshot scenarios and the no-snapshot warning on fixture SQL rows |
| Contracts | both OpenAPI documents and `schema.ts` without drift; every operation, field, status, and Problem type; the public document unchanged |
| Accessibility | matrix rows at 390 and 1440 pixels in the matrix's three color schemes: list empty and results; new and edit forms with field errors; incomplete create-time preview; workspace loading, each view mode, empty construction, not-found, deck-unavailable, unexpected error, catalog-unavailable search, search results, open card menu; import preview complete and incomplete; stale and conflict announcements; delete confirmation and the focused fallback after confirming |
| Journeys | create, edit, delete; create with complete import text, and create with incomplete text corrected in place; search and add; set and remove a commander; paste preview and save; file preview and save; mode change after preview; stale save; cross-user not-found with two users; URL view state, including an invalid `view` dropped; a keyboard-only journey (no pointer events) that creates a deck, adds a card, opens and uses a card menu, previews and saves an import, and deletes the deck, asserting focus after each step |
| Performance | app and database limited to 2 CPUs and 2 GiB, concurrency 1, five warmups, three repetitions of 20 requests on the seeded target: workspace read of a 100-entry Commander deck p95 ≤ 300 ms; preview of a 100-line list ≤ 500 ms; preview of a 1,000-line list (no trailing newline, so it stays within the line limit and resolves) ≤ 2,000 ms; `replace_all` apply of a 100-line list ≤ 750 ms; entry change ≤ 200 ms. Every repetition must meet its budget. Phoenix's context functions are timed for context only. A miss stops for the Repository Owner |

### 16. Validation and acceptance gates

| Gate | Pass condition |
| --- | --- |
| Spec | strict validation of every active change and main spec, `pnpm run check:openspec`, `--deltas-only` inspection, the task 8.1 rebase check, and an archive rehearsal in a throwaway worktree |
| Scenario map | every added requirement and scenario of the four capabilities, every baseline `deck-management-and-import` scenario, the two undated-snapshot reader scenarios of `mtg-rules-capabilities` "Versioned Rules And Banlist Provenance Without Verbatim Redistribution" (its ingestion scenarios belong to 5.7), and `public-api` "Enumerate the public REST operations" name a passing test |
| Known gaps | each of the four baseline known gaps names its closing test |
| Evidence | every Decision 15 row passes |
| Full | `pnpm target:validate` and the external-mode e2e. `mix precommit` is not required, because no Phoenix file may change |
| Review | independent plan review (data and concurrency; import and parity; contract, browser, and accessibility) and implementation and evidence review per slice, until no material feedback remains |

### 17. Slices, ownership, and concurrency

- **Slice 1, plan approval:** strict validation, three plan-review lanes, the umbrella edits in Decision 1, and one commit.
- **Slice 2, pure core,** after Slice 1 with no other dependency. The orchestrator first creates the `Features/Decks` skeleton (`DecksModule`, namespaces, architecture-test registrations), reserves the 1800–1899 block, and freezes the `DeckCardFacts` and parsed-row records in the lane briefs.

  | Lane | Owns | Lane-local done criteria |
  | --- | --- | --- |
  | G, grammar | `Features/Decks/Internal/Import/Parsing/**`, its unit tests, `tests/Fixtures/decks/import-corpus/**`, and the parser part of `scripts/target/deck-parity/**` | unit tests pass and parser parity shows zero differences |
  | W, workspace report | `Features/Decks/Internal/Reporting/**` as pure code over `DeckCardFacts`, with unit tests | every report case passes on in-memory facts |

- **Slice 3, persistence and Catalog contracts,** after the ingestion child's Slice 3 commit and the rules kernel's Slice 2 commit (the frozen `CatalogCardFacts` record).

  | Lane | Owns | Lane-local done criteria |
  | --- | --- | --- |
  | P, persistence | `Features/Decks/Internal/Persistence/**` (manifest, `DeckShapeStep`, `DecksDbContext`, entities, the availability gate), `Features/Decks/Internal/Banlists/**` (the reader), `tests/Fixtures/decks/banlists.sql`, and their tests | Decision 15's shape, availability, and banlist reader rows pass |
  | K, Catalog contracts | `Features/Catalog/Contracts/DeckCatalog*.cs`, `Features/Catalog/Internal/DeckSupport/**`, and their tests | batched resolution equals per-row resolution on the v3 fixture; the general-readiness gate yields `catalog_not_synced`; card facts match the catalog read model and cover every `CatalogCardFacts` member; the apply overload's ordered `FOR KEY SHARE` |

  The orchestrator owns the `DeckShape = 800` constant, the grant and fact lists, the module registrations (including the `CatalogModule.cs` line), and `Program.cs`, rebasing each shared file first under the umbrella rule (Decision 2).
- **Slice 4, services and transport.** The orchestrator freezes the service interfaces and the published contracts in the lane briefs. After the rules kernel's task 3.6 commit, the orchestrator adds the `Grimoire.Server` project reference to `Grimoire.GameRules` and the `Dockerfile.target` restore and copy lines; until then lane C waits and lanes S and T proceed, and the orchestrator may commit S and T first.
  - **Lane S, services:** `Features/Decks/Internal/{Construction,Import/Preview}/**`, the published contracts' implementations, the lock order, the deadlock retry, the fingerprint, create-with-import, and the concurrency suite.
  - **Lane T, transport:** `Features/Decks/Internal/Http/**`, the Problem types, contract tests, and redaction tests. The orchestrator regenerates both documents and `schema.ts`.
  - **Lane C, Commander validation:** `Features/Decks/Internal/Validation/**` (the `CatalogCardFacts` mapping, the construction checks, and the report assembly over `CardSnapshotNormalizer` and `CapabilityBundle`) and its tests, covering every baseline validation scenario, capability warnings included. Lane S implements `IDeckCommanderValidation` by delegating to it.
- **Slice 5, Vue.** In one commit the orchestrator registers the routes with a placeholder lazy deck view, the header link, and the budget group (the budget script throws on a group with no lazy entry); it also adds the Decision 12 Problem kinds to `src/api/problem.ts` and `src/api/index.ts` and the `view` and `group` e2e search parameters, treating those shared files like the umbrella's shared generated files while this change is the active child; it moves `ManaSymbols.vue` and `SetBadge.vue` to `src/shared/cards/` only if `migrate-collection` has not already done so. **Lane V** owns `src/features/decks/**`, `src/api/decks.ts`, its Vitest tests, the deck supplement fixture, the accessibility rows, and the journeys.
- **Slice 6, report ownership,** after `migrate-collection` publishes its contract: wire it and prove report parity. The ownership-unknown state stays only for a collection-unavailable answer.
- **Slice 7, evidence and documentation:** the catalog-replacement re-proof (after the ingestion child's Slice 4), the parity runs, performance, documentation (`README.md`; `docs/architecture.md` for the deck routes, their `/app-api` session pipeline, and the absence of a bearer deck API; `docs/development/target-development.md` for the parity flow; `docs/operations/target-operations.md` for deck diagnostics and the collision recovery), the full gate, and broad review. The orchestrator owns documentation.
- **Slice 8, archive,** after `migrate-catalog-ingestion-operations` and `migrate-collection` have archived (Decision 2): the rebase check, the scenario map, the umbrella 5.5 tick, archive with normal sync, and a commit.

Only the orchestrator runs `pnpm target:*`, Compose, or the parity databases, and only the orchestrator commits. Never touch the `grimoire` Compose project, `grimoire-db-1`, or `grimoire_postgres-data`. No step reads or writes the preserved database.

## Orchestrator Decisions

Each is decided here with its reason; none needs the Repository Owner.

| ID | Decision | Reason |
| --- | --- | --- |
| D-1 | ADDED deltas plus one MODIFIED budget requirement drafted against ingestion's and collection's end text, and a named MODIFIED context-count delta, both rebased in task 8.1 | avoids two active changes rewriting one requirement, and matches collection's budget approach |
| D-2 | one `decks` shape covering the deck and banlist tables, order 800 | validation must read banlists before 5.7 exists, the banlist foreign key is handed here, and 800 follows catalog 700 while leaving 750 for collection |
| D-3 | no target additions to the Phoenix shape | nothing in this change needs a new column or index |
| D-4 | per-deck `FOR UPDATE` in every construction mutation instead of table locks | closes the concurrency gap without blocking other decks |
| D-5 | client-held preview with resend and two fingerprints | no server state to expire or lose on restart, and the token becomes enforced |
| D-6 | reject unknown and alias modes with `400` | the fallback was non-normative and silently changes destructive behavior |
| D-7 | keep cross-store replacement unsupported | the baseline scenario requires it |
| D-8 | set-based resolution | bounds queries for 1,000-line lists with identical outcomes |
| D-9 | no browser route for the validation report | Phoenix has none; playtesting consumes the contract |
| D-10 | do not port `Decks.Simulation` | it has no caller |
| D-11 | Decks consumes new Catalog contracts written in new files only | keeps feature boundaries and avoids editing files the ingestion child owns |
| D-12 | optional Collection contract until Slice 6, ownership shown as unknown meanwhile | the deck feature ships without waiting for collection, as OD-2 directs |
| D-13 | validation consumes `Grimoire.GameRules` snapshots and capability bundles instead of porting `CardSnapshotAdapter` | the rules-kernel draft owns both and forbids a second copy; validation is off every browser path, so waiting costs no route |
| D-14 | reuse the catalog search operation for adding cards | Phoenix uses the same catalog search |
| D-15 | consume the shared card presentation that collection moves to `src/shared/cards/`; move it here only if collection has not | features cannot import one another, and one move avoids two edits of the catalog feature |
| D-16 | 512 KiB body limit, 120 KiB `decks` budget, and the Decision 15 performance budgets | they leave headroom over the 128,000-byte limit and the workspace's size while still catching regressions |
| D-17 | event block 1800–1899 | the next free block after jobs, leaving 1700–1799 for collection |
| D-18 | fixed lock order (deck, then ordered catalog `FOR KEY SHARE`, then deletes and inserts) and one bounded `40P01` retry | narrows the deadlock with catalog replacement and makes the residual case deterministic |
| D-19 | feature-local `decks-unavailable` instead of a readiness check | matches Catalog and collection; one feature's shape must not hold the whole application's readiness |
| D-20 | camelCase on every deck wire member | Decks is browser-only; the cross-draft casing convention reserves snake_case for browser routes mirroring `/api/v1` |
| D-21 | banlist `SELECT` only, no deck-owned ingestion, with the exact fact-check exception for 5.7's grants from its step 900 onward | the owner assigned the writer to 5.7, and least privilege |
| D-22 | publish the Playtesting handoff contracts (Decision 4) and modify the validation requirement for the explicit-input form | Phoenix readiness validates with explicit inputs; one owner per contract, frozen in task 4.1 after the task 1.6 review |

## Risks / Trade-offs

- **The ingestion child's Slice 3 slips.** Slice 2 keeps the pure work moving; Slices 3 onward wait. Nothing in this plan forks the catalog persistence.
- **The collection contract never arrives before the rest is done.** Only Slice 6 and the archive wait; every deck route ships with ownership shown as unknown. The `migrate-collection` draft publishes `ICollectionOwnedCopyCounts` in its Decision 3, as task 1.2 confirmed.
- **Deadlock with catalog replacement.** The lock order narrows it and the retry bounds it; if the replacement is the victim, the import fails and is rerun. Both outcomes are tested.
- **Rules-kernel timing.** Only Slice 4 lane C and the archive wait on the rules kernel's task 3.6 commit; no deck route depends on validation. If the library's public surface changes after lane C starts, `PublicSurface.txt` in that child makes the change explicit and the lane rebases.
- **Catalog-replacement collision.** Rare, but it blocks every later catalog import until the owner fixes one deck. Parity keeps the scope small; the recovery is documented and tested (owner decision OD-3).
- **Resending large text on apply.** At most 128,000 bytes per apply, which is small for a local single-user target.
- **Parity relies on identical catalogs.** Both sides import the committed seed on the same UTC day, so Oracle and print identifiers match; any difference is investigated, never sanctioned, unless Decision 13 names it.
- **Two parallel drafts pick the same order or event block.** The orchestrator reconciles 750/800 and 1700/1800 against the `migrate-collection` draft before approving either plan.

## Migration Plan

Target-only. `migrate` on an existing developer target database creates the five tables (step 800) and grants the web role. No data moves. Rolling back the change means checking out the previous revision and running `pnpm target:reset`. The canonical database is untouched; `cut-over-and-retire-phoenix` adopts its deck and banlist rows through the verify path.

## Repository Owner Decisions

Decided by the Repository Owner on 2026-11-20. No open decision remains.

| ID | Decision | Where applied |
| --- | --- | --- |
| OD-1 | Resolved by the ruleset and banlist decision: `migrate-commander-playtesting` (5.7) owns the ruleset and banlist tables and a rules-ingest command using the kernel's pure parser. The orchestrator's reconciliation keeps the banlist read side here with web-role `SELECT` only and moves every write seam to 5.7 | Decisions 1, 3, 7; the platform and deck deltas |
| OD-2 | Port both workspace extras, the canvas views and the "Ownership and value" report. Ownership counts come from collection's `ICollectionOwnedCopyCounts` and show as unknown until it is available | Decisions 2, 10, 12; Slices 5 and 6 |
| OD-3 | Match Phoenix on the catalog-replacement row collision, with a documented and tested recovery | Decision 8; task 7.1 |

## Plan Review Evidence

### Round 1

One combined independent read-only reviewer lane covered data and concurrency, import and parity, and contract, browser, and accessibility. The orchestrator verified findings 1 and 2 against the Phoenix code before acting.

| # | Finding | Severity | Disposition | Incorporated change |
| --- | --- | --- | --- | --- |
| 1 | The report's display price uses only the Oracle card's `featured_print_id`, never the exact print preference | material (claimed) | rejected after verification: `decks.ex` loads `featured_print_id` prints only as the fallback, and `Decks.Report.entry_display_print/2` prefers the entry's preloaded exact print; the Phoenix test "fetch_deck_report/2 prefers entry print preferences over featured prints" asserts it | the spec scenario "Price an entry from its exact print preference" and Decision 10 now name both sources precisely; the parity corpus includes that test's case |
| 2 | Import resolution gates on general `catalog_ready?()`, not Commander readiness | material | accepted, verified in `catalog.ex` (`resolve_mtg_import_cards/1`) | Decision 6 gates on `ICatalogReadiness.GeneralReady`; a spec scenario covers a general-ready, not Commander-ready catalog |
| 3 | Apply can deadlock against a catalog replacement (delete entries then insert Oracle-card references, against delete Oracle card then cascade) | material | accepted | Decision 5 fixes the lock order, adds ordered `FOR KEY SHARE` through the resolver's apply overload, maps `40P01` to one retry and then stale or `deck-conflict`; spec scenarios and a concurrency test |
| 4 | A deck readiness check holds the whole application's readiness on the deck shape | material | accepted | Decision 3 and the platform delta use a feature-local `503` `decks-unavailable` state; `/health/ready` is unchanged |
| 5 | No owner for banlist ingestion seams; web role over-granted on banlist tables | material | resolved by the owner decision and orchestrator reconciliation | Decision 7; banlist `SELECT` only; the deck-owned ingestion service removed; the "publishes only" text relaxed so 5.7 can add its seam |
| 6 | Card facts lack keywords, power, toughness, loyalty, defense, and face names that the kernel's `CatalogCardFacts` needs | material | accepted | Decision 4 derives `ICatalogDeckCards` from the kernel's Slice 2 record; Slice 3 waits for that commit; Decks maps, Catalog does not reference the library |
| 7 | Preview isolation unspecified | minor | accepted | Decision 6 and the spec run preview in one read-only `REPEATABLE READ` transaction |
| 8 | "Lanes S and T may commit first" contradicts orchestrator-only commits | minor | accepted | Decision 17 and task 4.6 read "the orchestrator may commit S and T first" |
| 9 | The `builtAt` passed to `CapabilityBundle.Build` is unnamed | minor | accepted | Decision 9 names `TimeProvider.GetUtcNow()` per report, matching Phoenix's default |

Cross-draft decisions applied in the same round: the JSON casing convention (Decision 11), the MODIFIED budget rebased at the start of apply (Decision 1; superseded by Round 2 item 10, which moves the rebase to task 8.1), the shared card components from collection (Decision 12), the shared generated files rule (Decision 2), and the archive order after ingestion and collection (Decision 2).

### Round 2

The same combined lane rereviewed the Round 1 revision and reported no material findings. It withdrew finding 1 after checking the Phoenix code.

| # | Finding | Severity | Disposition | Incorporated change |
| --- | --- | --- | --- | --- |
| 10 | Task 2.1's rebase onto the then-current main spec would drop the `admin` and `collection` budgets, because decks starts apply before ingestion and collection archive | P3 | accepted | the budget delta stays drafted against ingestion's and collection's end text; the rebase moved from task 2.1 to task 8.1 (Decision 1) |
| 11 | Once collection syncs "five separately owned contexts", `DecksDbContext` makes six, and no delta says so | P3 | accepted | Decision 1 and task 8.1 name the MODIFIED rebase of "Explicit Target Persistence and Identity Inspection Ownership" to six contexts |
| 12 | Cross-draft check: collection maps an exhausted deadlock retry to a `409` collection-conflict Problem | check | consistent | Decision 5 and the serialization requirement use the same "exhausted retry answers `409`" wording, with `deck-conflict` for manual mutations |

No material feedback remained after Round 2.

### Round 3 (2026-11-20)

The combined plan-review lane rechecked the Round 2 fixes. The budget rebase timing, the context-count delta, and the exhausted-retry `409` are resolved, and decks and collection agree on the `409` mapping. Three P3 nits were fixed: the Round 1 note now says Round 2 item 10 supersedes it, Decision 1 counts the context-count delta as an exception, and a new scenario covers a manual mutation answering `409` deck conflict after an exhausted retry.

Closeout: no further material feedback.

### Round 4 (2026-11-20)

Two specialist lanes reviewed the plan: lane A, import and parity, and lane B, Vue, browser, and accessibility. The orchestrator verified every finding against the cited source before acting; all were confirmed, and none was rejected.

| # | Lane | Finding | Severity | Disposition | Incorporated change |
| --- | --- | --- | --- | --- | --- |
| A1 | A | No resolution comparison against Phoenix; two name normalizations, two special predicates, unordered candidates, and the natural-sort tie-break unpinned (`catalog.ex` around 2036–2046, 2096–2103, 2184, 2216–2224, 2265, 2290–2297, 2349–2360) | P2 | accepted, verified | Decision 6 pins each; Decision 15 adds resolution parity over `resolution-corpus.json` with sorted candidates; task 7.2 |
| A2 | A | Transport decode differs: raw-byte size check, per-line BOM, invalid UTF-8 still previews (`import.ex` around 129, 245; `deck_live_test.exs` around 517) | P2 | accepted, verified | Decision 6 bytes-first parsing with `UTF8Encoding(false, true)`, per-line BOM, null `sourceText` on `invalid_encoding`; parity through both preview endpoints; a spec scenario |
| A3 | A | ASCII-only `\d` and `\s` (no `u` flag, around 283), trailing newline counts as a line (around 211–217), parse errors skip resolution, grapheme DEK sniffing (around 480) | P2 | accepted, verified | Decision 6 pins each; corpus cases for NBSP, full-width digits, and 1,000 lines with and without a trailing newline; the performance fixture has no trailing newline |
| A4 | A | Unbounded quantity crashes the apply on the `integer` column or the merge sum (`decks.ex` around 933) | P2 | accepted, verified | `quantity_too_large` error issue (Decision 6), a Decision 13 row, corpus cases, and a spec scenario |
| A5 | A | Preview-assembly quirks: parse errors drop resolution, doubled parse errors with no rows, only two integrity issues over current-plus-imported unions, prepend order, `multiple_prints_same_oracle` row-only, `set_without_collector` from the parser (`decks.ex` around 600–775) | P2 | accepted, verified | Decision 6 documents each. The doubled issue is fixed, not ported, and listed in Decision 13, because a doubled message is a visible defect that changes no completeness or apply outcome; the harness drops Phoenix's copy |
| A6 | A | Validation and report parity have no harness; allocation tie-break uses `inserted_at` then identifier (`report.ex` around 285–291) | P2 | accepted, verified | `validation-scenarios.json` and `parity-seed.sql` with fixed identifiers and timestamps loaded into both databases, `reference.exs` via `mix run --no-start`, `banlist_snapshot_id` normalization; fixed timestamps make the tie-break identical, so no sanctioned difference |
| A7 | A | Minor: drop "URL rejection"; absent mode, mode mismatch, and incomplete-before-stale differences; upload outcomes including a file named `.txt`; grapheme metadata lengths; missing `color_identity` is colorless; sort unordered sets; manual print and Oracle consistency (`entry.ex` around 66–71) | P3 | accepted, verified; verification found Phoenix accepts `.txt`, `.dec`, `.deck`, and `.list` and rejects uploads with field errors, not preview issues | Decisions 5, 6, and 13 (upload outcomes are `400` on `file` with Phoenix's messages); the report scenario now says colorless; manual mismatch is refused with `400` and listed in Decision 13; tasks 2.2 and 4.3 |
| B1 | B | The closed Problem classifier (`src/frontend/src/api/problem.ts` around 13–41) cannot produce the deck states | P2 | accepted, verified | Decision 12 lists six kinds with payloads and UI states; the orchestrator edits `problem.ts` and `index.ts` in task 5.1; the Vue delta requires the distinctions |
| B2 | B | No focus target after a confirmed destructive action | P2 | accepted, verified | Cancel and Escape return to the opener; confirmed deletions and removals move focus through `useFocusRecovery` to the next row, else the heading, and announce; the Vue keyboard scenario is fixed |
| B3 | B | Minor: the budget script throws without a lazy entry (`check-bundle-budgets.mjs` around 76–85); `view` and `group` missing from `allowedSearchParameters`; missing deck-unavailable and error matrix rows, create-time import and keyboard-only journeys; matrix runs three color schemes; a mode change after preview must invalidate it (`deck_live/show.ex` around 1442–1443) | P3 | accepted, verified | task 5.1 registers a placeholder lazy route in the budget commit and adds the search parameters; Decision 15 matrix and journeys; Decision 12 and the Vue delta discard the preview on a mode change with Phoenix's message |

### Round 5 (2026-11-20)

The import and parity lane and the Vue lane rereviewed the Round 4 revision. The orchestrator verified each finding against Phoenix before acting; none was rejected. The Vue lane reported no open P1 or P2.

| # | Lane | Finding | Severity | Disposition | Incorporated change |
| --- | --- | --- | --- | --- | --- |
| N1 | import and parity | A parser-level `quantity_too_large` breaks parser parity, because `parse_text/1` returns a valid row for 2,147,483,648 and 30-digit quantities (`import.ex` around 284), and grouped or merged sums need resolved rows, the deck, and the mode | P2 | accepted, verified | the parser stays unbounded (`BigInteger`, no issue); preview assembly raises `quantity_too_large` after the resolution issues and before the integrity issues on the first contributing line; the issue order, Decision 13, the spec scenario, and tasks 2.2 and 4.2 updated; the preview harness normalizes it by name |
| N2 | import and parity | One seed cannot hold validation's global state (latest Commander snapshot and Commander readiness, `decks.ex` around 509–516; `decks_test.exs` around 428, 436, 507, 580, 923), and fixture names become ambiguous beside the full catalog | P2 | accepted, verified | validation and report parity run on a separate fixture-only database pair with seed-unique card names, in four ordered phases (no snapshot, snapshot, full selection, partial selection), each replacing `catalog_imports` and banlist state; resolution and preview parity stay on the full-seed pair; task 7.2 |
| N3 | import and parity | Report color wording: an absent `color_identity` key is colorless, a null value is unavailable (`card_presentation.ex` around 161, `report.ex` around 358–372) | P3 | accepted, verified | the report scenario and Decision 15 say "absent" and "null" |
| N4 | import and parity | The preview carries resolved rows, and a parse error returns none | P3 | accepted, verified | the client-held preview requirement says "the resolved rows (none when the parse has an error)" |
| N5 | Vue | The shared-file list omits `src/api/problem.ts`, `src/api/index.ts`, and `e2e/support/fixtures.ts` | P3 | accepted | Decision 2's shared-file list names them, matching collection |
| N6 | Vue | Focus fallback order after a confirmed delete or removal (orchestrator decision for both drafts) | P3 | accepted | next row or card, else the previous one, else the list or section heading, in Decision 12, the Vue delta, and task 5.2 |

The lane's Round 5 rereview returned two P3s, both applied: the fixture-only pair keeps real card names (it has no seed, and Phoenix's authored-capability case recognizes Sol Ring and Counterspell by name), and `quantity_too_large` applies to entry rows only, because Phoenix ignores commander-row quantity.

Closeout: Round 5 closed with no material findings in the import and parity lane or the Vue lane; both P3s are incorporated.

### Round 6 (2026-11-21): Playtesting Handoff Revision

`migrate-commander-playtesting` plan review (its Round 1) required its handoff to be an explicit revision of this draft rather than "confirm with the decks owner". The revision adds Decision 4's "Playtesting handoff" items 1–6, the fact-check exception in Decision 3, the explicit-input form in Decision 9, the Playtest link in Decision 12, the budget-union rule in Decision 1, D-22, and the matching spec deltas and tasks 1.6, 3.2, 3.4, 4.1, 4.2, 4.4, 5.2, and 8.1. It modifies the drafted requirements "Target Commander Validation Contract" and "Target Commander Banlist Read Access" and the drafted platform persistence requirement.

Round 2 of the `migrate-commander-playtesting` plan review (2026-11-21) found three items in this revision, all incorporated:

| Finding | Severity | Incorporated change |
| --- | --- | --- |
| The banlist `INSERT` grant had three owners and two times | P2 | Decision 3, Decision 7, the platform "Grants and facts" bullet and its step-900 scenarios, and "Target Commander Banlist Read Access" now say the playtesting rules shape step grants the `INSERT` in its one four-entry list, and this child's check requires exactly that list |
| How the fact check detects step 900 was unspecified | P3 | a registered `ITargetMigrationStep` whose `Order` equals `TargetMigrationStepOrder.RulesShape`, with whichever child lands first adding the constant (Decision 3, task 3.4) |
| `updated_at` is a published field and a playtest fingerprint input, but no truncation rule was stated | P3 | collection's rule adopted: truncate to whole seconds in .NET, because `timestamp(0)` rounds and Ecto truncates (Decision 5, the construction-reader requirement and its scenario) |

Round 3 of the same review (2026-11-21) rechecked the fixes: one four-entry grant list on the rules-shape step, detection by `Order == TargetMigrationStepOrder.RulesShape` with "requires exactly", and whole-second timestamp truncation. It checked the commander deck summaries, the explicit-input validation form, and second precision against Phoenix (`decks.ex` 85–102, `playtest_readiness.ex` 81–85, `commander_validation_report.ex` 323–324, `deck.ex` 39) and found no conflict with `migrate-collection`.

Closeout: no further material feedback. This independent data, contract, and parity review satisfies task 1.6.
