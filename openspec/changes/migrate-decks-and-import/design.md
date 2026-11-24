## TL;DR

This change adds decks to the app: the tables, the `Decks` feature, the `/app-api/decks/**` browser contract, and the Vue workspace, plus the contracts Commander playtesting needs. The pure parser and report calculator already landed (Slice 2). Everything else is unblocked: the import tool `tools/data-import/` is on `main` and was rehearsed (`establish-canonical-app` tasks 6.1 and 6.2).

- **Own the tables.** A version 1 manifest for three deck tables and two banlist tables; a `migrate` step at 800 creates or verifies them. No adoption, no upgrade.
- **Port behavior, not bytes.** The old app (tag `phoenix-final`) describes what decks do. Its tests become ordinary .NET and Vue tests; nothing compares against it. Bugs are fixed, and every deliberate difference is in Decision 13, Behavior Changes.
- **Harden the import.** Per-deck locks, a client-held preview with an enforced fingerprint, strict modes, and a fixed lock order against catalog replacement.
- **Import the owner's decks once** through two table groups, `decks` and `banlists`, in the import tool's table map. The owner's run comes right after persistence lands and before the deck UI reaches the owner, because a deck created in the app first would make the group refuse (Decision 15).
- **Work in parallel lanes** with disjoint files (Decision 18): an orchestrator freeze, then four lanes (cleanup, persistence, Catalog contracts, validation), then the import lane and four more (services, report, transport, catalog replacement), then Vue and performance, with each lane committed as soon as it passes review.

## Re-scope (2026-11-24)

**Why.** The owner's direction of 2026-11-23 and 2026-11-24 changed the ground this plan stood on:

- the old app is deleted and readable only at the `phoenix-final` tag; it is a behavior reference, not an oracle, so the plan ports behavior, fixes bugs, and records each difference;
- the code, docs, specs, and plans describe one app in its own terms; the naming guard (`pnpm check:naming`, `scripts/naming/terms.json`) enforces that outside `openspec/changes/**`, with a temporary exemption for this change's in-flight paths;
- the app creates and owns its database; nothing adopts existing tables, and the owner's data comes in once per table group through `tools/data-import/`;
- integrate early and often.

At the same time, every dependency this plan waited on has landed: `migrate-catalog-ingestion-operations` and `migrate-collection` archived on 2026-11-23 (catalog tables, the import engine, `ICollectionOwnedCopyCounts`, and `src/shared/cards/`), and `port-mtg-rules-kernel` archived on 2026-11-24 (`CatalogCardFacts`, `CardSnapshotNormalizer`, and `CapabilityBundle.Build` with a `DateTimeOffset` `builtAt`).

**What changed in this plan:**

| Area | Before | Now |
| --- | --- | --- |
| Evidence | differential parity harnesses (`scripts/target/deck-parity/**`, `reference.exs` run through `mix`, a fixture-only database pair, golden comparisons) | behavior tests ported from the old app's deck tests (read with `git show phoenix-final:<path>`), a committed parser-corpus expectation file, and the Behavior Changes table (Decisions 13 and 16) |
| Data | create, or verify and stamp `adopted` on a Phoenix-migrated database; cutover adopts canonical rows | create or verify the app's own v1 shape only; the owner's rows arrive through the `decks` and `banlists` import groups (Decisions 3 and 15) |
| Names | `ITargetMigrationStep`, `TargetMigrationStepOrder`, `TargetAdoptedTable`, `target_shape_versions`, `TargetDiagnosticEvents*`, `pnpm target:*`, `Dockerfile.target`, `docs/*/target-*.md` | `IMigrationStep`, `MigrationStepOrder`, `OwnedTable`, `grimoire_platform.shape_versions`, `DiagnosticEvents*`, `pnpm validate` and friends, `Dockerfile`, `docs/development/development.md` and `docs/operations/operations.md` |
| Spec deltas | requirements titled and scoped "Target …" and "on the target application" beside stack-neutral baseline text | canonical titles; the two baseline requirements that describe a server-held preview and mode normalization are MODIFIED, so the synced main spec has one rule (Decision 1) |
| Sequencing | Slices 3 to 7 waited on ingestion, collection, and the rules kernel | all unblocked; lanes regrouped into waves with disjoint files (Decision 18); the old report-ownership slice folds into the report lane |
| Existing code | parser parity runner, `DeckImportElixirText`, a `phoenix/` corpus folder, comments citing the old app and this design | lane N deletes the runner and harness, renames the helper, moves the corpus folder, rewrites comments, and fixes the report's allocation tie-break (Decision 13) |
| Banlist tables | created or adopted here; cutover adopts | created here until playtesting takes the shape over; imported through the `banlists` group (Decisions 7 and 15) |
| Validation `builtAt` | an Elixir `DateTime` term through `ElixirDateTime` | `TimeProvider.GetUtcNow()` as a `DateTimeOffset` (Decision 9) |

**What stays.** The construction serialization, client-held preview, strict modes, lock order and retry, browser contract, Problem types, published contracts and the Playtesting handoff, the feature-local availability gate, the banlist read-only split with the step-900 fact-check exception, the report, the Vue feature, diagnostics, budgets, and the three owner decisions of 2026-11-20.

**Tasks.** Slices 1 and 2 stay done. Task 1.7 runs an independent plan review of this re-scope before any new apply work; the remaining tasks are re-sliced in Decision 18.

## Context

`migrate-decks-and-import` is umbrella child 5.5 (`openspec/changes/modernize-grimoire-platform/`, Decision 2 and task 5.5).

**What exists today:**

- **Features:** `Accounts`, `Analytics` (in flight), `Catalog`, `Collection`, `Operations`, and the start of `Decks`:
  - `Features/Decks/Internal/DecksModule.cs` (empty registrations) and `Contracts/DecksContracts.cs` (the `DecksFeature` marker);
  - `Internal/Import/Parsing/**`: `DeckImportTextParser`, `DeckImportUploadName`, `DeckImportElixirText`, `DeckImportParserTokens`, and `DeckImportParsingRecords`;
  - `Internal/Reporting/**`: `DeckReport`, `DeckReportCalculator`, and `DeckReportInputs` (`DeckCardFacts`, print anchors, report entries, nullable ownership);
  - `Internal/Construction/DeckSection.cs`;
  - tests under `tests/Grimoire.Server.IntegrationTests/Decks/**` (the parser, the report calculator, and `DeckImportParityRunnerTests`), the 196-file raw-byte corpus under `tests/Fixtures/decks/import-corpus/**`, and `scripts/target/deck-parity/{reference.exs,compare.mjs}`;
  - architecture-test registrations for the Decks areas in `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`, and the reserved event block in `Infrastructure/Diagnostics/DiagnosticEvents.Decks.cs`.
- **Persistence:** `migrate` runs feature steps by `MigrationStepOrder`: identity shape 300, identity migrations 400, credentials 500, clients 600, Operations 650, catalog shape 700, collection shape 750. Each shape step creates its tables when none exists, verifies them exactly when all exist, refuses a partial set or a mismatch, and records its row in `grimoire_platform.shape_versions` (shape, manifest version, stamp time; no origin). Grants and the post-grant fact check follow. Tables are registered as `OwnedTable`.
- **Contracts available:** `ICatalogReadiness` (`GeneralReady`, `CommanderReady`), `ICollectionOwnedCopyCounts` (an `Available` map or `Unavailable` state), and `Grimoire.GameRules` (`CatalogCardFacts`, `CardSnapshotNormalizer`, `CapabilityBundle.Build(snapshots, bundleVersion, includeInitialCapabilities, builtAt)` with `builtAt` a `DateTimeOffset`). No server project references the library yet; `GameRulesReferenceBoundaryTests` allows only `Decks` and `Playtesting` to.
- **Browser conventions:** `/app-api` is session-protected, camelCase, antiforgery-protected on unsafe methods, and fails with Problem Details. Validation failures answer `400` `urn:grimoire:problem:validation`; oversized bodies answer `413` `urn:grimoire:problem:payload-too-large`. Features under `src/frontend/src/features/*` may not import one another. `src/shared/cards/` holds `ManaSymbols.vue` and `SetBadge.vue`; `src/shared/unsavedWork.ts` and `src/shared/focusRecovery.ts` exist. Lazy groups have gzip budgets in `src/frontend/scripts/check-bundle-budgets.mjs` (`catalog`, `accounts`, `admin`, `collection`).
- **Stack:** `compose.yml` driven by `scripts/stack/stack.mjs`; profiles `app` (the owner's `grimoire-app` data, port 4100) and `validate` (disposable `grimoire-validate`, port 4110). `pnpm validate` is the gate.
- **Import tool:** `tools/data-import/` is on `main` (`establish-canonical-app` tasks 6.1 and 6.2 are done; task 6.3, the owner's run of `identity`, `catalog`, and `collection` into `grimoire-app`, ran on 2026-11-24 and its commit is landing). Its `tables.json` lists the three deck tables as pending for this change and the two banlist tables as pending in a `rules` group for `migrate-commander-playtesting`. As built, a run marked cleaned cannot be restored or imported from again, a run is restore-tested once, every group in one database must come from one run, and the missing-parent check reads only the restored source copy (`lib/state.mjs` `checkStepOrder`, `lib/steps.mjs` `chooseRun` and `importGroup`). Its table-map tests assume one manifest per group (`table-map.test.mjs`). Decision 15 lists what lane I changes.

**Old behavior sources** (read with `git show phoenix-final:<path>`; never run):

| Area | Source |
| --- | --- |
| Deck context and schemas | `src/lib/grimoire/decks.ex`; `src/lib/grimoire/decks/{deck,entry,commander,import,report,commander_validation_report}.ex` |
| Resolution | `resolve_mtg_import_cards/1` and its helpers in `src/lib/grimoire/catalog.ex` |
| Banlists | `latest_banlist_snapshot/1` and `list_banlist_entries/1` in `src/lib/grimoire/mtg.ex`; `src/lib/grimoire/mtg/{banlist_snapshot,banlist_entry}.ex` |
| Browser | `src/lib/grimoire_web/live/deck_live/{index,form,show}.ex` |
| Table shape | migrations `20260401002000_create_decks_and_deck_entries`, `20260601121000_create_mtg_rulesets_and_banlists` (banlist half), `20260601122000_create_deck_commanders`, and `20260602170000_add_deck_card_print_preferences` under `src/priv/repo/migrations/` |
| Tests to port | `src/test/grimoire/decks_test.exs` (36), `src/test/grimoire/deck_import_test.exs` (6), `src/test/grimoire/mtg/banlists_test.exs` (5; the reader assertions only), `src/test/grimoire_web/live/deck_live_test.exs` (34; the 15 playtest tests belong to `migrate-commander-playtesting`), and `src/test/support/fixtures/deck_fixtures.ex` |

**Handed-over obligations:**

- **Umbrella task 5.5:** deck and import UI behavior, stale-safe transactional modes, deterministic fixtures, and no bearer `/api/v1` deck API.
- **Catalog foreign keys (ingestion handoff, 2026-11-18):** `deck_entries.catalog_print_id` and `deck_commanders.catalog_print_id` `ON DELETE SET NULL`, `deck_entries.oracle_card_id` and `deck_commanders.oracle_card_id` `ON DELETE CASCADE`, `mtg_banlist_entries.oracle_card_id` `ON DELETE SET NULL`, and a proof of catalog replacement against their rows.
- **Baseline known gaps** (`openspec/changes/archive/2026-07-20-baseline-grimoire-current-capabilities/fixtures/capability-evidence.json`): `deck-unenforced-apply-token`, `deck-unknown-mode-fallback`, `deck-cross-table-concurrency`, and `deck-cross-store-move`.
- **Rules library (kernel Decision 1):** consume `CardSnapshotNormalizer` and `CapabilityBundle.Build`, never reimplement them; derive the Catalog card-facts contract member for member from `CatalogCardFacts`; add the first `Grimoire.Server` reference and the `Dockerfile` restore and copy lines.
- **One-time import (`establish-canonical-app` Decision 4):** add this change's table groups and map entries to `tools/data-import/tables.json`, give the tool a way to import a later group from the owner's kept backup, and import the groups once.

## Goals / Non-Goals

**Goals:**

- Deck CRUD, entry and commander editing, the text import with preview and three modes, Commander validation, and banlist reads, built to the specs, with every deliberate difference from the old app named.
- Five app-owned tables created by `migrate`, with the handed-off foreign keys.
- The four known gaps closed with tests.
- The browser contract only; isolation, concurrency, accessibility, and performance proven on app data.
- The owner's deck and banlist rows imported once.
- No migration-era names left in this change's paths, so its naming exemption can go at archive.

**Non-Goals:**

- **A bearer `/api/v1` deck, import, or banlist API.** That needs a separately approved versioned product and API change.
- **Playtesting:** the playtester, sessions, readiness, the ruleset tables, banlist writing and ingestion, and every rules or banlist operator command belong to `migrate-commander-playtesting` (Decision 7).
- **New import formats:** CSV, MTGO `.dek`, URL fetch, exact-print editing, and tags stay deferred.
- **The old deck simulation read model:** it had no caller, so it is not built.
- **Byte-exact reproduction of the old app:** no harness runs it, and no test compares against it.

## Decisions

### 1. Capabilities and spec deltas

This change modifies the umbrella-assigned `deck-management-and-import`, plus `modern-dotnet-platform`, `vue-frontend-application`, and `delivery-and-operability`:

- **Why `modern-dotnet-platform`:** a new feature owns five tables, a migration step, a shape-version row, grants, a feature-local availability gate, and cross-feature contracts.
- **Why `vue-frontend-application`:** the deck workspace is a new route group with its own experience and bundle budget.
- **Why `delivery-and-operability`:** decks add a diagnostic block with redaction rules.
- **Why no `public-api` delta:** the public surface stays as it is; a contract test proves "Enumerate the public REST operations" still holds.
- **Why no `mtg-rules-capabilities` delta:** its banlist scenarios are already stack-neutral; this change proves the two reader scenarios, and the ingestion scenarios belong to playtesting (Decision 7).

**Delta shape:**

- **ADDED** canonical requirements: "Deck Construction Serialization", "Client-Held Import Preview And Verified Apply", "Deck Browser Transport", "Commander Validation Contract", "Commander Banlist Read Access", "Deck Rows Across Catalog Replacement", "Deck Ownership, Value, And Composition Report", "Deck Legality Waits For Current Catalog Data", "Decks Feature Owns Deck Persistence", "Deck Workspace Experience", and "Deck Diagnostics".
- **MODIFIED** baseline `deck-management-and-import` "Non-Mutating Complete Import Preview" (its scenario "replaces the server-held preview" and its "normalized selected mode") and "Transactional Stale-Safe Bulk Apply Modes" (its "normalized save behaviors" and "normalizes to a mode"). With the old app gone, scoping the new rules "on the target application" beside those sentences would leave two contradictory rules in the main spec. No other active change modifies these two requirements.
- **MODIFIED** `vue-frontend-application` "Bounded Frontend Payload And Browser Storage", drafted on today's main text (which already holds the `admin` and `collection` budgets) plus `decks`.
- **Archive-time MODIFIED delta** of the persistence-ownership requirement: main today says "five separately owned contexts" under the title "Explicit Target Persistence and Identity Inspection Ownership", which `establish-canonical-app` renames to "Explicit Persistence Ownership". Task 9.1 adds a MODIFIED delta from the then-current text that makes the count six and adds `DecksDbContext`, and does the same for any other synced requirement that enumerates a closed list (contexts, shapes, step orders, diagnostic blocks, budget groups) omitting Decks.
- **Archive-time MODIFIED delta of "One-Time Data Import".** Lane I's tool changes (Decision 15) make three bullets of that `delivery-and-operability` requirement inaccurate: Restore test, Import, and Verify. The requirement reaches the main spec only when `establish-canonical-app` archives, and a MODIFIED delta of it fails validation before then, so it is a task, not a delta file today. Once `establish-canonical-app` has archived, task 7.1 (or task 9.1 at the latest) adds a MODIFIED delta from the then-current text. It says that a cleaned run's kept dump can be restored again, with `--destination`, for groups not yet imported into that database. It says that the import applies the shape's delete actions to parents missing from the destination, records the dropped and nulled keys per table, and refuses on a print-null collision with a no-print unique index. And it says that verify digests the source rows after the same recorded adjustment. If this change would archive first, it waits for `establish-canonical-app` (Decision 2).
- **Budget groups across siblings.** `migrate-analytics` and `migrate-commander-playtesting` also modify the budget requirement. Whichever archives later rebases its delta onto the union of every group then synced. Playtesting archives after this change and carries `decks` forward; task 9.1 includes `analytics` if it archived first.
- **Playtesting's deltas.** `migrate-commander-playtesting` modifies this change's "Commander Banlist Read Access" and "Decks Feature Owns Deck Persistence" for its banlist `INSERT`. Both MODIFIED deltas must be rebuilt on this change's current text (cross-change note below).

**Cross-change notes.** The orchestrator applies them in task 1.8, to both sides at once where two changes share a decision:

| Change | Note |
| --- | --- |
| `modernize-grimoire-platform` | task 5.5: append a dated note that the child was re-scoped on 2026-11-24 (no parity runs, no adoption, import table groups `decks` and `banlists`, all upstream prerequisites archived); drop "the parity runs wait for ingestion's Slice 4" |
| `migrate-commander-playtesting` | (5) **Withheld legality** (revision of 2026-11-24): `ICatalogDeckCards` now withholds legalities the catalog data has not caught up with (Decision 4), so playtesting readiness inherits it through its Decision 8. Its Decision 8 gains one sentence saying so, and that `ICatalogCommanderLegalCards` still selects by stored Commander legality and streams facts as stored, for a catalog-wide coverage report. (1) **Spec deltas:** retitle the MODIFIED header "Target Commander Banlist Read Access" to "Commander Banlist Read Access", and rebuild its MODIFIED "Decks Feature Owns Deck Persistence" body from this change's current ADDED text, changing only the banlist `INSERT` it adds. The current text has no "created or adopted", no ruleset-table clause before the rules step registers (Decision 3), and detects the step through `PrivilegeFactsFor`. (2) **Names:** `ITargetMigrationStep`, `TargetMigrationStepOrder`, and `TargetDiagnosticEvents*` become `IMigrationStep`, `MigrationStepOrder`, and `DiagnosticEvents*`. (3) **Task references:** "decks task 4.1 freezes the contracts" becomes decks task 3.1. "Decks task 3.4" and "the Decks Slice 3 commit" become decks task 3.1 for `DeckShape = 800` and the `PrivilegeFactsFor` member, and the lane P commit of decks task 4.2 for the banlist tables, the `SELECT` grant, and the fact-check exception. "The Decks Slice 4 commit" (lane R) becomes the lane S commit of decks task 5.2 for the construction reader and validation, plus the lane P commit of task 4.2 for `IDeckCommanderBanlistReader`. "The decks Slice 5 commit" (the Playtest link) becomes the lane V commit of decks tasks 6.2 and 6.3. (4) **Import groups:** the banlist tables leave its `rules` group for this change's `banlists` group. Its `rules` group keeps `mtg_rulesets` and `mtg_rule_entries` and no longer waits for the banlist tables. The owner's `banlists` import (decks task 7.3) must run before any `banlist-ingest` against `grimoire-app`, or the group refuses as non-empty. This needs playtesting's agreement, recorded in both designs |
| `establish-canonical-app` | Decision 4 (the tool-deletion rule already names all three changes, so it stays): (1) in the **Table groups** table (line ~127), add a `banlists` row (`mtg_banlist_snapshots`, `mtg_banlist_entries`; parent `catalog`; owned by `migrate-decks-and-import`), and narrow the `rules` row to `mtg_rulesets` and `mtg_rule_entries`, dropping "the group imports only after `migrate-decks-and-import` has created the banlist tables"; (2) on line ~129, replace "and `migrate-decks-and-import`'s shape step creates the banlist tables, so the `rules` group waits for both" with a statement that the banlist tables are this change's `banlists` group; (3) on line ~162, make "Pending" read "the deck, banlist, analytics, and ruleset tables". Its tool steps and its "One-Time Data Import" requirement stay as they are: they describe the tool it built, and this change carries the later behavior (Decision 1, "Archive-time MODIFIED delta of One-Time Data Import"). The matching edits under `tools/data-import/` (the README's Pending bullet and Table Groups table, and the `pending` rows of `tables.json`, lines ~291–292 for the two banlist tables) are lane I's, in task 7.1. This needs `migrate-commander-playtesting`'s agreement, because it moves two tables out of that change's group |

### 2. Dependencies and sequencing

| Dependency | State | Effect |
| --- | --- | --- |
| `migrate-catalog-ingestion-operations` | archived 2026-11-23 | catalog tables, `CatalogDbContext`, and the import engine exist; nothing waits |
| `migrate-collection` | archived 2026-11-23 | `ICollectionOwnedCopyCounts` and `src/shared/cards/` exist; the report wires ownership directly |
| `port-mtg-rules-kernel` | archived 2026-11-24 | `CatalogCardFacts`, `CardSnapshotNormalizer`, and `CapabilityBundle` are frozen; validation proceeds |
| `establish-canonical-app` tasks 6.1–6.3 | 6.1 and 6.2 done (the tool is on `main` and rehearsed); 6.3, the owner's run of `identity`, `catalog`, and `collection`, ran on 2026-11-24, and its commit is landing | task 7.1 starts after lane P and after the 6.3 commit lands on `main`, because both edit `tools/data-import/**`; task 7.3 needs 6.3's run and its kept `source.dump`; task 7.4's REMOVED delta needs `establish-canonical-app` archived first, so the "One-Time Data Import" requirement is in the main spec |
| `migrate-commander-playtesting` | active | consumes this change; nothing here waits on it. If it registers its rules shape step first, Decision 3's exception already covers it |
| `migrate-analytics` | active | shares only the budget requirement and shared files |

**Shared files (umbrella rule).** These are edited by one active change at a time, each edit rebased on the current branch head first, and within this change only by the orchestrator: `src/backend/Grimoire.Server/openapi/grimoire.json` and `grimoire-public.json`, `src/frontend/src/api/generated/schema.ts`, `src/frontend/scripts/check-bundle-budgets.mjs`, `Infrastructure/Diagnostics/DiagnosticEvents*.cs`, `Infrastructure/Persistence/PlatformPersistenceContracts.cs`, `src/frontend/e2e/support/**` and `src/frontend/e2e/fixtures/**`, `src/frontend/src/api/problem.ts` and `index.ts`, `src/frontend/src/app/router.ts` and `AppShell.vue`, `scripts/stack/stack.mjs`, `Features/Catalog/Internal/CatalogModule.cs`, `Features/Decks/Internal/DecksModule.cs`, `Infrastructure/Persistence/PlatformMigrationRunner.cs`, `tools/data-import/**` (within this change, lane I is its one editor), `Grimoire.slnx`, `src/backend/Grimoire.Server/Grimoire.Server.csproj`, `Dockerfile`, `package.json`, `scripts/naming/terms.json`, and `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`.

**Naming exemption.** This change's row in `scripts/naming/terms.json` already covers `Features/Decks/**`, `tests/**/Decks/**`, `tests/Fixtures/decks/**`, `scripts/target/deck-parity/**`, `scripts/perf/decks/**`, and `DiagnosticEvents.Decks.cs`. The orchestrator adds each new path in the commit that lands it, not at archive: `Features/Catalog/Contracts/DeckCatalog*.cs` (task 3.1), `Features/Catalog/Internal/DeckSupport/**` and `tests/Grimoire.Server.IntegrationTests/Catalog/DeckSupport/**` (lane K), and `src/frontend/src/features/decks/**`, `src/frontend/src/api/decks.ts` and its test, and `src/frontend/e2e/decks-*.e2e.ts` (lane V). The lane N commit drops `scripts/target/deck-parity/**`. The archive commit removes the row (task 9.2). Lanes still write new code in canonical terms; the row mainly covers the MTG Legacy format token until those files join `formatNames.paths`.

**Archive order.** This change archives after the owner's import run of its groups (task 7.3) or the owner's explicit skip of them; no group is deferred past this change's archive (umbrella Decision 2), after `establish-canonical-app` (the MODIFIED "One-Time Data Import" delta of Decision 1 and, if this change were the last to archive, task 7.4's REMOVED delta both need its requirement in the main spec), and before `migrate-commander-playtesting`.

