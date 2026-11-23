## Context

`migrate-collection` is umbrella child 5.3 (`openspec/changes/modernize-grimoire-platform/`, Decision 2, gate G5, and task 5.3). It builds on the archived `bootstrap-dotnet-platform`, `establish-dotnet-identity`, and `migrate-catalog-read-api` children, and on the active `migrate-catalog-ingestion-operations` child (Decision 1 explains why).

**What exists today (2026-11-20):**

- **Target features:** `Accounts`, `Catalog`, and `Operations`, found by reflection through `IFeatureModule`. There is no `Collection` feature, no `cards` mapping, and no `/api/v1/cards` or `/app-api/collection/**` route; those paths reach the `/api/v1/{**path}` and `/app-api/{**path}` `404` fallbacks.
- **Catalog:** published contracts are `ICatalogReadiness` and `IDisplayLocaleResolver`. There is no published print lookup; the print read (`ICatalogReadService`) is internal, and the architecture tests forbid other features from using it. Every wire member carries `[JsonPropertyName]` in snake_case, and decimals use `DecimalStringJsonConverter`.
- **Catalog persistence is mid-change.** Today the target reads the preserved catalog through the legacy read-only connection. `migrate-catalog-ingestion-operations` (Slice 3 onward, not yet landed) replaces that with `CatalogDbContext`, `CatalogShape.v3.json`, `CatalogShapeStep` at order 700, and `grimoire_platform.target_shape_versions`. This plan is written against that end state.
- **Accounts:** `ICurrentUserAccessor.GetRequired()` returns `CurrentUser(UserId, IsAdministrator, ProductTier, Locale)`. `AccountsPolicies.ApiScopeCardsRead` and `ApiScopeCardsWrite` already exist. Unsafe `/app-api` methods use `.RequireAppApiRequestProtection()` (expected user `409 principal-changed`, then antiforgery `400`). `PublicApiFailures` writes `400`, `401`, `403`, `404`, `500`, and `503` envelopes but no `422` field-error map.
- **Persistence:** `TargetMigrationStepOrder` has `IdentityShape = 300` through `OperationsMigrations = 650`, and ingestion adds 700. `TargetAdoptedTable` registrations drive both the guard and the "no privilege on unadopted `public` tables" fact. The identity manifest (`LegacyIdentityShape.v1.json`) shows the exact-manifest format: tables, columns with type modifiers, indexes and constraints by name.
- **Diagnostics:** events 1000–1434 are used, 1500–1699 are reserved by ingestion, 1800–1899 are claimed by the `migrate-decks-and-import` draft, and 1900 is in use (`target_migration_web_role_missing`). 1700–1799 is free and is this child's block.
- **Frontend:** features `accounts`, `catalog`, `home`, and (with ingestion) `admin`. Features may not import each other; they compose in `src/app`, and `src/shared` is importable by features. `check-bundle-budgets.mjs` fails on unattributed JavaScript. The e2e URL allowlist (`allowedSearchParameters`) has no collection keys. No collection seam exists in the catalog views.
- **Phoenix reference (frozen):**
  - **Domain:** `src/lib/grimoire/collection.ex` and `collection/{card,card_summary,valuation,stats,export}.ex`; condition multipliers in `src/config/config.exs`.
  - **API:** `CardController` and `CardJSON` under `resources "/cards"` in the `[:api, :api_access_token]` scope, with `FallbackController` and `ChangesetJSON`.
  - **Browser:** `card_live/{index,show,form,catalog_entry_form}.ex`, plus the collection parts of `catalog_live/{index,show}.ex`, all in `live_session :require_authenticated_user`.
  - **Schema:** `cards` from `20260325212238_create_cards.exs`, `20260326230000_split_catalog_into_oracle_cards_and_prints.exs` (`catalog_print_id`, `on_delete: :nilify_all`), and `20260330200000_add_card_finish_and_print_prices.exs` (`finish`, and the one-time explosion of quantities into per-copy rows).
  - **Tests:** `collection_test.exs`, `card_controller_test.exs`, `card_live_test.exs`, `card_mobile_flow_test.exs`, `card_print_selection_test.exs`, and the collection parts of `catalog_live_test.exs`.
- **Handoffs owned here** (umbrella task 5.3):
  - from `migrate-catalog-read-api`: the catalog-embedded collection controls (the add buttons, the add-print modal, the opened-set selector, the re-identification banner, and the `return_to`, `acquisition_context`, `add_print`, and `catalog_print_id` URL parameters) and reuse of the Catalog display-locale contract for collection display fields, including the collection half of "Prefer the saved actor locale";
  - from `migrate-catalog-ingestion-operations`: declare `cards.catalog_print_id` into `catalog_prints` with `ON DELETE SET NULL`, as Phoenix does, and re-prove catalog replacement against collection rows;
  - from the umbrella: G5 implementation acceptance, and the "Enumerate the public REST operations" half for the six `/api/v1/cards` operations, which `migrate-catalog-read-api` recorded as owned here.

**Discovery.** Read-only lanes inventoried the Phoenix browser behavior and the target seams on 2026-11-20. Their reports drive the decisions below and were not committed.

**Canonical inventory, planning evidence (2026-11-20).** The Repository Owner's standing approval allows read-only catalog queries against the preserved database in `grimoire-db-1`. The attempt found the container stopped (exited two days earlier). It was not started, because starting PostgreSQL on the preserved volume writes to it (recovery and checkpoint) and the approval covers reads only. Nothing was read. The container was still stopped at the planning commit, so the inventory moved from task 1.3 to task 4.4, which runs it once the Repository Owner has the container running; Decision 2 records the decision that does not depend on it and the one result that does.

**Canonical inventory, result (2026-11-23, task 4.4).** The Repository Owner explicitly approved starting the stopped `grimoire-db-1` for this run and stopping it afterwards (`docker start` of that container alone, not Compose). The last shutdown had been clean, so startup ran no recovery; the stop wrote its shutdown checkpoint (2 buffers). The databases were listed and `grimoire_dev` confirmed; every query ran inside `BEGIN READ ONLY; … ROLLBACK;` as `postgres` over the container's local socket, and `.env` was not read. Findings:

| Item | Canonical `public.cards` | Against Manifest v1 |
| --- | --- | --- |
| Owner | `postgres` | Not the migration role, so 6.2 transfers ownership as planned |
| Constraints | `cards_pkey` (p), `cards_user_id_fkey` (f, `ON DELETE CASCADE`), `cards_catalog_print_id_fkey` (f, `ON DELETE SET NULL`) | Names, keys, and actions match; no `items_*` name |
| Indexes | `cards_pkey`, `cards_user_id_index`, `cards_user_id_name_index`, `cards_catalog_print_id_index` | Names, methods, uniqueness, and keys match; operator classes and collations were not read, so the cutover's verify step is the full proof |
| Triggers, rules, policies | only the four internal foreign-key triggers; no rule, no policy, row security off | Match |
| Columns | the 13 manifest columns with the same types, nullability, and defaults (including `finish` `NOT NULL` with default `NULL::character varying`) | Match |
| Copies by `finish` | `nonfoil` 252, `foil` 46, `unknown` 0, `NULL` 0 | No `NULL` finding |
| Print-less copies | 0 copies in any game; 0 print-less MTG groups | Nothing to carry today |
| Totals | 298 copies in 287 groups for 1 user; 0 `unknown`-finish groups; no `public.items`; 42 Phoenix migration rows, the latest `20260602170000` (the repository has 41 files; the extra row is most likely the recognition-retention migration deleted in `8f4e243`) | — |

So the 6.2 constraint rename is **not needed**: the canonical table never began as `items`. The carry rule for unknown-finish and print-less MTG groups stays in the handoff, because the canonical collection can still change before cutover.

## Goals / Non-Goals

**Goals:**

- Complete target collection behavior, in the browser and over `/api/v1`, matching the normative specs and Phoenix's observed behavior, with every intentional difference named.
- Make `cards` target-owned through a creation path and an adoption path, with the Phoenix foreign-key actions.
- Prove per-copy and grouped behavior, transactionality, authorization and IDOR handling, contract parity, accessibility, and performance on isolated target data, and close G5's implementation acceptance.
- Close the catalog-read and catalog-ingestion handoffs.

**Non-Goals:**

- **Analytics:** post-mutation snapshot capture, product events (add-context selection, pack-set selection, collection-card creation, repeat maintenance, and value-surface engagement), and the collection-index analytics panel. These belong to `migrate-analytics` (Decision 1).
- **The Phoenix collection export task** (`mix collection.export`). No requirement covers it; the orchestrator deferred it (OD-4, decided).
- **The deck report.** This child publishes `ICollectionOwnedCopyCounts` (Decision 3); the "Ownership and value" report that consumes it belongs to `migrate-decks-and-import`.
- **Push updates across tabs.** The umbrella excludes SignalR, and the baseline promises none (Decision 9).
- **The preserved canonical database:** adopting `cards` there belongs to `cut-over-and-retire-phoenix`. The only access here is the read-only inventory under the standing read approval (Decision 2).
- **New collection features** such as search, filters, pagination, import, or a bearer stats endpoint.

## Decisions

### 1. Capabilities, handoffs, and sequencing

This child modifies the two capabilities the umbrella assigns, `collection-management` and `public-api`, and also `modern-dotnet-platform`, `vue-frontend-application`, and `delivery-and-operability`:

- **Why `modern-dotnet-platform`:** the `Collection` feature, its two transports, its published contracts, and the target-owned `cards` table with its manifest, step, gating, and grants are platform rules of the same kind that catalog and operations added there. They go in one ADDED requirement. Ingestion's synced "Explicit Target Persistence and Identity Inspection Ownership" enumerates a closed list ("four separately owned contexts"), which `CollectionDbContext` would contradict, so this child also carries one MODIFIED delta of that requirement: five contexts, a pointer bullet to the ADDED requirement, the `cards` web-role privileges, and the clean-boot scenario naming the collection shape. The draft is written against ingestion's current text, and task 2.1 rebases it on the synced main spec at the start of apply.
- **Why `vue-frontend-application`:** the collection routes, the catalog-embedded controls, and the lazy `collection` bundle budget are frontend contracts.
- **Why `delivery-and-operability`:** collection diagnostics are new behavior. They go in one ADDED requirement rather than modifying "Structured Redacted Local Diagnostics", which ingestion modifies.
- **Scoped to the target:** every stricter or changed behavior is written "on the target application", so the frozen Phoenix reference stays conformant. Baseline collection requirements stay as written, except the one browser-journey requirement this child modifies (Decision 9 and OD-1).
- **Scenarios unchanged and proved here:** every baseline `collection-management` scenario; the collection scenarios of `public-api` ("Bounded Public REST Surface" for the six card operations, "Bearer Actor and Scope Enforcement" for `cards:read` and `cards:write`, "JSON Envelopes and Error Outcomes", "Owner-Hidden Collection Access", "Grouped Collection Representation", "Collection Card Creation Contract", "PUT and PATCH Partial-Merge Compatibility", "Collection Deletion Transport", and the collection half of "Prefer the saved actor locale").

**Sequencing (orchestrator decision, 2026-11-20).** Plan approval may happen now. Apply begins only after `migrate-catalog-ingestion-operations` archives, because:

- the `cards.catalog_print_id` foreign key needs a target-owned `catalog_prints` and the 700 catalog step;
- the print lookup reads `CatalogDbContext`, and the pricing freshness caption reads ingestion's freshness rule;
- the two MODIFIED deltas (the `vue-frontend-application` budget requirement and the `modern-dotnet-platform` persistence requirement) must be rebased on ingestion's synced text, and both changes regenerate the same OpenAPI documents, `schema.ts`, e2e stack, and budget script.

**Rebasing MODIFIED deltas (orchestrator decision, 2026-11-20).** Both MODIFIED deltas are drafted now against the current text and rebased onto the then-current main spec at the start of apply (task 2.1), then re-validated strictly. `migrate-decks-and-import` modifies the same budget and persistence requirements but, because its apply starts before collection archives, drafts its deltas against the text collection will leave behind and rebases only at its archive-time task 8.1.

**Shared generated files (orchestrator decision, 2026-11-20, becoming an umbrella rule in the planning commit).** Files that several children regenerate or extend are serialized across children: both OpenAPI documents, `schema.ts`, `check-bundle-budgets.mjs`, `TargetDiagnosticEvents*.cs`, `PlatformPersistenceContracts.cs`, the e2e harness (`e2e/support/stack.ts`, `e2e/support/fixtures.ts`, `e2e/fixtures/**`, and the URL and storage allowlists), the shared Problem classifier and API barrel (`src/api/problem.ts` and `src/api/index.ts`), `scripts/target/stack.mjs`, and files of the same kind. Only one active child edits them at a time, and each slice rebases them on the current branch head before editing. Within this child the orchestrator alone owns them (Decision 15).

The umbrella's Decision 2 row and dependency graph gain the ingestion prerequisite in the planning commit.

**Handoffs, appended to the umbrella in the planning commit:**

| To | Handoff |
| --- | --- |
| `migrate-analytics` (5.4) | Register a snapshot-capture subscriber on the `ICollectionMutationObserver` seam and read grouped positions through `ICollectionReader` (Decision 3). This proves the baseline scenarios "Collection mutation refreshes today's snapshot" and "Post-mutation snapshot capture fails" on the target. Add the collection and catalog product events, with their surfaces and attributes as Phoenix records them. Note that Phoenix's `collection_card_created` `quantity` metadata is the whole group's count, not the number added. Also add the collection-index analytics panel, gated by the `AnalyticsCapability` policy. |
| `migrate-decks-and-import` (5.5) | Consume `ICollectionOwnedCopyCounts` (Decision 3) for the deck report's ownership section. While it answers unavailable, or before this child archives, the report shows ownership as unknown, never as zero. |
| `cut-over-and-retire-phoenix` (6.2) | Adopt the canonical `cards` table through the collection shape step, which requires the migration role to own `cards` (Decision 2, `ownership` refusal). No constraint rename is needed: the canonical inventory (task 4.4, 2026-11-23) found the manifest's `cards_*` names (Decision 2). Carry the canonical unknown-finish and print-less MTG groups unchanged; this is the umbrella's "unknown-finish/manual collection repair" compatibility row. |

### 2. Target-owned collection shape