### 3. Deck shape manifest and create-or-verify

**Manifest v1.** `Features/Decks/Internal/Persistence/DeckShape.v1.json`, in the format of `CollectionShape.v1.json`, covers five tables with every column, type, nullability, default, primary key, foreign key and delete action, check, and index:

| Table | Notes |
| --- | --- |
| `decks` | `user_id` → `users` cascade; indexes on `user_id`, `(user_id, updated_at)`, `(user_id, name)` |
| `deck_entries` | `deck_id` cascade; `oracle_card_id` → `catalog_oracle_cards` cascade; `catalog_print_id` → `catalog_prints` set null; checks `quantity > 0` and the three sections; partial unique indexes `(deck_id, section, oracle_card_id) WHERE catalog_print_id IS NULL` and `(deck_id, section, oracle_card_id, catalog_print_id) WHERE catalog_print_id IS NOT NULL` |
| `deck_commanders` | `deck_id` cascade; `oracle_card_id` cascade; `catalog_print_id` set null; unique `commander_designation_id`, `(deck_id, position)`, `(deck_id, oracle_card_id)`; checks `position >= 0` and the four roles |
| `mtg_banlist_snapshots` | unique `(format, source_sha256)`; source-kind and status checks |
| `mtg_banlist_entries` | `banlist_snapshot_id` cascade; `oracle_card_id` → `catalog_oracle_cards` set null; restriction-kind and resolution-status checks |

Lane P writes it from the four old migrations (Context). The tables keep the old column names, types (UUID keys, `timestamp(0)` timestamps), and constraint and index names, including `deck_entries_deck_id_section_oracle_card_id_index` and `deck_entries_exact_print_unique_index`, so the import map copies every column unchanged (Decision 15) and the collision error of Decision 8 names a known constraint. `mtg_rulesets` and `mtg_rule_entries` are not part of this shape. The banlist tables are here because validation reads them; playtesting may take their shape over through its own change.

**Step.** `DeckShapeStep` (`IMigrationStep`, order `MigrationStepOrder.DeckShape = 800`) runs after the catalog (700) and collection (750) steps, because its foreign keys reference catalog tables:

- **Create:** with none of the five tables, it creates v1.
- **Verify:** with all five, it verifies v1 exactly and changes nothing.
- Either way it records the `decks` row (version 1) in `shape_versions`.
- A partial set or any mismatch refuses with the object class and changes nothing. There is no upgrade path; a later shape change needs its own change and a reset or import plan.

**Preflight.** Read-only, run with the other preflights before any step writes. When any of the five tables exists, the migration role must own all five; the migration role must own, or hold `REFERENCES` on, `users`, `catalog_oracle_cards`, and `catalog_prints`. Either failure refuses with `ownership`.

**Grants and facts.** The five tables become `OwnedTable` registrations. The web role gets `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the three deck tables, and only `SELECT` on the two banlist tables, because nothing in this change writes them. The fact check forbids `UPDATE` or `DELETE` on either banlist table and `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the five.

**Playtesting exception.** While no rules shape step is registered, the check also forbids `INSERT` on either banlist table. It says nothing about `mtg_rulesets` or `mtg_rule_entries` then: those tables do not exist yet, `has_table_privilege` on a missing relation raises an error, and the platform fact that forbids the web role every unlisted `public` table already covers them once they exist. Once a registered step has `Order == MigrationStepOrder.RulesShape` (900), the check requires exactly that step's four-entry grant list: `SELECT` and `INSERT` on `mtg_rulesets`, `SELECT` and `INSERT` on `mtg_rule_entries`, `INSERT` on `mtg_banlist_snapshots`, and `INSERT` on `mtg_banlist_entries`. By then step 900 has created the ruleset tables before the grants run. That step grants the banlist `INSERT`; this change's grant list stays `SELECT` only.

**Detecting the rules step.** `DeckShapeStep` cannot take `IEnumerable<IMigrationStep>`, because it is one of them and the container would resolve it inside its own construction. The runner already holds the step list, so task 3.1 adds a default interface member to `IMigrationStep`: `IReadOnlyList<PrivilegeFact> PrivilegeFactsFor(IReadOnlySet<int> registeredOrders) => PrivilegeFacts;`. `PlatformMigrationRunner` calls it with the `Order` of every registered step, so existing steps are unchanged. `DeckShapeStep` overrides it and picks its banlist and ruleset facts by whether `registeredOrders` contains `MigrationStepOrder.RulesShape`. Nothing references Playtesting, and tests drive both sides by registering a test step at 900. Task 3.1 also adds `RulesShape = 900` beside `DeckShape` unless playtesting already has.

**Feature-local availability.** Like Catalog and Collection, Decks gates itself and leaves `/health/ready` alone. Deck reads and writes require the database marker to match, the `decks` row to name v1, and the `catalog` row to name the catalog version the running code expects. Otherwise every `/app-api/decks/**` operation and every published contract answers the deck-unavailable outcome: `503` `urn:grimoire:problem:decks-unavailable` with `decksState` `absent` or `incompatible` on the browser transport, and an unavailable result in process. Catalog readiness (a completed import) does not gate deck CRUD: decks and the workspace still render, and an import preview reports `catalog_not_synced` (Decision 6).

### 4. Feature structure and contracts

`Features/Decks` contains `Contracts/`, `Internal/Persistence`, `Internal/Import/Parsing`, `Internal/Import/Preview`, `Internal/Construction`, `Internal/Validation`, `Internal/Banlists` (the reader only), `Internal/Reporting`, and `Internal/Http`, as the architecture test already registers.

**Consumed contracts:**

| Contract | Owner | Purpose |
| --- | --- | --- |
| current user, `AuthenticatedUser` policy | Accounts | owner identity |
| `ICatalogReadiness` | Catalog (exists) | `GeneralReady` gates import resolution; `CommanderReady` feeds Commander validation |
| `ICatalogImportResolver` | Catalog (new, this change) | batched exact resolution of parsed rows: name, face name, and complete print hint, nonspecial cards only, with candidates and warnings. Its apply overload takes `FOR KEY SHARE` on given Oracle card and print rows on the caller's transaction (Decision 5) |
| `ICatalogDeckCards` | Catalog (new, this change) | for a set of Oracle card and print identifiers: one card-facts record per Oracle card whose members mirror `CatalogCardFacts` member for member, plus display presentation (image links, set and collector number), the featured print, and each requested print with its USD price anchor. Legalities are withheld (an empty map) for a card the catalog data has not caught up with |
| `ICollectionOwnedCopyCounts` | Collection (exists) | owned copy counts per Oracle card |

The two Catalog contracts live in new files only: `Features/Catalog/Contracts/DeckCatalog*.cs` (frozen by the orchestrator in task 3.1) and `Features/Catalog/Internal/DeckSupport/**` (lane K). The orchestrator adds their registration line to `CatalogModule.cs`. Decks never queries catalog or collection tables.

**Published contracts** (frozen in task 3.1): `IDeckConstructionReader` (owner-scoped constructions with their content fingerprint, and the caller's Commander deck summaries), `IDeckCommanderValidation` (the Commander validation report in a default and an explicit-input form), and `IDeckCommanderBanlistReader` (the latest completed snapshot with its entries). Playtesting consumes all three and never reads `DecksDbContext`. One lane implements each: lane P the banlist reader (with persistence), lane C the explicit-input validation, and lane S the construction reader and the default validation form, which loads its inputs and calls lane C's code.

**Playtesting handoff** (revision of 2026-11-21, reviewed in task 1.6; unchanged except names):

| # | Item | Detail |
| --- | --- | --- |
| 1 | construction reader fields | per owned deck: identifier, name, format, `inserted_at`, and `updated_at` at second precision, and the content fingerprint; per entry: identifier, section, Oracle card identifier, exact print identifier or none, and quantity; per commander: identifier, position, role, designation identifier, Oracle card identifier, exact print identifier or none, and `inserted_at`. These are the fields the playtester hashes and sorts on; the Oracle name comes from `ICatalogDeckCards` |
| 2 | Commander deck summaries | the caller's Commander-format decks (identifier, name, format, `inserted_at`, `updated_at`), ordered by PostgreSQL `lower(name)` then `inserted_at`, both ascending; Playtesting drops the active deck itself |
| 3 | `IDeckCommanderBanlistReader` | the latest completed snapshot for a format (identifier, format, source kind, URI, version, SHA-256, effective date, status, ingestion time, both counts) with its entries (Oracle card identifier, source and normalized name, restriction kind, condition text, category, resolution status, notes) ordered by `normalized_name` then `source_name` |
| 4 | explicit-input validation | `IDeckCommanderValidation` gains a form taking a construction from item 1, its `CatalogCardFacts`, an optional banlist snapshot from item 3, and the Commander-ready flag, reading nothing. Playtest readiness validates with no snapshot and adds ban blockers itself; the default form would double the ban errors and could see another snapshot or flag than the session bundle |
| 5 | Playtest link | a Commander deck's workspace shows a "Playtest" `RouterLink` to the path `/decks/{id}/playtest`, only once that path resolves to a registered route (Decision 12) |
| 6 | fact-check exception | Decision 3's exception for the rules shape step at `MigrationStepOrder.RulesShape` |

**Card snapshots for validation** (commander eligibility, Basic Land, color identity, legalities) come from `Grimoire.GameRules`: `Internal/Validation` maps each `ICatalogDeckCards` facts record one to one onto `CatalogCardFacts` and normalizes it with `CardSnapshotNormalizer`. Because the Catalog record is derived from the library record, the mapping is total, and a mapping test fails when the library record gains a member Catalog does not supply.

**Legality the catalog has not caught up with** (revision of 2026-11-24, after `flag-stale-catalog-legality` archived). Scryfall publishes `not_legal` in every format for a card until its release, and the stored legalities keep that placeholder until a catalog refresh brings newer data. The card page already hides legality in that case. Decks would otherwise count such a card as `not_legal` in the report and fail Commander validation with a legality error. `ICatalogDeckCards` therefore supplies an empty legality map for a card in the two cases the card page hides (`legalityState` in `src/frontend/src/features/catalog/prints.ts`):

- **Release pending:** no gameplay print (base or variation; `SpecialPrintProductRule` excludes special prints) is released by `ReleaseStatusProductRule`.
- **Refresh pending:** the catalog data date (catalog-management "Catalog Data Date") is known, and the earliest stored `released_at` among released gameplay prints that have one is on or after the data date's UTC day. A released print with no stored `released_at` is skipped, as the page skips it.

Otherwise the facts carry the stored legalities, including when the date is unknown.

- **Read.** Lane K reads the data date first, the way `CatalogReadService` does (`CatalogImportAuditReads.LatestSuccessful`, through `CatalogFreshness.Utc`), then the facts and release inputs, all in one read-only `REPEATABLE READ` transaction, so an import finishing between the reads cannot pair old legalities with a newer date.
- **Bounded.** Most deck cards settle with one row each: per requested Oracle card, one `LATERAL` row for a print whose stored `released_at` is on or before today and, with a known date, also before the data date's UTC day, and whose columns do not mark it possibly special (set type `memorabilia` or `art_series`, layout `art_series` or `token`, or a set name containing "art series"). That one print is confirmed with the full rule in C#, and the card keeps its stored legalities. Only cards with no such print, or whose candidate the full rule rejects, load their prints (with the payload fields the rules read) and take the full decision in C#. A basic land with hundreds of prints therefore reads one row. A test bounds the rows read for a fixture card with many prints.
- **Pure decision.** The full decision is one pure function in `Features/Catalog/Internal/DeckSupport/**` with unit tests. The calculator, `DeckCardFacts`, and lane C's validation code do not change: an empty map already reports `unavailable` and produces the `commander_legality_unavailable` warning (main spec "Commander legality is validated").
- **Why withhold in Catalog, not in Decks.** One rule covers the report, both validation forms when their facts come from `ICatalogDeckCards`, and Playtesting's readiness (its Decision 8 builds `CatalogCardFacts` from these facts), and Decks gains no catalog date or print-date inputs. The browser shows the `Unavailable` legality row as it does for any card without a legality for the format; the deck UI adds no notice.
- **Not here.** Collection pages show no legality. Playtesting's `ICatalogCommanderLegalCards` selects cards by stored Commander legality for a catalog-wide coverage report and is unchanged (cross-change note below).

### 5. Construction CRUD and serialization

- **Lock first.** Every construction mutation opens a `READ COMMITTED` transaction, runs `SELECT … FROM decks WHERE id = @id AND user_id = @user FOR UPDATE`, answers `deck-not-found` when that returns nothing, and only then reads or writes children. This per-deck lock covers manual mutations too and closes `deck-cross-table-concurrency`.
- **Entries:** an add-or-update replaces the quantity of the key (section, Oracle card, exact print) through the matching partial-index `ON CONFLICT`, and requires a positive quantity. A quantity change to zero through `PATCH /entries/{id}` removes the entry. Adding an Oracle card designated as a commander in that deck is a `400` on `oracleCardId`.
- **Commanders:** designate appends at the next position (max plus one, or zero), creates a new designation identity, and deletes every normal entry for that Oracle card in the same transaction. A duplicate is a `400`. Removal never creates an entry.
- **Metadata:** name trimmed and at most 120 characters, format one of the thirteen tokens with `commander` as default, notes trimmed and at most 1,000 characters. Lengths count grapheme clusters (`StringInfo` text elements), not UTF-16 code units.
- **Manual entry identity:** `PUT /entries` with an exact print whose Oracle card differs from `oracleCardId` is a `400` on `catalogPrintId`, because the browser contract accepts client identifiers.
- **Timestamps:** `decks.updated_at` changes only on metadata updates, so list order follows metadata edits. Every `inserted_at` and `updated_at` written to the three deck tables comes from the injected `TimeProvider`, truncated to whole seconds in .NET before writing, because the `timestamp(0)` columns would round. `updated_at` is a published reader field and a playtest fingerprint input.
- **Fingerprint:** SHA-256 over a canonical UTF-8 text of the sorted entry tuples and the sorted commander tuples, both named in the spec.
- **Lock order against catalog replacement.** A catalog replacement locks an Oracle card row to delete it and then cascades into `deck_entries` and `deck_commanders`; a deck mutation that deletes child rows and then inserts rows referencing Oracle cards takes the opposite order. Every construction mutation that writes a row referencing a catalog row (entry add or update, commander designation, import apply, create-with-import) therefore locks:
  1. the deck row, `FOR UPDATE`;
  2. through the resolver's apply overload, on the mutation's own transaction, `FOR KEY SHARE` on every Oracle card and print row the mutation will reference or the deck's current entries and commanders reference, in ascending identifier order; a referenced row that no longer exists answers stale (apply) or `409` `deck-conflict` (manual mutation). A manual mutation may look its card and print up before the transaction opens, but applies that result only when it validates values, after the deck lock has confirmed ownership, so `deck-not-found` and `deck-item-not-found` still come first;
  3. then the deletes, then the inserts and updates.

  This narrows the cycle but cannot remove it, because the replacement deletes Oracle cards in its own order. A quantity change, an entry or commander removal, a metadata update, and a deck deletion write no catalog reference column, so they take only the deck lock; PostgreSQL takes no parent-row lock for an update that leaves foreign-key columns unchanged.
- **Deadlock retry.** A `40P01` in a construction mutation rolls back and retries the whole mutation once in a new transaction, from step 1 and, for an apply, with a full preview rebuild. A second `40P01` writes nothing and answers `409`: `deck-import-stale` for apply and create-with-import, and `deck-conflict` for a manual mutation, matching collection's `409` collection-conflict. If the replacement is the victim instead, the catalog import fails and the operator reruns it.

### 6. Import pipeline

**Parser** (built in Slice 2; lane N renames its helper). It takes raw bytes and implements the bullet, quantity, `x`, and name grammar, both print-hint shapes, foil and caret adornments, trailing bracketed categories, section headers and their comment prefixes, ignored metadata and sections, the blank-line reset, and CSV and DEK detection. A URL line is an ordinary `invalid_line`. Its rules:

- **Bytes first.** The 128,000-byte limit is checked on the raw input before anything else (`input_too_large`), then the bytes are decoded strictly; invalid UTF-8 yields the `invalid_encoding` issue ("Deck import text must be UTF-8.") as an incomplete preview with a null `sourceText`, never a transport failure.
- **BOM per line.** A leading U+FEFF is stripped from each line before trimming.
- **Line count.** Lines split on `\n` keeping empties, so 1,000 lines plus a trailing newline is 1,001 and yields `too_many_lines`.
- **ASCII classes.** In the card-line patterns `\d` and `\s` match ASCII only; NBSP and full-width digits do not match.
- **DEK sniffing** lowercases the first 2,000 grapheme clusters.
- **Unbounded quantities.** Quantities are `BigInteger`; the parser never raises a quantity issue. The bound is checked in preview assembly.
- **`set_without_collector`** is a parser warning on the row.

**Resolution.** `ICatalogImportResolver` resolves all rows of a preview with set-based queries (one for complete print hints, one for names and face names), then decides per row in memory:

- **Two name normalizations.** The SQL name path compares `regexp_replace(lower(name), '\s+', ' ', 'g')` of the Oracle name and of each face name with the import name. The in-memory normalization trims, lowercases, rewrites ` / ` or ` // ` with surrounding whitespace to ` // `, and collapses ASCII whitespace; it normalizes the import name for both paths and checks hint candidates' Oracle and face names.
- **Two special predicates.** The print-hint path rejects special prints (special set types, art-series layout or set name, and special layouts missing gameplay metadata). The name path excludes Oracle cards whose payload `layout` is `art_series` or whose `set_type` is `art_series` or `memorabilia`.
- **Candidates** are ordered by Oracle name, then identifier.
- **Print choice.** Among a hint's prints for the one matching Oracle card, the chosen print sorts by set code, the natural-sort key of the collector number (digit runs as integers, other runs as text), then identifier. More than one matching print adds `multiple_prints_same_oracle` to the resolved row's warnings only.
- **Hint matching** compares `upper(set_code)` and `lower(collector_number)`.
- **Gate.** When `ICatalogReadiness.GeneralReady` is false, or the catalog state is not `available`, resolution yields `catalog_not_synced` and no resolved row. Commander readiness never gates an import.

**Preview.** No deck lock; one read-only `REPEATABLE READ` transaction, so the deck read, its fingerprint, and resolution see one snapshot. After the owner check, issues are assembled in this order:

- the empty-import issue when present (it is prepended), then parser issues, row-warning issues from the parser's row warnings, resolution issues, `quantity_too_large` issues, and the integrity issues;
- **quantity bound:** after resolution, resolved entry rows are grouped as the mode will group them, and one `quantity_too_large` error per offending key is emitted when a row quantity, a grouped quantity, or, in `merge_add`, the sum with the existing entry exceeds 2,147,483,647, on the key's first contributing line. Commander rows store no quantity and are ignored;
- **any parse error skips resolution**, so the preview has no resolved rows;
- **no parsed rows:** each parse error appears once;
- **two integrity issues:** `commander_import_not_supported` (a commander row in a non-Commander deck) and `commander_entry_duplicate` (an Oracle card in the union of current and imported entries that is also in the union of current and imported commanders, in every mode). Each is prepended, so `commander_entry_duplicate` precedes `commander_import_not_supported`, and `empty_import`, added only when there are no rows and no error, comes first. The union check keeps cross-store replacement unsupported;
- `multiple_prints_same_oracle` stays on the resolved row;
- **completeness** is at least one resolved row and no error issue. Touched sections and duplicate identifiers are returned sorted.

The response carries every field the spec lists, including both fingerprints and the decoded source text.

- **Paste:** `POST /app-api/decks/{id}/import/preview` with JSON `{mode, text}`; the text's UTF-8 bytes go to the parser.
- **File:** `POST /app-api/decks/{id}/import/preview-file`, multipart with `mode` and exactly one `file`; its raw bytes go to the parser.
  - **Extension:** accepted only when the case-folded extension is `.txt`, `.dec`, `.deck`, or `.list`, where a name that is only an extension (`.txt`) has none. A rejected name is a `400` on `file` with "Upload a .txt, .dec, .deck, or .list deck-list file."
  - **Count:** zero `file` parts is a `400` on `file` with "Choose a .txt, .dec, .deck, or .list deck-list file."; two or more is a `400` on `file` with "Upload one deck-list file at a time."
  - **Encoding:** invalid UTF-8 previews incomplete with `invalid_encoding` and a null `sourceText`.

**Apply** (`POST /app-api/decks/{id}/import/apply`, JSON `{mode, text, deckFingerprint, previewFingerprint}`), in a `READ COMMITTED` transaction: lock the deck, compare the deck fingerprint, rebuild the preview from `text` and `mode`, compare the preview fingerprint, require completeness, take the Decision 5 catalog locks, then run the mode:

- **`merge_add`:** grouped rows add quantities to matching keys or insert; commanders not already designated append in order.
- **`replace_touched_sections`:** delete and recreate only entry sections that have resolved rows; replace the commander list only when resolved commander rows exist.
- **`replace_all`:** delete all entries and commanders and insert the grouped import.

A `23503` (a catalog row removed after resolution) rolls back and answers stale; a `40P01` follows Decision 5. This enforces the preview token, closing `deck-unenforced-apply-token`.

**Modes.** Exactly `merge_add`, `replace_touched_sections`, or `replace_all`, required on preview and apply. Absent, unknown, or alias values are `400` on `mode`, closing `deck-unknown-mode-fallback`. Cross-store replacement stays unsupported through the union check, closing `deck-cross-store-move` by deliberate preservation.

**Create-with-import.** `POST /app-api/decks` with optional `importText`. Blank text creates only the deck. Otherwise one transaction inserts the deck, locks it, previews in `replace_all`, and applies, or rolls back and answers `422` `deck-import-incomplete` with the preview.

### 7. Banlist read access

**Owner decision (2026-11-20), reconciled by the orchestrator.** `migrate-commander-playtesting` owns the ruleset tables, the banlist writer and ingestion, and every operator command. Validation needs banlists before that change lands, so:

- **This change keeps the read side.** The deck shape creates and verifies the two banlist tables with the `mtg_banlist_entries.oracle_card_id` foreign key, the web role gets `SELECT` only until the rules shape step registers (Decision 3), and the reader is published as `IDeckCommanderBanlistReader`. Playtesting's design agrees: it leaves the banlist shape here, maps the tables in its own context for an insert-only writer, and depends on the `decks` shape row.
- **Playtesting owns everything else**, including the banlist `INSERT` grant on its step at 900, and may take the banlist shape over through its own change.
- **Reader:** latest completed snapshot for a format, ordered by effective date descending with nulls last, then `ingested_at` descending, then the snapshot identifier descending, so same-second ties have a stable order (the baseline left them unordered). No snapshot yields the baseline banlist-snapshot warning.
- **Rows.** Tests and e2e load banlist rows through fixture SQL run by the migration role (`tests/Fixtures/decks/banlists.sql`). The owner's rows arrive through the `banlists` import group (Decision 15). The ingestion scenarios of `mtg-rules-capabilities` belong to playtesting; this change proves the two undated-snapshot reader scenarios.

### 8. Deck rows across catalog replacement

A test runs the catalog import engine against a database holding deck, commander, and banlist rows that reference prints and Oracle cards the replacement removes. The spec states the outcomes: cascade for entries and commanders by Oracle card, set null for exact prints and banlist entries.

**Collision** (owner decision OD-3). When a deck has both an exact-print entry for print X and a no-print entry for the same deck, section, and Oracle card, the set-null action collides with the partial unique index. The whole import rolls back, its audit is `failed` with a bounded error naming the deck entry uniqueness constraint, and `docs/operations/operations.md` documents the recovery (remove or merge one of the two entries, then rerun the import). A test proves the failure and the unchanged rows.

### 9. Commander validation

`IDeckCommanderValidation` in two forms: the default form reads the construction, the latest completed Commander snapshot, and `CommanderReady` at call time; the explicit-input form (Decision 4, item 4) takes them from the caller and reads nothing. Both run the same checks: format, count, generic Partner pairing, 100-card size, empty sideboard, command-zone separation, eligibility and missing catalog data, singleton with the Basic Land exception, color identity and Basic Land production, Commander legality with the empty-map warning, resolved card-specific bans, the category and conditional banlist limits, and the readiness warnings, with the error and warning codes and facts of the old `commander_validation_report.ex`.

Card snapshots and capability-support warnings come from `Grimoire.GameRules`: `CapabilityBundle.Build(snapshots, "initial-capabilities-v1", includeInitialCapabilities: true, builtAt: TimeProvider.GetUtcNow())`, once per report. The report exposes only the bundle version, so `builtAt` never reaches the output. The construction checks are Decks code. No browser route exposes the report.

### 10. Workspace report

The calculator (built in Slice 2, owner decision OD-2): allocation by Oracle card in section-priority order, display print and USD price anchor, owned and missing values, unpriced counters, curve buckets, color totals, and legality counts.

- **Display print.** The entry's exact print preference when it has one, otherwise the Oracle card's featured print; the price anchor is that print's `price_usd`.
- **Allocation order.** Section priority, then `inserted_at` chronologically, then entry identifier (Decision 13 fixes the old field-by-field comparison).
- **Card facts.** The report reads cards once through `ICatalogDeckCards` and passes their facts to the calculator unchanged. That read supplies the color identity the calculator documents: an empty list for a missing key, null for JSON null or a non-array, and every element otherwise, with a non-string element kept as its raw JSON text. Validation is unaffected, because it treats null as empty and keeps only known colors. An entry or commander whose Oracle card is missing from the read (a catalog replacement between the deck read and the card read) is left out of the report totals and shown without card details; an exact print missing from the read falls back to the featured print.
- **Ownership.** Owned counts come from `ICollectionOwnedCopyCounts`. While it answers `Unavailable`, every ownership field is null on the wire and the browser shows ownership as unknown; value, curve, color, and legality still render.

### 11. Browser transport

The routes, Problem types, and status codes are in the spec's "Deck Browser Transport". Further choices:

- **Workspace shape:** `{deck, deckFingerprint, catalogState, entries, commanders, report}`. Entries and commanders carry their card presentation from `ICatalogDeckCards` and their identifiers. Every construction mutation returns it, so the TanStack Query cache is set from the response.
- **Casing:** a browser route that mirrors a public `/api/v1` resource uses the public snake_case shape, as collection does; Decks has no public API, so every field, request member, Problem extension member, and validation key is camelCase. Import issue detail keys are snake_case data tokens, like the enumerated values, and `oracle_card_ids` is one comma-joined string sorted in PostgreSQL uuid order.
- **Wire tokens:** formats, sections, roles, modes, issue severities, and issue codes are lowercase snake_case values.
- **Unavailable and conflict:** Decision 3's `503` `decks-unavailable` with `decksState`, and Decision 5's `409` `deck-conflict`.
- **Body limits:** 512 KiB on JSON and multipart deck operations, so a 128,000-byte list survives JSON escaping and the server can answer the size issue itself.
- **Catalog search for adding cards** uses the existing `/app-api/catalog/mtg/cards`. No deck-specific search endpoint.
- **Documents:** `openapi/grimoire.json` gains the deck operations; `openapi/grimoire-public.json` is unchanged, and a contract test asserts that.

### 12. Vue deck feature

- **Routes:** a lazy `decks` feature with `/decks`, `/decks/new`, `/decks/:id`, and `/decks/:id/edit`, all `requiresSession`, and a "Decks" header link.
- **Shared presentation:** `ManaSymbols.vue` and `SetBadge.vue` from `src/shared/cards/`.
- **State:** TanStack Query owns the deck list and workspace; mutations write the returned workspace into the cache. The router query owns `view` (`stacks`, `grid`, `list`) and `group` (`role`, `type`, `mana_value`, `color_identity`, `section`); an invalid value is dropped from the URL and the default applies. Both names join `allowedSearchParameters` in `src/frontend/e2e/support/fixtures.ts`. The client-held preview, the search form, and the open card menu are component-local. No new dependency.
- **Card actions:** a menu button per card with keyboard operation and focus return.
- **Playtest link:** a Commander deck's workspace shows a "Playtest" `RouterLink` to `/decks/{id}/playtest`, rendered only when `router.resolve(path)` matches a route other than the catch-all not-found, so it never leads to a not-found page; this is a route lookup, not a feature import. The journey that follows it belongs to playtesting.
- **Focus after confirm.** Cancel and Escape return focus to the opener. After a confirmed deck deletion, entry removal, or commander removal, focus moves through `useFocusRecovery` to the next row or card, else the previous one, else the list or section heading, and a polite live region announces the outcome.
- **Import panel:** paste or file, a mode selector defaulting to `merge_add`, preview rendering, Save Changes only when complete, the stale and incomplete branches by Problem `type`, and `unsavedWork` registration while a preview is pending. Changing the mode, text, or file after a preview discards it; a mode change shows "Import the selected save mode again."
- **Problem kinds.** `src/frontend/src/api/problem.ts` is a closed classifier; the orchestrator adds these kinds and URNs there and any export in `src/api/index.ts`:

  | Kind | Problem type | Payload | UI state |
  | --- | --- | --- | --- |
  | `decks-unavailable` | `urn:grimoire:problem:decks-unavailable` (`503`) | `decksState` | deck-unavailable panel on every deck route |
  | `deck-import-stale` | `…:deck-import-stale` (`409`) | none | discard the preview, keep the construction, announce "import the deck list again" |
  | `deck-conflict` | `…:deck-conflict` (`409`) | none | keep the construction, refetch the workspace, announce a retry message |
  | `deck-import-incomplete` | `…:deck-import-incomplete` (`422`) | the preview extension member | render the incomplete preview in place (import panel or new-deck form) |
  | `deck-item-not-found` | `…:deck-item-not-found` (`404`) | none | refetch the workspace and announce that the card is no longer in the deck |
  | `payload-too-large` | the existing type (`413`) | none | an input error on the paste field or file control |

  `deck-not-found` maps to the existing `not-found` kind. Classifier unit tests cover each row.
- **Budget:** a `decks` group of 122,880 bytes gzip in `check-bundle-budgets.mjs`.
- **Fixtures:** e2e uses the e2e stack's `tests/Fixtures/catalog/catalog.v1.data.sql` plus `tests/Fixtures/decks/deck-catalog.supplement.sql` (legendary creatures, partners, split and double-faced cards, art-series cards, and basic lands), loaded by the migration role. Lane K writes the supplement in wave A, because its resolution tests use it first; lane V reads it and asks the orchestrator for any addition. The orchestrator makes `src/frontend/e2e/support/stack.ts` load it after the catalog fixture (task 6.1).

### 13. Behavior Changes

Deliberate differences from the old app. Everything not listed keeps the old behavior, including create-time `replace_all`, the default `merge_add` in the panel, list ordering, `updated_at` semantics, and the unsupported cross-store move.

| Area | Before | Now |
| --- | --- | --- |
| Concurrency | table locks during apply only; manual mutations unlocked | per-deck `FOR UPDATE` in every construction mutation |
| Preview holding | server process state | client-held; apply resends the source and both fingerprints |
| Apply token | emitted, never checked | preview fingerprint enforced after rebuilding the preview |
| Legality of a new card | the stored legality was used, so Scryfall's pre-release `not_legal` placeholder counted as `not_legal` in the report and failed Commander validation, even for an unreleased card | withheld while no gameplay print is released or the catalog data predates the release (Decision 4): `unavailable` in the report and the `commander_legality_unavailable` warning, so such a card alone no longer makes a Commander deck invalid |
| Catalog change between preview and apply | apply used the held rows; a removed row failed the insert | the rebuilt preview detects it as stale; a late foreign-key violation also answers stale |
| Unknown, alias, or absent mode | normalized; unknown or absent fell back to `merge_add` | `400` on `mode` |
| Mode changed between preview and apply | `preview_mode_mismatch` with "Import the selected save mode again." | the mode is in the preview fingerprint, so apply answers `409` stale; the browser discards the held preview on a mode change and shows the same message |
| Incomplete and stale preview | incompleteness checked before staleness | deck fingerprint, then preview fingerprint, then completeness, so a preview that is both answers stale |
| Fingerprints | runtime-specific term hashes | canonical-text SHA-256, opaque |
| Resolution | one query set per row | set-based, same outcomes |
| Ambiguity candidates | unordered | Oracle name, then identifier |
| Deadlock against catalog replacement | possible; the transaction failed | fixed lock order, one bounded retry, then stale or conflict |
| Deck tables missing or mismatched | database errors | feature-local `503` `decks-unavailable`; application readiness unaffected |
| Banlist writes | ingestion callable from code | none here; playtesting owns the writer, and the web role holds only `SELECT` until its step grants `INSERT` |
| Cross-user or malformed identifier | redirect to `/decks` with a flash | in-place not-found state |
| Card context menu | right-click positioned menu | keyboard-operable menu button |
| Oversized upload | upload error | incomplete preview with the size issue; `413` only beyond 512 KiB |
| Quantity beyond `integer` | unbounded parse; the apply crashed on the column or the merge sum | same unbounded parse; preview assembly adds `quantity_too_large`, so nothing applies |
| Long internal whitespace on a card line | the backtracking engine hit its match limit (about 4,000–5,000 total whitespace characters) and reported `invalid_line`; the print-hint pattern was quadratic | a linear-time engine parses the line as a row; a unit test pins a 127,000-space line |
| Grapheme clusters across an Indic conjunct | consonant, virama, consonant formed one cluster (Unicode 17 rule GB9c) | `StringInfo` splits it in two, so the DEK window and the name and notes limits count such text slightly higher; accepted as harmless |
| Parse errors with no rows | each listed twice | each listed once |
| Manual entry print of another Oracle card | stored | `400` on `catalogPrintId` |
| Invalid UTF-8 `sourceText` | the raw bytes | null |
| Commander validation issues per card | a card on several playable rows (two mainboard entries, or a commander that is also an entry) got its color, legality, ban, and missing-data issues once per row | once per card per check |
| Commander pair error message | offered the `background` and `special` roles, which never passed | "Two commanders are supported only when both have the partner role and the generic Partner ability." |
| Commander validation issue order | the database preload order, arbitrary for large decks | entries by section, Oracle card, print, then identifier; singleton groups by name; command-zone errors by section order |
| Report allocation ties and display order | `inserted_at` compared field by field (day, hour, microsecond, minute, month, second, year), not chronologically, for both allocation and the report's entry order | chronological `inserted_at`, then entry identifier, for both, so same-card entries list in the order they fill |
| Deck simulation read model | existed without a caller | not built |

### 14. Diagnostics

Block 1800–1899, already reserved in `DiagnosticEvents.Decks.cs`: 1800–1819 persistence, shape, and availability; 1820–1849 construction, including deadlock retries; 1850–1879 import; 1880–1899 unused. Fields and redaction are in the spec. Request logs keep the route-template-only rule, so deck names and identifiers never appear.

**Ownership.** `DiagnosticEvents.Decks.cs` is a shared file. The orchestrator freezes every event's ID and `LoggerMessage` signature there in task 3.1, carrying only the spec's allowed fields as fixed tokens, counts, and elapsed time. Lanes call the frozen methods and never edit the file:

| IDs | Events | Emitted by |
| --- | --- | --- |
| 1800–1803 | shape created, verified, refused (object class and expected version), ownership refused | lane P, `DeckShapeStep` |
| 1804 | deck feature unavailable (state and object class) | lane P, the availability gate |
| 1820–1824 | deck created, updated, deleted; entry changed; commander changed | lane S, construction services |
| 1825 | construction deadlock retried (outcome) | lane S |
| 1850–1853 | import previewed (mode, completeness, row count, issue counts by severity); applied (mode, mutation counts); rejected as stale (which fingerprint); rejected as incomplete | lane S, preview and apply |

Lanes P and S test that their events fire with the expected fields; lane P's shape tests also assert that no row data or credentials appear. Lane T owns the redaction suite: it drives every construction, import, and unavailable event through the browser transport with sentinel source text, file names, deck names, notes, and card names, and asserts no sentinel appears.

### 15. One-time data import

The import tool (`establish-canonical-app` Decision 4) imports one table group per run, each once, after its parents are verified. This change owns two groups and their map entries in `tools/data-import/tables.json`:

| Group | App tables (foreign-key order) | Parents | Source tables | Missing-parent rows |
| --- | --- | --- | --- | --- |
| `decks` | `decks`, `deck_entries`, `deck_commanders` | `identity`, `catalog` | same names | missing from the source copy: refuse; missing from the destination: the shape's delete actions, reported (see "Tool changes") |
| `banlists` | `mtg_banlist_snapshots`, `mtg_banlist_entries` | `catalog` | same names | missing from the source copy: refuse; missing from the destination: the shape's delete actions, reported (see "Tool changes") |

- **Columns.** Every source column is copied unchanged under its own name; no column is dropped. A column the tool finds that the map does not list refuses the run, per the tool's completeness rule, and is fixed forward in the map or the manifest.
- **Shape check.** Both groups require the `decks` shape row at version 1, plus the parents' shape rows.
- **One manifest, two groups.** Both groups name the same shape (`{"from": "shape_versions", "name": "decks", "version": "v1"}`) and so the same manifest, `DeckShape.v1.json`. The tool's table-map tests change from one manifest per group to one manifest per shape: each manifest lists the groups that name it, the groups' tables are disjoint, their union equals the manifest's tables, and the key, reference, and column checks run per group against that manifest.
- **Digests.** The tool's standard per-table row count and content digest over the copied columns, in primary-key order; no group-specific check beyond that.
- **Keys.** All five tables use UUID primary keys, so no sequence needs advancing.
- **Pending until then.** Until task 7.1, the tool's map lists the three deck tables as pending for this change and the two banlist tables as pending in playtesting's `rules` group; task 7.1 replaces both with mapped entries, once task 1.8 has recorded playtesting's agreement.
- **Ruleset tables** are not here; they stay in `migrate-commander-playtesting`'s `rules` group (cross-change note, Decision 1).
- **Tool lifetime.** The last import-owning change to archive, once the owner has imported or skipped every group, deletes `tools/data-import/`, removes the "One-Time Data Import" requirement, and removes or rewrites the tool's other references (umbrella Decision 5). This change archives before `migrate-commander-playtesting`, so it never does; task 7.4 records that.

**Tool changes (lane I owns all of `tools/data-import/**`: `lib/`, the tests, `testing/`, `README.md`, and `tables.json`).** As built, the tool cannot import a later group from the owner's run (Context). The `establish-canonical-app` task 6.3 run ends with `cleanup`, which marks the run cleaned, and from then on `restore-test` and `import` refuse it. Lane I changes it as follows, as group-agnostic tool behavior driven by each cross-group reference's declared action in `tables.json`, not deck-specific code, because `migrate-analytics`' `analytics` group uses both the cleaned-run restore and the destination delete actions (its `user_id` references declare `cascade`) and its lane I waits for this commit:

- **Restore a cleaned run again.** `restore-test --run <stamp> --destination <app|validate>` on a cleaned run checks the kept `source.dump` against its recorded SHA-256, restores it into a fresh labelled scratch container and volume, compares the counts with the backup's, and records the new restore on the run. `--destination` is required in this case and names the database whose imported groups decide the rule (today `lib/args.mjs` allows `--destination` only with `--rehearsal`; lane I allows it here too). The restore is accepted only while the run has a mapped group not yet imported into that destination's marker, and that marker already holds the run's other groups. `import` then reads from the new copy, and `cleanup` removes it as before. A rehearsal run keeps its `--rehearsal` rules (the test password is set again on the new copy, and only `grimoire-validate` accepts it).
- **Still one backup per database.** The `chooseRun` rule stays: every group in one database comes from the one run that imported its first group. The owner's deck and banlist rows therefore come from the same instant as identity, catalog, and collection, and the stopped source is never backed up a second time.
- **Missing parents in the source copy** still refuse, as for every group: a row whose parent is missing from the restored copy means a broken source.
- **Missing parents in the destination are expected.** The owner's `identity`, `catalog`, and `collection` groups were imported on 2026-11-24, and every catalog refresh since then can remove Oracle cards and prints. The existing `omit` rule cannot handle this: it filters only rows whose parent is missing from the source copy, both in the copy (`copyOutSql`) and in verify's source digest (`presentParentsFilter`). So the import applies the shape's own delete actions to those rows, and the result equals what a catalog refresh would have done to rows already in the app:

  | Reference missing in the destination | Adjustment |
  | --- | --- |
  | `decks.user_id` (user gone) | drop the deck, and with it its entries and commanders |
  | `deck_entries.oracle_card_id`, `deck_commanders.oracle_card_id` (Oracle card gone) | drop the row |
  | `deck_entries.catalog_print_id`, `deck_commanders.catalog_print_id` (print gone) | set the column to null |
  | `mtg_banlist_entries.oracle_card_id` (Oracle card gone) | set the column to null |

  Each cross-group reference in `tables.json` declares its delete action (`cascade` or `set null`), and a table-map test proves it equals the manifest's. Inside the import transaction the tool copies the group into temporary staging tables, applies the adjustments in foreign-key order (drops cascade to staged children), inserts the staged rows into the app tables, and records the adjustment in the run's import report: per table, the number of rows dropped and nulled and their primary keys, never other row data. The log shows the counts. `verify` applies the same recorded adjustment to the source side of its digest (it leaves out the dropped keys and nulls the adjusted columns for the listed keys), so both sides digest the same adjusted rows and the counts match.
- **The one adjustment that cannot apply.** Nulling an entry's print can collide with the partial unique index on `(deck_id, section, oracle_card_id) WHERE catalog_print_id IS NULL` when the deck also has a no-print entry for that card. A catalog refresh fails on the same rows (Decision 8, OD-3). The import then refuses with a report naming the deck identifier and the constraint, and stops for the owner. The test suite and rehearsal prove that this refusal changes nothing.
- **Unchanged:** `group_not_empty` still refuses a group whose tables hold any row, so the import must run before the owner creates a deck in the app (`decks`) or ingests a banlist (`banlists`).
- **Tests and docs.** `node --test tools/data-import/` gains cases for each point above and the two new groups. `table-map.test.mjs` gains the one-manifest-per-shape rule. `README.md` gains both groups in its Table Groups table, drops them from the Pending bullet, and documents the later-group run (restore the kept run again, then import, verify, spot-check, and clean up).

**When the owner's run happens.** Task 7.3 runs right after persistence lands (lane P, task 4.2) and the tool changes and rehearsal pass (tasks 7.1 and 7.2), and before the deck UI reaches the owner. Task 6.1, which registers the deck routes and header link on `main`, waits for task 7.3 or the owner's explicit skip of both groups. A group is imported or skipped before this change archives, never deferred past it; once the deck UI is on `main`, a deck created in the app first would make the `decks` group refuse.

### 16. Evidence

| Evidence | Pass condition |
| --- | --- |
| Parser | the existing unit tests (every baseline grammar scenario and every old `deck_import_test.exs` and `decks_test.exs` grammar case) pass, and `DeckImportCorpusTests` parses every file under `tests/Fixtures/decks/import-corpus/**` and matches `tests/Fixtures/decks/import-corpus.expected.json`. Lane N creates that file from the parser's current output, which on 2026-11-23 agreed with the old parser on all 196 files; from then on it is an app-owned expectation that changes only in a reviewed commit |
| Resolution | integration tests on the e2e catalog fixture plus the deck supplement: Oracle names, face names, split and double-faced names with `/` and `//` spacing variants, case and whitespace variants, ambiguous names with ordered candidates, art-series and memorabilia cards on both paths, a hint whose name disagrees, collector-number case, duplicate prints of one Oracle card, an unresolved name, the general-readiness gate, and a 1,000-row list with a bounded query count whose outcomes equal resolving each row alone |
| Preview and apply | table-driven integration tests porting the old import and apply cases: each starting construction, import text, and mode in all three modes, with commanders, exact prints, duplicates, an empty header, the cross-store rejection, and a Commander header on a non-Commander deck, run through both `/import/preview` and `/import/preview-file` and applied through `/import/apply`, asserting previews and resulting constructions |
| Validation | lane C unit tests port every old `decks_test.exs` validation case and every baseline validation scenario on explicit inputs, each arranging its own banlist and readiness state (no snapshot, a completed snapshot, a full selection, a partial selection), capability warnings included; lane S integration tests prove the default form reads the latest snapshot and `CommanderReady` |
| Report | the existing calculator tests plus the allocation tie-break test, and an integration test with collection copies (including another user's) and the `Unavailable` path |
| Withheld legality | lane K unit tests of the decision (data date one day before, on, and one day after the earliest release; a recent reprint of an older card; no released gameplay print, with a known and an unknown date; special, unreleased, and undated prints skipped; a data date later than today) and integration tests that `ICatalogDeckCards` returns an empty map for a fixture card released on or after the latest completed import's source time, keeps a basic land's stored map while reading one row for it, and reads the date before the facts. Tests set the import's source time per test, as the migration role, and restore it afterwards; it never goes into `deck-catalog.supplement.sql`, which the browser suite loads; a lane R report test and a lane S default-validation test for "Deck Legality Waits For Current Catalog Data" |
| Concurrency | multi-connection PostgreSQL 16 tests with a test-only fault-point seam: each serialization scenario, plus apply against commander add, deck delete, and metadata update, create-with-import against a parallel list read, and apply against a replacement-shaped Oracle card delete (one retry; a second deadlock answers stale). Each asserts the final construction, fingerprints, and that no partial apply was ever visible |
| Catalog replacement | Decision 8's three cases on the catalog import engine |
| Shape | create on a clean database, verify on a second run with rows, every refusal class, ownership, order after 750, grants (banlist `SELECT` only), and facts, including both sides of the Playtesting exception |
| Availability | a missing or mismatched `decks` or `catalog` row answers `503` `decks-unavailable` on every operation and contract while `/health/ready` is unchanged |
| Banlist reader | the two `mtg-rules-capabilities` undated-snapshot scenarios, the no-snapshot warning, and the reader assertions of the old `banlists_test.exs`, on `banlists.sql` rows |
| Contracts | both OpenAPI documents and `schema.ts` without drift; every operation, field, status, and Problem type; the public document unchanged |
| Accessibility | matrix rows at 390 and 1440 pixels in the matrix's three color schemes: list empty and results; new and edit forms with field errors; incomplete create-time preview; workspace loading, each view mode, empty construction, not-found, deck-unavailable, unexpected error, catalog-unavailable search, search results, open card menu; import preview complete and incomplete; stale and conflict announcements; delete confirmation and the focused fallback |
| Journeys | the 19 non-playtest cases of the old `deck_live_test.exs`, as Vitest or Playwright tests, plus: create with complete and with incomplete import text corrected in place; mode change after preview; stale save; cross-user not-found with two users; URL view state with an invalid `view` dropped; a keyboard-only journey that creates a deck, adds a card, uses a card menu, previews and saves an import, and deletes the deck, asserting focus after each step |
| Performance | `scripts/perf/decks/perf.mjs` against `grimoire-validate` (`http://localhost:4110`), app and database limited to 2 CPUs and 2 GiB, concurrency 1, five warmups, three repetitions of 20 requests: workspace read of a 100-entry Commander deck p95 ≤ 300 ms; preview of a 100-line list ≤ 500 ms; preview of a 1,000-line list ≤ 2,000 ms; `replace_all` apply of a 100-line list ≤ 750 ms; entry change ≤ 200 ms. Every repetition meets its budget; a miss stops for the owner |
| Import | the tool's tests pass with both groups mapped, the shared-manifest rule, the cleaned-run restore, each destination adjustment, and the collision refusal; a rehearsal into `grimoire-validate` imports `identity` and `catalog`, runs `cleanup`, restores the cleaned run again, deletes from the destination catalog a referenced print, a referenced Oracle card, and a banlist-referenced Oracle card, imports `decks` and `banlists`, reports each adjusted and dropped row, and passes `verify` with matching counts and digests |

### 17. Validation and acceptance gates

| Gate | Pass condition |
| --- | --- |
| Spec | strict validation of every active change and main spec, `pnpm run check:openspec`, `--deltas-only` inspection, the task 9.1 rebase, and an archive rehearsal in a throwaway worktree |
| Scenario map | every added and modified requirement and scenario of the four capabilities, every baseline `deck-management-and-import` scenario, the two undated-snapshot reader scenarios of `mtg-rules-capabilities` "Versioned Rules And Banlist Provenance Without Verbatim Redistribution", and `public-api` "Enumerate the public REST operations" name a passing test |
| Known gaps | each of the four baseline known gaps names its closing test |
| Evidence | every Decision 16 row passes |
| Naming | `pnpm check:naming` passes with this change's exemption removed (task 9.2) |
| Full | `pnpm validate` |
| Review | independent plan review of the re-scope (task 1.7), implementation review per lane, and a broad review before archive, each until no material feedback remains |

### 18. Slices, lanes, and ownership

The orchestrator owns this change's artifacts, the task ledger, every shared file (Decision 2), integration, and every commit. Each lane works in its own worktree, writes only its listed paths, and is committed on its own as soon as it passes review and its checks ("integrate early and often"). Only the orchestrator runs `pnpm validate`, the stack, or the import tool, and nothing touches the `grimoire-app` project's data except the owner-approved import run.

**Slice 3, freeze (orchestrator, one commit).** The `Grimoire.Server` project reference to `Grimoire.GameRules` and the `Dockerfile` restore and copy lines; `MigrationStepOrder.DeckShape = 800` (and `RulesShape = 900` if absent); the `PrivilegeFactsFor` default member on `IMigrationStep` and the runner call that passes it the registered orders (Decision 3); every deck event's ID and signature in `DiagnosticEvents.Decks.cs` (Decision 14); the published Decks contracts and records in `Features/Decks/Contracts/**`; the Catalog contract interfaces and records in `Features/Catalog/Contracts/DeckCatalog*.cs`. It compiles and changes no behavior.

**Slice 4, wave A (four lanes in parallel, after Slice 3):**

| Lane | Owns | Done when |
| --- | --- | --- |
| N, cleanup | the existing parser files `Features/Decks/Internal/Import/Parsing/**`; the existing calculator files `Internal/Reporting/DeckReport.cs`, `DeckReportCalculator.cs`, and `DeckReportInputs.cs`; `Internal/Construction/DeckSection.cs`; the existing tests `tests/Grimoire.Server.IntegrationTests/Decks/DeckImportCorpus.cs`, `DeckImportTextParserTests.cs`, `DeckImportParityRunnerTests.cs` (deleted), and `Decks/Reporting/DeckReportCalculatorTests.cs`; the new `Decks/DeckImportCorpusTests.cs`; `tests/Fixtures/decks/import-corpus/**` and the new `import-corpus.expected.json`; deletion of `scripts/target/deck-parity/**` | no banned term in its paths, corpus and parser tests pass, allocation tie-break fixed in the calculator with a unit test |
| P, persistence | `Features/Decks/Internal/Persistence/**`, `Internal/Banlists/**` (the `IDeckCommanderBanlistReader` implementation), `tests/Fixtures/decks/banlists.sql`, `tests/Grimoire.Server.IntegrationTests/Decks/{Persistence,Banlists}/**` | Decision 16's shape, availability, and banlist reader rows pass; its Decision 14 events fire |
| K, Catalog contracts | `Features/Catalog/Internal/DeckSupport/**`, `tests/Grimoire.Server.IntegrationTests/Catalog/DeckSupport/**`, `tests/Fixtures/decks/deck-catalog.supplement.sql` | Decision 16's resolution row passes; card facts cover every `CatalogCardFacts` member; the apply overload's ordered `FOR KEY SHARE` is tested |
| C, Commander validation | `Features/Decks/Internal/Validation/**`, `tests/Grimoire.Server.IntegrationTests/Decks/Validation/**` | Decision 16's validation row passes on explicit inputs, including the mapping test |

The orchestrator wires each lane on merge: registrations in `DecksModule.cs` and `CatalogModule.cs`, architecture-test updates, and the lane's naming-exemption paths (Decision 2).

**Slice 5, wave B (after all four wave A lanes are committed).** Lanes S, R, and T build on N's renamed parser and fixed calculator, P's context, K's contracts, and C's validation, so the wave waits for all four. First the orchestrator freezes the internal service interfaces (construction, import, workspace, report) and the workspace records in their areas. Lane I (Slice 7) runs beside this wave.

| Lane | Owns | Done when |
| --- | --- | --- |
| S, services | `Features/Decks/Internal/Construction/**` except `DeckSection.cs`, `Internal/Import/Preview/**` (both except the files frozen in task 5.1, which the orchestrator owns), the `IDeckConstructionReader` implementation and the default `IDeckCommanderValidation` form (which loads its inputs and calls lane C's code), `tests/Grimoire.Server.IntegrationTests/Decks/{Construction,Import,Concurrency}/**` | Decision 16's preview and apply and concurrency rows, the construction reader tests, and the default-validation tests pass; its Decision 14 events fire |
| R, report | the new `Features/Decks/Internal/Reporting/DeckReportService.cs` only, and the new `tests/Grimoire.Server.IntegrationTests/Decks/Reporting/DeckReportServiceTests.cs`; the calculator files and their unit tests stay lane N's and are read-only here | Decision 16's report row passes in integration |
| T, transport | `Features/Decks/Internal/Http/**`, `tests/Grimoire.Server.IntegrationTests/Decks/Http/**` | endpoint, Problem, upload-outcome, metadata-limit, bearer-refusal, and the Decision 14 redaction tests pass against the frozen interfaces; full contract tests pass after S merges |
| X, catalog replacement | `tests/Grimoire.Server.IntegrationTests/Decks/CatalogReplacement/**` | Decision 16's catalog replacement row passes |

The orchestrator regenerates both OpenAPI documents and `schema.ts` after T merges.

**Slice 6, wave C (after Slice 5 merges; the route registration also after task 7.3 or the owner's skip of both groups).** Lanes V and F may start building once Slice 5 merges. The orchestrator's route commit puts the deck UI on `main`, so it waits for the owner's import run (Decision 15). In that commit it registers the four routes with a placeholder lazy view, the header link, and the `decks` budget group (the budget script throws on a group with no lazy entry). It also adds the Problem kinds to `problem.ts` and `index.ts`, adds `view` and `group` to the e2e search-parameter allowlist, and makes `src/frontend/e2e/support/stack.ts` load the deck supplement. It adds the `scripts/perf/decks/**` tests to `test:scripts` when F lands.

| Lane | Owns | Done when |
| --- | --- | --- |
| V, Vue | `src/frontend/src/features/decks/**`, `src/frontend/src/api/decks.ts` and its test, `src/frontend/e2e/decks-*.e2e.ts`, the deck rows of `src/frontend/e2e/accessibility-matrix.e2e.ts` | Vitest for each state and branch, the accessibility rows, and the journeys pass |
| F, performance | `scripts/perf/decks/**` | the client's `node:test` cases pass; the orchestrator runs the budgets |

**Slice 7, import groups (lane I, after lane P is committed and the `establish-canonical-app` task 6.3 commit lands; beside wave B).** Lane I owns all of `tools/data-import/**` and makes the Decision 15 tool changes and map entries. The orchestrator then rehearses (task 7.2), and the owner runs the import (task 7.3) before the deck UI reaches `main`.

**Slice 8, evidence and documentation (orchestrator).** Documentation, the performance run, the full gate, and the broad review.

**Slice 9, archive (orchestrator).** The rebase, the naming exemption and format files, the scenario map, and archive with normal sync.

## Orchestrator Decisions

Each is decided here with its reason; none needs the owner.

| ID | Decision | Reason |
| --- | --- | --- |
| D-1 | ADDED canonical requirements, two MODIFIED baseline requirements, the MODIFIED budget, and an archive-time context-count delta | the synced main spec must hold one rule per behavior and no migration framing |
| D-2 | one `decks` shape covering the deck and banlist tables, order 800 | validation must read banlists before playtesting exists, the banlist foreign key is handed here, and 800 follows collection's 750 |
| D-3 | keep the old column names and types; no additions | nothing needs a new column, and the import copies every column unchanged |
| D-4 | per-deck `FOR UPDATE` in every construction mutation | closes the concurrency gap without blocking other decks |
| D-5 | client-held preview with resend and two fingerprints | no server state to expire or lose on restart, and the token becomes enforced |
| D-6 | reject unknown and alias modes with `400` | a silent fallback changes destructive behavior |
| D-7 | keep cross-store replacement unsupported | the baseline scenario requires it |
| D-8 | set-based resolution with ordered candidates | bounds queries for 1,000-line lists, and a stable order is testable |
| D-9 | no browser route for the validation report | playtesting consumes the contract |
| D-10 | do not build the deck simulation read model | it had no caller |
| D-11 | Decks consumes new Catalog contracts written in new files only | keeps feature boundaries |
| D-12 | wire `ICollectionOwnedCopyCounts` directly, ownership unknown only on `Unavailable` | collection has archived |
| D-13 | validation consumes `Grimoire.GameRules` snapshots and capability bundles | the library owns both and forbids a second copy |
| D-14 | reuse the catalog search operation for adding cards | one search for the whole app |
| D-15 | consume `src/shared/cards/` | features cannot import one another |
| D-16 | 512 KiB body limit, 120 KiB `decks` budget, and the Decision 16 performance budgets | headroom over the 128,000-byte limit and the workspace, while still catching regressions |
| D-17 | event block 1800–1899 | already reserved; next free block after collection's 1700–1799 |
| D-18 | fixed lock order and one bounded `40P01` retry | narrows the deadlock with catalog replacement and makes the residual case deterministic |
| D-19 | feature-local `decks-unavailable` instead of a readiness check | one feature's shape must not hold the whole app's readiness |
| D-20 | camelCase on every deck wire member | Decks is browser-only |
| D-21 | banlist `SELECT` only, with the exact fact-check exception for playtesting's step at 900 | the owner assigned the writer to playtesting, and least privilege |
| D-22 | publish the Playtesting handoff contracts and the explicit-input validation form | playtest readiness validates with explicit inputs; one owner per contract |
| D-23 | behavior tests ported from the old tests, plus a committed parser-corpus expectation file; no comparison harness | owner direction 2026-11-23: a behavior reference, not an oracle; the corpus result is too useful to throw away |
| D-24 | two import groups, `decks` and `banlists`, sharing the `decks` manifest, every column copied; parents missing from the source copy refuse, and parents missing from the destination get the shape's delete actions, reported and verified on both sides | this change owns the five tables; the destination catalog was imported earlier and refreshed since, so the import must end where a refresh would have left the same rows, and `omit` filters only source-missing parents |
| D-25 | fix the report's allocation tie-break to chronological order | the old field-by-field comparison is a bug with a user-visible effect on which entry shows as owned |
| D-26 | lanes grouped in waves with per-lane commits | every upstream dependency has landed, so the only ordering left is interface freezes |
| D-27 | the archive waits for the owner's import run of both groups, or the owner's explicit skip; no group is deferred past archive, and the last import-owning change to archive deletes the tool | the tool's lifetime and the main spec's one-time import requirement depend on it |
| D-28 | lane I owns all of `tools/data-import/**`; a cleaned run's kept dump can be restored again for later groups; still one backup per database | the owner's run of the first groups ends with `cleanup`, and the source must not be backed up twice |
| D-29 | the owner's import runs right after persistence lands, before the deck routes reach `main` | `group_not_empty` refuses the group once the owner has created a deck in the app |
| D-30 | detect the rules step through a `PrivilegeFactsFor(registeredOrders)` default member on `IMigrationStep` | a step cannot depend on the step list it belongs to, and the runner already holds it |
| D-31 | freeze deck event IDs and signatures in the Slice 3 freeze; P and S emit, T tests redaction | `DiagnosticEvents.Decks.cs` is shared, and every event needs one emitter |
| D-32 | name the corpus folder `import-corpus/scenarios/` | its files are deck lists from the old deck and import test scenarios |

## Risks / Trade-offs

- **Deadlock with catalog replacement.** The lock order narrows it and the retry bounds it; if the replacement is the victim, the catalog import fails and is rerun. Both outcomes are tested.
- **Catalog-replacement collision.** Rare, but it blocks every later catalog import until the owner fixes one deck. The recovery is documented and tested (OD-3).
- **Manifest drift from the owner's data.** The manifest is written from the old migrations, not captured from a database. The import tool's completeness rule and the rehearsal catch any column difference before the owner's run; it is fixed forward.
- **Losing old-behavior detail without a harness.** The old tests and source stay readable at the tag; the parser corpus expectation keeps the most detailed vector set; review checks each ported test against its source.
- **Resending large text on apply.** At most 128,000 bytes per apply, which is small for a local single-user app.
- **Shared files across active changes.** Playtesting and analytics edit some of the same shared files; the one-editor-at-a-time rule and rebasing before each edit keep them mergeable.
- **The owner creates a deck before the import.** The `decks` group then refuses as non-empty. The deck routes reach `main` only after task 7.3 or the owner's explicit skip (Decision 15).
- **The destination catalog lost a parent since its import.** The import applies the shape's delete actions, reports every adjusted or dropped row, and verifies against the same adjustment. Only the print-null collision refuses and stops for the owner (Decision 15).

## Migration Plan

`migrate` creates the five tables (step 800) and grants the web role; no data moves. The owner's rows arrive through the `decks` and `banlists` import groups with the stack down (task 7.3), from the same backup run as the owner's identity, catalog, and collection import, restored again from its kept dump. Rollback is fix-forward: a disposable database is recreated with `pnpm reset --profile validate`, and the owner's `grimoire-app` data is never reset without the owner's approval.

## Open Decisions

None blocking.

- **OD-3 stays as decided.** The catalog-replacement collision keeps its documented failure and recovery step (remove or merge one of the two entries, then rerun the catalog import), as Decision 8 states. The decision predates the 2026-11-23 "fix bugs" direction, so the owner can revisit it; an automatic merge would need a catalog-import change and a Behavior Changes row, and nothing in this plan assumes it.

## Repository Owner Decisions

| Date | ID | Decision | Where applied |
| --- | --- | --- | --- |
| 2026-11-20 | OD-1 | `migrate-commander-playtesting` owns the ruleset and banlist tables' write side and a rules-ingest command; this change keeps the banlist read side with web-role `SELECT` only | Decisions 1, 3, 7 |
| 2026-11-20 | OD-2 | port the workspace canvas views and the ownership-and-value report; ownership comes from collection's `ICollectionOwnedCopyCounts` | Decisions 10, 12 |
| 2026-11-20 | OD-3 | keep the catalog-replacement row collision, with a documented and tested recovery | Decision 8 |
| 2026-11-23/24 | OD-4 | the old app is deleted and readable at `phoenix-final`; port behavior, fix bugs, list differences; no parity, no adoption, no migration-era naming; one-time import per table group; integrate early and often | Re-scope; Decisions 3, 13, 15, 16, 18 |

## Plan Review Evidence

Rounds 1 to 6 reviewed the plan before the re-scope and keep their original wording. The re-scope review is task 1.7, recorded as Round 7 at the end.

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

### Round 7 (2026-11-24): Re-scope Review

One independent plan reviewer read the re-scope against `main` at `d52036a`, including `tools/data-import/**` and the sibling changes. It found six material items and ten minor ones. All were accepted and incorporated; the orchestrator gave the decisions where a choice was needed.

| # | Finding | Severity | Incorporated change |
| --- | --- | --- | --- |
| M1 | Task 7.3 could not run with the tool as built: `cleanup` marks the owner's run cleaned, after which `restore-test` and `import` refuse it, a second backup per database is refused, and the missing-parent check reads only the source copy, so a parent removed by a catalog refresh would surface as a raw foreign-key error | material | Decision 15 "Tool changes": lane I owns all of `tools/data-import/**`, restores a cleaned run's kept `source.dump` again for groups not yet imported, keeps one backup per database, checks missing parents against the destination with a named report, and keeps `group_not_empty`. Task 7.3 runs right after persistence and before the deck routes reach `main` (Decision 15, Decision 18 Slices 6 and 7, tasks 6.1 and 7.1–7.3). D-24 no longer assumes the catalog is copied whole; D-28 and D-29 added |
| M2 | Wave B did not wait for lane N, though S, R, and T build on its paths, and lane R's paths overlapped lane N's | material | wave B waits for all four wave A lanes (Decision 18, section 5 of the tasks); lane N owns the calculator and its tie-break fix; lane R owns only `DeckReportService.cs` and `DeckReportServiceTests.cs` |
| M3 | The `establish-canonical-app` note rested on a false premise: on `main` the `rules` group already belongs to `migrate-commander-playtesting`, and the tool-deletion rule already names all three changes | material | the note now lists the real edits (the Decision 4 table, lines ~129 and ~162, steps 2, 3, and 7, and its requirement), puts the `tools/data-import/` edits in lane I, and records that playtesting must agree (Decision 1) |
| M4 | The platform delta made the fact check fail on any privilege on `mtg_rulesets` or `mtg_rule_entries` before step 900, which would raise an error on a missing relation | material | the clause and its scenario wording are dropped; the platform rule against unlisted `public` tables covers them (Decision 3, platform delta) |
| M5 | No one owned emitting the deck diagnostic events | material | task 3.1 freezes IDs and signatures; lanes P and S emit, lane T tests redaction (Decision 14, tasks 3.1, 4.2, 5.2, 5.4); D-31 |
| M6 | `decks` and `banlists` share `DeckShape.v1.json`, but the tool's table-map tests assume one manifest per group | material | Decision 15 "One manifest, two groups"; lane I owns the tests and README |
| m1 | Stale facts: the tool is on `main` and tasks 6.1 and 6.2 are done | minor | TL;DR, Context, Decision 2, proposal |
| m2 | The playtesting note missed the task renumbering and the rebuild of its MODIFIED persistence delta | minor | Decision 1 note items (1) and (3) |
| m3 | Two owners for the deck supplement fixture and for the banlist reader | minor | lane K owns the supplement and lane P the banlist reader (Decisions 4, 12, 18) |
| m4 | `src/frontend/e2e/support/stack.ts` must load the supplement | minor | task 6.1 and Decision 18 Slice 6 |
| m5 | Naming-exemption paths were left to archive | minor | each landing commit adds its paths (Decision 2 "Naming exemption", tasks 3.1, 4.5, 6.5) |
| m6 | "baseline" in the deck spec delta | minor | replaced with what each instance means |
| m7 | How `DeckShapeStep` detects the rules step without a circular dependency was unnamed | minor | the `PrivilegeFactsFor` default member (Decision 3, task 3.1); D-30 |
| m8 | Task 7.4's REMOVED delta needs `establish-canonical-app` archived first | minor | Decisions 2 and 15, task 7.4 |
| m9 | The corpus folder name was left open | minor | `import-corpus/scenarios/` (task 4.1, D-32) |
| m10 | OD-3 should be explicit | minor | Open Decisions keeps the documented collision failure and recovery, open to the owner |

Closeout: the rereview (Round 8) closed every item above.

### Round 8 (2026-11-24): Re-scope Rereview

The rereview closed every Round 7 item and found one new material item and four minor ones, all accepted and incorporated.

| # | Finding | Severity | Incorporated change |
| --- | --- | --- | --- |
| R8-1 | The `omit` fallback for a parent missing from the destination does not work: `omit` filters only rows whose parent is missing from the source copy, in the copy and in verify's source digest, so such a row still hits the foreign key, or verify still counts it. The case is likely, because the owner's catalog was imported on 2026-11-24 and refreshed since | material | Decision 15 "Tool changes", Decision 16 Import row, D-24, Risks, tasks 7.1–7.3: the import applies the shape's delete actions (drop on a missing user or Oracle card, null on a missing print or banlist Oracle card), reports every adjusted or dropped row by count and key, and `verify` applies the same recorded adjustment to its source digest. The print-null collision with the no-print partial unique index refuses, as a catalog refresh would (OD-3). It is tested in task 7.1 and rehearsed in task 7.2. The "owner switches to `omit`" step is gone |
| R8-2 | Restoring a cleaned run needs `--destination`, which `lib/args.mjs` allows only with `--rehearsal` | minor | Decision 15 and task 7.1: `restore-test --run <stamp> --destination <app\|validate>`, required for a cleaned run; task 7.3 passes `--destination app` |
| R8-3 | `tools/data-import/**` is edited by `establish-canonical-app` too | minor | Decision 2 adds it to the one-editor-at-a-time list; lane I starts only after the `establish-canonical-app` task 6.3 commit lands (Decisions 2 and 18, section 7 of the tasks) |
| R8-4 | Task 6.3 ran on 2026-11-24 | minor | Context and Decision 2 |
| R8-5 | D-28 to D-32 were out of order | minor | the Orchestrator Decisions table is in ID order |

The Round 8 rereview of these fixes found one more minor item: the `establish-canonical-app` cross-change note asked that change to describe behavior its tool does not have. Its item (4) is removed, and this change carries an archive-time MODIFIED delta of "One-Time Data Import" (Decision 1, Decision 2, tasks 7.1 and 9.1).

Closeout: no material feedback remains. This satisfies task 1.7.

### Round 9 (2026-11-24): Withheld Legality Amendment

An independent review of the amendment that withholds legalities the catalog data has not caught up with (Decision 4) confirmed its claims about existing code (the date read, the print rules, `CardSnapshotNormalizer` mapping null to empty, `DeckReportCalculator.LegalityStatus` returning `unavailable`, and the main spec's empty-map warning) and that strict validation passes. It found two material items and six minor ones, all accepted and incorporated.

| # | Finding | Severity | Incorporated change |
| --- | --- | --- | --- |
| R9-1 | The rule omitted the card page's release-pending case, so an unreleased card in a deck would still show `not_legal` and fail validation | material | Decision 4 and the requirement withhold when no gameplay print is released, with a scenario and unit tests |
| R9-2 | No bounded query for the earliest release; the special-print rule reads payloads, and a basic land has hundreds of prints | material | Decision 4 "Bounded": one `LATERAL` candidate row per card, confirmed in C#, with a full read only for the rest; a row-bound test (Decision 16) |
| R9-3 | Which release date counts was ambiguous | minor | the stored `released_at`, as the page uses |
| R9-4 | Reading the date after the facts could pair old placeholders with a newer date | minor | date first, in one `REPEATABLE READ` transaction |
| R9-5 | The requirement bound validation in general, and playtesting's coverage contract was not addressed | minor | the requirement covers the facts the system supplies for a deck; cross-change note (5) for `migrate-commander-playtesting` |
| R9-6 | Fixture date setup was unspecified and could change browser accessibility rows | minor | per-test source time, never in the supplement (Decision 16) |
| R9-7 | The validation scenario did not name the warning | minor | `commander_legality_unavailable` |
| R9-8 | No docs line or review record | minor | task 8.2 and this round |

### Round 10 (2026-11-24): Withheld Legality Rereview

The rereview confirmed R9-1 to R9-8 closed and the bounded candidate read equivalent to the full decision for a known date, an unknown date, and release pending, except for one edge. It found no material items and four minor ones, all incorporated:

- **R10-1:** a data date later than today let an unreleased print be a candidate. The candidate's stored `released_at` must now also be on or before today, with a unit test.
- **R10-2:** Decision 13 gains a "Legality of a new card" row.
- **R10-3:** a duplicate unknown-date case is gone from the Decision 16 row.
- **R10-4:** this round is recorded.

Closeout: no material feedback remains.

## Implementation Evidence

Task 8.3 records here each known gap's closing test and every accepted limitation. Per-task evidence stays in `tasks.md`; the scenario map is added by task 9.3.

### Baseline Known Gaps

| Gap | Closing test |
| --- | --- |
| `deck-unenforced-apply-token` | `DeckImportApplyTests.AForgedOrMismatchedApplyIsStaleAndChangesNothing` and `ACatalogChangeBetweenPreviewAndApplyIsStale` |
| `deck-unknown-mode-fallback` | `DeckTransportUploadTests.AnAbsentRepeatedOrUnknownModeIsTheModeProblem` |
| `deck-cross-table-concurrency` | `DeckConstructionConcurrencyTests` |
| `deck-cross-store-move` | `DeckImportPreviewTests.IntegrityIssuesComeFirstAndTheUnionKeepsCrossStoreReplacementUnsupported` |

### Review Gaps Closed In Task 8.3

| Gap | Closing test |
| --- | --- |
| Decision 16 "Preview and apply" through HTTP over the real services and PostgreSQL | `DeckImportHttpPostgreSqlTests` (both preview routes, every mode, the issue table, incomplete apply, stale deck, mode mismatch) |
| A stale apply's event names the Problem's trace id | `DeckImportHttpPostgreSqlTests.AChangedDeckIsStaleAndTheEventCarriesTheProblemTraceId` |
| Decks never query catalog or collection tables | `ArchitectureBoundaryTests.DecksSqlNeverQueriesCatalogOrCollectionTables`, with `ForeignTableQueryProbesAreRejected` |
| Shape mismatch on every published contract | `DecksAvailabilityPostgreSqlTests.EveryDeckContractRefusesOnAShapeMismatch`, with `AMissingOrMismatchedShapeRowMakesDecksUnavailable` for the banlist reader |
| A retried mutation deadlocks again, for every manual mutation | `DeckConstructionServiceTests.ASecondDeadlockAnswersConflictAndWritesNothing` (theory) |
| Another deck's entry or commander | `DeckConstructionServiceTests.AnotherDecksEntryOrCommanderIsNotFoundAndNeitherDeckChanges` |
| The web role cannot update or delete banlist entries | `DeckRulesStepPostgreSqlTests.TheRulesStepWithItsFourEntryListPasses` |
| Import tool refusals before any destination session | `steps.test.mjs` (cleaned run without `--rehearsal`, wrong rehearsal account) |

### Accepted Limitations

- **Import performance (Decision 16 exception).** `preview-100` (worst p95 1,471.8 ms against 500 ms) and `apply-replace-all-100` (1,479.1 ms against 750 ms) miss their budgets; the other three workloads pass. The owner accepted the miss on 2026-11-24 ("Record the miss") and kept the budgets and the resolver unchanged. Name resolution normalizes every Oracle card name and face name per request, which explains the cost only in part: the 100-line preview is about twice as slow as the 1,000-line one, likely from a different query plan, unconfirmed. Results and the fixes not taken are in `scripts/perf/README.md`.
- **Perf signal paths.** A signal during a create or an in-flight delete, and a delete with no timeout, are untested in the deck client (task 6.4).
- **Kestrel's own body limit.** Tests cover the routing-applied 512 KiB limit through the route table; Kestrel's own enforcement is not covered, and a form read first by antiforgery answers its `400` there rather than `413` (task 5.4).
- **The 413 in a browser.** Covered by Vitest and the transport tests, not Playwright (task 6.3).
- **Mocked browser states.** Deck-unavailable, loading, and unexpected states are mocked in the browser from real Problem bodies; the Vitest state tests and the transport `503` tests prove them (task 6.3).
- **Journeys that cannot fail today.** Commander color validation is never shown in the browser, and lane C's server tests prove the rule; the Playtest link is checked by `href` and the lint import boundary, and its navigation belongs to `migrate-commander-playtesting` (task 6.3).
- **Stacks view.** Per-card price and legality show only in the grid and list views. The report panel carries the deck value and the legality table in every view, and the deck value needs no ownership (task 8.3).
- **Banlist Oracle-card null adjustment.** The import tool's adjustment is proven on fakes only; the owner's data had no banlist entries (task 7.2).
- **Resolver privilege denial.** A privilege-denied (`42501`) catalog read makes the resolver throw instead of answering unavailable, as the deck card reader does, and it never reports rows as unresolved; `CatalogImportResolverPostgreSqlTests.APrivilegeDeniedReadFailsWithItsSqlStateAndAnswersNoRows` proves the resolver side. The preview's HTTP answer (an unexpected `500`) is not tested. The Greek final-sigma gap of task 4.3 is closed by `DeckImportKeysTests.NamesLowercaseEverySigmaWithoutTheFinalForm` and the resolver's `AGreekNameResolvesWithEverySigmaLowercasedAlike`.
- **Indic grapheme counting.** `StringInfo` splits an Indic conjunct (Unicode rule GB9c) in two, so the DEK window and the name and notes limits count such text slightly higher (Decision 13).
- **Ruleset ownership.** Handed to `migrate-commander-playtesting` task 3.2.
- **Catalog-replacement collision (OD-3).** The set-null collision stays a whole-import failure, and the one-time import refuses on it; the recovery is in `docs/operations/operations.md`.
- **Debug-only boundary test.** `GameRulesReferenceBoundaryTests.SignatureRuleReportsExactlyTheProbeViolation` fails in a Debug build and passes in the Release build that `pnpm validate` uses.

### Scenario Map

Task 9.3 maps every added and modified requirement and scenario of the four capabilities, every scenario of the synced `deck-management-and-import` baseline (the two modified requirements by their modified scenarios), the two undated-snapshot reader scenarios of `mtg-rules-capabilities`, and `public-api` "Enumerate the public REST operations" to passing tests: 156 rows, no gap. Every named test was checked to exist by its exact name, and all of them passed in `pnpm validate`.

Some proofs are indirect, and each is accepted:

- **Second deadlock:** the second deadlock in each retry scenario is raised by a test fault point, not by PostgreSQL. The first deadlock is real (`DeckConstructionConcurrencyTests`).
- **Partial catalog selection:** proven at the resolver (`CatalogImportResolverPostgreSqlTests`), not through a preview.
- **Explicit validation inputs:** that the explicit form reads no table follows from pure unit tests, not a captured-statement check.
- **Banlist outside the process:** no public route or mode ingests banlists. This is proven by the pinned public and application path lists and the runtime mode table, not by a search for a named route.
- **Deck URL in import text:** the parser makes no network request because it is pure code with no HTTP client. The test checks the `invalid_line` outcome.
- **Shared workspace view:** proven by the Vitest URL write and a Grid reload in the browser, not a grid-by-mana-value reload.
- **Playtest link:** checked by `href`, the route lookup, and the lint import boundary. Its navigation belongs to `migrate-commander-playtesting`.
- **One-time import:** the scenarios are proven on the tool's fakes, plus the real rehearsal and the owner's real import recorded in tasks 7.2 and 7.3.
- **Bundle budgets:** proven by `scripts/check-bundle-budgets.mjs` in every `pnpm validate` run.

| Capability | Requirement | Scenario | Proving test |
| --- | --- | --- | --- |
| deck-management-and-import | Deck Construction Serialization | An import apply deadlocks with a catalog replacement | `DeckConstructionConcurrencyTests.AnApplyDeadlockedByACatalogReplacementRetriesOnce` (cases "rolled back", "committed"); `DeckImportApplyTests.OneDeadlockRetriesFromTheDeckLockAndCommits`; `DeckConstructionConcurrencyTests.AnApplyLocksTheDeckThenEveryReferencedCatalogRowWithoutTableLocks` |
| deck-management-and-import | Deck Construction Serialization | The retried apply deadlocks again | `DeckImportApplyTests.ASecondDeadlockIsStaleAndChangesNothing`; `DeckConstructionConcurrencyTests.AnApplyDeadlockedByACatalogReplacementRetriesOnce` (case "deadlocked again"); `DeckCreateWithImportTests.ASecondDeadlockRollsTheCreationBackAsStale` |
| deck-management-and-import | Deck Construction Serialization | A retried manual mutation deadlocks again | `DeckConstructionServiceTests.ASecondDeadlockAnswersConflictAndWritesNothing` (theory, every manual entry and commander mutation); `DeckTransportOutcomeTests.ASecondDeadlockIsDeckConflict` |
| deck-management-and-import | Deck Construction Serialization | A manual entry change races an import apply | `DeckConstructionConcurrencyTests.AManualEntryAddThatCommitsFirstMakesTheWaitingApplyStale`; `DeckConstructionConcurrencyTests.ACommanderAddThatCommitsFirstMakesTheWaitingApplyStale` |
| deck-management-and-import | Deck Construction Serialization | An import apply commits before a manual change | `DeckConstructionConcurrencyTests.AnApplyHoldingTheLockCommitsWholeBeforeAWaitingCommanderRemoval` |
| deck-management-and-import | Deck Construction Serialization | The same preview is applied twice concurrently | `DeckConstructionConcurrencyTests.TheSamePreviewAppliedTwiceCommitsOnce` |
| deck-management-and-import | Deck Construction Serialization | A deck is deleted during an apply | `DeckConstructionConcurrencyTests.ADeckDeletedWhileAnApplyWaitsIsNotFoundAndKeepsNoRows` (both the waiting apply and an apply after the committed deletion) |
| deck-management-and-import | Deck Construction Serialization | Mutations of different decks proceed independently | `DeckConstructionConcurrencyTests.MutationsOfOtherDecksDoNotWaitForAHeldApply` (same owner and another user) |
| deck-management-and-import | Client-Held Import Preview And Verified Apply | Apply a fresh preview | `DeckImportApplyTests.EachModeAppliesTheVerifiedPreviewInOneTransaction`; `DeckImportHttpPostgreSqlTests.ACompletePreviewFromEitherRouteAppliesItsMode`; `decks-journeys.e2e.ts › a pasted deck list waits as a preview until Save Changes` |
| deck-management-and-import | Client-Held Import Preview And Verified Apply | The catalog changes between preview and apply | `DeckImportApplyTests.ACatalogChangeBetweenPreviewAndApplyIsStale`; `DeckImportApplyTests.ACatalogForeignKeyViolationRollsBackAsStaleWithoutARetry` |
| deck-management-and-import | Client-Held Import Preview And Verified Apply | A forged apply changes the resolved rows | `DeckImportApplyTests.AForgedOrMismatchedApplyIsStaleAndChangesNothing`; `DeckImportHttpPostgreSqlTests.AnApplyInAnotherModeIsStale` |
| deck-management-and-import | Client-Held Import Preview And Verified Apply | Submit an unknown or aliased mode | `DeckTransportUploadTests.AnAbsentRepeatedOrUnknownModeIsTheModeProblem` (preview-file: empty, `MERGE_ADD`, trailing space, repeated); `DeckTransportContractTests.RequestSyntaxAnswers400BeforeTheIdentifierAndTheService` (JSON preview `Merge_Add` and absent, apply `everything`) |
| deck-management-and-import | Client-Held Import Preview And Verified Apply | Preview an upload that is not UTF-8 | `DeckImportPreviewTests.AnUploadThatIsNotUtf8PreviewsIncomplete`; `DeckTransportUploadTests.InvalidUtf8IsAPreviewWithANullSourceText`; `decks-journeys.e2e.ts › unsupported, undecodable, and oversized uploads are refused` |
| deck-management-and-import | Client-Held Import Preview And Verified Apply | Preview a quantity beyond the stored range | `DeckImportPreviewTests.QuantitiesBeyondTheColumnAreBoundedAfterResolution` (row, grouped, merge-add sum, commander row ignored, order after resolution issues); `DeckImportTextParserTests.QuantitiesAreUnboundedAndRaiseNoIssue`; `DeckCreateWithImportTests.AnIncompleteImportRollsTheCreationBackAndReturnsThePreview` (case `quantity_too_large`) |
| deck-management-and-import | Client-Held Import Preview And Verified Apply | Preview a list with a parse error | `DeckImportPreviewTests.AParseErrorSkipsResolutionAndListsEachParseErrorOnce` |
| deck-management-and-import | Client-Held Import Preview And Verified Apply | Preview against a partial catalog selection | `CatalogImportResolverPostgreSqlTests.AGenerallyReadyCatalogResolvesWithoutTheFullCommanderSelection`; `CatalogImportResolverPostgreSqlTests.ACatalogThatIsNotGenerallyReadyIsNotSynced` |
| deck-management-and-import | Client-Held Import Preview And Verified Apply | Resolve a maximum-size list | `CatalogImportResolverPostgreSqlTests.AThousandRowsResolveWithTwoQueriesAndTheSameOutcomesAsEachAlone`; `CatalogImportResolverPostgreSqlTests.RowsResolveInInputOrderWithTheSameOutcomeAsAlone` |
| deck-management-and-import | Deck Browser Transport | Address another user's deck | `DeckTransportOutcomeTests.AnotherUsersDeckIsDeckNotFound` (theory, every deck operation); `DeckConstructionServiceTests.DeckAccessIsIsolatedByOwner`; `decks-journeys.e2e.ts › two users: each sees only their own decks, and the other deck is not found` |
| deck-management-and-import | Deck Browser Transport | Address another deck's entry | `DeckConstructionServiceTests.AnotherDecksEntryOrCommanderIsNotFoundAndNeitherDeckChanges`; `DeckTransportOutcomeTests.AnUnknownItemIsDeckItemNotFound` |
| deck-management-and-import | Deck Browser Transport | Add an entry whose print belongs to another Oracle card | `DeckConstructionServiceTests.InvalidEntriesAreRejectedWithoutChangingTheDeck` (case `other-print`); `DeckTransportOutcomeTests.APrintOfAnotherOracleCardIsAValidationProblem` |
| deck-management-and-import | Deck Browser Transport | Call the deck transport with a bearer token | `DeckTransportContractTests.ABearerTokenWithEveryScopeIsUnauthenticated` (theory, every operation) |
| deck-management-and-import | Deck Browser Transport | Create a deck with incomplete import text | `DeckCreateWithImportTests.AnIncompleteImportRollsTheCreationBackAndReturnsThePreview` (theory: unresolved, invalid line, empty, Commander import unsupported, duplicate, quantity); `DeckTransportOutcomeTests.CreateWithAnImportAppliesItOrAnswersTheImportOutcome`; `decks-journeys.e2e.ts › an incomplete deck list blocks creation and is corrected in place` |
| deck-management-and-import | Deck Browser Transport | Upload an oversized file within the body limit | `DeckTransportUploadTests.AFileOverTheParserLimitIsAnInputTooLargePreview`; `decks-journeys.e2e.ts › unsupported, undecodable, and oversized uploads are refused`; `DeckImportPreviewTests.OversizedInputPreviewsIncompleteWithInputTooLarge` |
| deck-management-and-import | Deck Browser Transport | Enumerate the public operations with decks in place | `PublicOpenApiDocumentTests.DocumentsAreSeparate`; `PublicOpenApiDocumentTests.ServedDocumentIsTheCommittedFile`; `DeckTransportContractTests.EveryEndpointCarriesTheBrowserTransportMetadata` |
| deck-management-and-import | Commander Validation Contract | Report unsupported card capabilities | `CommanderReadinessValidationTests.AuthoredCapabilitiesDecideUnsupportedWarnings`; `CommanderReadinessValidationTests.UnsupportedCardWarningCarriesTheBundleReasons` |
| deck-management-and-import | Commander Validation Contract | Validate an owned deck through the contract | `DeckConstructionReaderTests.TheDefaultFormValidatesAgainstTheLatestSnapshotAndCommanderReadiness` |
| deck-management-and-import | Commander Validation Contract | Validate with explicit inputs | `DeckConstructionReaderTests.TheDefaultFormValidatesAgainstTheLatestSnapshotAndCommanderReadiness` (explicit form equals default form, with a snapshot); `CommanderReadinessValidationTests.ReadinessSourcesOnlyWarn`; `CommanderReadinessValidationTests.BannedCardIsAnErrorOnlyWithASnapshot` |
| deck-management-and-import | Commander Validation Contract | Validate another user's deck through the contract | `DeckConstructionReaderTests.TheDefaultFormAnswersNullForAnotherUsersDeck` |
| deck-management-and-import | Commander Validation Contract | Read constructions and Commander deck summaries | `DeckConstructionReaderTests.TheReaderReturnsEveryConstructionFieldForTheOwnerOnly`; `DeckConstructionReaderTests.CommanderDeckSummariesListOnlyTheCallersCommanderDecksByLowerNameThenInsertion` |
| deck-management-and-import | Commander Validation Contract | Write a deck timestamp late in a second | `DeckConstructionReaderTests.AMetadataUpdateLateInASecondStoresAndReadsTheWholeSecond`; `DeckConstructionServiceTests.WritesTruncateTheClockToWholeSeconds` |
| deck-management-and-import | Commander Banlist Read Access | Select the latest snapshot | `DeckCommanderBanlistReaderTests.TheLatestCompletedDatedSnapshotIsSelectedWithItsFields`; `DeckCommanderBanlistReaderTests.UndatedSnapshotsWithDistinctSecondsPreferTheLaterIngestion`; `DeckCommanderBanlistReaderTests.UndatedSnapshotsSharingASecondAnswerOneOfThem`; `DeckCommanderBanlistReaderTests.UndatedSnapshotsSharingASecondPreferTheHighestIdentifier` (the Decision 7 tie-break) |
| deck-management-and-import | Commander Banlist Read Access | Read the published banlist contract | `DeckCommanderBanlistReaderTests.ThePublishedReaderResolvesFromTheFeature`; `DeckCommanderBanlistReaderTests.TheEntriesKeepEveryResolutionOutcomeInNormalizedNameOrder`; `DeckCommanderBanlistReaderTests.EntriesSharingANormalizedNameFollowTheirSourceNames` |
| deck-management-and-import | Commander Banlist Read Access | Validate without a banlist snapshot | `DeckCommanderBanlistReaderTests.NoCompletedSnapshotReadsAsNullAndWritesNothing`; `CommanderReadinessValidationTests.BannedCardIsAnErrorOnlyWithASnapshot` |
| deck-management-and-import | Commander Banlist Read Access | Attempt a banlist write as the web role | `DeckCommanderBanlistReaderTests.TheWebRoleCannotWriteTheBanlistTables` (before the rules step); `DeckRulesStepPostgreSqlTests.TheRulesStepWithItsFourEntryListPasses` (update and delete after it); `DeckShapePostgreSqlTests.TheWebRoleHasDeckDmlAndBanlistSelectOnly` |
| deck-management-and-import | Commander Banlist Read Access | Reach the banlist from outside the process | `AppOpenApiDocumentTests.DocumentCoversOnlyAccountAdminCatalogCollectionDecksSignInAndHealthOperations`; `DeckTransportContractTests.EveryEndpointCarriesTheBrowserTransportMetadata`; `FeatureHostCommandsTests.EveryOtherModeHasNoHostCommand` |
| deck-management-and-import | Deck Rows Across Catalog Replacement | Replace a catalog that drops a referenced print | `DeckCatalogReplacementPostgreSqlTests.DroppingAReferencedPrintNullsTheExactPrintOfTheEntryAndTheCommanderOnly` |
| deck-management-and-import | Deck Rows Across Catalog Replacement | Replace a catalog that drops a referenced Oracle card | `DeckCatalogReplacementPostgreSqlTests.DroppingAReferencedOracleCardDeletesTheEntryAndCommanderAndNullsTheBanlistOracleCard` |
| deck-management-and-import | Deck Rows Across Catalog Replacement | Replace a catalog that collides a deck entry | `DeckCatalogReplacementPostgreSqlTests.ACollidingExactPrintRollsTheReplacementBackAndFailsItsAudit` |
| deck-management-and-import | Deck Ownership, Value, And Composition Report | Price an entry from its exact print preference | `DeckReportServiceTests.AnExactPrintPreferencePricesTheEntryAndOtherwiseTheFeaturedPrintDoes`; `DeckReportCalculatorTests.PriceAnEntryFromItsExactPrintPreference` |
| deck-management-and-import | Deck Ownership, Value, And Composition Report | Price an entry without a print preference | `DeckReportCalculatorTests.PriceAnEntryWithoutAPrintPreference` (includes no featured print); `DeckReportServiceTests.AnExactPrintPreferencePricesTheEntryAndOtherwiseTheFeaturedPrintDoes` |
| deck-management-and-import | Deck Ownership, Value, And Composition Report | Report while ownership is unavailable | `DeckReportServiceTests.OwnershipIsUnknownWhileTheCollectionIsUnavailable`; `DeckReportCalculatorTests.ReportWhileOwnershipIsUnavailable`; `DeckTransportOutcomeTests.UnknownOwnershipLeavesTheReportsOwnershipMembersNull` |
| deck-management-and-import | Deck Ownership, Value, And Composition Report | Allocate owned copies across sections | `DeckReportServiceTests.OwnedCopiesFillTheMainboardBeforeTheSideboard`; `DeckReportCalculatorTests.AllocateOwnedCopiesAcrossSections` |
| deck-management-and-import | Deck Ownership, Value, And Composition Report | Allocate owned copies within a section | `DeckReportServiceTests.EarlierCreatedEntriesFillFirstAndSameSecondEntriesFillInIdentifierOrder`; `DeckReportCalculatorTests.AllocateOwnedCopiesWithinASection` |
| deck-management-and-import | Deck Ownership, Value, And Composition Report | Count only the owner's copies | `DeckReportServiceTests.AnotherUsersCopiesNeverCountTowardTheOwnersDeck` |
| deck-management-and-import | Deck Ownership, Value, And Composition Report | Report an entry without a price anchor | `DeckReportServiceTests.AnEntryWhoseDisplayPrintHasNoPriceIsCountedWithoutAPriceAnchor`; `DeckReportCalculatorTests.ReportAnEntryWithoutAPriceAnchor` |
| deck-management-and-import | Deck Ownership, Value, And Composition Report | Report composition and legality | `DeckReportServiceTests.CompositionAndLegalityTotalsSumRequiredQuantitiesInTheirFixedOrders` (absent, empty, null, and numeric color identity); `DeckReportCalculatorTests.ReportCompositionAndLegality`; `CatalogDeckCardsPostgreSqlTests.ColorIdentityKeepsTheShapeTheReportDistinguishes` |
| deck-management-and-import | Deck Legality Waits For Current Catalog Data | Report a card released after the catalog data | `DeckReportServiceTests.LegalityWaitsForCatalogDataThatPostdatesTheCardsRelease` (case 19); `CatalogDeckCardsPostgreSqlTests.ACardFirstReleasedOnOrAfterTheCatalogDataDateHasItsLegalitiesWithheld` (case 19) |
| deck-management-and-import | Deck Legality Waits For Current Catalog Data | Catalog data dated on the release day | `DeckLegalityReleaseTests.TheDataDateMustPostdateTheFirstRelease` (case 20); `CatalogDeckCardsPostgreSqlTests.ACardFirstReleasedOnOrAfterTheCatalogDataDateHasItsLegalitiesWithheld` (case 20); `DeckLegalityReleaseTests.TheDataDateIsTheUtcCalendarDateOfTheSourceTime` |
| deck-management-and-import | Deck Legality Waits For Current Catalog Data | Catalog data dated after the release | `DeckLegalityReleaseTests.TheDataDateMustPostdateTheFirstRelease` (case 21); `CatalogDeckCardsPostgreSqlTests.ACardFirstReleasedOnOrAfterTheCatalogDataDateHasItsLegalitiesWithheld` (case 21); `DeckReportServiceTests.LegalityWaitsForCatalogDataThatPostdatesTheCardsRelease` (case 21) |
| deck-management-and-import | Deck Legality Waits For Current Catalog Data | A recent reprint of an older card | `CatalogDeckCardsPostgreSqlTests.ARecentReprintDoesNotWithholdTheLegalitiesOfAnOlderCard`; `DeckLegalityReleaseTests.ARecentReprintDoesNotMoveTheFirstRelease` |
| deck-management-and-import | Deck Legality Waits For Current Catalog Data | A card that has not been released | `CatalogDeckCardsPostgreSqlTests.ACardWithNoReleasedGameplayPrintHasItsLegalitiesWithheld`; `DeckLegalityReleaseTests.NoReleasedGameplayPrintWithholdsWhateverTheDataDate` |
| deck-management-and-import | Deck Legality Waits For Current Catalog Data | Unknown catalog data date | `CatalogDeckCardsPostgreSqlTests.AnUnknownCatalogDataDateKeepsTheLegalitiesOfAReleasedCard`; `DeckLegalityReleaseTests.AnUnknownDataDateKeepsTheLegalitiesOfAReleasedCard`; `DeckReportServiceTests.LegalityWaitsForCatalogDataThatPostdatesTheCardsRelease` (case null) |
| deck-management-and-import | Deck Legality Waits For Current Catalog Data | Validate a Commander deck with a withheld legality | `DeckConstructionReaderTests.ValidateACommanderDeckWithAWithheldLegality`; `CommanderConstructionValidationTests.WithheldLegalityWarnsWithoutAnError` |
| deck-management-and-import | Deck lifecycle and metadata are owner-scoped | Owner creates and updates a deck | `DeckConstructionServiceTests.OwnerCreatesAndUpdatesADeckWithTrimmedValues`, `DeckConstructionServiceTests.AMissingFormatDefaultsToCommanderAndAnUnchangedUpdateWritesNothing`, `DeckTransportOutcomeTests.CreateAnswers201WithTheLocationAndTheWorkspace` |
| deck-management-and-import | Deck lifecycle and metadata are owner-scoped | Invalid deck metadata is rejected | `DeckConstructionServiceTests.InvalidDeckMetadataIsRejectedWithoutPersisting`, `DeckConstructionServiceTests.LengthsCountGraphemeClustersAndErrorsAccumulate`, `DeckTransportOutcomeTests.MetadataLimitsAreTheServicesGraphemeCounts` |
| deck-management-and-import | Deck lifecycle and metadata are owner-scoped | Deck access is isolated by owner | `DeckConstructionServiceTests.DeckAccessIsIsolatedByOwner`, `DeckImportPreviewTests.AnotherUsersDeckIsNotFoundAndEmitsNothing`, `DeckImportApplyTests.AnotherUsersDeckIsNotFoundAndNothingIsEmitted` |
| deck-management-and-import | Deck lifecycle and metadata are owner-scoped | Owner deletes a deck | `DeckConstructionServiceTests.OwnerDeletesADeckWithItsEntriesAndCommanders`, `DeckTransportOutcomeTests.DeleteAnswers204WithNoBody`, `decks-journeys.e2e.ts › delete a deck from the list` |
| deck-management-and-import | Deck Entries Preserve Section And Print Identity | Owner adds or updates a normal deck entry | `DeckConstructionServiceTests.EntriesAreKeyedBySectionCardAndPrintAndARepeatedSaveReplacesTheQuantity`, `DeckTransportOutcomeTests.PutEntryAddsOrReplacesAndPassesAManualPrint`, `decks-journeys.e2e.ts › a repeated add sets the quantity, and invalid entry input is shown in place` |
| deck-management-and-import | Deck Entries Preserve Section And Print Identity | Invalid normal entry is rejected | `DeckConstructionServiceTests.InvalidEntriesAreRejectedWithoutChangingTheDeck`, `DeckTransportOutcomeTests.ServiceRangesReachTheWireAsValidationProblems` |
| deck-management-and-import | Deck Entries Preserve Section And Print Identity | Zero quantity removes a normal entry | `DeckConstructionServiceTests.AQuantityChangeUpdatesAndZeroRemovesTheEntry`, `DeckTransportOutcomeTests.EntryQuantityChangesAndZeroRemoves` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Card moves into the construction command zone | `DeckConstructionServiceTests.DesignatingACommanderMovesItIntoTheCommandZone`, `DeckTransportOutcomeTests.DesignateCommanderPassesTheRoleAndAnswersTheWorkspace`, `decks-journeys.e2e.ts › set and remove a commander from the catalog search` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Commander designation is removed | `DeckConstructionServiceTests.RemovingACommanderCreatesNoEntryAndKeepsPositions`, `DeckTransportOutcomeTests.RemoveEntryAndRemoveCommanderAnswerTheWorkspace` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Commander format and count are validated | `CommanderConstructionValidationTests.NonCommanderFormatIsAnError`, `CommanderConstructionValidationTests.DeckWithoutCommanderIsAnError`, `CommanderConstructionValidationTests.MoreThanTwoCommandersIsAnErrorWithoutAPairingCheck` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Two commanders use the implemented generic Partner rule | `CommanderConstructionValidationTests.TwoGenericPartnersArePermitted`, `CommanderConstructionValidationTests.PairWithoutTwoGenericPartnersIsUnsupported`, `CommanderConstructionValidationTests.GenericPartnerLineIsRecognized` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Playable count and zones are validated | `CommanderConstructionValidationTests.PlayableCountIsMainboardPlusCommandersWithoutMaybeboard`, `CommanderConstructionValidationTests.PlayableCountOtherThanOneHundredIsAnError`, `CommanderConstructionValidationTests.NonemptySideboardIsAnError` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Commander is duplicated as a normal entry | `CommanderConstructionValidationTests.CommanderAlsoInAnEntrySectionIsAnError`, `CommanderConstructionValidationTests.CommandZoneErrorsFollowTheDeckSectionOrder` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Commander eligibility is validated | `CommanderConstructionValidationTests.CommanderThatIsNotEligibleIsAnError`, `CommanderConstructionValidationTests.CardThatSaysItCanBeYourCommanderIsEligible`, `CommanderConstructionValidationTests.CommanderWithoutCatalogDataIsAnError` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Singleton rule permits only basic-land repetition | `CommanderConstructionValidationTests.BasicLandsMayRepeat`, `CommanderConstructionValidationTests.NonbasicCardsGroupedByNameMayNotRepeat`, `CommanderConstructionValidationTests.SingletonGroupsCardsWhoseNamesNormalizeAlike` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Color identity is validated | `CommanderConstructionValidationTests.CardOutsideTheCommandersColorIdentityIsAnError`, `CommanderConstructionValidationTests.BasicLandProducingAnOutsideColorIsAnError`, `CommanderConstructionValidationTests.ColorlessCommanderAllowsWastesButNotColoredBasics` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Commander legality is validated | `CommanderConstructionValidationTests.CommanderLegalityOtherThanLegalIsAnError`, `CommanderConstructionValidationTests.NonemptyLegalityMapWithoutCommanderIsNotLegal`, `CommanderConstructionValidationTests.EmptyLegalityMapIsAnUnavailabilityWarning` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Resolved card-specific ban is enforced | `CommanderReadinessValidationTests.BannedCardIsAnErrorOnlyWithASnapshot`, `CommanderReadinessValidationTests.ResolvedBanAppliesToTheCommandZone`, `CommanderReadinessValidationTests.BannedCardOutsideThePlayableDeckIsNotABan` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Category and conditional banlist limits remain explicit | `CommanderReadinessValidationTests.CategoryAndConditionalLimitsAreNotGeneralizedIntoBans`, `CommanderReadinessValidationTests.UnresolvedOrAmbiguousEntriesWarnWithoutABan`, `CommanderReadinessValidationTests.CompanionOnlyEntryIsNotANormalBan` |
| deck-management-and-import | Commander Construction, Command-Zone Separation, And Banlist Readiness | Readiness source is unavailable | `CommanderReadinessValidationTests.ReadinessSourcesOnlyWarn`, `CommanderReadinessValidationTests.PartialCatalogSelectionWarnsThatReadinessIsUnverified`, `DeckCommanderBanlistReaderTests.NoCompletedSnapshotReadsAsNullAndWritesNothing` |
| deck-management-and-import | Bounded Text Decklist Grammar And Explicit Unsupported Formats | Common text deck list is parsed | `DeckImportTextParserTests.CommonTextDeckListIsParsed`, `DeckImportTextParserTests.AdornmentsAndCategoriesAreStripped`, `DeckImportCorpusTests.EveryCorpusFileParsesAsExpected` |
| deck-management-and-import | Bounded Text Decklist Grammar And Explicit Unsupported Formats | Print hint is followed by another trailing adornment | `DeckImportTextParserTests.PrintHintFollowedByATrailingCategoryIsNotPreserved`, `DeckImportTextParserTests.PrintHintsAreRecordedOnlyInTheirRecognizedShapes` |
| deck-management-and-import | Bounded Text Decklist Grammar And Explicit Unsupported Formats | Section headers route parsed rows | `DeckImportTextParserTests.SectionHeadersRouteParsedRows`, `DeckImportTextParserTests.ParsesBroadLineOrientedListsWithHeadersAndPrintHints`, `DeckImportPreviewTests.EachIssueCarriesItsSeverityLineAndMessage` |
| deck-management-and-import | Bounded Text Decklist Grammar And Explicit Unsupported Formats | Non-card export lines are ignored | `DeckImportTextParserTests.NonCardExportLinesAreIgnored`, `DeckImportTextParserTests.KeepsCommentsMetadataAndIgnoredSectionsOutOfParsedRows` |
| deck-management-and-import | Bounded Text Decklist Grammar And Explicit Unsupported Formats | Blank line ends a temporary section | `DeckImportTextParserTests.BlankLineEndsATemporarySection`, `DeckImportTextParserTests.BlankLineKeepsAPersistentSection` |
| deck-management-and-import | Bounded Text Decklist Grammar And Explicit Unsupported Formats | Invalid or excessive text is rejected | `DeckImportTextParserTests.RejectsInvalidUtf8AndOverLimitInput`, `DeckImportTextParserTests.NonGrammarLinesAreInvalidLineIssues`, `DeckImportPreviewTests.EachIssueCarriesItsSeverityLineAndMessage` |
| deck-management-and-import | Bounded Text Decklist Grammar And Explicit Unsupported Formats | CSV input is submitted | `DeckImportTextParserTests.CsvInputIsReportedUnsupported`, `DeckImportTextParserTests.UploadedCsvAndDekFilesAreRejectedByName`, `DeckTransportUploadTests.AnUnsupportedFileNameIsTheFileValidationProblem` |
| deck-management-and-import | Bounded Text Decklist Grammar And Explicit Unsupported Formats | Structured DEK input is submitted | `DeckImportTextParserTests.StructuredDekInputIsReportedUnsupported`, `DeckImportTextParserTests.UploadedCsvAndDekFilesAreRejectedByName`, `DeckTransportUploadTests.AnUnsupportedFileNameIsTheFileValidationProblem` |
| deck-management-and-import | Bounded Text Decklist Grammar And Explicit Unsupported Formats | Deck URL is submitted | `DeckImportTextParserTests.DeckUrlIsAnInvalidLineWithoutAnyRequest` |
| deck-management-and-import | Exact Local Catalog Resolution Without Fuzzy Guessing | Exact Oracle or face name resolves | `CatalogImportResolverPostgreSqlTests.AnExactOracleNameResolvesWithoutAPrintPreference`, `CatalogImportResolverPostgreSqlTests.SplitNamesResolveWithEitherSpacedSeparatorAndByFace`, `CatalogImportResolverPostgreSqlTests.ArtSeriesAndMemorabiliaCardsNeverMatchByName` |
| deck-management-and-import | Exact Local Catalog Resolution Without Fuzzy Guessing | Complete print hint resolves | `CatalogImportResolverPostgreSqlTests.ACompletePrintHintResolvesTheConceptAndThePrint`, `CatalogImportResolverPostgreSqlTests.APrintHintResolvesThroughAFaceNameAndIgnoresTheMemorabiliaConcept`, `CatalogImportResolverPostgreSqlTests.CollectorNumbersCompareCaseInsensitivelyAndThePrintChoiceIgnoresIdOrder` |
| deck-management-and-import | Exact Local Catalog Resolution Without Fuzzy Guessing | Set code lacks a collector number | `CatalogImportResolverPostgreSqlTests.AnIncompletePrintHintResolvesByNameAlone`, `DeckImportTextParserTests.SetWithoutCollectorIsARowWarningBeforeTheCompanionWarning`, `DeckImportPreviewTests.EachIssueCarriesItsSeverityLineAndMessage` |
| deck-management-and-import | Exact Local Catalog Resolution Without Fuzzy Guessing | Resolution is missing or ambiguous | `CatalogImportResolverPostgreSqlTests.APrintHintWhoseCardHasAnotherNameOrNoPrintIsUnresolved`, `CatalogImportResolverPostgreSqlTests.AmbiguousNamesListTheirCandidatesByNameThenId`, `DeckImportPreviewTests.EachIssueCarriesItsSeverityLineAndMessage` |
| deck-management-and-import | Exact Local Catalog Resolution Without Fuzzy Guessing | Duplicate physical prints represent one concept | `CatalogImportResolverPostgreSqlTests.DuplicatePrintsOfOneConceptResolveToTheLowestIdWithAWarning`, `CatalogImportResolverPostgreSqlTests.APrintHintSharedByTwoConceptsIsAmbiguous` |
| deck-management-and-import | Exact Local Catalog Resolution Without Fuzzy Guessing | Catalog is not synchronized | `CatalogImportResolverPostgreSqlTests.ACatalogThatIsNotGenerallyReadyIsNotSynced`, `CatalogImportResolverPostgreSqlTests.AnUnavailableCatalogIsNotSyncedAndRunsNoQuery`, `DeckImportPreviewTests.TheCatalogNotReadyYieldsNoResolvedRow` |
| deck-management-and-import | Non-Mutating Complete Import Preview (MODIFIED by this change; mapped to the MODIFIED scenarios) | Complete preview is generated | `DeckImportPreviewTests.ACompletePreviewIsGeneratedWhileTheDeckStaysUnchanged`, `DeckTransportOutcomeTests.TextPreviewPassesUtf8TextAndAnswersThePreview`, `DeckImportHttpPostgreSqlTests.EachRoutePreviewsTheIssueTable` |
| deck-management-and-import | Non-Mutating Complete Import Preview (MODIFIED by this change; mapped to the MODIFIED scenarios) | Preview has blocking issues | `DeckImportPreviewTests.EachIssueCarriesItsSeverityLineAndMessage`, `DeckImportPreviewTests.AnotherUsersDeckIsNotFoundAndEmitsNothing`, `DeckImportApplyTests.AnIncompleteRebuildIsRejectedWithItsPreview` |
| deck-management-and-import | Non-Mutating Complete Import Preview (MODIFIED by this change; mapped to the MODIFIED scenarios) | Direct replacement across the command-zone boundary is unsupported | `DeckImportPreviewTests.IntegrityIssuesComeFirstAndTheUnionKeepsCrossStoreReplacementUnsupported` |
| deck-management-and-import | Non-Mutating Complete Import Preview (MODIFIED by this change; mapped to the MODIFIED scenarios) | Another preview is submitted | `DeckImportPreviewTests.FingerprintsFollowTheModeTextAndDeck`, `DeckImportPanel.test.ts › discards the preview without a message when the text changes`, `decks-journeys.e2e.ts › changing the save mode after a preview discards it` |
| deck-management-and-import | Transactional Stale-Safe Bulk Apply Modes (MODIFIED by this change; mapped to the MODIFIED scenarios) | Merge-add import applies | `DeckImportApplyTests.EachModeAppliesTheVerifiedPreviewInOneTransaction`, `DeckImportApplyTests.MergeAddKeepsDesignatedCommandersAndSeparatesPrintKeys` |
| deck-management-and-import | Transactional Stale-Safe Bulk Apply Modes (MODIFIED by this change; mapped to the MODIFIED scenarios) | Replace-touched-sections import applies | `DeckImportApplyTests.EachModeAppliesTheVerifiedPreviewInOneTransaction`, `DeckImportApplyTests.ATouchedSectionWithoutCommanderRowsKeepsTheCommanders`, `DeckImportTextParserTests.SideboardOnlyImportTouchesOnlyTheSideboard` |
| deck-management-and-import | Transactional Stale-Safe Bulk Apply Modes (MODIFIED by this change; mapped to the MODIFIED scenarios) | Empty header does not clear a touched section | `DeckImportApplyTests.AnEmptyHeaderDoesNotClearItsSection` |
| deck-management-and-import | Transactional Stale-Safe Bulk Apply Modes (MODIFIED by this change; mapped to the MODIFIED scenarios) | Replace-all import applies | `DeckImportApplyTests.EachModeAppliesTheVerifiedPreviewInOneTransaction`, `DeckImportHttpPostgreSqlTests.ACompletePreviewFromEitherRouteAppliesItsMode` |
| deck-management-and-import | Transactional Stale-Safe Bulk Apply Modes (MODIFIED by this change; mapped to the MODIFIED scenarios) | Current construction still matches preview | `DeckImportApplyTests.EachModeAppliesTheVerifiedPreviewInOneTransaction`, `DeckTransportOutcomeTests.ApplyAnswersTheWorkspaceAndSummaryOrTheImportOutcome`, `decks-journeys.e2e.ts › a pasted deck list waits as a preview until Save Changes` |
| deck-management-and-import | Transactional Stale-Safe Bulk Apply Modes (MODIFIED by this change; mapped to the MODIFIED scenarios) | Entry or commander content changed after preview | `DeckImportApplyTests.AConstructionChangeAfterPreviewIsStaleBeforeAnyWrite`, `DeckContentFingerprintTests.EveryOtherTupleFieldFeedsTheFingerprint`, `DeckContentFingerprintTests.ARoleChangeAltersTheFingerprint` |
| deck-management-and-import | Transactional Stale-Safe Bulk Apply Modes (MODIFIED by this change; mapped to the MODIFIED scenarios) | Preview is incomplete or the mode differs at apply | `DeckImportApplyTests.AnIncompleteRebuildIsRejectedWithItsPreview`, `DeckImportHttpPostgreSqlTests.AnIncompletePreviewIsRejectedOnApplyWithItsPreview`, `DeckImportHttpPostgreSqlTests.AnApplyInAnotherModeIsStale` |
| deck-management-and-import | Transactional Stale-Safe Bulk Apply Modes (MODIFIED by this change; mapped to the MODIFIED scenarios) | Deck creation includes valid import text | `DeckCreateWithImportTests.ValidImportTextCreatesTheDeckAndItsConstructionTogether`, `DeckTransportOutcomeTests.CreateWithAnImportAppliesItOrAnswersTheImportOutcome`, `decks-journeys.e2e.ts › create a deck with a complete deck list` |
| deck-management-and-import | Transactional Stale-Safe Bulk Apply Modes (MODIFIED by this change; mapped to the MODIFIED scenarios) | Deck creation import is incomplete | `DeckCreateWithImportTests.AnIncompleteImportRollsTheCreationBackAndReturnsThePreview`, `decks.test.ts › answers an incomplete create-time import with its preview`, `decks-journeys.e2e.ts › an incomplete deck list blocks creation and is corrected in place` |
| deck-management-and-import | Authenticated Paste And File Bulk-Edit Workflow | Owner manages construction in the browser | `decks-journeys.e2e.ts › search the catalog and manage section entries`, `decks-journeys.e2e.ts › set and remove a commander from the catalog search`, `decks-journeys.e2e.ts › two users: each sees only their own decks, and the other deck is not found` |
| deck-management-and-import | Authenticated Paste And File Bulk-Edit Workflow | Owner previews then saves an existing-deck import | `decks-journeys.e2e.ts › a pasted deck list waits as a preview until Save Changes`, `decks-journeys.e2e.ts › an uploaded deck list waits as a preview until Save Changes`, `DeckImportPanel.test.ts › previews a pasted list, holds it as unsaved work, then saves it` |
| deck-management-and-import | Authenticated Paste And File Bulk-Edit Workflow | Browser apply finds a stale preview | `decks-journeys.e2e.ts › a save after the deck changed elsewhere is refused as stale`, `DeckImportPanel.test.ts › drops a stale preview, says to import again, and refreshes the deck` |
| mtg-rules-capabilities | Versioned Rules And Banlist Provenance Without Verbatim Redistribution (reader scenarios only) | Completed undated banlists have different ingestion seconds | `DeckCommanderBanlistReaderTests.UndatedSnapshotsWithDistinctSecondsPreferTheLaterIngestion` |
| mtg-rules-capabilities | Versioned Rules And Banlist Provenance Without Verbatim Redistribution (reader scenarios only; this change adds a stable identifier-descending tie-break, design Decision 7) | Completed undated banlists share an ingestion second | `DeckCommanderBanlistReaderTests.UndatedSnapshotsSharingASecondAnswerOneOfThem` |
| public-api | Bounded Public REST Surface (unchanged; the public document lists no deck operation) | Enumerate the public REST operations | `PublicOpenApiDocumentTests.DocumentsAreSeparate`, `PublicOpenApiDocumentTests.CollectionOperationsDeclareScopeBodyAndStatuses`, `PublicOpenApiDocumentTests.ServedDocumentIsTheCommittedFile` |
| delivery-and-operability | Deck Diagnostics | Diagnose a stale apply | `DeckImportHttpPostgreSqlTests.AChangedDeckIsStaleAndTheEventCarriesTheProblemTraceId`; `DeckImportHttpPostgreSqlTests.AnApplyInAnotherModeIsStale`; `DeckTransportRedactionTests.ConstructionAndImportEventsCarryNoCallerValue` |
| delivery-and-operability | Deck Diagnostics | Diagnose a refused deck shape | `DeckShapePostgreSqlTests.AMismatchedShapeIsRefusedByObjectClassWithoutChanges`; `DeckShapePostgreSqlTests.APartialTableSetIsRefusedWithoutChanges`; `DiagnosticEventRegistryTests.DecksEventsCarryOnlyTokensAndNumbers` |
| delivery-and-operability | Deck Diagnostics | Prove deck event redaction | `DeckTransportRedactionTests.ConstructionAndImportEventsCarryNoCallerValue`; `DeckTransportRedactionTests.TheUnavailableEventCarriesNoCallerValue`; `DiagnosticEventRegistryTests.DecksEventsReduceHostileValuesToTokens` |
| delivery-and-operability | One-Time Data Import | Back up a stopped source | `tools/data-import/steps.test.mjs › backup of a stopped source copies its volume read-only and dumps from a scratch server on the copy`; `tools/data-import/steps.test.mjs › backup deletes the copy and refuses when the stopped source started or stopped meanwhile`; `tools/data-import/steps.test.mjs › restore-test restores into an unpublished PostgreSQL 16 scratch container and compares counts` |
| delivery-and-operability | One-Time Data Import | Back up a running source | `tools/data-import/steps.test.mjs › backup of a running source counts and dumps one read-only snapshot, sending only allowlisted statements`; `tools/data-import/guard.test.mjs › a running source is reached only by psql over stdin and pg_dump of the snapshot, both read-only` |
| delivery-and-operability | One-Time Data Import | Refuse a destination that is not quiet or not fresh | `tools/data-import/steps.test.mjs › import refuses before copying anything when the destination is not quiet or not fresh`; `tools/data-import/sql.test.mjs › every write session checks role, migration lock, other sessions, and marker before anything else` |
| delivery-and-operability | One-Time Data Import | Refuse a group before its parents | `tools/data-import/steps.test.mjs › import refuses a group before its parents are verified into the same database, naming the parent`; `tools/data-import/state.test.mjs › a group imports only after every parent group passed verification into the same database, and only once` |
| delivery-and-operability | One-Time Data Import | Refuse an unmapped column or table | `tools/data-import/table-map.test.mjs › a source column that is neither copied nor dropped is refused by name`; `tools/data-import/table-map.test.mjs › a source table with rows that is neither mapped, pending, nor skipped is refused; an empty one is not`; `tools/data-import/table-map.test.mjs › the map is complete against the source schema replayed from its migrations` |
| delivery-and-operability | One-Time Data Import | Report rows whose parent is missing | `tools/data-import/steps.test.mjs › import reports source rows with a missing parent by table and refuses before copying`; `tools/data-import/sql.test.mjs › the missing-parent report counts, per reference, source rows whose parent is missing`; `tools/data-import/table-map.test.mjs › missing parents refuse the import for this change's groups, and are reported either way` |
| delivery-and-operability | One-Time Data Import | Discard a group that failed verification | `tools/data-import/steps.test.mjs › discard deletes a group that failed verification so it can be imported again, and refuses one that passed`; `tools/data-import/steps.test.mjs › discard removes child groups imported after the group first, and refuses a child that passed`; `tools/data-import/sql.test.mjs › discard deletes children before parents inside the guarded transaction` |
| delivery-and-operability | One-Time Data Import | Roll back a failed copy | `tools/data-import/steps.test.mjs › a refusal or failure inside the session rolls the group back and records nothing`; `tools/data-import/runner.test.mjs › a failed producer stops the stream before COMMIT is written` |
| delivery-and-operability | One-Time Data Import | Verify an import | `tools/data-import/steps.test.mjs › verify compares counts and row-hash digests once, and records counts and digests only`; `tools/data-import/steps.test.mjs › spot-check reads catalog readiness, and checks that a copied bcrypt hash verifies and is rehashed on sign-in`; `tools/data-import/steps.test.mjs › spot-check checks an account without a password by an emailed-link sign-in the owner makes` |
| delivery-and-operability | One-Time Data Import | Rehearse without touching owner data | `tools/data-import/steps.test.mjs › --rehearsal is accepted only for grimoire-validate and replaces one account's password in the restored copy`; `tools/data-import/steps.test.mjs › a full rehearsal touches the source only through inspect and the read-only copy`; `tools/data-import/steps.test.mjs › import refuses a rehearsal run into grimoire-app, any other destination, pending groups, and a run that was cleaned up` |
| delivery-and-operability | One-Time Data Import | Leave no copy behind | `tools/data-import/steps.test.mjs › cleanup removes only labelled scratch containers and volumes and keeps the dump and reports`; `tools/data-import/guard.test.mjs › removal is limited to scratch objects found by their label, and the destination only gets psql as the migration role` |
| delivery-and-operability | One-Time Data Import | Restore a cleaned run for a later group | `tools/data-import/steps.test.mjs › a cleaned run is restored again from its kept dump, and the later groups import and verify from the new copy`; `tools/data-import/state.test.mjs › a cleaned run is restored again only with --destination, for a database holding this run's groups alone and lacking a group` |
| delivery-and-operability | One-Time Data Import | Refuse to restore a cleaned run again | `tools/data-import/steps.test.mjs › restoring a cleaned run again needs --destination, and each refusal changes nothing`; `tools/data-import/steps.test.mjs › --destination without --rehearsal is only for a cleaned run`; `tools/data-import/state.test.mjs › a cleaned run is restored again only with --destination, for a database holding this run's groups alone and lacking a group` |
| delivery-and-operability | One-Time Data Import | Apply delete actions for parents missing from the destination | `tools/data-import/steps.test.mjs › import drops and nulls rows whose parents are missing from the destination, records their keys, and verify digests the adjusted rows`; `tools/data-import/sql.test.mjs › the decks session applies each declared delete action to the staged rows, drops before nulls, in foreign-key order`; `tools/data-import/table-map.test.mjs › the adjustment report lists every table of the group with its dropped and nulled counts and keys` |
| delivery-and-operability | One-Time Data Import | Refuse a print-null collision | `tools/data-import/steps.test.mjs › a nulled print that collides with a no-print entry refuses, naming the deck and the constraint, and imports nothing`; `tools/data-import/sql.test.mjs › a unique violation is an adjustment collision only when the adjustment nulled a column in that table` |
| delivery-and-operability | One-Time Data Import | Verify adjusted rows | `tools/data-import/steps.test.mjs › import drops and nulls rows whose parents are missing from the destination, records their keys, and verify digests the adjusted rows`; `tools/data-import/sql.test.mjs › a digest replays a recorded adjustment: dropped keys are left out and nulled columns digest as null`; `tools/data-import/steps.test.mjs › an import whose adjustment report was not read is recorded, and verify refuses it until it is discarded` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence | Create the deck shape on a clean database | `DeckShapePostgreSqlTests.CleanDatabaseGetsTheV1ShapeAndIsStamped`; `DeckShapePostgreSqlTests.TheDeckStepRunsAfterTheCollectionStep`; `PersistencePostgreSqlTests.ReadinessReportsReadyAfterMigrationAndRuntimeGrants` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence | Verify an existing deck shape | `DeckShapePostgreSqlTests.ASecondRunVerifiesTheShapeAndKeepsEveryRow` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence | Refuse a partial or mismatched deck table set | `DeckShapePostgreSqlTests.APartialTableSetIsRefusedWithoutChanges`; `DeckShapePostgreSqlTests.AMismatchedShapeIsRefusedByObjectClassWithoutChanges` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence | Refuse deck tables the migration role does not own | `DeckShapePostgreSqlTests.ATableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership`; `DeckShapePostgreSqlTests.OwnershipIsCheckedBeforeThePartialSet`; `DeckShapePostgreSqlTests.AnUnreferenceableUsersTableIsRefusedAsOwnership` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence | Refuse deck access on a shape version mismatch | `DecksAvailabilityPostgreSqlTests.AMissingOrMismatchedShapeRowMakesDecksUnavailable`; `DecksAvailabilityPostgreSqlTests.EveryDeckContractRefusesOnAShapeMismatch`; `DecksAvailabilityPostgreSqlTests.ApplicationReadinessIsUnchangedWhileDecksAreUnavailable` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence | Grant the web role an excess deck privilege | `DeckShapePostgreSqlTests.AForbiddenPrivilegeFailsTheFactCheck`; `DeckPrivilegeFactsTests.TheGrantListGivesTheBanlistTablesSelectOnly` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence | Register the playtesting rules shape step | `DeckRulesStepPostgreSqlTests.TheRulesStepWithItsFourEntryListPasses`; `DeckRulesStepPostgreSqlTests.AnExtraPrivilegeFailsTheCheckWithTheRulesStep`; `DeckPrivilegeFactsTests.WithTheRulesStepTheFourEntryListIsRequired` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence | Register the rules shape step with an incomplete grant list | `DeckRulesStepPostgreSqlTests.AMissingEntryFailsTheCheck` |
| modern-dotnet-platform | Decks Feature Owns Deck Persistence | Query catalog tables from the Decks feature | `ArchitectureBoundaryTests.DecksNeverDependsOnAnotherFeaturesInternals`; `ArchitectureBoundaryTests.ProviderFeaturesNeverDependOnDecks`; `ArchitectureBoundaryTests.DecksSqlNeverQueriesCatalogOrCollectionTables` |
| modern-dotnet-platform | Explicit Persistence Ownership | Boot against a clean database | `PersistencePostgreSqlTests.MigrationCreatesOnlyOwnedObjectsAndIsIdempotent`; `PersistencePostgreSqlTests.ReadinessReportsReadyAfterMigrationAndRuntimeGrants`; `PersistencePostgreSqlTests.CleanMigratedDatabaseReportsNotReady` |
| modern-dotnet-platform | Explicit Persistence Ownership | Create the catalog shape | `CatalogShapePostgreSqlTests.CleanDatabaseGetsTheV1ShapeAndExtensionsAndIsStamped` |
| modern-dotnet-platform | Explicit Persistence Ownership | Refuse catalog tables the migration role does not own | `CatalogShapePostgreSqlTests.ACatalogTableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership` |
| modern-dotnet-platform | Explicit Persistence Ownership | Run Operations migrations before the catalog shape step | `CatalogShapePostgreSqlTests.TheCatalogStepRunsAfterTheOperationsStep`; `CatalogShapePostgreSqlTests.CleanDatabaseGetsTheV1ShapeAndExtensionsAndIsStamped` |
| modern-dotnet-platform | Explicit Persistence Ownership | Refuse a partial or mismatched catalog table set | `CatalogShapePostgreSqlTests.AMismatchedShapeIsRefusedByObjectClassWithoutChanges` (its theory data includes the five-of-six partial set) |
| modern-dotnet-platform | Explicit Persistence Ownership | Verify a current catalog shape without change | `CatalogShapePostgreSqlTests.VerifyOfTheCurrentShapeWritesNothing` |
| modern-dotnet-platform | Explicit Persistence Ownership | Refuse catalog access on a shape version mismatch | `PersistencePostgreSqlTests.ShapeVersionRowGatesTheCatalogUntilMigrateStampsItAgain`; `CatalogShapeVersionGatePostgreSqlTests.SeedAndSnapshotImportsAreRefusedWithoutChangingTheSixTables`; `CatalogShapeVersionGatePostgreSqlTests.APricingRefreshRefusesWithoutWritingTheSixTables` |
| modern-dotnet-platform | Explicit Persistence Ownership | Grant the web role an excess privilege | `CatalogShapePostgreSqlTests.AForbiddenWebPrivilegeFailsTheFactCheck`; `OperationsSchemaPostgreSqlTests.EachForbiddenOperationsPrivilegeTripsTheFactCheck`; `DatabaseGuardPostgreSqlTests.PublicGrantOnAnUnownedPublicTableTripsTheFactCheck` |
| modern-dotnet-platform | Explicit Persistence Ownership | Prove the web role's catalog and job privileges | `CatalogShapePostgreSqlTests.TheWebRoleHasCatalogDmlAndTemporaryButNoDdl`; `OperationsSchemaPostgreSqlTests.WebRoleHoldsExactlyDmlOnTheJobRecordAndEveryQuartzTable`; `SchedulerRolesPostgreSqlTests.UnstartedWebSchedulesButNeverExecutesAndOneStartedWorkerRunsEachTriggerOnce` |
| modern-dotnet-platform | Explicit Persistence Ownership | Use only the application database | `FeatureContextConnectionPostgreSqlTests.EveryFeatureContextResolvesTheModesConnection` (all six contexts, including `DecksDbContext`, in every platform mode); `ConnectionSettingTests.TheServerReadsOnlyThePlatformConnectionSettings` and `ShippedSettingsNameOnlyThePlatformConnection`; `RuntimeModeParserTests.UnknownPositionalModeFailsClosed` (no `inspect` mode) |
| modern-dotnet-platform | Explicit Persistence Ownership | Run migration steps as the migration role | `FeatureContextConnectionPostgreSqlTests.EveryFeatureContextResolvesTheModesConnection`; `PersistencePostgreSqlTests.MigrationCreatesOnlyOwnedObjectsAndIsIdempotent`; `DeckShapePostgreSqlTests.CleanDatabaseGetsTheV1ShapeAndIsStamped` (deck tables owned by the migration role) |
| vue-frontend-application | Deck Workspace Experience | Create a deck with create-time import | `decks-journeys.e2e.ts › create a deck with a complete deck list`; `DeckCreateWithImportTests.ValidImportTextCreatesTheDeckAndItsConstructionTogether`; `DeckFormView.test.ts › creates a deck with the chosen values, then opens it` |
| vue-frontend-application | Deck Workspace Experience | Correct incomplete create-time import text | `decks-journeys.e2e.ts › an incomplete deck list blocks creation and is corrected in place`; `DeckFormView.test.ts › renders an incomplete create-time import in place, keeps the values, and creates nothing` |
| vue-frontend-application | Deck Workspace Experience | Preview and save an import | `decks-journeys.e2e.ts › a pasted deck list waits as a preview until Save Changes`; `decks-journeys.e2e.ts › an uploaded deck list waits as a preview until Save Changes`; `DeckImportPanel.test.ts › previews a pasted list, holds it as unsaved work, then saves it` |
| vue-frontend-application | Deck Workspace Experience | Save a stale preview | `decks-journeys.e2e.ts › a save after the deck changed elsewhere is refused as stale`; `DeckImportPanel.test.ts › drops a stale preview, says to import again, and refreshes the deck` |
| vue-frontend-application | Deck Workspace Experience | Share a workspace view | `DeckWorkspaceView.test.ts › writes a chosen view and group to the URL and regroups the canvas`; `decks-journeys.e2e.ts › an invalid view or group is dropped from the URL` (reloads and keeps Grid); `presentation.test.ts › reads valid values and applies the defaults otherwise` |
| vue-frontend-application | Deck Workspace Experience | Operate the workspace with a keyboard | `decks-journeys.e2e.ts › keyboard only: create, add a card, use the card menu, import, and delete`; `DeckWorkspaceView.test.ts › opens from the keyboard, moves through items, and returns focus on Escape`; `DeckListView.test.ts › moves focus to the next deck, then the previous, then the heading after confirmed deletes` |
| vue-frontend-application | Deck Workspace Experience | Follow the Playtest link | `DeckWorkspaceView.test.ts › links a Commander deck to its playtest when that route is registered`; `presentation.test.ts › finds a registered playtest route and refuses the catch-all`; `src/frontend/scripts/check-boundaries.mjs` (cross-feature import probes for the `eslint.config.js` boundaries rule) |
| vue-frontend-application | Deck Workspace Experience | Show unknown ownership | `DeckWorkspaceView.test.ts › shows ownership unknown when the collection could not be read`; `DeckTransportOutcomeTests.UnknownOwnershipLeavesTheReportsOwnershipMembersNull` |
| vue-frontend-application | Bounded Frontend Payload And Browser Storage | Check release bundle budgets | `src/frontend/scripts/check-bundle-budgets.mjs` (`pnpm budget:check`, run by the frontend `check` script in validate; fails on JavaScript outside every budget group) |
| vue-frontend-application | Bounded Frontend Payload And Browser Storage | Inspect browser storage | `e2e/support/fixtures.ts › storageGuard` (auto fixture after every Playwright test); `decks-journeys.e2e.ts › an invalid view or group is dropped from the URL` (`expectNoClientSecrets`); `decks-accessibility.e2e.ts › list and form rows` (`expectStorageAllowlist`) |