**Manifest v1.** One exact manifest, `CollectionShape.v1.json`, under `Features/Collection/Internal/Persistence/`, in the identity manifest's format. It describes `public.cards` exactly as Phoenix's migrations leave it, and Task 2.1 captures the exact file from a Phoenix-migrated database:

| Column | Shape |
| --- | --- |
| `id` | `uuid` not null, no default, primary key `cards_pkey` |
| `game` | `varchar(255)` not null, default `'mtg'::character varying` |
| `name` | `varchar(255)` not null |
| `set_code`, `collector_number`, `notes` | `varchar(255)` null |
| `quantity` | `integer` not null, default `1` |
| `condition` | `varchar(255)` not null, default `'near_mint'::character varying` |
| `finish` | `varchar(255)` not null, default `NULL::character varying` (Phoenix's migration adds the column with an explicit null default, which the capture keeps; task 2.1) |
| `user_id` | `uuid` not null, `cards_user_id_fkey` to `users(id)` `ON DELETE CASCADE` |
| `catalog_print_id` | `uuid` null, `cards_catalog_print_id_fkey` to `catalog_prints(id)` `ON DELETE SET NULL` |
| `inserted_at`, `updated_at` | `timestamp(0) without time zone` not null |

Indexes: `cards_pkey`, `cards_user_id_index`, `cards_user_id_name_index`, and `cards_catalog_print_id_index`. There are no check constraints, triggers, rules, or policies. The target adds nothing, so the created and adopted shapes are identical and there is no upgrade path. A later shape change ships as manifest v2 with a versioned upgrade step.

**Constraint names on a table that began as `items` (orchestrator decision, 2026-11-20).** Phoenix's `20260326000100_rename_items_to_cards.exs` renames a pre-existing `items` table and its two indexes, but not its constraints. A database whose table began as `items` therefore keeps `items_pkey` (and its index) and `items_user_id_fkey`. `cards_catalog_print_id_fkey` and `cards_catalog_print_id_index` always carry `cards_` names, because they were added after the rename. Decision:

- **The manifest stays exact, with no name tolerance.** The created and adopted shapes stay identical, and the failure mapping (Decision 5) keys on exact constraint names. Verification of an `items_*`-named table refuses with object class `constraint` (or `index` for the primary-key index) and names the expected and found names.
- **The cutover renames, not the target.** On a database whose table began as `items`, the cutover would run `ALTER TABLE cards RENAME CONSTRAINT items_pkey TO cards_pkey` and `… items_user_id_fkey TO cards_user_id_fkey` before `migrate`, in the owner-operated step that transfers ownership of `cards` to the migration role. Both are metadata-only. The canonical database needs neither (next bullet).
- **The inventory decides only whether the rename runs.** It ran on 2026-11-23 (task 4.4) and found `cards_pkey` and `cards_user_id_fkey`, so the 6.2 handoff carries no rename.

**Canonical inventory.** Read-only, under the Repository Owner's standing approval for reads of `grimoire-db-1`: catalog queries and aggregate counts only, inside `BEGIN READ ONLY; … ROLLBACK;`, after confirming the database name with `\l`, and never reading credentials from `.env`. It records, as dated planning evidence with no row data beyond counts:

- the owner of `public.cards`, and every constraint (name, type, and delete action), index, trigger, rule, and policy name on it, compared with manifest v1;
- copy counts by `finish`, including `unknown` and `NULL` (the column is `NOT NULL`, so a `NULL` count above zero is itself a finding);
- print-less copies by `game`, and print-less MTG groups;
- total copies, groups, and `unknown`-finish groups.

If the container is not running, the inventory does not start it without the Repository Owner's explicit approval for that run, because starting PostgreSQL writes to the preserved volume. The 2026-11-23 run had that approval.

**Create or verify.** A `CollectionShapeStep` (`ITargetMigrationStep`, order `TargetMigrationStepOrder.CollectionShape = 750`, after the catalog shape step at 700) runs under the existing advisory lock:

- **Create:** when `public.cards` is absent, it creates the v1 shape exactly, whether the database is created or adopted, and stamps `collection` with origin `created`.
- **Verify:** when `public.cards` exists, it verifies v1 exactly and stamps origin `adopted`, or keeps the existing row when it already names v1.
- **Refuse:** a mismatch refuses with the differing object class (`table`, `column`, `index`, `constraint`, `trigger`, `rule`, `policy`) and changes nothing. A `catalog_print_id` key with any action other than `SET NULL`, or a missing one, is a `constraint` mismatch.

**Preflight.** The step's read-only preflight runs with the others. When `cards` exists, it requires the migration role to own it. When the step will create `cards`, it requires the migration role to own, or hold `REFERENCES` on, `users` and `catalog_prints`, because both foreign keys need it (`users` is adopted on an Adopt run and may have another owner). Either failure refuses with `ownership`. On an Adopt run, every collection refusal happens in preflight, before identity stamps the marker at 300. Creation is proven against a clean database; verification against a database built by Phoenix's own migrations, run by `mix ecto.migrate` as the non-superuser migration role on a disposable cluster, exactly as ingestion does.

**Shape version and gating.** The step stamps `grimoire_platform.target_shape_versions` row `collection` with `v1`, its origin, and the time. Collection reads and writes require all three:

- the target-database marker matches the current server and database, as `AGENTS.md` requires;
- the `collection` row names v1;
- the `catalog` row names the catalog manifest version the running code expects, because `cards` references `catalog_prints` and valuation reads it.

Otherwise both transports answer with the collection-unavailable outcome (Decision 7). Catalog *readiness* (`not_ready`) does not gate the collection, matching Phoenix: lists still render, with unlinked or unpriced groups valued `missing_price`, and an MTG create fails validation because no print resolves.

**Grants and facts.** `public.cards` becomes a `TargetAdoptedTable` registration. The web role gets `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on it. The fact check forbids the web role `TRUNCATE`, `REFERENCES`, or `TRIGGER` on `cards`, as well as ownership. Referential actions (`CASCADE` from `users`, `SET NULL` from `catalog_prints`) run with the table owner's rights, so the web role needs nothing more for catalog replacement or user deletion.

### 3. Collection feature structure and published contracts

`Features/Collection` keeps one internal module, `CollectionModule.cs`:

- **`Contracts`:**
  - `ICollectionReader`: an owner's grouped summaries and aggregates, for `migrate-analytics`.
  - `ICollectionMutationObserver`: called after commit with the owner id and mutation kind (`create`, `update`, `delete`). Subscriber exceptions are logged with event 1712 and never fail or undo the mutation. No subscriber is registered in this change.
  - `ICollectionOwnedCopyCounts`, for `migrate-decks-and-import`: `GetOwnedCopyCountsAsync(ownerId, oracleCardIds, ct)` returns either `Available`, a map from each requested Oracle card id to the owner's copy count, or `Unavailable` with the collection state (`absent` or `incompatible`).
    - **Counting matches Phoenix's `load_owned_quantities_by_oracle_id`:** every copy row of the owner whose `catalog_print_id` resolves to a print of that Oracle card, whatever its finish (including `unknown`), condition, or notes. Print-less copies count for nothing. A requested id with no copies maps to `0`. An empty request answers an empty `Available` map without a query.
    - **Reading:** Collection never joins catalog tables. It counts the owner's rows per `catalog_print_id` on `CollectionDbContext` (owner predicate included), maps print ids to Oracle ids through `ICatalogPrintLookup.GetValuationInputsAsync`, and keeps only the requested Oracle ids. It is no-tracking, takes no lock, and sees committed state.
    - **Unavailable:** when the collection gate (Decision 2) fails, it answers `Unavailable` rather than throwing, and the deck report shows ownership as unknown, never as zero. Decks owns that display; this contract only reports the state.
    - **Owner:** the caller passes its own current user's id. The contract trusts it, as `ICollectionReader` does, and is never exposed on a transport.
- **`Internal/Persistence`:** `CollectionDbContext` (maps `cards` only, `ExcludeFromMigrations`, gate-aware interceptor), the manifest, `CollectionShapeStep`, and the owner lock.
- **`Internal/Rules`**, each named `*ProductRule`:
  - normalization and casting;
  - identity (catalog-backed and manual);
  - finish availability and default finish;
  - valuation;
  - grouping and the two orderings;
  - representative choice and resizing.
- **`Internal/Mutation`:** the one mutation service (create, update, delete) that both transports call.
- **`Internal/Reading`:** the one read service and the representation records.
- **`Internal/Http`:** the two endpoint groups and the card-body binder.

**Catalog contracts consumed.** Collection may use only published Catalog contracts. This change adds three to `Features/Catalog/Contracts`, implemented over `CatalogDbContext` inside Catalog:

- `ICatalogPrintLookup`:
  - `ResolveForReferenceAsync(printId, DbTransaction, ct)` resolves an MTG Scryfall print on the caller's transaction and takes `FOR KEY SHARE` on its row, so a concurrent catalog replacement cannot delete it before commit. It returns `id`, `name`, `set_code`, `collector_number`, the three finish flags, and `oracle_card_id`.
  - `GetValuationInputsAsync(printIds, ct)` returns, per print, the three USD prices, the finish flags, `oracle_card_id`, and `set_name` for reads. It is no-tracking and read-only.
- `ICatalogDisplayFormatting`: locale-aware currency and date-time display, built on the existing Catalog price and date display rules. Task 2.3 adds date-time formatting matching Phoenix's `Localization.format_datetime` if the existing rules lack it.
- `ICatalogPricingFreshness`: the latest completed or skipped pricing refresh's time and its `fresh`, `stale`, or `missing` state, built on ingestion's read-time freshness rule.

Catalog's existing Elixir-compatible case mapping moves from Catalog internals to a published contract, so the value ordering's tie key (Decision 4) uses the same mapping. Catalog behavior does not change.

**Display locale.** Both transports resolve the display locale through `IDisplayLocaleResolver`: the saved locale from `CurrentUser.Locale`, then `Accept-Language`, then `en-US`. This is the catalog-read handoff.

### 4. Per-copy and grouped behavior

The C# port reproduces `Grimoire.Collection` and `Collection.Card`, including these parity hazards, each pinned by a named rule test and a differential corpus entry:

- **Casting** (Ecto `cast/4` parity):
  - Unknown members of `card`, including `id`, `user_id`, `copy_count`, and `inserted_at`, are ignored.
  - An empty string casts to the field's schema default, as Ecto 3.13 does: `game` to `mtg`, `finish` to `unknown`, `condition` to `near_mint`, and every other field to no value. (Corrected 2026-11-23 from a Phoenix oracle run of `Card.changeset/4`; the plan said every field cast to no value.)
  - `quantity` accepts a JSON integer or a string holding a base-10 integer with an optional sign (`"3"`, `"+3"`). Floats, booleans, other strings, and whitespace-padded digits are `is invalid`.
  - **Reconciling `"3"` with the baseline (orchestrator decision, 2026-11-20): accept it, with no sanctioned difference.** The baseline's "explicitly supplied positive integer quantity" is checked after casting. Phoenix's Ecto `:integer` cast turns `"3"` into `3` (`Integer.parse/1` with nothing left over) before `validate_number(:quantity, greater_than: 0)` runs, so the conformant reference accepts it, and the target matches. A value that does not cast is `is invalid`, never coerced.
  - Text fields accept JSON strings or `null`; any other JSON type is `is invalid`.
  - `game`, `finish`, and `condition` accept only their exact lowercase values.
  - `catalog_print_id` accepts a 36-character hyphenated UUID in either case. Anything else is `is invalid`, a deliberate fix (Decision 11).
- **Normalization:** trim `name` and `collector_number`; trim and uppercase `set_code`; trim `notes` and `catalog_print_id`, with blank becoming no value.
- **Defaults:** on create, `game` defaults to `mtg` and `condition` to `near_mint`. The Ecto schema defaults `finish` to `unknown` (the column's only default is `NULL`), so a create that omits `finish` fails with `finish: must be selected for new collection entries`, not `can't be blank`. A create with `finish` `""` casts to `unknown` and fails with that message alone; `null` fails with `must be selected for new collection entries`, then `can't be blank`; an invalid value such as `"FOIL"` fails with that message, then `is invalid`. An update with `finish` `""` fails with `must be selected for collection entries`. The differential corpus has a row for each.
- **Catalog identity:**
  - The print reference is resolved first: from the request when the member is present (a JSON `null` means none), otherwise from the existing group.
  - A resolved print forces `game` `mtg` and the print's `name`, `set_code`, and `collector_number`. So an update that changes `game` while a print stays referenced keeps `mtg`.
  - An unresolved reference adds `catalog_print_id: does not reference a known catalog print`.
  - An MTG entry without a reference adds `catalog_print_id: must reference a catalog print for Magic entries`, after `name`, `set_code`, and `collector_number` are required.
- **Finish rules:**
  - `unknown` on a new entry: `must be selected for new collection entries`.
  - `unknown` on an existing group already `unknown`: accepted.
  - `unknown` on a known finish: `must be selected for collection entries`.
  - A concrete finish not advertised by a print that advertises any: `is not available for the selected print`. A print with no advertised finish accepts all three.
- **Error map:** field keys and message strings match Phoenix's `ChangesetJSON` output, including each field's message order. The differential compares them as arrays. Key order inside `errors` is not significant.
- **Grouping:** SQL `GROUP BY` over `user_id` and the eight grouping fields, so null-valued fields group together and `notes` compare exactly.
- **Default order:** SQL `ORDER BY lower(name), set_code, collector_number, finish, condition, notes NULLS LAST` under the database collation, as Phoenix does. Finish and condition sort as their stored strings.
- **Value order:**
  - It sorts in memory after valuation: priced values descending, unavailable values last.
  - Ties use Phoenix's `identity_sort_key`: the Elixir-downcased name, `set_code` and `collector_number` with no value as the empty string, the lowercased finish and condition, then notes as `{0, downcased notes}` or, with no value, `{1, ""}`, so present notes sort first. Both the name and the notes are downcased with the promoted Elixir-compatible case mapping.
  - "Ordinal" means UTF-8 byte order, as Elixir compares binaries: the port compares the UTF-8 encodings byte by byte, not .NET UTF-16 ordinal order, which differs for supplementary characters.
  - The sort is stable over the default SQL order.
- **Representative identifier:** a list group uses `MIN(id::text)`; an item read keeps the requested copy id; a create returns the lowest new id.
- **Create:**
  - It inserts `quantity` rows, each with `quantity = 1` and one shared timestamp, then returns the whole resulting group.
  - That group can include copies that already existed with the same identity.
- **Update:**
  - The group is the rows matching the addressed copy's grouping fields, ordered by `inserted_at`, then `id`.
  - It keeps the addressed copy plus the oldest others up to the requested quantity, deletes the rest, and inserts new copies for any increase.
  - It writes the resulting fields to every kept row with a fresh `updated_at`, leaving `inserted_at` untouched, and returns the group under the addressed id.
  - An update with no supplied field still rewrites `updated_at` and re-derives catalog identity, as Phoenix does.
- **Delete:** removes every row of the addressed copy's group and answers `204`. An absent or foreign id is not found.
- **Timestamps:** written from the injected `TimeProvider`, truncated to whole seconds in .NET before writing. `timestamp(0)` would round, and Ecto truncates.
- **Valuation:**
  - The base price per finish uses the baseline fallbacks.
  - Condition multipliers are decimals `1.10`, `1.00`, `0.85`, `0.70`, `0.50`, and `0.30`.
  - The estimate is `unit × (copies × multiplier)` in `decimal`, keeping the scale the multiplication produces. For example, `1.50 × 3.30` is `4.9500`, as Elixir `Decimal` gives.
  - Statuses: `missing_finish` only for `unknown` with a print; `missing_price` when there is no print, no price, or no multiplier.
  - The total sums priced estimates only, starting from `0`.
- **Aggregates (browser only):** `total_value_usd`, `total_copies`, `unique_cards`, `priced_groups`, `missing_finish_groups`, and `missing_price_groups`, with Phoenix's names.

### 5. Transactionality and concurrency

Phoenix reads a group's rows outside any transaction and then writes them, so two concurrent updates of one group, or an update racing a create of the same identity, can lose or duplicate copies. A print can also vanish between its lookup and the insert. The target serializes instead:

1. Each mutation opens one `READ COMMITTED` transaction on `CollectionDbContext`.
2. It takes `pg_advisory_xact_lock(CollectionLocks.Namespace, hashtext(@owner::text))`, a two-integer key with a fixed namespace constant named in code. Every create, update, and delete of the same owner therefore serializes. A hash collision only serializes two owners. The two-integer key space never collides with the catalog write lock's single 64-bit key.
3. For update and delete, it reads the addressed copy (`WHERE id = @id AND user_id = @owner`) and its group without row locks. A missing copy is not found. The owner lock already keeps every other collection mutation away; only catalog replacement's `ON DELETE SET NULL` cascade (and user deletion's cascade) can still change these rows.
4. **Print first.** When the resulting state references a print, `ICatalogPrintLookup.ResolveForReferenceAsync` resolves it on the same transaction with `FOR KEY SHARE`, before any `cards` row is locked. An absent print is the catalog reference validation error.
5. **Rows second, re-verified.** For update and delete, it re-reads the addressed copy and the whole group `ORDER BY inserted_at, id FOR UPDATE`, and re-verifies them against step 3. If the addressed copy is gone, the answer is not found. If a replacement committed between steps 3 and 5 and changed the group (typically `catalog_print_id` set to no value), the resulting state is recomputed from the locked rows; if it now needs a print that step 4 did not lock, the whole mutation retries once (below). Under the owner lock only a replacement can change a group's print, and it only clears it, so this retry is defensive; its test relinks the group directly.
6. It validates the resulting state, then writes with set-based statements: one `UPDATE … WHERE id = ANY(@keep)`, one `DELETE … WHERE id = ANY(@drop)`, and one multi-row `INSERT` for new copies.
7. It commits, then notifies `ICollectionMutationObserver`.

**Why print first.** Catalog replacement deletes `catalog_prints` rows, and each delete cascades `SET NULL` into `cards`, locking those rows. If a mutation locked its `cards` rows first and then asked for `FOR KEY SHARE` on a print the replacement had already locked for delete, each side would wait on the other. Taking the print lock first removes that cycle for the common case. A cycle remains possible when an update moves a group from a print the replacement is deleting to another print the replacement deletes later; PostgreSQL then aborts one side with `40P01`.

**Bounded retry.** A `40P01` (deadlock detected) or a step 5 re-verification that needs an unlocked print rolls the transaction back and runs the whole mutation once more from step 1, logging event 1713. A second failure of either kind writes nothing and answers `409` collection conflict, logging event 1714: Problem Details `urn:grimoire:problem:collection-conflict` on `/app-api`, and `{"errors":{"detail":"Conflict"}}` on `/api/v1`, consistent with decks' `409` `deck-conflict`. The client may retry. If PostgreSQL picks the replacement as the deadlock victim instead, the mutation proceeds, and the replacement fails, leaving the catalog and the group unchanged by it; the operator reruns it. The real import finalize cannot produce this deadlock (Decision 10's implementation note), so the branch is defensive. The update-versus-replacement re-proof (Decision 10) shows a single deadlock is absorbed and the retried mutation sees the replacement's committed state.

**Failure mapping:**

- Any exception before commit rolls everything back.
- A `23503` on `cards_catalog_print_id_fkey`, which the key-share lock makes unreachable but which is kept as a backstop, becomes the `catalog_print_id` "does not reference a known catalog print" validation error.
- A `23503` on `cards_user_id_fkey` (the owner was deleted mid-request) becomes the not-found outcome.
- Neither is ever a `500`, and neither is an exhausted deadlock retry, which is the `409` collection conflict above. Constraint names are matched exactly; Decision 2 keeps the manifest exact so they are stable.

**Lock cost.** One owner's mutations are rare and short, so serializing them costs nothing measurable. Reads take no lock and see committed state.

**Failure injection** uses a test-only fault-point seam after each write statement (Decision 13).

### 6. Authorization and IDOR

- **Owner source:** both transports take the owner only from `ICurrentUserAccessor.GetRequired().UserId`, the persisted current user. No request field, route value, or query parameter can name an owner. `user_id` in a body is ignored by casting.
- **Owner-scoped queries:** every statement carries `user_id = @owner`, including the addressed-copy read, the group read, every write's `WHERE`, and the resulting-group read, which runs inside the write's transaction so a successful write never answers not found; valuation follows the commit. A test captures every collection statement and fails if any lacks the owner predicate.
- **Indistinguishable outcomes:** an absent id and another owner's id produce the same status, the same body, and the same headers on both transports. On `/api/v1` the envelope is `{"errors":{"detail":"Not Found"}}`; on `/app-api` it is Problem Details `urn:grimoire:problem:collection-card-not-found`, with no extension member naming the id. Neither path writes, so the other owner's rows are unchanged.
- **Check order:** `/api/v1` checks scope (`cards:read` or `cards:write`) before anything that reads a row, so a missing scope is always `403`, whatever the identifier. The browser transport checks the session, then for unsafe methods the expected user and antiforgery, before any read.
- **Transport separation:** the browser transport refuses bearer tokens (`401` Problem Details), and `/api/v1` refuses session cookies (`401` `invalid_token`), through the existing shared policies.
- **Print identifiers** are global catalog data, not owner data, so print reads stay as they are.
- **Browser parameters:** `return_to_card_id` reaches data only through the owner-scoped edit read, so a foreign id renders the not-found state.

### 7. Two transports, one collection service

| Transport | Routes | Policy | Success | Failure |
| --- | --- | --- | --- | --- |
| Public | `GET /api/v1/cards`, `POST /api/v1/cards`, `GET`/`PATCH`/`PUT`/`DELETE /api/v1/cards/{id}` | `ApiScope:cards:read` (GET), `ApiScope:cards:write` (others) | `data`; create `201` with `Location: /api/v1/cards/{id}`; delete `204` empty | `errors` envelope: `401`/`403` from the bearer policies; `400` body or malformed id; `404` absent or foreign, and on create an owner deleted mid-request (Decision 11); `415` media type; `409` collection conflict (`errors.detail` `Conflict`) after an exhausted deadlock retry; `422` field errors; `503` collection unavailable |
| Browser | `GET /app-api/collection/cards?sort=`, `POST /app-api/collection/cards`, `GET`/`PATCH`/`DELETE /app-api/collection/cards/{id}` | `AuthenticatedUser`, plus `.RequireAppApiRequestProtection()` on POST, PATCH, and DELETE | `{data, meta}` for the list; `{data, print}` for an item; the summary for create and update; delete `204` | Problem Details: `urn:grimoire:problem:validation` (`400`, field keys), `…:collection-card-not-found` (`404`), `…:collection-conflict` (`409`, after an exhausted deadlock retry), `…:collection-unavailable` (`503`, with `collectionState`) |

- **Order of checks (public):** scope; then, for create and update, the body's envelope (valid JSON, a top-level object, and a present `card` member); then the identifier; then ownership; then, for update, the `card` member's type; then validation. From the body's `card` envelope onward this matches Phoenix, which parses the body before its scope check (Decision 11):
  - a missing `card` member fails the action clause (`%{"id" => id, "card" => card_params}`) before `get_card!` runs, so it is `400` whatever the identifier;
  - a present `card` that is `null` or not an object (for example `"x"`) matches the clause, so update runs `get_card!` first: an absent or foreign id is `404`, and only an owned id reaches Ecto's cast, whose `Ecto.CastError` is `400`;
  - on create there is no identifier, so a present non-object `card` is `400`.

  The differential corpus has rows for `card: null` and `card: "x"` on update against an owned, an absent, and a foreign id, and on create. An array `card` is recorded too; if Phoenix answers anything other than `400` there, the corpus row records it as a sanctioned difference.
- **Body (public):**
  - A body that is not valid JSON, a top-level value that is not an object, or a missing `card` member answers `400` with `errors.detail` `"Bad Request"` before the identifier is read. A present `card` that is `null` or not an object answers `400` with the same body after the identifier and ownership checks above.
  - A present non-JSON `Content-Type` answers `415` with `errors.detail` (Decision 11). A missing `Content-Type` is read as JSON.
  - The binder reads the raw object loosely (Decision 4 casting), not through the strict global serializer.
  - A body over 16 KiB, the account and import routes' limit, is a malformed body.
- **Collection gate placement:** Phoenix has no gate, so the target places it after scope (and, on the browser, after the session and request protection) and before the media type, the body, and the identifier. An unavailable collection is `503` whatever the body or identifier.
- **Body (browser):** the browser transport has no `415`. A non-JSON `Content-Type`, a malformed body, or a missing `card` answers the `400` validation Problem with `{"card": ["is invalid"]}` before the identifier. A present non-object `card` follows the public order: on create it is that `400` at once; on update the identifier and ownership come first, so an absent or foreign id is the not-found Problem, and only an owned id reaches the `400`.
- **Identifier:** only the 36-character hyphenated UUID form, in either case. Anything else is `400` `"Bad Request"` on `/api/v1`, as Phoenix answers its cast error, and the not-found state on `/app-api`. Identifiers bind as strings, so a malformed value never falls through to a fallback.
- **Validation:** `422` with `{"errors": {field: [message, …]}}`, through a new `PublicApiFailures.WriteUnprocessableEntityAsync`. The browser gets the same keys (snake_case, Decision 9) and messages in a `400` validation Problem.
- **Unavailable:** `503` `errors.detail` "The target collection is unavailable. Run the target migrate step." on `/api/v1`; the browser Problem carries `collectionState` `absent` or `incompatible`.
- **Representations:**
  - Both transports serialize the same `CollectionCardSummary` record: the baseline's sixteen fields in snake_case with `[JsonPropertyName]`, decimal strings through the existing converter, and `quantity` equal to `copy_count`.
  - The browser list's `meta` adds `sort` (`name_identity` or `value_desc`), `stats` (the aggregates, with `total_value_usd` and its `_display`), and `pricing` (`status`, `refreshed_at`, and `refreshed_at_display`).
  - The browser item adds `print` (`oracle_card_id`, `set_name`, `available_finishes` in nonfoil, foil, etched order, and `default_finish`), or `null`.
  - `/api/v1` ignores unknown query parameters, including `sort`.
- **Browser write bodies** use the same `{"card": {...}}` shape and snake_case member names as `/api/v1`, so one binder and one validator serve both. Browser update is PATCH only; PUT stays a public compatibility verb.
- **Browser JSON casing (orchestrator decision, 2026-11-20, recorded as a cross-child convention):**
  - A browser `/app-api` route that mirrors a public `/api/v1` resource uses the public wire shape, snake_case, as Catalog's browser routes do. `/app-api/collection/cards/**` mirrors `/api/v1/cards`, so its card summaries, write bodies, and field-error keys are snake_case, and so are the browser-only members on those same responses (`meta` with `sort`, `stats`, and `pricing`; and `print`), so that one response body never mixes casings.
  - A browser-only resource with no public counterpart uses camelCase, as Accounts and the admin console do.
  - Problem Details extension members follow the existing shared Problem convention, camelCase, as Catalog's `catalogState` does; hence `collectionState`.
- **Routing:** all routes are literal and outrank the `/api/v1/{**path}` and `/app-api/{**path}` fallbacks. An unhandled exception on `/api/v1/cards/**` returns the existing `500` `errors` envelope with `X-Trace-Id`.
- **OpenAPI:**
  - The public document gains the six operations, with `cards:read` or `cards:write` requirements.
  - `PATCH` and `PUT` are two operations with distinct operation ids (`updateCardPatch` and `updateCardPut`) sharing one `CollectionCardUpdateRequest` schema, in which every inner field is optional. `POST` uses `CollectionCardCreateRequest`, which requires `quantity` and `finish`.
  - The responses `200`, `201`, `204`, `400`, `401`, `403`, `404`, `409` (on create, PATCH, PUT, and DELETE), `415`, `422`, and `503` are declared.
  - The application document gains the five browser operations.
  - The orchestrator regenerates both documents and `schema.ts`.
  - This is G5's "unique documented PUT/PATCH operations, split create/update schemas".

### 8. Display locale and presentation

- `unit_price_usd_display`, `estimated_value_usd_display`, `total_value_usd_display`, and `refreshed_at_display` come from `ICatalogDisplayFormatting` in the resolved display locale (Decision 3). Raw decimals stay locale-independent.
- A bearer actor's saved locale wins over `Accept-Language`, which closes the collection half of "Prefer the saved actor locale".
- The browser uses the same resolver. Phoenix's LiveView ignores `Accept-Language` and falls back to a session locale; the target's resolver order is the one catalog reads already use, and this is a recorded browser difference.

### 9. Browser application

**Routes** in a lazy `collection` route group, all with `requiresSession`: `/cards`, `/cards/new`, `/cards/:id`, and `/cards/:id/edit`, the Phoenix paths, which become canonical at cutover. The header gains a "Collection" link for signed-in users, and the home page's collection link arrives with this child.

**List (`/cards`):**

- Stat tiles for collection value (with Phoenix's freshness caption from `meta.pricing`, using its four copy variants verbatim), total copies, and unique cards, plus a "Review highest value" control.
- A sort control that writes `sort=value_desc` or removes it, with a history replace. Its state is exposed as a two-option radio group ("Name" and "Highest value"), not a bare button.
- Add-context tiles: "Single-card add" and "Pack add" go to `/catalog/mtg/cards?acquisition_context=single_card|pack`; "Manual add" goes to `/cards/new?game=other&acquisition_context=manual`.
- Rows with name, set and number, copy count, finish, condition, a Manual or Catalog chip, notes, and estimated value ("Need finish", "Unavailable", or the value). Each row links to its detail and has Edit and Delete.
- Delete opens a `<dialog>` that names the copy count ("Delete all 3 copies of …?"). Cancel and Escape close it and return focus to the Delete control that opened it. A confirmed delete removes that control, so focus moves to a named fallback instead, in the order the orchestrator set for both drafts: the next row's link, else the previous row's, else the list heading (or the empty state's heading). The sequence is:
  1. at confirm time, before the request, the view records the fallback target from the current rows;
  2. when the delete answers `204` (or `404`, treated as already gone), the dialog closes first, so focus returns to the Delete control inside the list container;
  3. only then does the list refetch; `useFocusRecovery` in `src/shared/focusRecovery.ts`, keyed on the list contents, sees that focus was inside the container and that the Delete control is gone, and moves focus to the recorded target (it acts only when focus is inside the container, `focusRecovery.ts`);
  4. the outcome is announced ("Deleted 3 copies of …") through the shared announcer.
- A `409` collection conflict from the delete keeps the dialog open with the retry message "Someone else changed this collection at the same moment. Try again."; focus stays on Confirm.
- An empty state with the add actions. Phoenix renders nothing; this is a recorded difference.
- The analytics panel arrives with `migrate-analytics`.

**Detail (`/cards/:id`):** Phoenix's fields and actions: Back, "Catalog details" to `/catalog/mtg/cards/{print.oracle_card_id}` when a print exists, and "Edit card" with `return_to=show`. Like Phoenix, it has no delete control. A missing or foreign id renders an in-place not-found state.

**Form (`/cards/new`, `/cards/:id/edit`):**

- **Catalog-backed** (a resolved `catalog_print_id`): the print summary with "Change printing", quantity, finish (a static chip for one advertised finish, a radio group for several, all three when none is advertised), condition, notes, Save and Cancel. The full form never offers "Save and add another"; only the add-print dialog does (below).
- **Manual and edit:** game select (Pokemon, Disney Lorcana, Yu-Gi-Oh!, Other; MTG is not offered), name, set code, and collector number only when there is no print; finish select with "Select a finish" for a new entry and "Unknown (legacy)" for an existing `unknown` group; condition; quantity; notes.
- **Re-identification:** editing an MTG group with no print and no `catalog_print_id` parameter redirects to `/catalog/mtg/cards?q=<name>&return_to_card_id=<id>&return_to=<…>&acquisition_context=<…>` with the announced message "Select the matching print before editing that MTG entry." The redirect uses a history replace, so Back from the catalog does not land on the edit route and redirect again; Phoenix's `push_navigate` pushes, and this is a recorded difference. Phoenix's ignored `set_code` and `collector_number` parameters are dropped.
- **Print change:**
  - While *creating*, choosing a different print resets quantity to 1, the finish to the new default, condition to `near_mint`, and clears notes, per the baseline scenario.
  - While *editing* on the target, it keeps quantity, condition, and notes, and keeps the finish when the new print advertises it, otherwise selecting the new default. The Repository Owner decided this on 2026-11-20 (OD-1); it is a sanctioned difference, and the MODIFIED `collection-management` requirement narrows the baseline reset scenario to creation.
- **Outcomes:**
  - A save announces "Card created successfully" or "Card updated successfully".
  - It navigates as Phoenix does: edit returns to `/cards` or `/cards/:id`; a catalog-backed create returns to the pack list or `/catalog/mtg/prints/:id`; a manual create returns to the list.
  - Validation errors render beside their fields from the Problem's field keys, with `aria-invalid` and `aria-describedby` on each field.
  - A form-level error summary at the top of the form lists every error and receives focus after a failed save. Errors with no visible field (`catalog_print_id`, and `game` when the game select is hidden for a print-backed entry) appear only there, and the summary's id is added to the `aria-describedby` of the print summary or the form so assistive technology reaches them.
  - A `404` on save renders the not-found state instead of crashing; a `409` collection conflict keeps the form and its values and shows the retry message in the summary.
- **Unsaved work:** the form and the add-print dialog each register with `useUnsavedWork` from `src/shared/unsavedWork.ts`, reporting dirty while their values differ from the loaded or initial values, so that a session or user change reports unsaved work, as decks does. That registry is read only by the session's user-change handling (`dropsUnsavedWork` in `src/shared/session.ts`); this change adds no route-leave or `beforeunload` guard, and Escape and Cancel close the dialog without asking.
- **Manual add from the catalog:** the form's `game` URL parameter is normalized to `pokemon`, `lorcana`, `yugioh`, or `other` (Phoenix's `default_game/2` forwards any string); anything else is dropped and the form starts on `other`.

**Catalog-embedded controls (the catalog-read handoff):**

- **Shared card presentation (orchestrator decision, 2026-11-20):** `ManaSymbols.vue` and `SetBadge.vue`, with the presentation helpers they need, move from `src/features/catalog/` to `src/shared/cards/` in one mechanical orchestrator commit in Slice 2 (task 2.4), with catalog imports updated and no behavior change. This child moves them because it lands first and its print summary and add-print dialog render them; `migrate-decks-and-import` consumes them from there and does not repeat the move.
- **Composition:** the catalog feature does not import the collection feature. `src/shared/catalogExtensions.ts` declares typed `InjectionKey` slots: list context, list banner, and print action. The catalog list and detail views render whatever the app provides, and `src/app` provides the collection feature's components. `check-boundaries.mjs` gains a live fixture proving the slot path is allowed and a direct import is not.
- **No leakage into the initial bundle:** `src/app/router.ts` imports each feature's `index.ts` statically, so `src/features/collection/index.ts` is necessarily initial. It holds only route records (with `() => import(...)` components) and loader functions for the slot components, and no other collection module may be initial. `src/app` wraps each loader in `defineAsyncComponent` before providing it to a slot.
  - **Enforcement (orchestrator decision, 2026-11-20): a lint rule, not a manifest check.** The Vite manifest folds statically re-exported `.vue` files into the main chunk without listing them, so a manifest-based assertion would catch nothing. `eslint.config.js` gains an override for `src/features/collection/index.ts` that allows only `import type` and dynamic `import()`: any static value import or re-export (`.vue` or otherwise) fails lint. In flat config, that override's `no-restricted-syntax` options replace the `src/**` options rather than merging, so it repeats the existing `ImportExpression[source.type!="Literal"]` selector and adds selectors for static value imports (`ImportDeclaration[importKind!="type"]`), `ExportNamedDeclaration[source]` (`export … from`), and `ExportAllDeclaration` (`export *`). `check-boundaries.mjs` gains a live case linting a `.vue` re-export from that path and asserting the rule rejects it. The orchestrator adds both in task 2.4.
- **URL parameters** on catalog routes, normalized by the pure functions in `src/shared/collectionUrlContext.ts` (below):

  | Parameter | Values | Otherwise |
  | --- | --- | --- |
  | `acquisition_context` | `single_card` or `pack` | dropped |
  | `return_to_card_id` | hyphenated UUID | dropped |
  | `return_to` | `show` or `index` | dropped |
  | `add_print` | `true` or `1` | dropped |
  | `catalog_print_id` | hyphenated UUID of a print on the current detail page (the Oracle card's prints, or the print route's print) | dropped |

  On collection routes the parser also normalizes `sort` (`value_desc`), `acquisition_context` on `/cards/new` (`single_card`, `pack`, or `manual`), and `game` (above). `save_mode` is a submit-button name, not a URL parameter, so it is not allowlisted. The e2e `allowedSearchParameters` in `e2e/support/fixtures.ts` gains `acquisition_context`, `return_to_card_id`, `return_to`, `add_print`, `catalog_print_id`, `sort`, and `game`.
- **Catalog URL-context seam (the catalog edit).** Today the catalog list rewrites any URL that fails `isCanonicalCatalogQuery` to `toCatalogQuery(state)`, which keeps only `q`, `page`, and the filters, and the list, detail, and print-row links are rebuilt from `toCatalogQuery`. The collection parameters would be stripped on arrival and on every link, losing the pack and re-identification banners and turning a re-identification into a new group. So `src/shared/catalogExtensions.ts` also declares a typed `CatalogUrlContext`. Its implementation must exist synchronously, because the catalog list canonicalizes its URL in an immediate watcher on mount, before any lazy chunk could load; and it cannot live in the collection feature, whose `index.ts` holds only route records and loaders and whose other modules must stay lazy. **Orchestrator decision (2026-11-20):** the preserved-key list and the two pure functions live in a new `src/shared/collectionUrlContext.ts`, owned by the orchestrator in task 2.4 under the shared-file rule, with unit tests; `src/app` imports it statically and provides it as the catalog's `CatalogUrlContext`, while the collection feature's views and slot components import the same module for their own parsing. Its parts:
  - `keys`: the parameter names to preserve (`acquisition_context`, `return_to_card_id`, `return_to`; `add_print` and `catalog_print_id` on the current detail URL only);
  - `normalize(query)`: returns the normalized values to keep, dropping the rest;
  - `withholdResults(context, openedSets)`: true in pack context while the catalog reports no opened set, matching Phoenix's `pack_set_required?/1`, so the list shows the prompt and makes no search request.

  Canonicalizing the current detail URL keeps `add_print` and `catalog_print_id`, so a reload keeps the dialog open. Link builders never carry them: `toCatalogQuery` with the context emits only `acquisition_context`, `return_to_card_id`, and `return_to`, so following any catalog link never reopens the dialog.

  **Opened set through the seam (orchestrator decision, 2026-11-20).** Collection code never reads or writes the catalog's `sets[]` parameter. The catalog list passes the list-context slot two typed props, `openedSets` (the parsed `sets` values) and `selectOpenedSet(code | null)`, which the catalog implements with its own codec and a history replace; the catalog calls `withholdResults` with its own parsed sets. This is smaller than moving the catalog's query codec into `src/shared`.

  `parseCatalogQuery`, `toCatalogQuery`, and `isCanonicalCatalogQuery` in `src/features/catalog/urlState.ts` take the context as an optional argument. With no context provided, catalog behavior is unchanged. `urlState.test.ts` gains cases for preservation, normalization, canonicalization with context, link round trips, and withholding. This is an orchestrator-owned edit to catalog files (task 2.4).
- **Catalog fallbacks:** the catalog list's "Continue with manual entry" action (to `/cards/new?game=other&acquisition_context=manual`) when the catalog is not ready, and its "Collection" back link to `/cards`, as Phoenix's catalog index shows them, arrive through the list-context slot.
- **List context:** "Single-card add" and "Pack add" as a two-option radio group exposing the current context (a history replace; switching to single clears the opened set through the seam). In pack context an "Opened set" `<select>` ("Choose the opened set") calls `selectOpenedSet`, which the catalog applies to `sets[]`; switching to single calls `selectOpenedSet(null)`. While no set is chosen, `withholdResults` suppresses the search and the prompt "Choose the opened set to narrow the pack-add search before selecting the exact print." is shown.
- **Banner:** while `return_to_card_id` is present, the list shows "Select the matching printing to continue editing that MTG collection entry."
- **Print action** on Oracle and print detail, labelled "Add this pack card" in pack context and "Add this print" otherwise:
  - Without `return_to_card_id`, it adds `add_print=true&catalog_print_id=<print>` to the URL, opening the add-print `<dialog>` (`showModal`, labelled, Escape and Cancel close it by removing both keys, focus returns to the action). The dialog contains the catalog-backed form, and the pack hint appears in pack context.
  - With `return_to_card_id`, it navigates to `/cards/<id>/edit?catalog_print_id=<print>&return_to=…&acquisition_context=…`.
- **Save and add another** is offered only in the add-print dialog (pack context, an opened set, and a print). It returns to `/catalog/mtg/cards` with `acquisition_context=pack` and every filter kept except `q` and `page`. Otherwise saving closes the dialog and stays on the detail page. The full form does not offer it: no catalog link reaches `/cards/new` with a print, because Phoenix's `collection_path/2` renders only when `return_to_card_id` is set, so its `/cards/new` branch is dead, and the target's print action opens the dialog or the edit form instead.

**Server state and updates:**

- TanStack Query keys per owner session. A mutation invalidates the list and the item, and lists refetch on window focus.
- There are no push updates. Phoenix reloads the list and detail on PubSub changes from other tabs; the target shows the other tab's change on the next focus or navigation. A detail whose group was deleted elsewhere renders not-found on its next fetch instead of Phoenix's flash and redirect. These are recorded differences.

**Problem classification.** `src/api/problem.ts` is a closed list of kinds, and today a `503` is `unavailable` only with `catalogState`, while `409` falls to `unexpected` and extension members are dropped. This change adds:

| Problem type | Status | Kind and payload | UI state |
| --- | --- | --- | --- |
| `urn:grimoire:problem:collection-unavailable` | `503` | `collection-unavailable`, with `collectionState` (`absent` or `incompatible`) | the in-place unavailable state on every collection view and the add-print dialog |
| `urn:grimoire:problem:collection-conflict` | `409` | `collection-conflict` | the retry message in the form summary or the delete dialog; values kept |
| `urn:grimoire:problem:collection-card-not-found` | `404` | the existing `not-found` kind (a `404` already classifies there); the type is added to `problemTypes` so it is matched by type first | the in-place not-found state |

The browser's `400` validation Problem already maps to `validation`. The edits to `src/api/problem.ts` and `src/api/index.ts` are shared files under the serialization rule (Decision 1): the orchestrator makes them in Slice 2 while this is the active child, with classifier tests for each row.

**E2E fixtures.** The unknown-finish and print-less MTG groups cannot be created through either transport, and `e2e/support/stack.ts` seeds only the catalog. An orchestrator-owned `tests/Fixtures/collection/collection.v1.data.sql`, loaded by the migration role after `migrate` and the catalog fixture, seeds two harness users with known emails (`collection-fixture-a@example.test` and `collection-fixture-b@example.test`) and, for the first: a catalog-backed group, an `unknown`-finish catalog-backed group, a print-less MTG group, a manual group, and a three-copy group for the delete dialog.
  - Journeys sign in to these users explicitly by their known email, once per project and server, and reuse that user's own cached session (`collection-owner` and `collection-other` in `e2e/support/fixtures.ts`), never the shared catalog session. One sign-in per user keeps each known address under the three-mails-per-fifteen-minutes cap. Data-changing journeys on fresh users run on the `accounts` server, whose harness raises the per-IP sign-in limit.
  - Fixture users are read-only across the matrix: rows that only render (the populated list, the three-copy delete dialog opened and cancelled, the unknown-finish form, the re-identify redirect) use them, so the viewport projects see the same state.
  - Every journey that changes data (create, edit, delete, save and add another, the OD-1 print change) signs in as a fresh `uniqueEmail` user and creates its own rows, so it cannot disturb the fixture-backed rows; the empty-list row also uses a fresh user.
  - A two-user journey signs in as the second fixture user and proves that `/cards/:id` and `/cards/:id/edit` for the first user's group render not-found, and that the first user's rows are unchanged.

**Budget:** the `collection` bundle group is 60 KiB gzip. `check-bundle-budgets.mjs` throws when a group has no lazy entry, so task 2.4 registers a placeholder lazy `/cards` route in the same commit that adds the empty group; Lane V replaces it.

**Accessibility:** matrix rows in the matrix's three color schemes (light, dark, and stored light on a dark system, `accessibility-matrix.e2e.ts`) and both viewports for:

- the list (loading, results, empty, value-sorted, unexpected error, collection unavailable, delete dialog);
- detail and not-found;
- the form (manual, catalog-backed, legacy unknown finish, field errors with the error summary, collection unavailable, re-identify redirect message);
- the catalog list in pack context with and without an opened set, and with the banner;
- the catalog detail with the add-print dialog open.

Dialog rows also check focus: on open (into the dialog), on Cancel and Escape (back to the opener), and after a confirmed delete (to the named fallback, with the announcement). The journeys add a print change while editing an existing group (OD-1), proving quantity, condition, and notes are kept.

### 10. Catalog replacement and the foreign-key handoff

- **Create path:** declares `cards_catalog_print_id_fkey … ON DELETE SET NULL`. On an adopted database, verification refuses any other action (Decision 2).
- **Re-proof on the target import path:** a PostgreSQL integration test builds a target database with the v3 catalog shape and the v1 collection shape. It seeds two owners' groups referencing prints P1 (kept) and P2 (absent from the replacement), then runs ingestion's finalize step through the Catalog import contract with a fixture source. It asserts:
  - the import completes;
  - P2's copies keep their rows, ids, name, set code, collector number, finish, condition, notes, and timestamps, with `catalog_print_id` set to no value;
  - those copies regroup apart from any P1-linked copies and are valued `missing_price`;
  - P1's copies are unchanged;
  - the other owner's rows are untouched apart from the same rule;
  - an update of the now-unlinked MTG group without a print fails with the catalog reference error, while one with a valid print succeeds.
- **Concurrency re-proof:** a create referencing P2, held at a fault-point gate after `ResolveForReferenceAsync`, blocks the replacement's delete of P2 until it commits. The replacement then unlinks the new copies, and neither side errors. A create that resolves P2 after the replacement commits fails validation.
- **Update-versus-replacement re-proof (Decision 5 lock order):** a group on P2 is updated to P3 while a replacement removes both P2 and P3, with fault-point gates on both sides, run in each interleaving:
  - the update holds P3's key share and then waits for the group rows the replacement's cascade has locked: the replacement's delete of P3 waits on the update, PostgreSQL aborts one side with `40P01`. If the update is the victim, its single retry either commits against the replacement's committed state or fails with the catalog reference validation error. If the replacement is the victim, the update commits, the replacement fails, the catalog keeps P2 and P3, and the group is left as the update wrote it, untouched by the replacement; the real finalize cannot produce this interleaving (implementation note below), so the re-proof emulates a two-statement replacement;
  - the update locks P3 and the rows before the replacement starts: the replacement waits, then unlinks the updated group;
  - the replacement commits first: the update's re-verification sees the unlinked group and answers the validation error.

  Implementation note (2026-11-23): the real finalize deletes every removed print in one statement whose `SET NULL` cascades fire at its end, so the import path cannot produce the first interleaving's deadlock; the re-proof emulates a two-statement replacement to exercise the `40P01` handling, and the replacement-victim branch is defensive. The real-import interleavings, including an update held after the print key share, run in task 4.2.

  In every interleaving, neither side answers `500`, the group's copy count and stored identity are consistent with one serial order, and an injected second `40P01` produces the `409` collection conflict with event 1714 and nothing written. A test also injects one `40P01` directly and asserts exactly one retry (event 1713).
- **Adopted path:** the same assertions run on a Phoenix-migrated database adopted through `migrate`.

### 11. Deliberate fixes and sanctioned differences

| Item | Phoenix | Target |
| --- | --- | --- |
| Group mutation concurrency | group rows read outside the transaction; concurrent writes can lose or duplicate copies | owner advisory lock and in-transaction re-read (Decision 5) |
| Print removed after validation | insert raises a foreign-key error (`500`) | key-share lock on the print; the backstop maps `23503` to `422` |
| Malformed `catalog_print_id` | the API's catalog lookup raises a cast error: `400` "Bad Request", a 16-byte string included (the changeset alone casts one as a raw UUID and would answer `422` `does not reference a known catalog print`, but the lookup raises first) | `422` `catalog_print_id: ["is invalid"]` |
| Text over 255 characters | the insert raises `22001` (`500`) | `422` `should be at most 255 character(s)` on that field |
| Quantity bound | none; a create above about 5,000 copies exceeds the bind-parameter limit (`500`), and a huge value exhausts memory | `422` `must be less than or equal to 5000` on create and update (OD-2, decided by the orchestrator, 2026-11-20) |
| Request media types | JSON and form-encoded bodies | JSON only; a present non-JSON `Content-Type` is `415` (as in `migrate-catalog-ingestion-operations`) |
| Body without a `Content-Type` | `Plug.Parsers` leaves it unparsed, so the request has no `card`: `400` | read as JSON (Decision 7) |
| Malformed body with a missing, invalid, or under-scoped token | `Plug.Parsers` runs in the endpoint, before the controller's scope plug: `400` | scope first (Decision 7): `401`, or `403` for a missing scope |
| Owner deleted mid-request | foreign-key error (`500`) | not found |
| Documented update verbs | only `PATCH` documented, one shared schema | `PATCH` and `PUT` documented with distinct ids; split create and update schemas (G5) |
| Browser save after a concurrent delete | `CaseClauseError` crashes the LiveView | in-place not-found state |
| Browser list delete after a concurrent delete | hard match crashes the LiveView | treated as already gone; the list refetches |
| Collection URL parameters | raw strings forwarded; `PACK` treated as single | normalized to the allowed values; others dropped |
| Add-print print | any print id, even another card's | only a print on the current detail page |
| Save and add another | the dialog keeps every filter; the full form offers it on `/cards/new` with a print, keeping `q` and `sets` only, but no catalog link reaches that URL (dead `collection_path/2` branch) | dialog only, keeping every filter except `q` and `page` (scoped "on the target application" in the delta; the opened set is kept, as the unscoped scenario requires) |
| Re-identify URL | carries `set_code` and `collector_number`, which the catalog ignores | dropped |
| Re-identify redirect history | `push_navigate` pushes a history entry, so Back returns to the edit route and redirects again | history replace |
| Manual-add `game` parameter | any string forwarded into the form's default | normalized to `pokemon`, `lorcana`, `yugioh`, or `other`; others dropped |
| Print change while editing | resets quantity to 1 and clears notes, so saving shrinks the group | keeps quantity, condition, and notes (OD-1, decided by the Repository Owner, 2026-11-20); the reset still applies to new entries |
| Delete confirmation | "Delete this card?" for a whole group | names the copy count (scoped "on the target application" in the delta) |
| Empty list | renders nothing | an empty state with the add actions |
| Cross-tab updates | PubSub reload | refetch on focus and after own mutations |
| Browser display locale | saved, then session locale, then default | saved, then `Accept-Language`, then `en-US` (the catalog resolver) |
| Copy order when resizing a group | `Enum.sort_by(&{&1.inserted_at, &1.id})` compares `DateTime` structs field by field, so 1 February sorts before 31 January | chronological `inserted_at`, then `id`, as Decision 4 states |
| Unchanged print on update | the preloaded print is reused without the MTG and Scryfall filter | the print is re-resolved through `ICatalogPrintLookup`, so a group on a non-MTG or non-Scryfall print gets `does not reference a known catalog print` |
| Unstorable text (NUL, unpaired surrogates) | `500` or `400` from the database or the parser | `422` `is invalid` on that field |
| "Change printing" in the pack context | goes to the bare pack catalog URL, dropping `return_to_card_id` | keeps `return_to_card_id`, `q`, and `return_to`, so the edit returns to the same group |
| Product events and analytics panel | present | absent until `migrate-analytics` (handoff, not permanent) |

Everything else matches Phoenix, including behavior the baseline deliberately keeps: whole-group deletion, `quantity` as an alias of `copy_count`, creates merging into an existing identity, an empty update rewriting `updated_at`, catalog identity overriding supplied text, no catalog-readiness gate on collection reads, `missing_price` for an unlinked `unknown`-finish group, and both update verbs as partial merges.

### 12. Diagnostics

- **Event block:** 1700–1799 for the collection, reserved by the orchestrator in Slice 2. 1800–1899 belongs to the decks draft and 1900 is already in use, so nothing here goes above 1799.
  - 1700–1709: shape step (created, verified, refused by object class, ownership refused).
  - 1710–1719: mutations (create, update, and delete committed; validation refused with field keys only; not found; observer failure 1712; deadlock or re-verification retry 1713; retry exhausted, answered `409` collection conflict, 1714; print-lock backstop hit).
  - 1720–1729: unavailable outcomes by state.
- **Fields:** mutation kind, copies added, copies removed, resulting group size, elapsed time, and outcome.
- **Request completion:** `TargetDiagnosticContext` gains a collection-state key, and the request completion event carries it once the gate has been consulted.
- **Never logged:** names, set codes, collector numbers, notes, card or print identifiers, owner identifiers, validation values, or request bodies.
- **Health:** `/health/ready` is unchanged; collection state is not a readiness input.

### 13. Evidence

| Evidence | Pass condition |
| --- | --- |
| Differential parity | Decision 13 below; zero unsanctioned differences |
| Contract | both transports field by field, including null presence; every envelope and status in Decision 7, in order; `Location`; `204` empty body; documents and `schema.ts` without drift; documented `PUT` and `PATCH` with distinct ids and split schemas; document schemas matching serialized responses; literal routes beating both fallbacks; the browser refusing bearer tokens and `/api/v1` refusing cookies |
| IDOR | for every operation on both transports × {own, other owner's, absent, malformed}: the other-owner and absent responses are byte-equal apart from the trace id; the other owner's rows digest is unchanged; a scope-less token gets `403` before any read; `user_id` in a body is ignored; the statement-capture test finds the owner predicate on every collection statement |
| Transactionality | fault points after each write statement leave the group unchanged; two concurrent updates of one group equal a sequential order; update racing delete; 50 parallel identical creates yield the exact copy total; create racing catalog replacement and update racing catalog replacement in every interleaving (Decision 10); one injected `40P01` retried exactly once, a second one the `409` collection conflict on both transports with nothing written; a two-statement replacement chosen as deadlock victim fails with the group unchanged by it (the real finalize cannot deadlock, Decision 10); observer exception after commit leaves the mutation committed |
| Catalog replacement | Decision 10 on the create and adopted paths |
| Shape | create, verify on a Phoenix-migrated database, every refusal by object class, `ownership` for a foreign-owned `cards` and for a create without ownership of or `REFERENCES` on `users` or `catalog_prints`, an `index` refusal for `items_pkey` (its index is checked before its constraint) and a `constraint` refusal for `items_user_id_fkey`, step order 700 before 750, gating on both shape rows, grants and facts |
| Owned-copy counts | `ICollectionOwnedCopyCounts` against Phoenix's `load_owned_quantities_by_oracle_id` on the same rows: every finish and condition counted, print-less copies excluded, zero for a requested id with no copies, the owner predicate captured, and `Unavailable` (never an exception) when the gate fails |
| Browser | accessibility matrix rows, including dialog focus on open, cancel, Escape, and confirmed delete (Decision 9); journeys for list, sort, detail, manual create, catalog create from the dialog, pack flow with "Save and add another" from the dialog, re-identification (collection parameters surviving catalog canonicalization and every catalog link), edit, print change while editing (OD-1), delete, the two-user cross-owner journey on the seeded fixture, direct refresh on every route, the dialog not reopening from any catalog link, and storage and URL guards; Vitest for unsaved-work registration, `urlState.test.ts`, and `problem.ts` classifier tests; budgets, and the lint rule keeping `index.ts` the only initial collection module |
| Performance | below |

**Differential parity.** New `scripts/target/collection-parity/**` reuses `scripts/target/catalog-parity/lib/{normalize,compare,stats,target-client}.mjs` read-only.

- **Setup:** a labelled disposable `postgres:16.14-alpine` on a free port, Ecto-migrated by the non-superuser migration role and seeded with `mix catalog.bootstrap mtg`. A disposable target database is migrated and bootstrapped from the same committed seed, on the same UTC day. Ingestion's import equivalence makes the prints identical. Two harness users per side.
- **Reference side:** `reference.exs` runs with `mix run --no-start` and starts only what dispatch needs:
  - `Grimoire.Repo`;
  - `Phoenix.PubSub` as `Grimoire.PubSub`, because collection writes broadcast;
  - Boruta and its dependencies (`Application.ensure_all_started(:boruta)`, which starts its cache), because both minting and the `api_access_token` pipeline's token lookup need them;
  - `GrimoireWeb.Endpoint` with `server: false`, because `Phoenix.ConnTest` dispatch needs the endpoint's configuration and process even though no port is opened.

  Oban, DNS clustering, and the signing-credential gate stay off; collection writes call the analytics snapshot synchronously and enqueue no job. It mints a Boruta access token with `cards:read cards:write` for each harness user on the disposable database, then dispatches each corpus request through `GrimoireWeb.Endpoint` with `Phoenix.ConnTest`. Wrapper, cast, `404`, `422`, and `201` outcomes therefore come from the real router, parsers, controller, and fallback. Task 2.5 spikes this, and records any further process the dispatch turns out to need. If minting a token or dispatching proves impractical, the fallback calls `CardController` actions directly with the scope assigns that the `api_access_token` pipeline sets, and translates exceptions through `Plug.Exception.status/1` and `ErrorJSON`. Phoenix's analytics snapshot writes land only on the disposable database.
- **Target side:** the release image, with tokens from the documentation client's PKCE flow (`acquireToken` with scope `openid cards:read cards:write`).
- **Corpus:** each scenario starts from empty collections and is a sequence of requests:
  - creates: catalog-backed with conflicting identity text; each finish-availability case; `unknown`; each manual game; normalization; defaults; quantity `0`, `-1`, `"3"`, `"+3"`, `3.5`, `"abc"`, `null`; missing `quantity`; `finish` omitted and `""` (`must be selected for new collection entries`), `null` (that message, then `can't be blank`), and `"FOIL"` (that message, then `is invalid`); MTG without print; unknown print; creating into an existing identity;
  - updates through both verbs: each field alone; an empty `card`; quantity up and down with the addressed copy kept; a grouping change that merges into another group; a print change; `catalog_print_id: null` on MTG; a `game` change with a print; `unknown` retained and introduced;
  - deletes and their not-found cases;
  - `400` for a missing wrapper and a malformed id; `404` for absent and foreign ids;
  - `card: null` and `card: "x"` on create (`400`) and on update of an owned id (`400`), an absent id (`404`), and a foreign id (`404`), plus an array `card` (Decision 7);
  - lists in default order with ties on every key, and in both locales (`en-US` and `en-GB`, saved and by `Accept-Language`).
- **Comparison:**
  - Status, `Location` path shape, and bodies after mapping each side's card ids to first-seen ordinals.
  - After every step, each user's normalized collection state: the multiset of grouping fields with copy counts, ignoring ids and timestamps.
  - Numbers compare by value and decimal strings exactly.
- **Sanctioned differences:** the Decision 11 rows that the API can show (malformed print reference, overlong text, quantity bound, media type, unstorable text, a body without a `Content-Type`) and Decision 7's array `card`. Corpus entries for them assert the target outcome and record Phoenix's.

**Performance.** On the disposable target database, with the release image and database each limited to 2 CPUs and 2 GiB, a warm cache, and the Gate-0 client shape (10 warm-ups, then 3 × 50 requests at concurrency 1 and 5):

- **Synthetic owner:** 5,000 copies in 1,000 groups, a third catalog-backed across distinct prints, inserted by fixture SQL.
- **Budgets at concurrency 1:** p95 of `GET /api/v1/cards` and the browser list (both sorts) ≤ 500 ms; p95 of an item read, a create of one copy, a quantity update on a five-copy group, and a delete ≤ 250 ms. Every repetition must meet its budget, with zero errors at either concurrency. Concurrency-5 percentiles are recorded.
- **Context only:** Phoenix's grouped-list statement is timed with `EXPLAIN (ANALYZE, BUFFERS)` on the parity database.
- **A miss** stops for the Repository Owner. An admitted index would be manifest v2 with an upgrade step.

**Canonical inventory.** Decision 2 defines it, under the standing read approval. It was planned as planning evidence (task 1.3), moved to task 4.4 because the container was still stopped at the planning commit, and ran on 2026-11-23 (Planning Evidence): no rename is needed, and no data or schema was changed.

### 14. Validation and acceptance gates

| Gate | Pass condition |
| --- | --- |
| Spec | strict validation of every active change and main spec, `pnpm run check:openspec`, `--deltas-only` inspection, the rebase check of the MODIFIED deltas against the synced main specs after ingestion archives, and an archive rehearsal in a throwaway worktree |
| Scenario map | every added or modified requirement and scenario of the five capabilities, every baseline `collection-management` scenario, and the `public-api` collection scenarios listed in Decision 1 name a passing test. The two analytics snapshot scenarios are handed to `migrate-analytics` |
| G5 | the umbrella's G5 evidence list passes: normalized target OpenAPI parity, unique documented PUT and PATCH operations, split create and update schemas, minimal-body omitted-field preservation, create defaults and conditional identity, and matching `200`, `401`, missing-scope `403`, owner-scoped `404`, and invalid-state `422` envelopes, all fixture-tested |
| Contract, IDOR, transactions, replacement, shape | Decision 13 |
| Differential and performance | Decision 13 |
| Browser | the accessibility matrix rows, journeys, storage and URL guards, and budgets |
| Full | `pnpm target:validate` with `stack.mjs verify` updated (the collection routes answer `401` anonymously and `503` never on a migrated stack), and the external-mode e2e. `mix precommit` is not required, because no Phoenix file may change |
| Review | independent plan review until no material feedback remains (Plan Review Evidence), and implementation and evidence review per slice, until no material feedback remains |

### 15. Slices, ownership, and concurrency

- **Slice 1, plan approval:** strict validation, the canonical inventory when the container is available, plan review, the umbrella edits in Decision 1, and one commit. This may run while ingestion is still active.
- **Slice 2, entry and foundations** (after ingestion archives). The orchestrator runs it:
  - rebases the two MODIFIED deltas (bundle budget and persistence ownership) on the synced main specs, and rebases every shared generated file on the branch head (Decision 1);
  - adds `TargetMigrationStepOrder.CollectionShape = 750`, the manifest captured from a Phoenix-migrated database, `CollectionShapeStep`, the adopted-table registration, grants and facts, and shape-version gating;
  - adds the three Catalog contracts and the case-mapping promotion;
  - adds `PublicApiFailures.WriteUnprocessableEntityAsync`, the frozen representation records, a stub collection service, both endpoint groups returning real gating, binding, and identifier outcomes, both OpenAPI documents, and `schema.ts`;
  - adds `ICollectionReader`, `ICollectionMutationObserver`, and `ICollectionOwnedCopyCounts` with stub implementations that answer `Unavailable` or empty;
  - adds the catalog URL-context seam with `urlState.ts` tests, the collection Problem kinds in `src/api/problem.ts` with classifier tests, and the collection e2e fixture SQL and loader;
  - adds the 1700–1799 event block, the `src/shared/catalogExtensions.ts` slot keys, the move of `ManaSymbols.vue` and `SetBadge.vue` to `src/shared/cards/`, the empty `collection` bundle group and budget with a placeholder lazy route and the `index.ts` lint rule, and the `reference.exs` dispatch spike.

  It ends green.
- **Slice 3, three concurrent lanes** in worktrees reset to the Slice 2 commit:

  | Lane | Owns | Lane-local done criteria |
  | --- | --- | --- |
  | D, domain and persistence | `Features/Collection/Internal/{Rules,Mutation,Reading,Persistence}/**` except the frozen records and the manifest, the Catalog contract implementations, and their unit and PostgreSQL tests (casting, rules, ordering, valuation, transactions, fault points, concurrency, replacement re-proof, statement capture) | unit and PostgreSQL tests pass; registers nothing in `CollectionModule.cs` |
  | T, transports | `Features/Collection/Internal/Http/**`, the binder, the diagnostics, the contract and IDOR suites, and `scripts/target/stack.mjs` verify | contract and IDOR tests pass against the Slice 2 stub service; the database-backed runs follow integration |
  | V, Vue | `src/frontend/src/features/collection/**`, the catalog views' slot rendering, the `src/app` composition (`defineAsyncComponent` wrappers, and providing `src/shared/collectionUrlContext.ts` as the `CatalogUrlContext`), header and home links, the slot fixture in `check-boundaries.mjs`, the collection e2e journeys, and the matrix rows | Vitest with MSW, typecheck, lint, boundaries, and budgets pass; release e2e runs after integration |

  The orchestrator owns `CollectionModule.cs`, `CatalogModule.cs` registrations, `src/shared/cards/**`, the catalog URL-context edits (`src/shared/catalogExtensions.ts`, `src/shared/collectionUrlContext.ts`, `src/features/catalog/urlState.ts` and its tests, and the catalog views' calls), `src/api/problem.ts` and `src/api/index.ts`, `tests/Fixtures/collection/**`, `e2e/support/fixtures.ts`, and every shared generated file named in Decision 1 (`PlatformPersistenceContracts.cs`, `TargetDiagnosticEvents*.cs`, the generated documents and `schema.ts`, `check-bundle-budgets.mjs`, `e2e/support/stack.ts` and `e2e/fixtures/**`, and the allowlists), plus `package.json`. While another child holds the cross-child edit turn on a shared generated file, this child waits and rebases. It integrates the lanes, compares copied files byte for byte, runs the database-backed contract tests and the release e2e, and commits after review.
- **Slice 4, evidence and documentation:**
  - the differential, the performance run, and the canonical inventory if Slice 1 could not run it;
  - `README.md`, `docs/architecture.md` (the collection routes, their pipelines, and the session and bearer auth boundaries), `docs/development/target-development.md` (the collection parity flow), and `docs/operations/target-operations.md` (shape refusals and recovery);
  - full validation, broad review, and a commit.
- **Slice 5, archive:** verification against every scenario, the umbrella 5.3 tick and G5 row, archive with normal sync, and a commit.

Only the orchestrator runs `pnpm target:*`, Compose, or the parity databases. Never touch the `grimoire` Compose project, `grimoire-db-1`, or `grimoire_postgres-data` except for the read-only inventory, which starts or stops the container only with the Repository Owner's explicit approval for that run (given for the 2026-11-23 run).

## Risks / Trade-offs

- **Dependency on an unfinished child.** Apply waits for `migrate-catalog-ingestion-operations` to archive. If ingestion changes `CatalogDbContext`, the freshness rule, or the budget requirement text, Slice 2's rebase absorbs it before any lane starts.
- **Ecto casting parity is subtle.** The named casting rules, the differential corpus, and exact error-map comparison catch drift. Unknown cases default to Phoenix's observed behavior.
- **Collation-dependent default order.** Both sides sort in SQL under their database's collation. The parity and target databases are created with the same locale settings, and a test pins the order on the target's own collation.
- **Decimal scale drift.** Estimates keep the multiplication's scale, matching Elixir `Decimal`; differential strings compare exactly.
- **Lock contention on bulk use.** The per-owner lock serializes only one owner's writes, and the performance run measures a mutation on a large collection.
- **Cross-feature coupling through catalog views.** Typed slots and the boundary fixture keep catalog and collection independent; the catalog views render nothing when no slot is provided.
- **Catalog replacement deadlocks.** The print-first lock order removes the common cycle; the rare remaining one is absorbed by one bounded retry, and the update-versus-replacement re-proof covers every interleaving (Decisions 5 and 10).
- **Legacy constraint names on the canonical table.** Retired on 2026-11-23: the inventory found the manifest's names. Any other database with an unrenamed `items_*` table still refuses adoption loudly rather than being half-adopted (Decision 2).

## Migration Plan

Target-only. `migrate` on an existing developer target database creates `public.cards` (step 750) and grants the web role. No data is backfilled. Rolling back means checking out the previous revision and running `pnpm target:reset`. The preserved database is never written. At cutover, `cut-over-and-retire-phoenix` adopts the canonical `cards` through the verify path.

## Open Decisions

None. The four planning questions were settled on 2026-11-20:

- **OD-1, print change while editing an existing group: decided by the Repository Owner.** Phoenix resets quantity to 1, the finish to the new print's default, condition to `near_mint`, and clears notes whenever the print changes in the form, including on edit and re-identification, so saving such an edit shrinks an N-copy group to one copy. On the target, a print change while editing keeps quantity, condition, and notes, and keeps the finish when the new print advertises it. The reset still applies to new entries. This is a sanctioned difference (Decision 11). The MODIFIED `collection-management` requirement narrows the baseline scenario "Change the selected MTG print before saving" to creation and adds the target-scoped edit scenario.
- **OD-2, quantity upper bound: decided by the orchestrator.** 5,000 per request, answered `422` `must be less than or equal to 5000` on `quantity` for create and update. Every request Phoenix can complete stays accepted, apart from a narrow band between 5,001 and about 5,040 on create.
- **OD-3, canonical inventory: no longer a decision.** It runs under the Repository Owner's standing read approval (Decision 2). The 2026-11-20 attempt found the container stopped, and it was still stopped at the planning commit, so the inventory runs in task 4.4. It ran on 2026-11-23.
- **OD-4, the Phoenix collection export task: decided by the orchestrator.** `mix collection.export` is not ported now. No requirement covers it, it has no import path, and the cutover's restore-tested dump is the recovery path. A later change can add a target export command.

## Orchestrator Decisions

Each was decided by the orchestrator on 2026-11-20 because the migration implies it.

| Decision | Reason |
| --- | --- |
| Apply starts after `migrate-catalog-ingestion-operations` archives | the foreign key, print lookup, freshness, shared generated files, and MODIFIED budget text all need ingestion's end state |
| Also modify `modern-dotnet-platform`, `vue-frontend-application`, and `delivery-and-operability` with ADDED requirements, plus two MODIFIED deltas (the bundle budget and the persistence-ownership context list) rebased at the start of apply | they own the feature, frontend, and diagnostics contracts; ADDED avoids colliding with ingestion's rewrites, and the two MODIFIED deltas exist only because those requirements enumerate closed lists. `migrate-decks-and-import` rebases its own deltas later, at its task 8.1 |
| Manifest v1 equals the Phoenix shape, with no target additions | nothing the target needs requires a new column or index, so create and adopt stay identical |
| Step order 750, after catalog 700 | `cards` references `catalog_prints` |
| Collection gating needs the `collection` and `catalog` shape rows, not catalog readiness | Phoenix never gates the collection on readiness, but the table needs the catalog shape |
| Per-owner transaction advisory lock, then `FOR KEY SHARE` on the print, then `FOR UPDATE` on the re-verified group rows, with one retry on `40P01` | the simplest way to make group mutations and print references race-free without a lock-order cycle against catalog replacement |
| Exact manifest names; legacy `items_*` constraint names renamed by the cutover, not tolerated | keeps created and adopted shapes identical and the failure mapping's constraint names stable |
| Publish `ICollectionOwnedCopyCounts`, answering `Unavailable` while the gate fails | decks needs Phoenix's owned counts without joining collection tables, and must show ownership as unknown rather than zero when the collection is unavailable |
| Three new Catalog contracts and the case-mapping promotion | features may use only published contracts |
| One summary record and snake_case on both transports, including browser bodies, error keys, and the browser-only `meta` and `print` members | the browser JSON casing convention (Decision 7): a browser route mirroring a public resource uses the public wire shape, as Catalog does; browser-only resources use camelCase, as Accounts and the admin console do |
| `/api/v1` malformed id stays `400`; browser renders not-found | Phoenix answers its cast error with `400`; the browser has no reason to differ visibly |
| JSON-only bodies with `415` | consistent with the ingestion child's public import contract |
| Overlong text and malformed print references become `422` | Phoenix answers `500` or `400` for what is a validation failure |
| Analytics snapshot, product events, and analytics panel handed to 5.4 through `ICollectionMutationObserver` and `ICollectionReader` | Collection must not depend on Analytics, and the baseline keeps a mutation committed when the snapshot fails |
| No push updates | the umbrella excludes SignalR, and the baseline promises none |
| Catalog-embedded controls through typed slots in `src/shared` | the boundary rules forbid feature-to-feature imports |
| A typed catalog URL-context seam threaded through the catalog URL functions | the catalog's canonical-URL rewrite and link builders otherwise strip the collection parameters |
| New `collection-unavailable` and `collection-conflict` Problem kinds; `collection-card-not-found` reuses `not-found` | the shared classifier is a closed list; a `404` already classifies as `not-found` |
| Async slot components, and a lint rule allowing only type imports and `import()` in collection's `index.ts` | the router imports feature `index.ts` statically, and the Vite manifest hides re-exported `.vue` files |
| Collection URL-context functions in `src/shared/collectionUrlContext.ts` | the catalog canonicalizes synchronously on mount, and collection's `index.ts` may hold no other code |
| The opened set through seam props (`openedSets`, `selectOpenedSet`) | smaller than moving the catalog codec to `src/shared`, and collection never touches `sets[]` |
| Focus to a named fallback after a confirmed delete | the opener no longer exists |
| An orchestrator-owned collection e2e fixture | the unknown-finish and print-less MTG states cannot be created through the API |
| URL parameters normalized to allowed values | Phoenix forwards raw strings into links |
| Save and add another, in the dialog only, keeps every filter except `q` and `page` | the dialog is the only reachable path; Phoenix's full-form path is dead |
| Empty state and copy-count delete confirmation | accessibility and clarity; no stored behavior changes |
| Browser locale through the Catalog resolver | the catalog-read handoff, and the order catalog reads already use |
| Event block 1700–1799 | the next free block after ingestion's reservations; decks holds 1800–1899 and 1900 is in use |
| Quantity bound 5,000, answered `422` (OD-2) | covers every request Phoenix can complete apart from a narrow band, and removes the bind-parameter and memory failures |
| Defer the collection export (OD-4) | no requirement covers it, and the cutover dump is the recovery path |
| Accept `"3"` as a quantity | Phoenix's Ecto `:integer` cast accepts it before the positive-integer check, so the baseline is satisfied after casting |
| Update with a present non-object `card` checks ownership first | Phoenix's action clause matches and `get_card!` runs before the cast fails |
| Move `ManaSymbols` and `SetBadge` to `src/shared/cards/` | this child lands first and both collection and decks render them |
| Serialize shared generated files across children | concurrent regeneration of the same documents, scripts, and registries cannot be merged safely |
| 60 KiB `collection` budget | the same size as the accounts and admin groups |

## Plan Review Evidence

### Round 1 (2026-11-20)

**Lane:** one combined independent reviewer covering data, contract, and governance. **Result:** five material and seven minor findings, all incorporated in the 2026-11-20 revision. Rereview of the revision and a Vue, browser, and accessibility lane follow in task 1.4.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| M1 | Material | Decks consumes an owned-copy count from Collection, but this plan published no such contract | `ICollectionOwnedCopyCounts` added to Decision 3 (Phoenix counting, two-step read, `Unavailable` shown as unknown ownership), the `modern-dotnet-platform` ADDED requirement and two scenarios, the Decision 1 handoff table, umbrella task 1.5 (5.3 and 5.5 edits), and the task 2.3 skeleton |
| M2 | Material | `FOR UPDATE` on group rows before `FOR KEY SHARE` on the print can deadlock against catalog replacement's delete and `SET NULL` cascade | Decision 5 locks the print first, then re-verifies and locks the rows; `40P01` gets one bounded retry (events 1713 and 1714); Decision 10 and the evidence table add the update-versus-replacement re-proof; the `collection-management` requirement and a new scenario state it |
| M3 | Material | Phoenix's rename migration renamed only indexes, so a table that began as `items` keeps `items_pkey` and `items_user_id_fkey`; the canonical table was never inventoried | Decision 2 keeps the manifest exact and hands a conditional constraint rename to 6.2; the inventory is defined (names, owner, finish and print-less counts) and attempted as planning evidence; the container was stopped and was not started, so task 1.3 (or 4.4) runs it |
| M4 | Material | Scenarios required a copy-count delete confirmation and keeping every filter except `q` and `page`, which Phoenix lacks | The MODIFIED journey requirement and its scenarios scope both "on the target application"; the unscoped scenarios now match Phoenix |
| M5 | Material | Ingestion's synced persistence requirement says "four separately owned contexts", which `CollectionDbContext` contradicts | A MODIFIED delta of "Explicit Target Persistence and Identity Inspection Ownership" (five contexts, the collection bullet, `cards` privileges, clean-boot scenario), rebased by task 2.1 |
| m1 | Minor | A create without `finish` fails with "must be selected for new collection entries" because the Ecto default is `:unknown` | Decision 4 defaults and corpus rows for omitted, `null`, and `""` |
| m2 | Minor | The value-order tie key also lowercases notes, and "ordinal" was undefined | Decision 4 names Phoenix's `identity_sort_key` and UTF-8 byte order |
| m3 | Minor | For `card: null` or `"x"` on update, Phoenix runs `get_card!` first, so an absent id gets `404` | Decision 7 check order, the `public-api` body rule and two scenarios, and corpus rows |
| m4 | Minor | `reference.exs` also needs the Endpoint (`server: false`) and Boruta's dependencies | Decision 13 reference side and task 2.5 |
| m5 | Minor | No `REFERENCES` or ownership preflight on `users` and `catalog_prints` before a create | Decision 2 preflight, the ADDED requirement and a scenario, task 2.2, and the shape evidence row |
| m6 | Minor | Accepting `"3"` looked inconsistent with the baseline's "MUST require integer quantity" | Accepted, citing Phoenix's Ecto `:integer` cast before `validate_number`; no sanctioned difference (Decision 4 and the `public-api` casting rule) |
| m7 | Minor | Event 1900 is in use, so "1700 upward is free" was wrong | Context and Decision 12 state the 1700–1799 block |

The same revision records the 2026-11-20 decisions: OD-1 (Repository Owner), OD-2 and OD-4 (orchestrator), OD-3 withdrawn, and the cross-draft decisions on the browser JSON casing convention, the MODIFIED-delta rebase approach, the shared card components, and shared generated-file serialization.

### Round 2 (2026-11-20)

**Lane:** the same combined data, contract, and governance reviewer, rereviewing the Round 1 revision. **Result:** two P2 findings and one P3, all incorporated.

| # | Severity | Finding | Incorporated change |
| --- | --- | --- | --- |
| R2-1 | P2 | The update-races-replacement scenario omitted the branch where PostgreSQL picks the replacement as the deadlock victim | The `collection-management` scenario adds it (the import fails through ingestion's failed-import path, and the group is unchanged by the import); Decisions 5 and 10 and the evidence row mirror it, as decks Decision 5 does |
| R2-2 | P2 | The spec promised "never a server error", but an exhausted deadlock retry answered `500` | An exhausted retry answers `409` `urn:grimoire:problem:collection-conflict` on `/app-api` and `409` `errors.detail` `Conflict` on `/api/v1`, consistent with decks' `deck-conflict`; Decisions 5, 7, 10, 12, and 13, the OpenAPI response list, the `public-api` documented outcomes, and a new `collection-management` scenario |
| R2-3 | P3 | The MODIFIED `modern-dotnet-platform` delta targets a requirement name that exists only after ingestion's RENAMED delta syncs | Task 1.1 notes that strict validation checks format only now, and task 2.1's rebase is the first existence check |

### Round 3 (2026-11-20)

The combined plan-review lane rechecked the Round 2 fixes. R2-1, R2-2, and R2-3 are resolved, and collection and decks agree on the exhausted-retry `409`. Two P3 wording nits were fixed: the `collection-management` mutation requirement now names a failed re-verification as a retry trigger beside a deadlock, and the three lines that said decks rebases "the same way" now say decks rebases at its task 8.1.

Closeout: no further material feedback.

### Round 4 (2026-11-20)

**Lane:** Vue, browser, and accessibility. **Result:** one P1, four P2s, and nine P3s. Each was checked against the cited source first. All were accepted; V2 and P3-9 were accepted with refinements, noted below.

| # | Severity | Finding | Verification | Incorporated change |
| --- | --- | --- | --- | --- |
| V1 | P1 | Catalog URL handling strips the collection parameters, and pack context must withhold results | Confirmed: `CatalogListView.vue` replaces any non-canonical query with `toCatalogQuery(state)`, which keeps only `q`, `page`, and filters; detail and print-row links reuse it. Phoenix withholds results through `pack_set_required?/1` in `catalog_live/index.ex` | Decision 9's typed `CatalogUrlContext` seam (keys, `normalize`, `withholdResults`) threaded through the three URL functions and link builders, `urlState.test.ts` cases, task 2.4 (orchestrator-owned catalog edit), the Vue delta's URL bullet and a re-identification scenario |
| V2 | P2 | The shared Problem classifier cannot produce the collection states | Confirmed: `src/api/problem.ts` is a closed kind list, `503` is `unavailable` only with `catalogState`, and `409` falls to `unexpected`. Refinement: a `404` already classifies as `not-found` whatever its type, so `collection-card-not-found` reuses that kind; and the browser transport answers validation as `400`, which already maps to `validation`, so `422` never reaches it | Decision 9 Problem table (`collection-unavailable` with `collectionState`, `collection-conflict` with the retry message, `collection-card-not-found` as `not-found`) with UI states; `problem.ts` and `index.ts` added to the shared-file rule and task 2.4; the Vue delta's states bullet |
| V3 | P2 | Slot components could leak into the initial bundle | Confirmed: `router.ts` imports each feature's `index.ts` statically | Collection `index.ts` exports routes and loader functions only, `src/app` wraps them in `defineAsyncComponent`, and the budget script asserts no `src/features/collection/` module is initial (Decision 9, task 2.4, Vue delta) |
| V4 | P2 | Focus cannot return to the opener after a confirmed delete | Confirmed: the Delete control is removed with its row; `useFocusRecovery(source, container, target)` exists in `src/shared/focusRecovery.ts` | Cancel and Escape return to the opener; a confirmed delete (or a `404` treated as gone) focuses the next row, previous row, or list heading through `useFocusRecovery` and announces the outcome (Decision 9, Vue delta and scenario, matrix focus checks) |
| V5 | P2 | No e2e fixture for the unknown-finish and print-less states | Confirmed: neither state can be created through the transports, and `e2e/support/stack.ts` loads only `catalog.v3.data.sql` | Orchestrator-owned `tests/Fixtures/collection/collection.v1.data.sql`, loaded by the migration role, and a two-user cross-owner journey (Decision 9, task 2.4, evidence row) |
| P3-1 | P3 | The budget script throws on a group with no lazy entry | Confirmed: `dynamicEntries` throws when none is found | Placeholder lazy `/cards` route in the same commit as the empty group (task 2.4) |
| P3-2 | P3 | URL allowlist and normalized keys are wrong | Confirmed: `save_mode` is a submit-button name in `card_live/form.ex`; `default_game/2` forwards any `game` string | `save_mode` removed; `game` normalized to `pokemon`, `lorcana`, `yugioh`, or `other` (a recorded difference); the target keys added to `allowedSearchParameters` in `e2e/support/fixtures.ts` |
| P3-3 | P3 | Matrix rows and journeys incomplete | Confirmed: the matrix runs three color schemes in `accessibility-matrix.e2e.ts` | Loading, unexpected-error, and collection-unavailable rows, dialog focus checks, the three schemes named, and an OD-1 print-change-while-editing journey |
| P3-4 | P3 | The re-identification redirect differs from Phoenix | Confirmed: Phoenix uses `push_navigate` | History replace kept and recorded in Decision 11 |
| P3-5 | P3 | No error summary for errors without a visible field | Confirmed: `catalog_print_id` and a hidden `game` have no field | Form-level error summary with `aria-invalid` and `aria-describedby` (Decision 9, Vue delta) |
| P3-6 | P3 | Toggle state is not exposed | Confirmed against Decision 9's earlier text | Sort and add-context controls are radio groups |
| P3-7 | P3 | Forms do not guard unsaved work | Confirmed: `useUnsavedWork` exists in `src/shared/unsavedWork.ts` | The form and the add-print dialog register with it |
| P3-8 | P3 | Catalog fallbacks missing | Confirmed: Phoenix's catalog index shows "Continue with manual entry" and a "Collection" back link | Both arrive through the list-context slot |
| P3-9 | P3 | Save and add another from the full form must carry `q` and `sets` on `/cards/new` | Confirmed: `build_catalog_return_state/1` reads `q` and `sets` from the form's params. Refinement: the target keeps every filter, so `/cards/new` carries the whole catalog list query, parsed with the catalog URL seam | Decision 9 save-and-add-another text and the full-form journey |

### Round 5 (2026-11-20)

**Lane:** Vue, browser, and accessibility rereview. **Result:** two P2s and five P3s, each checked against the cited source and accepted.

| # | Severity | Finding | Verification | Incorporated change |
| --- | --- | --- | --- | --- |
| N1 | P2 | "Ask before discarding unsaved changes" had no mechanism and conflicted with the Escape scenario | Confirmed: `useUnsavedWork` is read only by `dropsUnsavedWork` in `src/shared/session.ts`; no `onBeforeRouteLeave` or `beforeunload` exists | Reworded to registration so a session or user change reports unsaved work, as decks does; no leave guard planned (Decision 9, Vue delta, task 3.3) |
| N2 | P2 | "No collection module in initial JS" was unmeetable, and the manifest check would catch nothing | Confirmed: `router.ts` imports feature `index.ts` statically, and the manifest does not list folded re-exported `.vue` files | The spec allows only `index.ts` (route records and loader functions); enforcement is an `eslint.config.js` rule allowing only `import type` and `import()` in that file, assigned to task 2.4; the budget-script assertion is dropped |
| N3 | P3 | "Save and add another" on the full form is unreachable | Confirmed: Phoenix's `collection_path/2` renders only when `return_to_card_id` is set, so its `/cards/new` branch is dead | Offered only in the add-print dialog; the full-form journey is removed; the Decision 11 row records Phoenix's dead full-form path as a sanctioned difference |
| N4 | P3 | Collection code read and wrote the catalog's `sets[]` | Confirmed against Decision 9's earlier text | The smaller option: the list-context slot receives `openedSets` and `selectOpenedSet` from the catalog, and the catalog calls `withholdResults` with its own parsed sets |
| N5 | P3 | Links could reopen the add-print dialog | Confirmed: the seam preserved `add_print` and `catalog_print_id` without saying links drop them | Canonicalization keeps them on the current detail URL; link builders never emit them (Decision 9, Vue delta, task 2.4, evidence row) |
| N6 | P3 | Focus fallback ran with the dialog still open | Confirmed: `useFocusRecovery` acts only when focus is inside the container (`focusRecovery.ts`) | Fallback chosen at confirm time, dialog closed before the refetch, then recovery and announcement; order next row, previous row, list heading (orchestrator decision for both drafts) |
| N7 | P3 | Fixture users lacked known emails and data-changing journeys could break matrix rows across projects | Confirmed: the cached catalog session signs in a fresh `uniqueEmail` user per project and server (`e2e/support/fixtures.ts`) | Known fixture emails with explicit sign-in; fixture users are read-only; data-changing journeys and the empty row use fresh `uniqueEmail` users |

### Round 6 (2026-11-20)

**Lane:** Vue, browser, and accessibility rereview. **Result:** one P2 and two P3s, each checked against the source and accepted.

| # | Severity | Finding | Verification | Incorporated change |
| --- | --- | --- | --- | --- |
| W1 | P2 | The synchronous catalog URL-context functions had no allowed home | Confirmed: `CatalogListView.vue` canonicalizes in an `immediate` watcher, while the Round 5 lint rule and spec keep collection's `index.ts` to route records and loaders | Orchestrator decision: the preserved-key list, `normalize`, and `withholdResults` move to `src/shared/collectionUrlContext.ts`, owned by the orchestrator in task 2.4; `src/app` provides it synchronously (Decision 9 URL parameters and seam text, the Lane V row, ownership, the Vue delta) |
| W2 | P3 | The `index.ts` lint override would replace, not extend, the `src/**` `no-restricted-syntax` options | Confirmed: `eslint.config.js` sets `no-restricted-syntax` with the dynamic-import-literal selector for `src/**`, and flat config replaces rule options per matching block | The override repeats that selector and adds selectors for static value imports, `export … from`, and `export *` (Decision 9, task 2.4) |
| W3 | P3 | No proof the rule rejects a `.vue` re-export | Confirmed: `check-boundaries.mjs` already lints live sources with `ESLint.lintText` | A live case linting a `.vue` re-export from collection's `index.ts` path and asserting rejection (Decision 9, task 2.4) |

Closeout: the Vue, browser, and accessibility lane's Round 6 rereview found no P1 or P2. Two implementation notes carry into task 2.4: the file uses `import type` only, because the override also rejects inline type imports and `export type … from`, and the live `check-boundaries.mjs` case filters for the `no-restricted-syntax` message, since a missing `.vue` target can also raise `boundaries/no-unknown-dependencies`. With the combined lane's Round 3 closeout, every plan-review lane for this change has closed with no material feedback.

## Implementation Review Evidence

### Slice 2 Foundations (2026-11-23)

| Lane | Material Findings | Outcome |
| --- | --- | --- |
| Independent implementation review, round 1 | 1: the 2.5 spike README still said nothing had run | The README records the real endpoint-mode run |
| Independent implementation review, round 2 | 0 | Closed |

Round 1's minor findings: the `finish` default wording (fixed), browser `DELETE` declaring the validation `400` (fixed), missing `items_pkey`, `catalog_prints` referenceability, and over-16 KiB body cases (added), untested `CatalogPrintLookup` and `CatalogPricingFreshnessReader` (assigned to Lane D in task 3.1), the component move mixed with behavior changes (landed alone first), and the catalog withholding pack-context results before the collection UI exists (noted for Lane V).

### Slice 3 Lanes (2026-11-23)

| Lane | Round | Material Findings | Outcome |
| --- | --- | --- | --- |
| T, transports | 1 | 0 | Closed. Minor: undeclared create `404` (declared), the verify check's name (narrowed), IDOR assertions that were no-ops on PostgreSQL (counting decorators), a vacuous foreign-owner test (asserts the `404`), the world's fresh-database precondition (documented), and the browser update order (recorded in Decision 7) |
| V, Vue | 1 | 2: the OD-1 journey read the URL before navigation; no Vitest for unsaved-work registration | Both fixed, with pack-context Cancel, print-not-found copy, and a read-only matrix row |
| V, Vue | 2 | 0 | Closed |
| D, domain and persistence | 1 | 0 | Closed. Minor: raw-value no-change check, the per-alias owner-predicate check, forced-overlap serialization tests, and a scoped lock-waiter wait (all fixed with break-it proofs); the 16-byte UUID cast, the real-finalize deadlock, and the defensive retry (recorded in Decisions 5, 10, and 11) |

The first release e2e run of the new journeys failed 20 tests, from a mobile overflow, the per-address sign-in mail cap and the per-IP limit, a sign-out locator, and a `Foil` locator matching `Nonfoil`. The fix caches one sign-in per fixture user and runs data-changing journeys on the `accounts` server; no server limit changed.

### Slice 4 Evidence And Documentation (2026-11-23)

| Lane | Round | Material Findings | Outcome |
| --- | --- | --- | --- |
| Broad implementation and evidence | 1 | 1: the missing-`Content-Type` sanction accepted any non-`415`, non-`5xx` status, so a target that ignored the body would pass | Fixed: the target must answer `201` and echo the body's fields. Minor, all fixed: unbounded carried state, sanctioned harness failures, undeclared rows, array `card` as `404`, no corpus digest, secrets in Phoenix exception messages, docs and order-of-checks gaps, two replacement re-proofs only on the created database, and PATCH-only update cases. Both sides re-ran on the new corpus |
| Fix re-review | 2 | 0 | Closed. Minor, fixed: every qualifying row must be proven, a refusal must leave the target state unchanged, `readAsJson` checks every sent field and refuses an empty body, the digest ignores metadata only on scenarios and steps, and README and Decision 13 rows. Observation: the Phoenix digest comes from `reference.sh`, so a hand-run `reference.exs --corpus-digest` can record a wrong one |

Gate: `pnpm target:validate` passed (363 unit, 2,303 integration with 3 skipped, 856 Vitest, 547 release e2e with 1 skipped, 301 script tests, 29 verify checks, 31 restart-gate checks); the external-mode e2e against the Compose stack passed 74 of 74; the replacement re-proofs pass 22 of 22 after the review; `test:target-scripts` passes 303; `check:openspec`, `check:docs`, and `openspec validate migrate-collection --strict` pass.

## Verification Evidence

### Task 5.1 Verification Evidence

**Scenario verification (2026-11-23).** Three independent read-only reviewers mapped every in-scope scenario to a target test or harness row. The first pass found 109 proved, 24 partial, 1 gap, and 1 handoff. The handoff became a proof when its scenario text was corrected to the contract outcome. Three worktree lanes with disjoint files then wrote the missing proofs, and the implementation review's last fix proved the remaining valuation branch. The orchestrator applied each diff here and reran the touched tests. The per-scenario reports were working notes and are not kept; the counts after the fixes:

| Scope | Scenarios | Proved | Partial | Gap | Handoff |
| --- | --- | --- | --- | --- | --- |
| `collection-management`: the 15 ADDED scenarios, the 11 of the MODIFIED browser-journey requirement, and the 33 unmodified baseline scenarios | 59 | 59 | 0 | 0 | 0 |
| `public-api`: the 10 delta scenarios and the 25 baseline collection scenarios Decision 1 names | 35 | 35 | 0 | 0 | 0 |
| `modern-dotnet-platform`, `delivery-and-operability`, and `vue-frontend-application` deltas | 41 | 41 | 0 | 0 | 0 |

**Proved-or-handed-off list.** Every scenario is proved. Two notes:
- **The no-multiplier valuation branch** of the baseline scenario "Value a group without an applicable catalog price" is proved at the rule (`CollectionRuleTests.ValuationStatuses`, a condition with no multiplier). Writes never store such a condition, because all six accepted conditions carry a multiplier (`EveryAcceptedConditionHasAMultiplier`); a stored row from outside the target could still carry one, and `ICollectionReader` values it `missing_price`.
- **Handed off to `migrate-analytics`** (Decision 1), outside the counts above: the `analytics-and-operations` scenarios "Collection mutation refreshes today's snapshot" and "Post-mutation snapshot capture fails". This child publishes the `ICollectionMutationObserver` and `ICollectionReader` seams they use; observers run after commit, and an observer failure keeps the mutation (`ObserversRunAfterCommitAndTheirFailureKeepsTheMutation`).

**New proofs.**
- **Transport (lane T):**
  - a missing `card` wrapper on another owner's card is the same `400` as on an owned or absent one, before ownership, with nothing called or written;
  - a string quantity creates that many copies over HTTP;
  - on all six card routes, the exact `invalid_token` and `insufficient_scope` envelopes and challenges, with stub and with real tokens, and for a session cookie;
  - deleted-user, revoked, expired, forged, and malformed tokens refused with `invalid_token` on all six routes (`CollectionPublicBearerPostgreSqlTests`);
  - the saved locale wins over `Accept-Language` in `*_display` fields, with raw members byte-equal (shown able to fail by inverting the rule);
  - PATCH and PUT with only `notes` change only `notes`, and an empty `card` answers the summary before.
- **Domain (lane D):**
  - update racing delete in the delete-first order (`NotFound`, nothing left);
  - both deadlock-victim branches of update racing a replacement, each made deterministic with per-session `deadlock_timeout`, on created and adopted databases, three runs in a row;
  - quantity 5,001 refused on create and update with nothing written;
  - the committed-update event 1710 and the validation-refusal event 1711 by counts and field keys only;
  - an `unknown`-finish copy counted for a deck;
  - the observer-failure create stays committed.
- **Frontend (lane F):** each test was shown able to fail by breaking the behavior it guards.
  - the add-print dialog resets the owned fields when its print changes, including a cached second switch; the unused `printChangedWhileCreating` helper was removed;
  - every catalog filter except the search and page is kept after save and add another;
  - a print-less group's edit route locks to the chosen print without a name field;
  - all four collection routes redirect a signed-out visitor to sign-in with the return URL and make no collection request (the one gap);
  - an unsupported `acquisition_context` shows the single-card context;
  - the pack and re-identification context carries from the list to the print action;
  - the delete dialog is closed before every refresh request.

**Spec-text defects found and fixed.** No scenario contradicted the implementation; six were imprecise:
- the `public-api` check order now names the availability check and the media type;
- "Change the selected MTG print before saving" names the add-print dialog's `catalog_print_id` change as its trigger, the only creation path where a print can change;
- "Update races catalog replacement" limits the replacement-victim branch to a multi-statement replacement, which the real finalize is not (Decisions 5 and 10 follow);
- "Keep the re-identification context on the catalog" shows the banner on the list, as Decision 9 says, and adds the opened set the pack context needs;
- the owned-count unavailable scenario states the contract outcome; showing ownership as unknown is `migrate-decks-and-import`'s;
- the shape step's `REFERENCES` preflight notes that the catalog step refuses a migration role without `catalog_prints` ownership first.

The implementation review also found that the `public-api` order claimed Phoenix's order for the scope check, which Phoenix runs after parsing the body. The requirement now states the difference, and Decision 11 gains the row: a malformed body with a missing, invalid, or under-scoped token answers `400` on Phoenix and `401` or `403` on the target. The differential cannot show it, because every step carries a valid token.

One tension stays unmodified: the baseline "Collection Card Creation Contract" says the create transport "MUST require" integer `quantity` and `finish`. The target documents both as required and, like Phoenix, casts `"3"` and answers a missing `finish` with the `422` field error. Read as the documented schema, the baseline holds.

**Archive (2026-11-23).** A rehearsal in a throwaway worktree archived with normal sync (8 requirements added, 3 modified) and passed strict validation of every change and main spec and the governance checks; the archive then ran here the same way.

**Validation (2026-11-23).** `pnpm target:validate` exits `0` on the combined tree: 363 unit and 2,329 integration tests (3 skipped), 864 Vitest, 547 release e2e (1 skipped), 303 target-script tests, the image build, 29 verify checks, and 31 restart-gate checks. Before it, the Collection namespace passed 343 of 343 and `BearerPolicyTests` 11 of 11. After the implementation review's fixes, the Release build has no warnings, `dotnet format` is clean, `CollectionRuleTests` passes 125 of 125, and the replacement re-proofs 11 of 11 twice.

**Implementation review (2026-11-23).**

| Lane | Round | Material Findings | Outcome |
| --- | --- | --- | --- |
| Slice 5 implementation and evidence | 1 | 2: the G5 row credited the differential with `401` and `403` parity it never exercised; task 5.2 was ticked before its umbrella tick | Fixed: the row cites the bearer-envelope tests, and 5.2 will be ticked with the archive. Minor, fixed: the no-multiplier branch proved at the rule, Phoenix's parse-before-scope order stated with a Decision 11 row, the counts reconciled, a stale Decision 10 bullet, and a 5-second update-victim timeout |
| Slice 5 fix re-review | 2 | 0 | Closed. Minor, fixed: Decision 7's Phoenix-order claim limited to the envelope onward, the Decision 11 row widened to invalid and under-scoped tokens, the public-api sentence names the checks Phoenix lacks, and the last failed-import wording |
