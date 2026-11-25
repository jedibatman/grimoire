## TL;DR

This change adds analytics to the app: daily collection value snapshots captured after every collection change, the premium dashboard at `/analytics`, product events from the collection and catalog pages, the console's product-access and usage sections, and the `grant-analytics` recovery command. The pure rules already landed (Slice 2). Every upstream dependency has archived, so nothing waits except the order of lanes.

- **Own the tables.** A version 1 manifest for three tables; a `migrate` step at 850 creates or verifies them. No adoption, no upgrade.
- **No identity work.** Identity v1 already omits `users.analytics_access`, and the import tool drops the column (both from `establish-canonical-app`), so identity persistence is untouched; the only identity delta adds `grant-analytics` to one scenario's mode list.
- **Port behavior, not bytes.** The old app (tag `phoenix-final`) describes what analytics does. Its tests become ordinary .NET and Vue tests; the committed vector files become app-owned expectations; nothing compares against the old app. Bugs are fixed, and each difference is in Decision 16, Behavior Changes.
- **Import the owner's analytics rows once** through an `analytics` table group (3 snapshots, 631 positions, and 607 product events in the owner's backup). The owner's run comes before the capture subscriber and the Vue dashboard reach `main`, because any snapshot or event written in the app first makes the group refuse (Decision 21).
- **Work in parallel lanes** with disjoint files (Decision 20): a freeze, then wave A (cleanup, persistence, entitlement), then wave B (capture, events and usage, dashboard) beside the import lane, then the Vue lanes, each committed as soon as it passes review.

## Re-scope (2026-11-24)

**Why.** The owner's direction of 2026-11-23 and 2026-11-24 changed the ground this plan stood on:

- the old app is deleted and readable only at the `phoenix-final` tag; it is a behavior reference, not an oracle, so the plan ports behavior, fixes bugs, and records each difference;
- the code, docs, specs, and plans describe one app in its own terms; `pnpm check:naming` enforces that outside `openspec/changes/**`, with a temporary exemption for this change's in-flight paths;
- the app creates and owns its database; nothing adopts existing tables, and the owner's data comes in once per table group through `tools/data-import/`;
- integrate early and often.

At the same time, every dependency this plan waited on has landed: `migrate-catalog-ingestion-operations` and `migrate-collection` archived on 2026-11-23 (the console, the Operations job seam, `ICollectionReader`, `ICollectionMutationObserver`, and the Vue `collection` and `admin` features), and `establish-canonical-app` archived on 2026-11-24 (canonical names, identity v1 without `analytics_access`, the database guard, and the import tool, with the owner's `identity`, `catalog`, and `collection` groups imported).

**What changed in this plan:**

| Area | Before | Now |
| --- | --- | --- |
| Identity | lane I: identity manifest v2 dropping `users.analytics_access`, a v1 upgrade in the identity step, a lock timeout, readiness and command version checks, and an `identity-and-access` MODIFIED delta | nothing in identity persistence: identity v1 already omits the column and the import tool drops it (OD-1 is satisfied); lane I and events 2001–2004 are gone, and the identity delta only names `grant-analytics` among the writing one-shot modes (Decisions 1 and 15) |
| Data | create, or verify and stamp `adopted` on a database built by the old migrations; cutover adopts canonical rows | create or verify the app's own v1 shape only; the owner's rows arrive through the `analytics` import group (Decisions 3 and 21) |
| Evidence | a differential harness (`scripts/target/analytics-parity/`, `reference.exs` through `mix`, two parity databases) and golden vectors regenerated from the old functions | behavior tests ported from the old app's tests (read with `git show phoenix-final:<path>`), the three committed vector files kept as app-owned expectations, and the Behavior Changes table (Decisions 16 and 18) |
| Names | `ITargetMigrationStep`, `TargetMigrationStepOrder`, `TargetAdoptedTable`, `target_shape_versions`, `TargetDiagnosticEvents*`, `pnpm target:*`, `docs/*/target-*.md`, `ElixirDecimal` | `IMigrationStep`, `MigrationStepOrder`, `OwnedTable`, `grimoire_platform.shape_versions`, `DiagnosticEvents*`, `pnpm validate`, `docs/development/development.md` and `docs/operations/operations.md`, `ContextDecimal` |
| Spec deltas | requirements titled "Target …" and scoped "on the target application", a MODIFIED identity requirement that no longer exists | canonical titles and wording; a MODIFIED "Operator Console And Recovery" replaces its "until the analytics capability provides them" sentence (Decision 1) |
| Recovery command | `grant-analytics <email>` through `pnpm target:grant-analytics`, exit `1` for an unknown email and `2` for usage | `grant-analytics --email <address>`, run like `promote-admin` in the web container, with `promote-admin`'s exit codes: `2` for no such user, `1` for a process failure (Decision 11) |
| Sequencing | slices gated on ingestion's Slice 5, ingestion's archive, collection's task 3.4, and collection's archive | all unblocked; lanes regrouped into waves with disjoint files, and the capture subscriber and Vue dashboard wait only for the owner's import (Decision 20) |
| Existing code | `reference.exs`, `ElixirDecimal`, comments citing the old app and this design, a reservation comment naming the identity upgrade | lane N deletes the script, renames the type, and rewrites the comments; the freeze rewrites the reservation (Decisions 17 and 20) |

**What stays.** Capture inline after commit with the per-owner lock and read after the lock, the same-day retry job with payload redaction, the position key, the dashboard read model and decimal semantics, valuation freshness, the event vocabulary and browser submission, entitlement and product access through `IAccountAccessDirectory`, the usage projection, the browser transport, the Vue design, diagnostics block 2000–2099, step order 850, budgets, and the owner's fix-forward decision.

**Tasks.** Slices 1 and 2 stay done. Task 1.6 runs an independent plan review of this re-scope before any new apply work; the remaining tasks are re-sliced in Decision 20.

## Context

`migrate-analytics` is umbrella child 5.4 (`openspec/changes/modernize-grimoire-platform/`, Decision 2 and task 5.4).

**What exists today** (checked against the code on 2026-11-24):

- **Features:** `Accounts`, `Analytics`, `Catalog`, `Collection`, `Decks` (in flight), and `Operations`.
- **Analytics:** `Features/Analytics/Internal/AnalyticsModule.cs` (empty registrations), eleven rule files under `Internal/Rules/**` (`ElixirDecimal`, `AnalyticsText`, and the position key, capture assembly, history, usage merge, movement, concentration, division, display, and product-event rules), their tests under `tests/Grimoire.Server.IntegrationTests/Analytics/**`, the vector files `tests/Fixtures/analytics/{position-keys,dashboard-vectors,event-vectors}.json`, the generator `scripts/target/analytics-parity/reference.exs`, architecture-test registrations, and the reserved block in `Infrastructure/Diagnostics/DiagnosticEvents.Analytics.cs` (sub-blocks 2000–2079, 2080–2099 reserved; its comment still names the identity upgrade and this design).
- **Accounts:** `ICurrentUserAccessor.GetRequired()` returns `CurrentUser(UserId, IsAdministrator, ProductTier, Locale)` from the persisted user. `AccountsPolicies.AnalyticsCapability` (`ProductCapability:analytics`) requires the `premium` tier. `IAccountAccessService.UpdateAsync` takes the administrators lock and reports `Updated`, `Unchanged`, `UserNotFound`, `FinalAdministrator`, or `UnknownProductTier`; it has no browser caller. There is no lookup by email. The session status (`Internal/Http/AccountTransportModels.cs`, `AccountEndpoints.cs`) carries `isAdministrator`.
- **Identity:** `IdentityShape.v1.json` has no `analytics_access` (`ShapeManifestTests` asserts it), and `tools/data-import/tables.json` drops the column from `users`. The main spec "Identity Persistence And Database Guard" states both.
- **Collection** (archived 2026-11-23): `ICollectionReader.ReadAsync(ownerId)` returns `CollectionReadResult.Available(Groups, Aggregates)` or `Unavailable(State)`; `CollectionGroup` carries the representative id, print, game, name, set code, collector number, finish, condition, notes, copy count, unit price, estimated value, and valuation status. `ICollectionMutationObserver.OnCommittedAsync(ownerId, kind)` is called after commit by `CollectionMutationNotifier`, which logs an observer failure as event `1712` and never undoes the mutation; no subscriber is registered. `CollectionModule` registers everything without a mode gate. The collection's write path trims names, collector numbers, and notes.
- **Catalog:** `ICatalogPricingFreshness`, `IDisplayLocaleResolver`, and `ICatalogDisplayFormatting` (`FormatCurrency`, `FormatDateTime`; no date-only member).
- **Console** (archived with ingestion): Catalog-owned routes under `/app-api/admin/**` in `Features/Catalog/Internal/Admin/CatalogAdminEndpoints.cs`, the Vue `admin` feature, and the session flag `isAdministrator`. The main spec "Operator Console And Recovery" says product access, usage, and analytics-snapshot diagnostics stay absent "until the analytics capability provides them".
- **Operations:** `JobKind(Kind, Queue, ArgsVersion, AdministratorRecovery, MaxAttempts)` with no redaction member; `JobSummary` carries `Args` and `UniqueKey`; `IJobReader` has `GetAsync`, `ListAsync`, and `CountAsync(kind, state)`; `OperationsRegistration.AddJobKind`; one queue job per declared queue.
- **Persistence:** `MigrationStepOrder` has identity shape 300, identity migrations 400, credentials 500, clients 600, Operations 650, catalog shape 700, and collection shape 750; decks takes 800 (its task 3.1) and playtesting 900. Shape steps create or verify and record `grimoire_platform.shape_versions` rows; tables are `OwnedTable` registrations.
- **Diagnostics:** blocks in use 1000–1721 and 1900; 1800–1899 is reserved for decks, 2000–2099 for this change, and 2100–2199 is planned by playtesting.
- **Runtime modes:** `Web`, `Migrate`, `PromoteAdmin`, `Worker`, `CatalogBootstrap`, `CatalogSeedRefresh`, `CatalogSync`, and `Jobs`. `promote-admin --email <address>` runs in the web container (`docker exec grimoire-app-web-1 dotnet Grimoire.Server.dll …`) with exit codes `0`, `2` (no such user), and `1` (process failure); it has no package script.
- **Frontend:** features `accounts`, `admin`, `catalog`, `collection`, and `home`; budgets `initial`, `catalog`, `accounts`, `admin`, and `collection` in `src/frontend/scripts/check-bundle-budgets.mjs`; `src/shared/collectionUrlContext.ts` normalizes `acquisition_context`.
- **Stack and import:** `compose.yml` through `scripts/stack/stack.mjs`; `pnpm validate` is the gate; the owner's data is in `grimoire-app`, disposable work in `grimoire-validate`. `tools/data-import/tables.json` lists the three analytics tables as `pending` for this change. The owner's backup runs under `.tmp/data-import/` count 3 `collection_value_snapshots`, 631 `collection_value_snapshot_positions`, and 607 `product_events` rows.

**Old behavior sources** (read with `git show phoenix-final:<path>`; never run):

| Area | Source |
| --- | --- |
| Snapshots, dashboard queries, usage | `src/lib/grimoire/analytics.ex` (including `position_key/1` and `operator_usage_summary/1`), `src/lib/grimoire/analytics/{snapshot,snapshot_position}.ex` |
| Post-mutation capture | `capture_snapshot_after_write/2` in `src/lib/grimoire/collection.ex` |
| Product events | `src/lib/grimoire/instrumentation.ex`, `src/lib/grimoire/instrumentation/product_event.ex`; callers in `src/lib/grimoire_web/live/card_live/{index,show,form}.ex` and `catalog_live/{index,show}.ex`; `classifyDevice` in `src/assets/js/app.js` |
| Entitlement | `src/lib/grimoire/accounts.ex`, `require_product_capability/2` in `src/lib/grimoire_web/user_auth.ex` |
| Dashboard and console | `src/lib/grimoire_web/live/analytics_live/index.ex`; the product-access and usage sections of `src/lib/grimoire_web/live/admin_live/index.ex` |
| Recovery | `src/lib/mix/tasks/users.grant_analytics.ex` |
| Table shape | migrations `20260331193000_create_product_events` and `20260401000000_create_collection_value_snapshots` under `src/priv/repo/migrations/` |
| Tests to port | `src/test/grimoire/analytics_test.exs` (7), `src/test/grimoire/instrumentation/product_events_test.exs` (4), `src/test/grimoire_web/live/analytics_live_test.exs` (5), and the product-access and usage tests of `src/test/grimoire_web/live/admin_live_test.exs` (6 of 29) |

**Handed-over obligations** (umbrella task 5.4):

- **From `migrate-catalog-read-api`:** own the catalog instrumentation events.
- **From `migrate-catalog-ingestion-operations`:** add product access, usage, and the analytics-snapshot diagnostics to the console; register analytics-snapshot jobs as Operations job kinds; own valuation freshness; prove the product-access and usage parts of "Internal administrator opens the operator console" and the product-event and analytics-snapshot sources of "Diagnostic source fails".
- **From `migrate-collection`:** capture through an `ICollectionMutationObserver` subscriber, read through `ICollectionReader`, prove "Collection mutation refreshes today's snapshot" and "Post-mutation snapshot capture fails", add the collection and catalog product events (`collection_card_created` `quantity` is the whole group's count), and add the collection-index panel behind `AnalyticsCapability`.
- **From the umbrella compatibility table:** a tested replacement for `mix users.grant_analytics`. The `analytics_access` row is already met (Decision 15).
- **From `establish-canonical-app` Decision 4:** add the `analytics` group's map entries to `tools/data-import/tables.json` and import the group once.

## Goals / Non-Goals

**Goals:**

- Snapshot capture, the dashboard, the entitlement, product events, the console's product-access and usage sections, and the grant command, built to the specs, with every deliberate difference from the old app named.
- Three app-owned tables created by `migrate`.
- The owner's analytics rows imported once.
- Capture ordering and failure isolation, entitlement and IDOR handling, accessibility, and performance proven on app data.
- No migration-era names left in this change's paths, so its naming exemption can go at archive.

**Non-Goals:**

- **A bearer `/api/v1` analytics, event, or product-access API.** That needs a separately approved versioned product and API change.
- **A scheduled all-user capture, backfill, or catch-up of missed days.** History density stays as the old app made it: captures happen after a mutation or on a dashboard load.
- **Billing, plans, self-service upgrades, or capabilities beyond `analytics`.**
- **New dashboard features:** charts, longer windows, filters, or exports.
- **Push updates** on the dashboard or console.
- **Identity changes.** `analytics_access` is already gone (Decision 15).
- **Collection, catalog, or Operations behavior** beyond the two additions this change owns (Decision 1).
- **Byte-exact reproduction of the old app:** no harness runs it, and no test compares against it.

## Decisions

### 1. Capabilities and spec deltas

This change modifies the umbrella-assigned `analytics-and-operations`, plus `modern-dotnet-platform`, `vue-frontend-application`, and `delivery-and-operability`:

- **Why `modern-dotnet-platform`:** a new feature owns three tables, a migration step, a shape-version row, grants, a feature-local gate, and a runtime mode, and it uses two new Accounts contracts, which widens the closed contract list of "Accounts Feature Owns Identity".
- **Why `vue-frontend-application`:** a new route group and budget, plus experiences in the collection, catalog, and admin features.
- **Why `delivery-and-operability`:** analytics adds a diagnostic block with redaction rules.
- **Why `identity-and-access`:** only to add `grant-analytics` to the writing one-shot modes named in the "Run a writing one-shot mode against an unmarked database" scenario of "Identity Persistence And Database Guard". Identity v1 already has no `analytics_access` column, so nothing else in identity changes.
- **Why no `public-api` delta:** the public surface stays as it is; a contract test proves "Enumerate the public REST operations" still holds and the public document is byte-identical.
- **Why no `collection-management` or `catalog-management` delta:** the reader, observer, freshness, and formatting contracts are platform contracts those features publish, and instrumentation is analytics behavior.

**Delta shape:**

- **ADDED** `analytics-and-operations`: "Snapshot Capture After Collection Changes", "Snapshot Capture Retry Job", "Analytics Dashboard Contract", "Valuation Freshness", "Product Event Recording", "Product Access Administration", and "Usage And Analytics-Snapshot Diagnostics". The baseline analytics requirements are stack-neutral and stay as written; this change proves them.
- **MODIFIED** `analytics-and-operations` "Operator Console And Recovery": its sentence "Until the analytics capability provides them, product-access controls, usage summaries, and analytics-snapshot diagnostics MUST be absent rather than shown as empty or zero" becomes a statement that the console response carries none of them and that their own routes serve them. Everything else is today's main text word for word. No other active change modifies it.
- **ADDED** `modern-dotnet-platform` "Analytics Feature And Analytics Tables"; `vue-frontend-application` "Analytics Dashboard Experience", "Analytics Entry And Product Instrumentation Experience", and "Administrator Product Access And Usage Experience"; `delivery-and-operability` "Analytics Diagnostics".
- **MODIFIED** `vue-frontend-application` "Bounded Frontend Payload And Browser Storage", drafted on today's main text plus `analytics`.
- **MODIFIED** `analytics-and-operations` "Durable Job Record And Execution", drafted now on today's main text, because no other active change modifies it: the job population gains analytics-snapshot jobs, the kind-and-queue list gains `analytics.snapshot_capture` on `analytics`, the partition-key list gains `{user_id}:{snapshot_date}` on `analytics`, the handlers that complete inside their final business transaction gain snapshot capture, and one scenario covers the snapshot partition.
- **MODIFIED** `modern-dotnet-platform` "Accounts Feature Owns Identity", drafted now on today's main text: its closed list of contracts other features may use gains the account access service, the access directory, and the product-tier grant command (Decision 4).
- **MODIFIED** `identity-and-access` "Identity Persistence And Database Guard", drafted now on today's main text, with `grant-analytics` added to the one-shot scenario's mode list and nothing else changed. No other active change modifies it.
- **Archive-time MODIFIED deltas** (task 9.1), added from the then-current text because other active changes also edit them (decks adds its context, privileges, and step to the same lists): "Explicit Persistence Ownership" (the context count plus `AnalyticsDbContext`, `grant-analytics` in both mode lists, the analytics tables in the web-role privileges, and the clean-boot scenario), and any other synced requirement that enumerates a closed list (contexts, shapes, step orders, modes, diagnostic blocks, budget groups) and omits Analytics. Task 9.1 also rechecks the four MODIFIED requirements drafted now ("Operator Console And Recovery", "Durable Job Record And Execution", "Accounts Feature Owns Identity", and "Identity Persistence And Database Guard") against their then-current text. If this change is the last import owner, task 9.2 removes "One-Time Data Import" (Decision 21).
- **Budget groups across siblings.** `migrate-decks-and-import` and `migrate-commander-playtesting` also modify the budget requirement. Whichever archives later rebases its delta onto the union of every group then synced, with each sibling's group, budget, and storage wording unchanged. Decks is expected to archive first, so task 9.1 keeps `decks` (and playtesting's storage wording if it has archived).

**Cross-change notes.** The orchestrator applies them in task 1.7:

| Change | Note |
| --- | --- |
| `modernize-grimoire-platform` | task 5.4: append a dated note that the child was re-scoped on 2026-11-24 (no parity runs, no adoption, no identity v2 and no identity persistence change because canonical identity v1 already omits `analytics_access`; one `identity-and-access` scenario names `grant-analytics`; an `analytics` import group, `grant-analytics --email <address>` as a one-shot mode with no package script, all upstream prerequisites archived). Compatibility rows: `analytics_access` is met by `establish-canonical-app` (identity v1 and the import tool's dropped column); the admin/analytics recovery row names `grant-analytics --email <address>`. Drop the analytics handoff from task 6.2: nothing is adopted. |
| `migrate-decks-and-import` | Decision 15 and task 7.1 (lane I): build the cleaned-run restore and the destination delete actions as group-agnostic tool behavior driven by each cross-group reference's declared action in `tables.json`, not deck-specific code, because the `analytics` group uses both (its `user_id` references declare `cascade`). This change's lane I waits for that commit and edits only the analytics entries, README rows, and analytics tests. |
| `migrate-commander-playtesting` | "Identity Persistence And Database Guard": this change's MODIFIED delta adds `grant-analytics` to the writing one-shot modes of the "Run a writing one-shot mode against an unmarked database" scenario. Whichever of the two changes archives later rebases on the synced text and adds its own writing one-shot modes to that scenario, keeping the other's. |
| `migrate-commander-playtesting` | Decision 10 and task 2.4 say the rules manifest is captured from a database built by the old migrations "as the collection and analytics drafts do". Analytics now writes its manifest from the old migrations and relies on the import tool's completeness rule and rehearsal to catch drift; playtesting may keep or drop its capture step, but the cross-reference to analytics is stale. |

### 2. Dependencies and sequencing

| Dependency | State | Effect |
| --- | --- | --- |
| `migrate-catalog-ingestion-operations` | archived 2026-11-23 | console, Operations seam, `JobKind`, and job views exist; nothing waits |
| `migrate-collection` | archived 2026-11-23 | reader, observer, Vue `collection` feature, and `ICatalogDisplayFormatting` exist; nothing waits |
| `establish-canonical-app` | archived 2026-11-24 | identity v1 without `analytics_access`, canonical names, and the import tool; the owner's `identity` group is imported, so the `analytics` group's parent is verified |
| `migrate-decks-and-import` task 7.1 (lane I) | not started | this change's lane I (task 6.1) waits for its commit, because both edit `tools/data-import/**` and analytics uses its cleaned-run restore and destination delete actions |
| `migrate-decks-and-import` task 3.1 | committed (6684d40) | added `DeckShape = 800`, `RulesShape = 900`, `PrivilegeFactsFor`, and the deck events with their registry-test additions; this freeze rebases `PlatformPersistenceContracts.cs`, `DiagnosticEvents*.cs`, and `DiagnosticEventRegistryTests.cs` on it and adds only `AnalyticsShape = 850` and the analytics events |
| `migrate-commander-playtesting` | active | nothing at run time; it takes order 900 and block 2100–2199 |

**Reservations** (unchanged from 2026-11-21, checked against the code on 2026-11-24):

| Change | Step order | Diagnostic block |
| --- | --- | --- |
| `migrate-collection` (archived) | 750 | 1700–1799 |
| `migrate-decks-and-import` | 800 | 1800–1899 |
| `migrate-analytics` | 850 (`AnalyticsShape`) | 2000–2099 |
| `migrate-commander-playtesting` | 900 (`RulesShape`) | 2100–2199 |

**Shared files (umbrella rule).** Edited by one active change at a time, each edit rebased on the branch head first, and within this change only by the orchestrator: both OpenAPI documents (`src/backend/Grimoire.Server/openapi/grimoire.json` and `grimoire-public.json`), `src/frontend/src/api/generated/schema.ts`, `src/frontend/scripts/check-bundle-budgets.mjs`, `Infrastructure/Diagnostics/DiagnosticEvents*.cs`, `Infrastructure/Persistence/PlatformPersistenceContracts.cs`, `tests/Grimoire.Server.IntegrationTests/Diagnostics/DiagnosticEventRegistryTests.cs`, `Infrastructure/Persistence/RuntimeMode.cs`, `Program.cs`, `Infrastructure/Persistence/Database/DatabaseGuard.cs`, `Infrastructure/Diagnostics/ProcessFailureReporter.cs`, the Accounts module registrations, `src/frontend/e2e/accessibility-matrix.e2e.ts`, `Features/Analytics/Internal/AnalyticsModule.cs`, `src/frontend/e2e/support/**` and `src/frontend/e2e/fixtures/**`, `src/frontend/src/api/problem.ts` and `index.ts`, `src/frontend/src/app/**`, `src/frontend/src/shared/session.ts`, `scripts/stack/stack.mjs`, `package.json`, `scripts/naming/terms.json`, and `tests/Grimoire.Server.Tests/ArchitectureBoundaryTests.cs`. `tools/data-import/**` belongs to `migrate-decks-and-import`'s lane I until its commit, then to this change's lane I.

**Naming exemption.** This change's row in `scripts/naming/terms.json` covers `Features/Analytics/**`, `tests/**/Analytics/**`, `tests/Fixtures/analytics/**`, `scripts/target/analytics-parity/**`, `scripts/perf/analytics/**`, and `DiagnosticEvents.Analytics.cs`. Lanes write new code in canonical terms, so no new path is added. The lane N commit drops `scripts/target/analytics-parity/**`; the archive commit removes the row (task 9.2).

**Archive order.** This change archives after the owner has imported the `analytics` group (task 6.3) or explicitly skipped it (OD-2); no group is left pending past this change's archive (umbrella Decision 2). It also archives after `migrate-decks-and-import`, because its import relies on the tool behavior that change adds and on its MODIFIED "One-Time Data Import" delta. Its order relative to playtesting does not matter, because task 9.1 rebases every closed list on whatever has synced.

### 3. Analytics shape manifest and create-or-verify

**Manifest v1.** `Features/Analytics/Internal/Persistence/AnalyticsShape.v1.json`, in the format of `CollectionShape.v1.json`. Lane P writes it from the two old migrations (Context); the tables keep the old column names, types, and constraint and index names, so the import map copies every column unchanged (Decision 21):

| Table | Shape |
| --- | --- |
| `collection_value_snapshots` | `id uuid` primary key; `snapshot_date date` not null; `capture_source varchar(255)` not null default `'system'`; `total_value_usd numeric` not null default `0`; `total_copies`, `unique_cards`, `priced_groups`, `missing_finish_groups`, `missing_price_groups` `integer` not null default `0`; `user_id uuid` not null to `users(id)` `ON DELETE CASCADE`; `inserted_at`, `updated_at` `timestamp(0)` not null; unique index `collection_value_snapshots_user_id_snapshot_date_index`, index `collection_value_snapshots_snapshot_date_index` |
| `collection_value_snapshot_positions` | `id uuid` primary key; `position_key`, `game`, `name`, `finish`, `condition`, `valuation_status` `varchar(255)` not null; `set_code`, `collector_number`, `notes` `varchar(255)` null; `catalog_print_id uuid` null with no foreign key; `copy_count integer` not null; `unit_price_usd`, `estimated_value_usd` `numeric` null; `snapshot_id uuid` not null to `collection_value_snapshots(id)` `ON DELETE CASCADE`; `inserted_at timestamp(0)` not null; index `…_snapshot_id_index`, unique index `collection_value_snapshot_positions_snapshot_id_position_key_in` (the stored name: PostgreSQL cuts identifiers at 63 bytes) |
| `product_events` | `id uuid` primary key; `event_name`, `surface` `varchar(255)` not null; `device_class varchar(255)` not null default `'unknown'`; `acquisition_context`, `value_intent` `varchar(255)` null; `metadata jsonb` not null default `'{}'`; `user_id uuid` not null to `users(id)` `ON DELETE CASCADE`; `inserted_at timestamp(0)` not null; indexes on `user_id`, `event_name`, `surface`, `inserted_at`, and `(user_id, inserted_at)` |

Primary keys and foreign keys use PostgreSQL's default names (`<table>_pkey`, `<table>_<column>_fkey`). The app adds nothing. Positions keep no catalog foreign key, so a catalog replacement never touches snapshot history.

**Step.** `AnalyticsShapeStep` (`IMigrationStep`, order `MigrationStepOrder.AnalyticsShape = 850`) runs under the existing advisory lock, after the collection (750) and deck (800) steps and before grants:

- **Create:** with none of the three tables, it creates v1.
- **Verify:** with all three, it verifies v1 exactly and changes nothing.
- Either way it records the `analytics` row (version 1) in `shape_versions`.
- A partial set refuses with object class `table`; a mismatch refuses with the differing object class. Either refusal changes nothing. There is no upgrade path; a later shape change needs its own change and a reset or import plan.

**Preflight.** Read-only, run with the other preflights before any step writes. When any of the three tables exists, the migration role must own all three; when the step will create them, it must own, or hold `REFERENCES` on, `users`. Either failure refuses with `ownership`.

**Gating.** Like Catalog, Collection, and Decks, Analytics gates itself and leaves `/health/ready` alone. Analytics reads and writes require the database marker to match and the `analytics` row to name v1. Otherwise the three routes that touch analytics tables (dashboard, events, and usage) answer the analytics-unavailable outcome (Decision 13), the subscriber skips capture, and the retry handler fails the attempt so it retries (Decision 6). The product-access routes and `grant-analytics` touch only `users` through Accounts and are not gated. Capture also needs `ICollectionReader` to answer available; otherwise it fails as `collection-unavailable` and writes nothing (Decision 5).

**Grants and facts.** The three tables become `OwnedTable` registrations, with least privilege:

| Table | Web-role privileges |
| --- | --- |
| `collection_value_snapshots` | `SELECT`, `INSERT`, `UPDATE` |
| `collection_value_snapshot_positions` | `SELECT`, `INSERT`, `DELETE` |
| `product_events` | `SELECT`, `INSERT` |

The fact check also forbids, on all three, `TRUNCATE`, `REFERENCES`, `TRIGGER`, and ownership. Deleting a user still removes that user's rows, because the cascades run with the table owner's rights; that matches "remain durable business evidence until explicitly removed with their owning user".

### 4. Feature structure and contracts

`Features/Analytics` has one module, `Internal/AnalyticsModule.cs`, and these internal areas:

- **`Internal/Persistence`:** `AnalyticsDbContext` (maps the three tables, excluded from migrations, read-only interceptor as Collection's context has), the manifest and its DDL, `AnalyticsShapeStep`, the state probe behind the gate, and `AnalyticsLocks`.
- **`Internal/Rules`**, pure and named `*ProductRule`: the position key, capture assembly, history, movement and concentration selection, `ContextDecimal` division and rounding, display formatting, the event vocabulary and normalization, and the usage merge. Already built (Slice 2).
- **`Internal/Capture`:** the capture service and the observer subscriber.
- **`Internal/Jobs`:** the `analytics.snapshot_capture` kind and handler.
- **`Internal/Dashboard`**, **`Internal/Events`**, **`Internal/Usage`**, and **`Internal/Entitlement`:** the services behind each transport, including the `grant-analytics` command.
- **`Internal/Http`:** one endpoint group per area (`Dashboard`, `Events`, `Usage`, `Admin`).

Analytics publishes no contract. Nothing else reads analytics data.

**Contracts consumed:**

| Owner | Contract | Use |
| --- | --- | --- |
| Collection | `ICollectionReader` | the owner's grouped summaries and aggregates, read inside the capture lock |
| Collection | `ICollectionMutationObserver` | the post-commit capture subscriber |
| Catalog | `ICatalogPricingFreshness` | valuation freshness on the dashboard |
| Catalog | `ICatalogDisplayFormatting` and `IDisplayLocaleResolver` | currency, date, and date-time display in the resolved locale; lane T adds the date-only member (Decision 20) |
| Accounts | `ICurrentUserAccessor`, `AccountsPolicies`, `IAccountAccessService` | the caller, the policies, and tier and administrator updates |
| Accounts | `IAccountAccessDirectory` (new) | read-only lookup of an account's access |
| Accounts | `IProductTierGrantCommand` (new) | the `grant-analytics` mode's identity-shape check and tier write |
| Operations | `IJobEnqueuer`, `IJobHandler<TArgs>`, `OperationsRegistration`, `IJobReader` | the retry job and its diagnostic counts |

**New Accounts contracts.** `IAccountAccessDirectory` in `Features/Accounts/Contracts/AccountAccessDirectory.cs`, implemented in `Features/Accounts/Internal/Access/AccountAccessDirectory.cs` over `AccountsDbContext`, no-tracking:

- `FindByEmailAsync(email, ct)` normalizes the email with Accounts' own rules and returns `AccountAccessSubject(UserId, Email, IsAdministrator, ProductTier)` or `null`, whatever the confirmation state.
- `GetAsync(userId, ct)` returns the same record or `null`.

It never writes and is never exposed on a transport by Accounts.

`IProductTierGrantCommand` in the same contract file, beside `IAdministratorPromotionCommand`, implemented in `Features/Accounts/Internal/Access/ProductTierGrantCommand.cs`:

- `RunAsync(email, productTier, ct)` first verifies the identity marker version and the identity shape read-only, exactly as `AdministratorPromotionCommand` does (refusing with `DatabaseRefusedException`), then finds the account by normalized email in any confirmation state and sets the tier through the access service's rules. It returns `ProductTierGrantResult` with `Granted`, `Unchanged`, or `UserNotFound` and the internal identifier when one exists.
- It never creates users or changes administrator status. The identity-shape check is Accounts-internal (`IdentityShape` is internal), which is why the command lives in Accounts: lane E moves the check out of `AdministratorPromotionCommand.cs` into an Accounts-internal helper both commands call, with no behavior change to promotion.

**Session flag.** Accounts' session status gains `hasAnalyticsCapability`, always present, computed from the persisted tier with the same rule the policy uses. The Vue guard and header use it only to route; the server authorizes every call. Lane E adds the backend member; the orchestrator adds `src/shared/session.ts` in the Vue foundations.

### 5. Snapshot capture

**Inline after commit.** Analytics registers one `ICollectionMutationObserver` subscriber. After a collection create, update, or delete commits, it captures the owner's current-day snapshot with source `collection_create`, `collection_update`, or `collection_delete`, whatever the owner's tier, synchronously, so the collection response follows the capture as it did in the old app. The dashboard capture (Decision 8) uses `analytics_page`. `system` stays in the vocabulary for stored rows; the app writes it from no path.

**Capture algorithm:**

1. Resolve the snapshot date as the UTC calendar date of the injected `TimeProvider`.
2. Open one `READ COMMITTED` transaction on `AnalyticsDbContext` and take `pg_advisory_xact_lock(AnalyticsLocks.Namespace, hashtext(@owner::text))`, a two-integer key whose namespace differs from the collection owner lock's.
3. Only after the lock is held, read the owner's grouped summaries through `ICollectionReader`. The reader runs on its own connection and sees committed state, so a capture that acquires the lock later never reads an older collection than one that acquired it earlier.
4. If the reader answers unavailable, roll back, write nothing, and fail as `collection-unavailable`.
5. Compute the header aggregates from those same summaries, so header and positions describe one read.
6. Upsert the header with `INSERT … ON CONFLICT (user_id, snapshot_date) DO UPDATE SET capture_source, the six aggregates, updated_at … RETURNING id, (xmax = 0) AS inserted`. A new row is `captured`; an existing row is `deduplicated`. `id` and `inserted_at` never change. Every capture sets `updated_at` to the capture time.
7. Build one position per key (Decision 7): when two groups yield the same key, merge them into one position whose copy count and estimated value are the sums, and whose other fields are the first group's in reader order. Delete the snapshot's positions and insert the new set with binary `COPY`, so any collection size fits. An empty collection stores a header and no positions.
8. When the capture runs inside a retry job, mark the job completed on this transaction as its last write (Decision 6).
9. Commit.

**Position rows.** Each row copies the group's `game`, `name`, `set_code`, `collector_number`, `catalog_print_id`, `finish`, `condition`, `notes`, `copy_count`, `valuation_status` (`missing_price` when absent), `unit_price_usd`, and `estimated_value_usd`, plus the key and a new UUIDv4 `id`. Decimals keep the scale the collection valuation produced. Timestamps are truncated to whole seconds before writing.

**Failure isolation.** Any failure rolls back the whole capture. The subscriber catches every exception (the collection's `1712` wrapper is the outer backstop), logs the failure with its stage, never claims a refresh, and enqueues one retry job (Decision 6). The capture runs on the request's cancellation token, bounded to 30 seconds. The enqueue uses its own short transaction, independent of the request token, bounded to five seconds; its own failure is only logged.

### 6. Snapshot retry job kind

| Property | Value |
| --- | --- |
| Kind and queue | `analytics.snapshot_capture` on queue `analytics`, which exists because the kind declares it; one retry at a time across owners, never behind catalog or pricing jobs |
| Arguments (version 1) | `{user_id, snapshot_date, source}` |
| Partition | `unique_key` `{user_id}:{snapshot_date}` |
| Attempts | 5, with the Operations backoff |
| Administrator recovery | off: browser and CLI retry and cancel stay limited to catalog and pricing jobs |
| Payload redaction | on: lane C adds `bool RedactPayload = false` to `JobKind`, and Operations maps `args` and `unique_key` to `[redacted]` where it builds `JobSummary` behind `IJobReader` and in its own job diagnostics, so the console's job views show `[redacted]` and `jobs list`, which prints no arguments or unique key for any kind, shows neither, with no Catalog file change. Handler errors are fixed stage tokens (`lock`, `read`, `collection-unavailable`, `write`, `cancelled`, `analytics-unavailable`) |
| Producer | only the capture subscriber, after an inline capture fails |

**Worker composition.** The handler runs in `worker`, which composes every feature module. Collection and Catalog register without a mode gate today (Context); a worker-host composition test resolves the handler and its capture graph from a host built in `worker` mode, so a later web-only registration fails the build.

**Handler:**

- If `snapshot_date` is no longer the current UTC date, it completes without capturing and logs `expired`.
- If the user no longer exists, it completes without capturing and logs `user-missing`.
- If the analytics gate fails, the attempt fails and retries.
- Otherwise it runs the Decision 5 capture with the original source, completing the job on the capture's final transaction.

Pruning removes final job rows after seven days; snapshots are never pruned.

### 7. Stable position key

The key is the old app's `position_key/1`:

1. Build the fields `v1`, the print id (or `manual`), `game`, `name`, `set_code`, `collector_number`, `notes`, `finish`, and `condition`, in that order. An absent value becomes the empty string, and each value is trimmed of the 25 Unicode whitespace code points `AnalyticsText` lists.
2. Join them with U+0000.
3. Hash the UTF-8 bytes with SHA-256 and write lowercase hex.

The key must stay exactly this, because imported positions carry keys made this way and movement matches across snapshots by key. The committed `position-keys.json` covers manual and catalog groups, absent fields, Unicode whitespace, and non-ASCII names. Because the key ignores the representative copy, "Position identity survives representative-copy changes" holds by construction. The collection trims names, collector numbers, and notes on write, so a key collision needs whitespace the two trims treat differently or an imported row; Decision 5 merges such groups.

### 8. Dashboard read model

**Load sequence** (`POST /app-api/analytics/dashboard`):

1. If the owner's latest snapshot is not dated today (UTC), capture with source `analytics_page`. A failure answers analytics-unavailable with state `capture-failed` or `collection-unavailable`, and the browser returns to the collection with the load-failure message.
2. Otherwise the status is `present` and nothing is written.
3. Read the 30 most recent snapshots by `snapshot_date` descending, then `updated_at` and `id` descending, then reverse to chronological order.

**Movers and losers** (only with at least two snapshots; otherwise both empty and `comparisonWindowReady` false):

1. `latest` is the newest snapshot; `prior` is the newest snapshot dated before it.
2. Read `latest`'s positions by `estimated_value_usd` descending (nulls first, as PostgreSQL orders them), then `position_key`, and keep the priced ones (`priced` with an estimate).
3. `previous` is the prior position with the same key when it is priced; the delta is `current − previous`, or `current` with no previous.
4. Sort stably by delta, then current value, descending for movers and ascending for losers; take 15; keep rows with a prior snapshot and a positive (movers) or negative (losers) delta; take 5.

A position new since the prior snapshot moves by its whole value; a vanished position appears in neither list.

**Concentration.** With a positive `latest` total, take its priced positions in the same order, compute `share = estimate ÷ total`, sort stably by estimate descending, and take 5; otherwise empty.

**Decimal semantics.** Division uses a 28-significant-digit context rounding half up, which .NET `decimal` cannot hold (`0.01 ÷ 7000` has scale 33), so `ContextDecimal` does it. Shares display independent of the locale: multiply by 100, round half up to one decimal place, write with a `.` and one fractional digit, append `%` (`12.5%`, `10.0%`); an absent share is `0%`. Deltas display with a leading `+` or `-` and zero shows no sign. The committed `dashboard-vectors.json` pins all three, including an `en-GB` case.

**Snapshot status.** `snapshotStatus` reports this request's own outcome: `captured` or `deduplicated` when step 1 captured, otherwise `present`.

**Response** (camelCase): `snapshotStatus`, `history`, `latestSnapshot`, `comparisonWindowReady`, `movers`, `losers`, `concentration`, and `valuation` (Decision 9). Rows carry raw decimal strings and `*Display` strings in the resolved locale. Positions carry no copy identifier.

### 9. Valuation freshness

Computed at read time from persisted rows, never from job history:

- `valuation.capturedAt`: the latest snapshot's `updated_at`.
- `valuation.snapshotDate` and `valuation.isCurrentDay`.
- `valuation.pricing`: the `ICatalogPricingFreshness` answer (`fresh`, `stale`, or `missing`, with `refreshedAt`), which drives the pricing caption.
- `valuation.pricesChangedSinceCapture`: true when a pricing refresh completed after `capturedAt`. A skipped refresh (the source had not changed) does not count; `ICatalogPricingFreshness` reports the latest completed refresh as `CompletedAt` beside the freshness status for this.

When it is true, the latest-value tile adds "Prices were refreshed after this snapshot was captured." It does not recapture; the owner's next collection change refreshes the snapshot.

### 10. Product events

**Who records.** The Vue pages submit events to `POST /app-api/analytics/events` at the moments the old app recorded them server-side (Decision 14). The owner always comes from the current user. Because the browser submits them, validation is stricter than the old app's; every shape the old helpers produced stays accepted.

**Vocabulary** (wire values are the stored snake_case strings):

| Event | Allowed surfaces | Context | Metadata (wire member → stored key) |
| --- | --- | --- | --- |
| `collection_add_context_selected` | `collection_index`, `catalog_index` | `acquisitionContext` required | `from` → `from`, only `catalog_index`, only on `catalog_index` |
| `pack_set_selected` | `catalog_index` | stored as `pack`, whatever the body says | `setCode` → `set_code`, trimmed and uppercased, 1–32 characters |
| `collection_card_created` | `card_form`, `catalog_show` | `acquisitionContext` optional | `cardId` → `card_id`, `catalogPrintId` → `catalog_print_id` (or null), `quantity` → `quantity` (the whole group's copy count, 1 to 2,147,483,647), `saveMode` → `save_mode` (`save` or `save_and_add_another`, default `save`) |
| `repeat_maintenance_saved` | `card_form` | `acquisitionContext` optional | `cardId`, `catalogPrintId`, `quantity`, as above |
| `value_surface_engaged` | `collection_index`, `card_show` | `valueIntent` required; `acquisitionContext` optional | `sort` → `sort` (`value_desc`) with `highest_value_sort`; `cardId` → `card_id` with `card_detail` |

**Normalization and validation:**

- `deviceClass` normalizes to `mobile`, `tablet`, `desktop`, or `unknown`.
- `acquisitionContext` normalizes to `single_card`, `pack`, `manual`, or none; `valueIntent` to `collection_overview`, `highest_value_sort`, `card_detail`, or none.
- `400` validation, naming the field and storing nothing: an unknown `eventName`, a surface not allowed for the event, a missing required context, or an invalid known metadata value (identifiers must be 8-4-4-4-12 hex UUIDs).
- Unknown metadata members are dropped. A body over 4 KiB answers `413`.
- Validation errors, and the rejected event's field keys, name the wire member: top-level members by name (`surface`), metadata members by their bare name (`setCode`), never the stored key or a `metadata.` prefix.
- The transport keeps `metadata` as raw JSON members and validates them per event, so an unknown member never fails binding.

**After persistence**, one diagnostic event records the event name, surface, device class, acquisition context, and value intent, and nothing else. A rejected event logs its failing field keys only.

**Client delivery** is fire and forget: nothing is retried or queued in browser storage.

### 11. Entitlement and product access

| Surface | Policy |
| --- | --- |
| `POST /app-api/analytics/dashboard` | `AnalyticsCapability` |
| `POST /app-api/analytics/events` | `AuthenticatedUser` |
| the two product-access routes and `GET /app-api/admin/analytics/usage` | `InternalAdministrator` |
| `grant-analytics` | none: a one-shot mode behind the database guard |

`AnalyticsCapability` reads the persisted tier on each request. Administrator status never implies the capability, and the reverse.

**Console product access** (session, `InternalAdministrator`, request protection on unsafe methods; camelCase):

- `POST /app-api/admin/product-access/lookup` with `{email}`, trimmed and lowercased, present, matching `^[^@,;\s]+@[^@,;\s]+$`, at most 160 characters; otherwise `400` validation under `email`. A match returns `{userId, email, productTier, capabilities, isAdministrator}` (`capabilities` is `["analytics"]` for premium, `[]` for free). No match returns `404` `urn:grimoire:problem:account-not-found` with no member echoing the email.
- `PATCH /app-api/admin/product-access/users/{userId}` with `{productTier, isAdministrator}`, both required, through `IAccountAccessService.UpdateAsync`:

  | Outcome | Answer |
  | --- | --- |
  | `Updated` or `Unchanged` | `200` with the subject |
  | `UnknownProductTier` | `400` validation, `productTier: ["is invalid"]` |
  | `FinalAdministrator` | `400` validation, `isAdministrator: ["must leave at least one internal admin in the system"]` |
  | `UserNotFound`, or a malformed id | `404` `account-not-found` |

  When the actor removed their own administrator status, the `200` body sets `actorAdministratorRemoved: true`.
- Each update logs the actor's and the affected user's internal identifiers, the resulting tier and administrator status, and the outcome, never an email.

**Recovery command.** `grant-analytics --email <address>` is a one-shot runtime mode shaped like `promote-admin`: it runs as the web role behind the database guard, and calls `IProductTierGrantCommand.RunAsync(email, "premium")`, which verifies the identity shape read-only, finds the user in any confirmation state, and sets the tier (Decision 4). Analytics maps the result to the exit code and its diagnostics. It never creates users or changes administrator status, and reports by internal identifier only.

| Exit code | Meaning |
| --- | --- |
| `0` | granted, or already premium (nothing written) |
| `2` | no user has that email; nothing changed |
| `1` | a process failure (`1900`): `configuration_invalid` for a missing or repeated `--email`, `database_refused` when the guard or the identity shape refuses, or `grant_failed` otherwise; nothing changed |

It is run like `promote-admin`: `docker exec grimoire-app-web-1 dotnet Grimoire.Server.dll grant-analytics --email <address>`, or through the `http` launch profile in the native loop. No package script is added.

### 12. Usage and analytics-snapshot diagnostics

`GET /app-api/admin/analytics/usage` (session, `InternalAdministrator`) returns two independently loaded sources and one merged feed. The seven-day window applies to the counts only; each source's eight recent rows are its newest of all time.

- **`productEvents`:** in the window, the count, distinct users, and latest `inserted_at`; the eight newest events by `inserted_at` then `id` descending (`eventName`, `surface`, `deviceClass`, `acquisitionContext`, `valueIntent`, `occurredAt`; no metadata values, no user identity).
- **`analyticsSnapshots`:** the same window over `updated_at`; the eight newest refreshes by `updated_at` then `id` descending (`captureSource`, `snapshotDate`, `uniqueCards`, `pricedGroups`, `missingPriceGroups`, `totalValueUsd`, `occurredAt`); and `captureRetries`: `waiting` (jobs in `available`, `scheduled`, or `retryable`) and `abandoned` (`discarded`), read through `IJobReader.CountAsync`.
- **`recentActivity`:** both lists merged newest first, taking 8.

Each source carries `status` (`ok` or `error`). A source that throws, or does not answer within 250 ms (the console's signal-evidence bound), is `error` with zeroed fields the view must not show as zero activity. When the analytics gate fails, the route answers `503` analytics-unavailable and the section renders degraded.

### 13. Browser transport

| Route | Policy | Success | Failure |
| --- | --- | --- | --- |
| `POST /app-api/analytics/dashboard` | `AnalyticsCapability` + request protection | `200` dashboard | `403`; `503` `analytics-unavailable` with `analyticsState` (`absent`, `incompatible`, `collection-unavailable`, `capture-failed`) |
| `POST /app-api/analytics/events` | `AuthenticatedUser` + request protection | `204` | `400` validation; `413`; `503` `analytics-unavailable` |
| `POST /app-api/admin/product-access/lookup` | `InternalAdministrator` + request protection | `200` subject | `400` validation; `404` `account-not-found` |
| `PATCH /app-api/admin/product-access/users/{userId}` | `InternalAdministrator` + request protection | `200` subject | `400` validation; `404` `account-not-found` |
| `GET /app-api/admin/analytics/usage` | `InternalAdministrator` | `200` usage | `503` `analytics-unavailable` |

**Conventions:** camelCase members (no public resource mirrors these routes); decimals as strings; request protection means the expected-user `409 principal-changed`, then antiforgery `400`; literal routes outrank the `/app-api/{**path}` fallback; bearer tokens answer `401`; the orchestrator regenerates the application OpenAPI document and `schema.ts`, and the public document stays byte-identical.

**Why the dashboard is a POST:** a load may capture a snapshot, and a GET must not write.

### 14. Vue application

**`analytics` feature** (lazy, 60 KiB budget): `/analytics` with `requiresSession` and `requiresAnalytics` meta.

- **Denial:** anonymous goes to sign-in with the return path kept; a session without `hasAnalyticsCapability` is redirected to `/cards` with "Premium analytics are not enabled for your account yet. Ask an operator to grant analytics access." and no dashboard request; a `403` invalidates the session status and applies the same redirect; a `503` or unexpected error redirects to `/cards` with "Premium analytics could not be loaded right now. Please try again from your collection page."
- **Views**, with the old app's copy (`analytics_live/index.ex`): the four overview tiles (latest value with the pricing caption and the Decision 9 line, snapshot window, pricing coverage, today's snapshot with its three status labels), the history table newest first, movers and losers with their two empty messages, the concentration table, and a "Back to collection" link. Tables have captions and header cells; a delta badge conveys its sign in text.
- **Header:** an "Analytics" link only while `hasAnalyticsCapability` is true.

**Collection-index panel** (in `collection`): "Premium analytics" with the old app's entitled and locked copy, "Open analytics" for entitled users and a non-interactive "Locked for this account" otherwise. It reads only the session flag.

**Product-event emitters.** `src/shared/deviceClass.ts` follows `classifyDevice`: below 640 CSS pixels mobile, below 1024 tablet, otherwise desktop, unknown with no width. `src/api/productEvents.ts` posts and swallows every failure.

| Page | Moment | Event |
| --- | --- | --- |
| `/cards` | each navigation into the route (not query changes) | `value_surface_engaged` `collection_overview` |
| `/cards` | the sort control selects highest value | `value_surface_engaged` `highest_value_sort`, `sort: value_desc` |
| `/cards` | an add-context tile is chosen | `collection_add_context_selected` on `collection_index` |
| `/cards/:id` | each navigation into the route | `value_surface_engaged` `card_detail` with `cardId` |
| `/cards/new` | a create succeeds | `collection_card_created` on `card_form`, the response's group copy count as `quantity`, the submitted save mode, and the route's normalized `acquisition_context` when present |
| `/cards/:id/edit` | an update succeeds | `repeat_maintenance_saved` on `card_form`, with the route's normalized `acquisition_context` when present |
| `/catalog/mtg/cards` | the add context changes to a known value | `collection_add_context_selected` on `catalog_index`, `from: catalog_index` |
| `/catalog/mtg/cards` | a pack set is selected | `pack_set_selected` with `setCode` |
| catalog detail add-print dialog | a create succeeds | `collection_card_created` on `catalog_show`, with the catalog URL's normalized `acquisition_context` when present |

The add flow already carries `acquisition_context` in the URL (`src/shared/collectionUrlContext.ts`), so no new state is added.

**Admin sections** (in `admin`, inside its 60 KiB budget):

- **Product access:** lookup form, empty state, subject card, and update form with "Product tier" and "Internal admin" selects, with the old app's labels and copy; field errors beside their fields and announced. A self-demotion announces "Updated product access for {email}. Your admin access was removed, so the admin console is closing.", invalidates the session status, and redirects to `/`.
- **Usage:** both source cards with status badges, degraded copy naming the failed sources, the activity feed, and the retry counts.

Each section loads through its own request with its own loading and degraded states; no push updates.

### 15. `analytics_access` (settled, no work here)

The owner decided on 2026-11-21 (OD-1) to drop `users.analytics_access`. `establish-canonical-app` carried it out: identity v1 omits the column, and the import tool lists it under `dropped` for `users`, so the owner's imported users never had it. The old migration `20260402083500_add_product_tier_to_users` had already moved every `true` value to `premium`, and the baseline says no superseded flag overrides the tier. Nothing in this change upgrades identity; its only identity writes are product-tier and administrator updates through Accounts contracts.

### 16. Behavior Changes

| Item | Old app | App |
| --- | --- | --- |
| Concurrent captures of one owner | read the collection outside the transaction, so a slower capture could overwrite a newer one | per-owner advisory lock with the read after the lock (Decision 5) |
| Large collections | one `insert_all` of every position, which exceeds PostgreSQL's 65,535 bind parameters above 4,095 groups | binary `COPY`, any size |
| Two groups with one position key | the capture failed on the unique index | the groups merge into one position with summed copies and value (Decision 5) |
| Collection unavailable | n/a | capture fails as `collection-unavailable`; no empty snapshot |
| Failed post-mutation capture | logged and dropped | logged, then one retry job for the same UTC day (Decision 6) |
| Snapshot update time | an unchanged recapture issued no `UPDATE`, so `updated_at` kept the earlier time | every capture sets `updated_at`; `capturedAt` is the last time prices were applied, the usage window counts any capture, and an unchanged recapture moves to the top of the feed |
| Capture outcome on an insert race | reported `captured` when `ON CONFLICT` updated another capture's row | `captured` only when the row was inserted (`xmax = 0`) |
| Dashboard snapshot status | the first render captured and the second mount reported "Already current" | the one request reports its own outcome, so the capturing load shows "Captured now" |
| Absent print on an event | a `nil` `catalog_print_id` was stored as the text `"nil"` | stored as JSON `null`; imported rows keep their stored value |
| Event source | server-side page handlers | browser submission against a closed per-event vocabulary, required context, and typed metadata |
| Dashboard transport | page mount | `POST`, because a load may write |
| Product-access lookup | page form event | `POST` body, so the email never appears in a URL |
| Self-demotion destination | `/cards` | `/`, the console's denial destination |
| Valuation freshness | none | the `valuation` member and one caption line (Decision 9) |
| Recovery command | `mix users.grant_analytics EMAIL`, exit `1` for every failure | `grant-analytics --email <address>` with `promote-admin`'s exit codes: `2` for no such user, `1` for a process failure |
| Usage source timeout | none; a slow query blocked the console | 250 ms per source, then degraded |
| Diagnostic content | logs included user identifiers and inspected failure reasons | no owner identifiers, emails, card content, amounts, or metadata values, except the actor and affected user on product-access updates (Decision 17) |

Everything else matches the old app, including capture regardless of tier, no catch-up of missed days, whole-value movement for new positions, vanished positions in neither list, the 15-row movement query before filtering, the `missing_price` default, the 28-digit half-up division, the eight-row usage feed with only the counts windowed, the locale-independent percent display, the denial redirect to `/cards` with its message, and retry and cancel limited to catalog and pricing jobs.

### 17. Diagnostics

Block 2000–2099; the freeze (task 3.1) rewrites the reservation in `DiagnosticEvents.Analytics.cs` and fixes every ID and signature:

| Range | Events |
| --- | --- |
| 2000–2009 | shape step: created (2000), verified (2001), refused by object class (2002), ownership refused (2003) |
| 2010–2029 | capture: captured, deduplicated, failed (stage `lock`, `read`, `collection-unavailable`, `write`, or `cancelled`), skipped (analytics unavailable), retry enqueued, retry enqueue failed, retry expired, retry user missing; each with source, outcome, snapshot date, group count, and elapsed time |
| 2030–2039 | dashboard: loaded (snapshot status, history length), load failed (stage) |
| 2040–2049 | product events: recorded (categorical fields only), rejected (field keys), unavailable |
| 2050–2059 | product access: lookup outcome, update outcome (actor and affected user's internal identifiers, tier, administrator status; tier logs as none and status as empty when no user was found: user not found or invalid) |
| 2060–2069 | usage: source failed or timed out, with the source name |
| 2070–2079 | `grant-analytics`: granted, unchanged, not found, with the internal identifier when one exists |
| 2080–2099 | reserved |

A request its authorization policy refuses runs no endpoint, so it has no analytics event; the request log (`1000`) records its route template and outcome. The freeze dropped the draft's capability-denied and product-access-denied rows for that reason.

**Never logged:** emails, card names, set codes, collector numbers, notes, print, card, or owner identifiers (outside the product-access rows), monetary amounts, event metadata values, request bodies, or connection details.

### 18. Evidence

| Evidence | Pass condition |
| --- | --- |
| Pure rules | the existing rule tests pass against the three committed vector files, which are app-owned expectations from now on: they change only in a reviewed commit, and nothing regenerates them |
| Ported behavior tests | every case of the old `analytics_test.exs` (7), `product_events_test.exs` (4), `analytics_live_test.exs` (5), and the six product-access and usage cases of `admin_live_test.exs` becomes a .NET integration or Vue/Playwright test, each citing its source case in the review notes, not in code |
| Capture concurrency and failure injection | Testcontainers PostgreSQL 16 with `FakeTimeProvider` and a test-only fault-point seam: (1) two concurrent captures of one owner after two mutations leave the later state; (2) a fault after the header upsert leaves no header change and no partial positions; (3) a reader answering unavailable writes nothing; (4) a failing capture after a committed mutation keeps the mutation and enqueues one retry, and a second failure the same day reuses it; (5) a retry on the next UTC day completes as `expired`; (6) a retry for a deleted user completes as `user-missing`; (7) a successful retry completes its job on the capture transaction; (8) 5,000 groups capture through `COPY`; (9) captures of two owners do not block each other; (10) an unchanged recapture reports `deduplicated` and moves `updated_at`; (11) a host built in `worker` mode resolves the retry handler and runs one retry end to end; (12) the console's job views show `[redacted]` for the retry's `args` and `unique_key` and `jobs list` shows neither, and no event carries the owner identifier; (13) two groups with one key merge into one position |
| Entitlement and IDOR | every route's policy matrix (anonymous, free, premium, administrator, free administrator, premium non-administrator, bearer); a tier change takes effect on the next request; dashboard data contains only the caller's rows while another owner has snapshots; events are stored under the caller whatever the body says |
| Product events | every vocabulary row accepted with its normalized shape, and every rejection rule refused with its field key and nothing stored |
| Product access and grant command | lookup, update, final-administrator refusal (including two concurrent demotions), self-demotion, unknown tier, missing user, and the command's three exit codes, including a guard refusal |
| Usage | both sources, one failing or timing out, the merged feed, the retry counts, and recent rows older than the window still listed |
| Shape | create on a clean database, verify on a second run with rows, partial-set and mismatch refusals, both ownership refusals, order after 750 and 800, grants and facts with a violation test per forbidden privilege, and gating (dashboard, events, and usage gated; product access and `grant-analytics` not) |
| Import | Decision 21's rows: the tool's tests with the group mapped, the rehearsal into `grimoire-validate` with matching counts and digests, and a destination user deleted before the import dropping that user's rows, reported and verified |
| Performance | `scripts/perf/analytics/` at 2 CPUs and 2 GiB against `grimoire-validate`: a capture of 5,000 groups at p95 ≤ 1.5 s; a dashboard load over 30 snapshots of 5,000 positions with a present snapshot at p95 ≤ 750 ms; an event post at p95 ≤ 50 ms; and collection's create, quantity update, and delete at 1,000 groups (5,000 copies) with the subscriber attached at p95 ≤ 600 ms each, with zero errors at concurrency 1 and 5, recording the capture's own elapsed time alongside. A miss stops for the owner; the recorded fallback is to always enqueue the retry job instead of capturing inline |
| Browser | accessibility matrix rows in all three color schemes for the dashboard (results, empty history, single snapshot, unpriced only), the denial redirects, the collection panel in both states, and both admin sections (results, empty, degraded, validation); journeys for premium access, free denial, a tier change from the console followed by access, event emission (through a request spy), and self-demotion |
| Recovery rehearsal | a scripted run of `grant-analytics` (granted, unchanged, not found), a forced capture failure whose retry drains on the worker, worker downtime leaving retries `available` until restart, and `migrate` refusing an analytics ownership mismatch, each with its documented command |

### 19. Validation and acceptance gates

| Gate | Pass condition |
| --- | --- |
| Spec | strict validation of every active change and main spec, `pnpm run check:openspec`, `--deltas-only` inspection, the task 9.1 rebase, and an archive rehearsal in a throwaway worktree |
| Scenario map | every added and modified requirement and scenario; every baseline scenario of "Tier-Derived Analytics Entitlement", "Durable Daily Collection Value Snapshots", "Owner-Scoped Snapshot Analytics", and "Durable Product-Usage Evidence"; the product-access and usage parts of "Internal administrator opens the operator console"; the product-event and analytics-snapshot sources of "Diagnostic source fails"; the `identity-and-access` scenarios "Remove the final administrator", "Deny an administrator or premium feature", and "Demote two administrators concurrently" on the console route; and "Enumerate the public REST operations", each naming a passing test |
| Contract | every route field by field, the Problem types, the casing, the regenerated application document and `schema.ts` without drift, and the public document byte-identical |
| Evidence | every Decision 18 row passes |
| Naming | `pnpm check:naming` passes with this change's exemption removed (task 9.2) |
| Full | `pnpm validate`, with `stack.mjs verify` checking the `analytics` shape row and the dashboard route answering `401` anonymously |
| Review | independent plan review of the re-scope (task 1.6), implementation review per lane, and a broad review before archive, each until no material feedback remains |

### 20. Slices, lanes, and ownership

The orchestrator owns this change's artifacts, the task ledger, every shared file (Decision 2), integration, and every commit. Each lane works in its own worktree, writes only its listed paths, and is committed on its own as soon as it passes review and its checks. Only the orchestrator runs `pnpm validate`, the stack, or the import tool; nothing touches `grimoire-app` data except the owner's import run.

**Activation gate.** Three things make the app write analytics rows in normal use: the capture subscriber, the Vue `/analytics` route (a dashboard load captures), and the product-event emitters. All three wait for the owner's `analytics` import (task 6.3) or the owner's explicit skip of the group (OD-2), because any row in the three tables makes the group refuse (Decision 21). Everything else integrates early:

- Backend routes land with their lanes; no page calls them yet. Lanes test the subscriber by registering it in their own test hosts.
- `src/frontend/src/api/productEvents.ts` is inert until activation: its submit function returns without a request while the module-level variable `productEventsEnabled` is `false`. The module exports a setter used only by tests, and `src/frontend/src/api/index.ts` does not re-export it. Lane H commits the emitter calls in the collection and catalog pages behind it, with unit tests that flip the variable through that setter. The collection panel's "Open analytics" link is added in task 7.7 with the route; until then lane H's panel shows only the locked state's markup and the entitled message without a link.
- Lane A commits the dashboard feature without a route registration, with component tests.
- Lanes A and H write their journeys and hand their accessibility-matrix rows to the orchestrator; both are run in the lane's worktree with the switch on and the route registered locally, and are committed in the Vue activation commit (task 7.7), which registers the route, header link, and budget group, sets `productEventsEnabled` to `true`, adds the panel's "Open analytics" link, and adds the journeys and matrix rows.
- The capture subscriber registration is task 6.4.

**Slice 3, freeze (orchestrator, one commit, after task 1.7).** It compiles and changes no behavior:

- `MigrationStepOrder.AnalyticsShape = 850` in `PlatformPersistenceContracts.cs`, rebased on decks task 3.1 (6684d40), which already added `DeckShape = 800` and `RulesShape = 900`;
- `DiagnosticEvents.Analytics.cs`: the Decision 17 reservation without the identity upgrade or design references, and every event's ID and `LoggerMessage` signature;
- `Features/Accounts/Contracts/AccountAccessDirectory.cs` (`IAccountAccessDirectory`, `AccountAccessSubject`, `IProductTierGrantCommand`, and `ProductTierGrantResult`);
- the internal interfaces lanes build against: the capture service (`IAnalyticsSnapshotCapture`, with its outcome record), the state probe (`IAnalyticsStateProbe` and `AnalyticsState`), and the route request and response records under `Internal/Http/**`;
- `AnalyticsModule.cs` comments rewritten without design references.

**Slice 4, wave A (three lanes in parallel, after Slice 3):**

| Lane | Owns | Done when |
| --- | --- | --- |
| N, cleanup | `Features/Analytics/Internal/Rules/**`, the existing `tests/Grimoire.Server.IntegrationTests/Analytics/*RuleTests.cs` and `AnalyticsVectors.cs`, `tests/Fixtures/analytics/{position-keys,dashboard-vectors,event-vectors}.json` (read-only content), and deletion of `scripts/target/analytics-parity/**` | `ElixirDecimal` is `ContextDecimal`; no comment or test cites the old app, its language, or this design; `AnalyticsVectors` no longer names a generator; every rule test passes on the unchanged vector files; no banned term in its paths |
| P, persistence | `Features/Analytics/Internal/Persistence/**` and `tests/Grimoire.Server.IntegrationTests/Analytics/Persistence/**` | Decision 18's shape row passes; its Decision 17 events fire |
| E, entitlement | `Features/Accounts/Internal/Access/AccountAccessDirectory.cs` and `ProductTierGrantCommand.cs` (new), the extracted identity-shape check in `Features/Accounts/Internal/Access/` and its call in `AdministratorPromotionCommand.cs` (no other change to that file), the `hasAnalyticsCapability` member in `Features/Accounts/Internal/Http/AccountTransportModels.cs` and `AccountEndpoints.cs`, `Features/Analytics/Internal/Entitlement/**`, `Internal/Http/Admin/**`, and `tests/Grimoire.Server.IntegrationTests/Analytics/Entitlement/**` | the policy matrix, lookup, update, final-administrator (including two concurrent demotions), self-demotion, session-flag, grant-command (granted, unchanged, not found, identity-shape refusal before any write), and exit-code tests pass, and the existing promotion tests still pass |

The orchestrator wires each lane on merge: registrations in `AnalyticsModule.cs` (the shape step, `OwnedTable` entries, context, probe, routes) and in the Accounts module (directory and grant command), architecture-test updates, and both OpenAPI documents and `schema.ts` after lane E. With lane E it wires the `grant-analytics` mode end to end: `RuntimeMode.cs` (the mode and its `--email` parsing), `Program.cs` (the one-shot dispatch beside `promote-admin`), `Infrastructure/Persistence/Database/DatabaseGuard.cs` (the mode's guard policy), `Infrastructure/Diagnostics/ProcessFailureReporter.cs` (its `1900` failure reasons), and the `RouteFor` map in `Infrastructure/Diagnostics/DiagnosticEvents.cs` (`grant_analytics`), each with its existing tests extended. Because Analytics publishes no contract and code outside a feature never calls its internals, `Program.cs` reaches the command through a typed delegate, `GrantAnalyticsModeCommand` in `RuntimeMode.cs`, which only Analytics registers; the tier grant itself refuses unless the process runs in `grant-analytics` with the write gate open, so no other mode can use it. The `--email` parser is shared with `promote-admin` and takes the command name for its usage messages.

**Slice 5, wave B (after wave A is committed):**

| Lane | Owns | Done when |
| --- | --- | --- |
| C, capture | `Features/Analytics/Internal/{Capture,Jobs}/**`; in `Features/Operations/**`, the `JobKind.RedactPayload` member, the `JobSummary` mapping behind `IJobReader`, and Operations job diagnostics; `tests/Grimoire.Server.IntegrationTests/Analytics/Capture/**` and an Operations redaction test | Decision 18's capture items (1) to (13) pass, item (11) on a test host that registers the subscriber |
| V, events and usage | `Features/Analytics/Internal/{Events,Usage}/**`, `Internal/Http/{Events,Usage}/**`, `tests/Grimoire.Server.IntegrationTests/Analytics/{Events,Usage}/**` | the product-event and usage rows of Decision 18 pass |
| T, dashboard | `Features/Analytics/Internal/Dashboard/**`, `Internal/Http/Dashboard/**`, the date-only member on `Features/Catalog/Contracts/ICatalogDisplayFormatting.cs` and its Catalog implementation, the `CompletedAt` member on `Features/Catalog/Contracts/ICatalogPricingFreshness.cs` and `CatalogPricingFreshnessReader`, `tests/Grimoire.Server.IntegrationTests/Analytics/Dashboard/**`, and the Catalog formatting and pricing-freshness contract tests for the new members | the date-only member matches `DateDisplayProductRule`'s vectors; dashboard contract, IDOR, and freshness tests pass against a seeded history, with the load capture through the frozen interface and, after C merges, the real one |

The orchestrator registers the job kind, events, usage, and dashboard on merge, regenerates the documents and `schema.ts`, and runs the database-backed suites. The capture subscriber registration is the activation commit of task 6.4.

**Slice 6, import (lane I, after lane P is committed and `migrate-decks-and-import` task 7.1 is committed; beside wave B).** Lane I owns the analytics entries of `tools/data-import/tables.json`, the analytics rows of `tools/data-import/README.md`, and the analytics cases in the tool's tests. The orchestrator rehearses (task 6.2) the way `migrate-decks-and-import` task 7.2 does, or inside that rehearsal's session: a fresh `--rehearsal` backup through the tool's source module, `identity` imported and verified into a clean `grimoire-validate`, `cleanup`, the cleaned run restored again with `--destination validate`, then `analytics` imported and verified. A cleaned run can be restored again only into a destination that already holds that run's other groups, so the rehearsal cannot reuse the owner's run. The owner runs the import (task 6.3), and the orchestrator lands the activation commit (task 6.4).

**Slice 7, Vue (after Slice 5's backend lanes are committed).** The orchestrator's foundations commit comes first: `src/shared/session.ts`, the `requiresAnalytics` guard, the `analytics-unavailable` Problem kind and the `account-not-found` classification in `problem.ts`, `src/api/index.ts` exports, and the e2e allowlists and fixtures (`tests/Fixtures/analytics/analytics.data.sql` and its loader in `src/frontend/e2e/support/stack.ts`). The route registration, header link, and `analytics` budget group (one commit, because the budget script refuses a group with no lazy entry), the `productEventsEnabled` switch, the lanes' journeys, and the accessibility-matrix rows land together in the Vue activation commit after task 6.4 (task 7.7). `src/frontend/e2e/accessibility-matrix.e2e.ts` is orchestrator-owned: lanes hand over their rows, and no lane edits it.

| Lane | Owns |
| --- | --- |
| A, dashboard UI | `src/frontend/src/features/analytics/**`, `src/frontend/src/api/analytics.ts` and its test, `src/frontend/e2e/analytics-*.e2e.ts` (committed in task 7.7), and the dashboard's matrix rows handed to the orchestrator |
| H, instrumentation and panel | `src/frontend/src/shared/deviceClass.ts`, `src/frontend/src/api/productEvents.ts`, the emitter calls and the panel in `src/frontend/src/features/collection/**`, the emitter calls in `src/frontend/src/features/catalog/**`, their unit tests; journeys and the panel's matrix rows handed over for task 7.7 |
| M, admin sections | the product-access and usage sections in `src/frontend/src/features/admin/**`, `src/frontend/src/api/productAccess.ts`, `src/frontend/src/api/usage.ts`, their tests and journeys (in its own `src/frontend/e2e/admin-analytics.e2e.ts`), and matrix rows handed to the orchestrator |
| F, performance client | `scripts/perf/analytics/**` |

**Slice 8, evidence and documentation (orchestrator).** The performance run, the recovery rehearsal, `README.md`, `docs/architecture.md`, `docs/development/development.md`, `docs/operations/operations.md`, `stack.mjs verify`, the full gate, and the broad review.

**Slice 9, archive (orchestrator).** The rebase, the naming exemption, the tool deletion if this change is the last import owner (otherwise a record of which change still owns it), the scenario map, and archive with normal sync.

### 21. One-time data import

The owner's backup holds 3 snapshots, 631 positions, and 607 product events. This change owns one group and its map entries in `tools/data-import/tables.json`:

| Group | App tables (foreign-key order) | Parents | Source tables | Missing-parent rows |
| --- | --- | --- | --- | --- |
| `analytics` | `collection_value_snapshots`, `collection_value_snapshot_positions`, `product_events` | `identity` | same names | missing from the source copy: refuse; a user missing from the destination: the shape's `cascade`, dropping that user's snapshots (with their positions) and events, reported |

- **Columns.** Every source column is copied unchanged under its own name; none is dropped. A column the map does not list refuses the run and is fixed forward in the map or the manifest.
- **References.** `collection_value_snapshots.user_id` and `product_events.user_id` reference `identity`'s `users` and declare `cascade`. `collection_value_snapshot_positions.snapshot_id` references a table in the same group. `catalog_print_id` has no foreign key, so a print removed by a catalog refresh since the owner's import needs no adjustment.
- **Shape check.** The `analytics` shape row at version 1 and the identity marker at version 1.
- **Digests.** The tool's standard per-table row count and content digest over the copied columns, in primary-key order. `jsonb` and `numeric` render identically on both sides, because both are the same types.
- **Keys.** UUID primary keys; no sequence to advance.
- **Run.** Every group in one database comes from one backup run, so the owner's analytics rows come from the same instant as their identity, catalog, and collection rows: the cleaned run is restored again (`--destination app`) through `migrate-decks-and-import`'s tool change, which accepts it because `grimoire-app` already holds that run's other groups. The import can share one session with the decks groups. The rehearsal cannot use the owner's run and takes its own (Decision 20, Slice 6).
- **Before activation.** `group_not_empty` refuses a group whose tables hold any row. A collection change after the subscriber is registered, a dashboard load, or an event post writes one, so the activation gate (Decision 20) holds the subscriber, the dashboard route, and the event switch until the import or the owner's explicit skip.
- **Imported or skipped, never pending.** Every group is imported or explicitly skipped by the owner before this change archives. A skip (OD-2) marks the three tables `skipped` in `tables.json`, and tasks 6.4 and 9 then wait on that commit instead of the import.
- **Tool lifetime.** The last import-owning change to archive (of `migrate-decks-and-import`, this change, and `migrate-commander-playtesting`), once the owner has imported or skipped every group, deletes `tools/data-import/`, removes "One-Time Data Import" through a REMOVED delta, and removes or rewrites the tool's other references: the `delivery-and-operability` naming-guard bullet that lists the tool as not scanned and the stack sentence that names it, the tool's scan entry in `scripts/naming/terms.json`, and its case in `scripts/naming/cases.json`. When this change is not last, task 9.2 records that the `analytics` group was imported or skipped and which change still owns the deletion.

## Orchestrator Decisions

Each is decided here with its reason; none needs the owner.

| ID | Decision | Reason |
| --- | --- | --- |
| D-1 | ADDED canonical requirements; MODIFIED console, budget, job-record, Accounts-contract, and database-guard requirements drafted now; archive-time deltas only for closed lists other changes also edit | the synced main spec must hold one rule per behavior, and a closed list that omits Analytics is a defect |
| D-2 | capture inline in the observer subscriber, after commit | the old app captured synchronously, and the baseline keeps the mutation committed when capture fails |
| D-3 | `analytics.snapshot_capture` exists only as a same-day retry | the ingestion handoff asks for analytics-snapshot job kinds; a scheduled or backfill capture would change history density |
| D-4 | per-owner advisory lock with the collection read after the lock | the simplest way to make the last committed capture hold the latest state |
| D-5 | never capture an unavailable collection | an empty snapshot would invent a zero-value day |
| D-6 | binary `COPY` for positions | removes the 4,095-group ceiling |
| D-7 | merge groups that share a key | the key must stay compatible with imported positions, and failing every capture for that owner is worse |
| D-8 | manifest v1 equals the old tables' shape, at step 850; written from the old migrations | nothing needs a new column or index, the import copies every column unchanged, and the import's completeness rule and rehearsal catch drift |
| D-9 | least-privilege grants per table | events are insert-only, and headers are never deleted by the web role |
| D-10 | analytics publishes no contract | no other feature reads analytics data |
| D-11 | new `IAccountAccessDirectory` and `IProductTierGrantCommand` in Accounts | product access needs a lookup by email, the grant must check the Accounts-internal identity shape before writing, and features use only published contracts |
| D-12 | `hasAnalyticsCapability` on the session status | the router and header need it, as `isAdministrator` |
| D-13 | product-access routes in Analytics, calling Accounts | the baseline places entitlement in `analytics-and-operations`, while the access rules stay in `IAccountAccessService` |
| D-14 | console sections through their own routes | sections load independently, and the console response stays as specified |
| D-15 | browser-submitted events with a closed per-event vocabulary | the SPA has no server-side handler moment, and a browser endpoint must refuse invented shapes |
| D-16 | camelCase on every analytics route | no public resource mirrors them |
| D-17 | `POST` for the dashboard and the product-access lookup | a load may write; an email never goes in a URL |
| D-18 | valuation freshness as read-time fields and one caption line, without recapture | owns the handoff without breaking the no-second-capture rule |
| D-19 | `grant-analytics --email <address>` as a one-shot mode with `promote-admin`'s shape and exit codes | one convention for the app's recovery commands; no package script, as `promote-admin` has none |
| D-20 | 250 ms bound per usage source | matches the console's signal-evidence bound |
| D-21 | step order 850 and block 2000–2099 | already reserved and free in the code |
| D-22 | 60 KiB `analytics` budget; admin sections stay in `admin` | the size of the accounts and admin groups; the sections belong to the admin route |
| D-23 | every capture sets `updated_at` | one upsert statement, and `capturedAt` then means the last time prices were applied |
| D-24 | report the dashboard request's own snapshot outcome | one request has one outcome |
| D-25 | usage counts windowed, recent rows all-time | matches the old `operator_usage_summary` |
| D-26 | redact the retry job's payload in Operations views | its arguments and key carry the owner identifier |
| D-27 | behavior tests ported from the old tests, the vector files kept as app-owned expectations, no comparison harness | owner direction 2026-11-23: a behavior reference, not an oracle |
| D-28 | one `analytics` group, parent `identity`, every column copied, destination-missing users cascaded | this change owns the three tables, and the only cross-group reference is to `users` |
| D-29 | the capture subscriber, the Vue route, and the event switch wait for the owner's import or skip; everything else lands early, with `productEventsEnabled` keeping the emitters inert | `group_not_empty` refuses the group once any analytics row exists, and integrating early keeps lanes small |
| D-30 | lanes grouped in waves with per-lane commits | every upstream dependency has landed, so the only ordering left is interface freezes and the activation gate |

## Risks / Trade-offs

- **Collection write latency.** Inline capture reads and rewrites the owner's whole position set after every mutation. The performance run measures it (Decision 18); a miss stops for the owner, whose fallback is to always enqueue the retry job.
- **Waiting on decks' tool change.** Lane I and the owner's import wait for `migrate-decks-and-import` task 7.1. Wave B and the Vue lanes do not; only the activation commits wait. If decks stalls, the owner can skip the `analytics` group explicitly, or this change takes over the tool change with decks' agreement.
- **Browser-submitted events can be forged by their own owner.** They are business evidence about that owner only, and are validated against a closed vocabulary.
- **Decimal drift.** `ContextDecimal` and the committed vectors pin division and rounding.
- **Manifest drift from the owner's data.** The manifest is written from the old migrations, not captured from a database; the tool's completeness rule and the rehearsal catch any column difference before the owner's run.
- **Losing old-behavior detail without a harness.** The old tests and source stay readable at the tag; the vector files keep the most detailed expectations; review checks each ported test against its source.
- **Admin bundle growth.** The two sections join the 60 KiB `admin` group. A miss is a material finding, resolved by trimming or a reviewed budget change in task 9.1.

## Migration Plan

`migrate` creates the three tables (step 850) and grants the web role; no data moves. The owner's rows arrive through the `analytics` import group with the stack down (task 6.3), from the same backup run as the owner's other groups, restored again from its kept dump, before the capture subscriber is registered. Rollback is fix-forward: a disposable database is recreated with `pnpm reset --profile validate`, and `grimoire-app` is never reset without the owner's approval.

## Open Decisions

- **OD-2: import or skip the owner's analytics rows.** The backup holds 3 snapshots, 631 positions, and 607 product events. Skipping loses the dashboard's history before the first capture in the app and the old usage evidence; importing costs one more group in the owner's import session. **Recommended default: import all three tables** (Decision 21). The plan runs on that default; a skip marks the three tables `skipped` in `tables.json` in task 6.1 instead, and tasks 6.2 and 6.3 drop out.

## Repository Owner Decisions

| Date | ID | Decision | Where applied |
| --- | --- | --- | --- |
| 2026-11-21 | OD-1 | drop `users.analytics_access` | carried out by `establish-canonical-app` (identity v1 and the import map); Decision 15 |
| 2026-11-21 | — | fix forward: prefer fix-forward choices over rollback ability or interim compatibility, unless correctness needs them | no rollback windows; step transactions stay atomic for correctness |
| 2026-11-23/24 | — | the old app is deleted and readable at `phoenix-final`; port behavior, fix bugs, list differences; no parity, no adoption, no migration-era naming; one-time import per table group; integrate early and often | Re-scope; Decisions 3, 16, 18, 20, 21 |

## Plan Review Evidence

Rounds 1 to 3 reviewed the plan before the re-scope and keep their original wording. The re-scope review is task 1.6, recorded as Round 4 below them.

### Round 1 (2026-11-21, one independent plan reviewer)

Findings and dispositions, all incorporated in this revision:

| Finding | Severity | Disposition |
| --- | --- | --- |
| The drop path refused every existing database: the upgrade applied only to `adopted` markers, every developer, test, and e2e database is v1 `created`, and first adoption checked against v2 | P1 | fixed: one upgrade rule for every v1 shape, inside the step transaction that verifies, adopts, or re-stamps (Decision 15) |
| Step order 850 collided with playtesting's draft, and the bundle-budget delta omitted the decks and playtest groups | P1 | fixed: analytics keeps 850, playtesting takes 900 (reservation table); the delta is drafted on the union of route groups and the later-archiving child rebases (Decision 1) |
| Lane I omitted the Accounts files that compare marker versions | P2 | fixed: lane I owns `IdentityShapeStep.cs`, `AccountsReadinessCheck.cs`, `AdministratorPromotionCommand.cs`, `TargetMigrationRun.cs`, and the marker store; lane E excludes them |
| Phoenix keeps `updated_at` on an unchanged recapture and reports `captured` on an insert race | P2 | deliberate fix, named with its effects on `capturedAt`, the usage window, and the feed (Decisions 5 and 16) |
| Phoenix's double mount shows "Already current" after capturing | P2 | deliberate fix: the request reports its own outcome (Decisions 8 and 16) |
| `acquisitionContext` missing on create, maintenance, and value-surface events | P2 | fixed: optional on those events; the add flow passes the route's value (Decisions 10 and 14) |
| Usage recent rows were windowed, unlike Phoenix | P2 | fixed: matches Phoenix (Decision 12) |
| Lanes edited files owned by active children | P2 | fixed: lanes gated on the owners' archives; the Catalog date member and worker registrations are handoffs to collection (Decisions 1, 2, and 20) |
| Collection's mutation latency was not rerun with inline capture | P2 | fixed: combined p95 ≤ 600 ms at 1,000 groups (Decision 18) |
| The retry job lacked worker registrations, queue detail, and payload redaction | P2 | fixed (Decision 6; handoffs to collection and ingestion) |
| `format_percent` locale behavior unpinned | P3 | fixed: pinned to Phoenix, locale-independent (Decision 8) |
| The denial-redirect "difference" does not exist | P3 | fixed: row removed; listed as matching Phoenix |
| `grant-analytics` exit `2` on usage differs from Phoenix's `1` | P3 | named in Decision 16 |
| "Every analytics route" was ambiguous about product access and `grant-analytics` | P3 | fixed: policy table (Decision 11) and gate scope (Decision 3) |
| Contract freeze named "task 2.3" in tasks and "Slice 2 commit" in Decision 2 | P3 | fixed: the collection Slice 2 commit (its task 2.5 commit) everywhere |

Also fixed while revising: Decision 3 said the retry handler completes when the analytics gate fails, while Decision 6 said it retries; both now say it fails the attempt and retries.

### Round 2 (2026-11-21, independent rereview)

Findings and dispositions, all incorporated in this revision:

| Finding | Severity | Disposition |
| --- | --- | --- |
| The budget-and-storage delta forbade the playtest handle in Session Storage and allowed only `grimoire:theme`, against the settled `grimoire:playtest` decision | P2 | fixed: the delta carries playtesting's storage sentences and scenario word for word, and task 7.1 keeps the storage clause exactly as synced (Decision 1) |
| The `RedactPayload` and date-only formatting handoffs were mirrored into approved and active plans after plan review, with no review there | P2 | fixed: this child owns both additions and the worker registration check, each landed in its own lane after the owner archives (Decisions 1, 2, and 20; tasks 4.1 to 4.4); task 1.4 edits no other child plan |
| The OD-1 drop takes `ACCESS EXCLUSIVE` on `users` and a verify run may overlap a serving process | P3 | fixed: 5-second `lock_timeout` with the `identity-upgrade-lock-timeout` refusal and event 2004 (Decision 15; identity spec scenario) |

### Round 3 (2026-11-21, independent rereview)

The same lane rechecked the Round 2 fixes and closed all seven. It found two P3s, both incorporated: the 2000–2009 event row now numbers every event (shape step 2000 and 2005–2007, identity 2001–2004), and the `RedactPayload` readers are the Operations `JobSummary` mapping behind `IJobReader` and Operations' own diagnostics, so lane C changes no Catalog file and one test proves the Catalog console's job views and `jobs list` show `[redacted]`.

Closeout: no further material feedback.

### Round 4 (2026-11-24, independent review of the re-scope)

Findings and dispositions, all incorporated in this revision:

| Finding | Severity | Disposition |
| --- | --- | --- |
| `grant-analytics` must check the identity shape before writing, but that check is Accounts-internal (`IdentityShape`, used inside `AdministratorPromotionCommand`) | material | fixed: a published `IProductTierGrantCommand` in the freeze; lane E implements it in Accounts and moves the shape check into a shared Accounts-internal helper (Decisions 4, 11, and 20) |
| Holding the route and emitters until the import contradicted lanes A and H's finish conditions, and committing them earlier would write `product_events` into `grimoire-app` | material | fixed: `productEventsEnabled` keeps emitters inert; lanes commit components and unit tests; journeys, matrix rows, route registration, and the switch land in the Vue activation commit (Decision 20, task 7.7) |
| The rehearsal could not restore the owner's cleaned run into `grimoire-validate` | material | fixed: the rehearsal takes its own `--rehearsal` backup, imports `identity`, cleans up, restores again, and imports `analytics`, or runs inside decks task 7.2's session (Decision 20, Slice 6; task 6.2) |
| "Deferral" contradicted the program rule that every group is imported or skipped before archive, and the tool-deletion duties were incomplete | material | fixed: deferral removed; OD-2 skip marks the tables `skipped`; the last import owner deletes the tool, removes "One-Time Data Import", and rewrites the naming-guard bullet, the stack sentence, the `terms.json` scan entry, and the `cases.json` case; task 9.2 records the remaining owner otherwise (Decision 21) |
| "Accounts Feature Owns Identity" limits other features to three Accounts contracts | material | fixed: MODIFIED delta drafted now from today's text, adding the access service, the directory, and the grant command |
| Lanes A, H, and M all edited `accessibility-matrix.e2e.ts` | material | fixed: the matrix is orchestrator-owned; lanes hand over rows (Decision 20) |
| "Durable Job Record And Execution" has three closed lists and no other change modifies it; the archive-time reason was wrong | minor | fixed: MODIFIED delta drafted now covering the job population, kind and queue, partition key, and completion inside the business transaction; Decision 1's reason corrected |
| The orchestrator's mode wiring omitted `Program.cs`, `DatabaseGuard.cs`, `ProcessFailureReporter.cs`, and the `RouteFor` map | minor | fixed (Decision 20, Slice 4) |
| "Submit events at their moments" undercounted: a save returns to `/cards` and fires a third entry event | minor | fixed: three `value_surface_engaged` events, each named |
| The identity one-shot scenario omits `grant-analytics` | minor | fixed: MODIFIED "Identity Persistence And Database Guard" adds it to that scenario only |

### Round 5 (2026-11-24, independent rereview)

The same reviewer closed all ten Round 4 findings. It found six minor items, all incorporated: decks task 3.1 has landed (6684d40), so the freeze rebases on it and `DiagnosticEventRegistryTests.cs` joins the shared files; the umbrella note says identity persistence is unchanged and one scenario names `grant-analytics`; Decision 1 names all four MODIFIED requirements drafted now, and the proposal's status names the decks-archive dependency; the panel's "Open analytics" link waits for task 7.7; `productEventsEnabled` is a module-level variable whose test-only setter `src/api/index.ts` does not re-export; and a playtesting cross-change row covers the shared one-shot scenario.

Closeout: no further material feedback.

### Scenario Map

Task 9.3 maps every added and modified requirement and scenario of the five capabilities, every baseline scenario of "Tier-Derived Analytics Entitlement", "Durable Daily Collection Value Snapshots", "Owner-Scoped Snapshot Analytics", and "Durable Product-Usage Evidence", the product-access and usage parts of "Internal administrator opens the operator console", the product-event and analytics-snapshot sources of "Diagnostic source fails", three `identity-and-access` scenarios on the console route, and `public-api` "Enumerate the public REST operations" to passing tests: 161 rows, no gap. Every named test was checked to exist by its exact name and to assert the scenario's outcome, and all of them passed in `pnpm validate`.

Some proofs are indirect, and each is accepted:

- **Load capture failure:** the dashboard tests answer the failure from a capture double. That no partial snapshot exists rests on the capture atomicity tests (`AFaultPartwayThroughLeavesTheSnapshotExactlyAsItWas`).
- **Refused recovery of a retry:** the test calls the job recovery service that the console and the jobs command share. That they turn its not-found into `404` and a not-found command result is proven with other non-catalog kinds.
- **Manual group key:** the scenario's exact example is not a committed vector. The vectors cover each part of it: the `manual` prefix with absent optional fields, and trimming of the name.
- **Representative copy:** the key's input has no copy identifier, so the key cannot change with it. This is proven by the rule vectors, not by a capture that swaps the representative copy.
- **`grant-analytics` against a mismatched marker:** a missing marker is tested on the mode itself. A mismatch follows from the shared marked-writer guard policy, whose mismatch refusal is tested on `promote-admin`.
- **Forged claims on the console route:** proven at the policy handler and on probe routes under the same policies, not on the product-access routes themselves.
- **Shared retry for one owner and day:** the analytics test proves one job with its first arguments after two enqueues. The conflict flag on the second enqueue is the Operations partition rule (`Case06`).
- **Stale attempt number:** proven through recovering re-fires whose claim changes no row (`Case03`, `Case04`). No test fires a plain trigger with a wrong attempt number.
- **Retry of a job that used every attempt:** `Case10` proves the same `max(max_attempts, attempt + 1)` rule at one of one attempts (to 2), not five of five.
- **Lose the capability:** the browser tests stub the dashboard's `403`. The server's `403` after a tier change is `DashboardAccessPostgreSqlTests.ATierChangeAppliesOnTheNextRequest`.
- **First load today in the browser:** the journey's user has no earlier snapshot. The case with yesterday's snapshot is proven by the backend test and the Vitest label case.
- **Only the two new Accounts contracts:** the architecture tests limit Analytics to `Accounts.Contracts`. That the directory and the grant command are the only new ones there follows from that namespace's contents.
- **Bundle budgets:** proven by `src/frontend/scripts/check-bundle-budgets.mjs` in every `pnpm validate` run.
- **One-time import and a copied user's identifier:** the import scenarios are proven on the tool's fakes, plus the real rehearsal and the owner's import recorded in tasks 6.2 and 6.3. A manifest fixture user stands in for a copied one.
- **Live evidence:** the performance run (task 8.1) and the recovery rehearsal (task 8.2) add live proof for a 5,000-group capture, a retry drained on the worker, worker downtime, an ownership refusal, and the grant command's three outcomes. Each row still names a test.

Test files: .NET classes live under `tests/Grimoire.Server.IntegrationTests/` unless marked unit. Analytics: `Analytics/` (`AnalyticsPositionRuleTests`), `Analytics/Capture/` (`AnalyticsSnapshotCapturePostgreSqlTests`, `AnalyticsActivationPostgreSqlTests`, and `AnalyticsSnapshotRetryPostgreSqlTests.cs`, which also holds `AnalyticsCaptureWorkerCompositionTests`), `Analytics/Dashboard/` (`DashboardContractPostgreSqlTests`, `DashboardAccessPostgreSqlTests`, `DashboardRealCapturePostgreSqlTests`, `DashboardSnapshotStatusAndFreshnessPostgreSqlTests`), `Analytics/ProductEvents/ProductEventHttpPostgreSqlTests`, `Analytics/Usage/UsageHttpPostgreSqlTests`, `Analytics/Entitlement/` (`ProductAccessHttpPostgreSqlTests`, `GrantAnalyticsCommandPostgreSqlTests`, `GrantAnalyticsProcessTests`, `EntitlementUngatedPostgreSqlTests`, `SessionCapabilityFlagPostgreSqlTests`), and `Analytics/Persistence/` (`AnalyticsShapePostgreSqlTests`, `AnalyticsStateProbePostgreSqlTests`). Others: `Accounts/` (`AccountsPostgreSqlTests`, `AccountSessionPostgreSqlTests`, `AccountPasswordSettingsPostgreSqlTests`, and `AccountPolicyTests.cs`, which holds `AccountPolicyPostgreSqlTests` and `AccountPolicyClaimTests`), `Catalog/` (`CatalogShapePostgreSqlTests`, `Ingestion/CatalogShapeVersionGatePostgreSqlTests`, `Admin/CatalogAdminHttpPostgreSqlTests`, `Summaries/CatalogConsolePostgreSqlTests`), `Decks/Persistence/DeckShapePostgreSqlTests`, `Diagnostics/` (`DiagnosticEventRegistryTests`, `HealthEndpointTests`), `OpenApi/PublicOpenApiDocumentTests`, `Operations/` (`JobIntentPostgreSqlTests`, `JobRecoveryPostgreSqlTests`, `JobLifecyclePostgreSqlTests`, `CatalogJobKindsPostgreSqlTests`, `JobPayloadRedactionPostgreSqlTests`, `OperationsSchemaPostgreSqlTests`, `SchedulerRolesPostgreSqlTests`), and `Persistence/` (`PersistencePostgreSqlTests`, `DatabaseGuardPostgreSqlTests`, `WebReadinessPostgreSqlTests`, `FeatureContextConnectionPostgreSqlTests`). Unit, under `tests/Grimoire.Server.Tests/`: `ArchitectureBoundaryTests`, `DatabaseGuardContractTests`, `ConnectionSettingTests`, `RuntimeModeParserTests`. Vitest, under `src/frontend/src/`: `features/analytics/AnalyticsDashboardView.test.ts`, `app/analytics.test.ts`, `features/collection/productEvents.test.ts`, `features/admin/adminAnalytics.test.ts`. Playwright, under `src/frontend/e2e/`: `analytics-dashboard.e2e.ts`, `collection-analytics.e2e.ts`, `admin-analytics.e2e.ts`, `accessibility-matrix.e2e.ts` (each matrix row runs in all three color schemes), and the `storageGuard` fixture in `support/fixtures.ts`. Node tests carry their full path.

| Capability | Requirement | Scenario | Proving test |
| --- | --- | --- | --- |
| analytics-and-operations | Snapshot Capture After Collection Changes | Capture after a collection create | `AnalyticsSnapshotCapturePostgreSqlTests.ACreateCapturesTodaysSnapshotFromTheGroupedCollection`; `AnalyticsActivationPostgreSqlTests.EachBrowserCollectionWriteCapturesTheOwnersSnapshot` |
| analytics-and-operations | Snapshot Capture After Collection Changes | Refresh today's snapshot after a later update | `AnalyticsSnapshotCapturePostgreSqlTests.ALaterUpdateRefreshesTheSameHeaderInPlace` |
| analytics-and-operations | Snapshot Capture After Collection Changes | Recapture an unchanged collection | `AnalyticsSnapshotCapturePostgreSqlTests.AnUnchangedRecaptureIsDeduplicatedAndMovesTheUpdateTime` |
| analytics-and-operations | Snapshot Capture After Collection Changes | Serialize concurrent captures of one owner | `AnalyticsSnapshotCapturePostgreSqlTests.TwoConcurrentCapturesOfOneOwnerLeaveTheLaterState`; `AnalyticsSnapshotCapturePostgreSqlTests.CapturesOfTwoOwnersDoNotBlockEachOther` |
| analytics-and-operations | Snapshot Capture After Collection Changes | Fail partway through a capture | `AnalyticsSnapshotCapturePostgreSqlTests.AFaultPartwayThroughLeavesTheSnapshotExactlyAsItWas` (after the header upsert, after the positions, before commit) |
| analytics-and-operations | Snapshot Capture After Collection Changes | Capture while the collection is unavailable | `AnalyticsSnapshotCapturePostgreSqlTests.AReaderAnsweringUnavailableWritesNothing` |
| analytics-and-operations | Snapshot Capture After Collection Changes | Capture a large collection | `AnalyticsSnapshotCapturePostgreSqlTests.FiveThousandGroupsCaptureInOneSnapshot` |
| analytics-and-operations | Snapshot Capture After Collection Changes | Key a manual group | `AnalyticsPositionRuleTests.PositionKeysMatchTheVectors` (cases `absent-optional-fields`, `catalog-print-trimmed-fields`, and the whitespace trims) |
| analytics-and-operations | Snapshot Capture After Collection Changes | Merge two groups that share a key | `AnalyticsSnapshotCapturePostgreSqlTests.TwoGroupsWithOneKeyMergeIntoOnePosition` |
| analytics-and-operations | Snapshot Capture After Collection Changes | Capture an empty collection | `AnalyticsSnapshotCapturePostgreSqlTests.DeletingTheLastCardStoresAZeroHeaderWithNoPositions` |
| analytics-and-operations | Snapshot Capture Retry Job | Retry after a failed capture | `AnalyticsSnapshotCapturePostgreSqlTests.AFailingCaptureKeepsTheMutationAndSharesOneRetryForTheDay`; `AnalyticsSnapshotRetryPostgreSqlTests.ASuccessfulRetryCompletesItsJobOnTheCaptureTransaction` |
| analytics-and-operations | Snapshot Capture Retry Job | Share one retry for repeated failures | `AnalyticsSnapshotCapturePostgreSqlTests.AFailingCaptureKeepsTheMutationAndSharesOneRetryForTheDay` |
| analytics-and-operations | Snapshot Capture Retry Job | Expire a retry on a later date | `AnalyticsSnapshotRetryPostgreSqlTests.ARetryOnTheNextUtcDayCompletesAsExpired` |
| analytics-and-operations | Snapshot Capture Retry Job | Run a retry on the worker | `AnalyticsSnapshotRetryPostgreSqlTests.AWorkerResolvesTheRetryHandlerAndRunsOneRetryEndToEnd`; `AnalyticsCaptureWorkerCompositionTests.AWorkerHostDeclaresTheRetryKindAndResolvesItsWholeCaptureGraph` |
| analytics-and-operations | Snapshot Capture Retry Job | List a retry job without its owner | `AnalyticsSnapshotCapturePostgreSqlTests.RetryListingsShowARedactedPayloadAndNoEventNamesTheOwner` (the jobs command and the console's job reader); `JobPayloadRedactionPostgreSqlTests.TheJobReaderRedactsOnlyARedactedKindsArgumentsAndPartitionKey` |
| analytics-and-operations | Snapshot Capture Retry Job | Refuse administrator recovery of a retry | `AnalyticsSnapshotRetryPostgreSqlTests.AdministratorRecoveryOfARetryAnswersNotFound`; `AnalyticsCaptureWorkerCompositionTests.AWorkerHostDeclaresTheRetryKindAndResolvesItsWholeCaptureGraph` (not administrator-recoverable) |
| analytics-and-operations | Analytics Dashboard Contract | Load with no snapshot today | `DashboardContractPostgreSqlTests.ALoadWithoutTodaysSnapshotCapturesItAndComparesWithThePriorDay`; `DashboardRealCapturePostgreSqlTests.TheFirstLoadOfTheDayCapturesThroughTheRealServiceAndTheNextFindsIt` |
| analytics-and-operations | Analytics Dashboard Contract | Display a share in another locale | `DashboardContractPostgreSqlTests.AnEnGbOwnerSeesLocalizedDatesAndCurrencyAndTheSameShareDisplay` |
| analytics-and-operations | Analytics Dashboard Contract | Load with a current snapshot | `DashboardSnapshotStatusAndFreshnessPostgreSqlTests.ALoadWithTodaysSnapshotWritesNothingAndReportsPresent` |
| analytics-and-operations | Analytics Dashboard Contract | Compare against the prior snapshot | `DashboardContractPostgreSqlTests.MovementComparesAgainstTheNewestPriorSnapshot` |
| analytics-and-operations | Analytics Dashboard Contract | Show a single snapshot | `DashboardContractPostgreSqlTests.ASingleSnapshotHasNoComparisonWindow` |
| analytics-and-operations | Analytics Dashboard Contract | Scope the dashboard to the owner | `DashboardAccessPostgreSqlTests.TheDashboardHoldsOnlyTheCallersRows`; `DashboardAccessPostgreSqlTests.AnOwnerNamedInTheRequestIsIgnored` |
| analytics-and-operations | Analytics Dashboard Contract | Load without the capability | `DashboardAccessPostgreSqlTests.ThePolicyMatrixDecidesBeforeTheLoad` |
| analytics-and-operations | Analytics Dashboard Contract | Load while capture fails | `DashboardAccessPostgreSqlTests.AFailedLoadCaptureAnswersUnavailableWithItsState`; `AnalyticsSnapshotCapturePostgreSqlTests.AFaultPartwayThroughLeavesTheSnapshotExactlyAsItWas` |
| analytics-and-operations | Valuation Freshness | Prices refreshed after the snapshot | `DashboardSnapshotStatusAndFreshnessPostgreSqlTests.APricingRefreshAfterTheCaptureIsReportedWithoutCapturing`; `AnalyticsDashboardView.test.ts › adds the valuation-freshness line when prices were refreshed after the capture` |
| analytics-and-operations | Valuation Freshness | Prices unchanged since the snapshot | `DashboardSnapshotStatusAndFreshnessPostgreSqlTests.APricingRefreshAtOrBeforeTheCaptureIsNotReported`; `AnalyticsDashboardView.test.ts › announces loading, then the four overview tiles with today’s snapshot status` (no freshness line) |
| analytics-and-operations | Product Event Recording | Record a pack set selection | `ProductEventHttpPostgreSqlTests.RecordsTheSpecifiedScenarios` |
| analytics-and-operations | Product Event Recording | Record a group-sized creation | `ProductEventHttpPostgreSqlTests.RecordsTheSpecifiedScenarios` |
| analytics-and-operations | Product Event Recording | Record a creation with its acquisition context | `ProductEventHttpPostgreSqlTests.RecordsTheSpecifiedScenarios` |
| analytics-and-operations | Product Event Recording | Refuse a surface the event does not allow | `ProductEventHttpPostgreSqlTests.RefusesEachRuleUnderItsFieldKeyAndStoresNothing` (case `pack_set_selected` on `card_show`) |
| analytics-and-operations | Product Event Recording | Ignore a body-supplied owner | `ProductEventHttpPostgreSqlTests.StoresTheEventUnderTheCallerWhateverTheBodySays` |
| analytics-and-operations | Product Event Recording | Normalize an unknown device class | `ProductEventHttpPostgreSqlTests.RecordsTheSpecifiedScenarios` (device class `watch`) |
| analytics-and-operations | Product Access Administration | Grant premium from the console | `ProductAccessHttpPostgreSqlTests.ATierChangeTakesEffectOnTheNextRequest`; `DashboardAccessPostgreSqlTests.ATierChangeAppliesOnTheNextRequest`; `admin-analytics.e2e.ts › a lookup by email loads the subject, and saving Premium grants the analytics capability` |
| analytics-and-operations | Product Access Administration | Refuse removing the final administrator | `ProductAccessHttpPostgreSqlTests.RemovingTheFinalAdministratorIsRefused` |
| analytics-and-operations | Product Access Administration | Remove one's own administrator status | `ProductAccessHttpPostgreSqlTests.RemovingOnesOwnAdministratorStatusClosesTheConsole` |
| analytics-and-operations | Product Access Administration | Look up an unknown email | `ProductAccessHttpPostgreSqlTests.LookupOfAnUnknownEmailIsNotFoundWithoutEchoingIt` |
| analytics-and-operations | Product Access Administration | Deny a non-administrator | `ProductAccessHttpPostgreSqlTests.PolicyMatrixAdmitsOnlyInternalAdministrators` |
| analytics-and-operations | Product Access Administration | Grant analytics from the command line | `GrantAnalyticsCommandPostgreSqlTests.GrantsPremiumOnceAndThenWritesNothing`; `GrantAnalyticsProcessTests.GrantsAnUnconfirmedUserThenExitsZeroUnchanged` |
| analytics-and-operations | Product Access Administration | Grant analytics for an unknown email | `GrantAnalyticsCommandPostgreSqlTests.UnknownEmailExitsTwoAndChangesNothing`; `GrantAnalyticsProcessTests.UnknownUserChangesNothingAndExitsTwo` |
| analytics-and-operations | Product Access Administration | Run the grant against an unmarked database | `GrantAnalyticsCommandPostgreSqlTests.GuardRefusalExitsOneBeforeAnyWrite`; `GrantAnalyticsProcessTests.RefusedGuardExitsOneWithARedactedFailureAndNoChange`; `DatabaseGuardContractTests.EveryModeHasAnExplicitGuardPolicy` (unit) with `DatabaseGuardPostgreSqlTests.DatabaseRestoredFromAnotherServerIsRefusedUntilRestamped` (mismatch) |
| analytics-and-operations | Usage And Analytics-Snapshot Diagnostics | Show recent usage | `UsageHttpPostgreSqlTests.ShowsRecentUsageFromBothSources` |
| analytics-and-operations | Usage And Analytics-Snapshot Diagnostics | List activity older than the window | `UsageHttpPostgreSqlTests.ListsActivityOlderThanTheWindow` |
| analytics-and-operations | Usage And Analytics-Snapshot Diagnostics | Degrade one source | `UsageHttpPostgreSqlTests.DegradesAFailingSourceAlone`; `adminAnalytics.test.ts › names a failed product-event source as degraded, never zero, and still shows snapshots and retries` |
| analytics-and-operations | Usage And Analytics-Snapshot Diagnostics | Report waiting and abandoned retries | `UsageHttpPostgreSqlTests.ReportsOneWaitingAndOneAbandonedRetry` |
| analytics-and-operations | Operator Console And Recovery | An administrator opens the console | `CatalogAdminHttpPostgreSqlTests.TheConsoleLoadsItsThreeSections` (exactly `refreshHealth`, `cardData`, `pricing`); `CatalogConsolePostgreSqlTests.OpeningTheConsoleDiscardsStaleRefreshJobsAndFailsTheirStartedAudits` |
| analytics-and-operations | Operator Console And Recovery | Signal evidence is slow | `CatalogConsolePostgreSqlTests.SlowSignalEvidenceDegradesOnlyTheEvidence` |
| analytics-and-operations | Operator Console And Recovery | An administrator is demoted while the console is open | `CatalogAdminHttpPostgreSqlTests.ADemotedAdministratorCannotRetryOrCancelFromAnOpenConsole` |
| analytics-and-operations | Operator Console And Recovery | An administrator queues pricing before the catalog is ready | `CatalogAdminHttpPostgreSqlTests.PricingRefreshWaitsForAReadyCatalog` |
| analytics-and-operations | Operator Console And Recovery | An administrator submits an invalid browser import | `CatalogAdminHttpPostgreSqlTests.TheBrowserImportFollowsTheAdministratorContract` |
| analytics-and-operations | Operator Console And Recovery | An administrator requests the detail of a non-catalog job | `CatalogAdminHttpPostgreSqlTests.JobsAreReadRetriedAndCancelledByState` (`catalog.signal`, `operations.prune`, missing id) |
| analytics-and-operations | Operator Console And Recovery | An administrator retries or cancels a non-catalog job | `CatalogAdminHttpPostgreSqlTests.JobsAreReadRetriedAndCancelledByState` |
| analytics-and-operations | Operator Console And Recovery | An administrator retries a discarded job that used every attempt | `JobLifecyclePostgreSqlTests.Case10RetryAndCancelRacesFailClosed` (one of one attempts, raised to 2); `CatalogAdminHttpPostgreSqlTests.JobsAreReadRetriedAndCancelledByState` (discarded pricing job retried, actor logged) |
| analytics-and-operations | Operator Console And Recovery | An administrator retries a job waiting on its backoff | `JobLifecyclePostgreSqlTests.Case17RetryReplacesThePendingBackoffTriggerAndRunsOnce` |
| analytics-and-operations | Operator Console And Recovery | A retry and a cancel race | `JobLifecyclePostgreSqlTests.Case10RetryAndCancelRacesFailClosed`; `CatalogAdminHttpPostgreSqlTests.JobsAreReadRetriedAndCancelledByState` (`409` with the current `job`) |
| analytics-and-operations | Durable Job Record And Execution | The caller's transaction rolls back after an enqueue | `JobIntentPostgreSqlTests.Case01ThrowBeforeCommitLeavesNoBusinessRowJobOrTrigger` |
| analytics-and-operations | Durable Job Record And Execution | The process stops between commit and first fire | `JobIntentPostgreSqlTests.Case02StopAfterCommitBeforeFirstFireRunsOnceAfterRestart` |
| analytics-and-operations | Durable Job Record And Execution | A job fires again after its business commit | `JobRecoveryPostgreSqlTests.Case04StopAfterBusinessCommitRefiresAsADuplicate` |
| analytics-and-operations | Durable Job Record And Execution | An attempt runs past its timeout | `JobLifecyclePostgreSqlTests.Case05TimeoutRetriesWithBackoffUntilDiscarded` |
| analytics-and-operations | Durable Job Record And Execution | Fifty enqueues race in one partition | `JobIntentPostgreSqlTests.Case06FiftyParallelEnqueuesInOnePartitionCreateOneJob`; `CatalogJobKindsPostgreSqlTests.FiftyRefreshEnqueuesInTheSnapshotPartitionCreateOneJobWithTheWinnersArguments` |
| analytics-and-operations | Durable Job Record And Execution | Web and worker schedulers both exist | `JobIntentPostgreSqlTests.Case07TwoSchedulersWithOneStartedRunEachTriggerOnceOnTheWorker` |
| analytics-and-operations | Durable Job Record And Execution | A job arrives with an unknown argument version | `CatalogJobKindsPostgreSqlTests.ARefreshJobWithAnUnknownArgumentVersionIsCancelledWithoutAnAudit` |
| analytics-and-operations | Durable Job Record And Execution | A fire carries a stale attempt number | `JobRecoveryPostgreSqlTests.Case03StopAfterClaimIsRecoveredOnceAndRunsOnceMore`; `JobRecoveryPostgreSqlTests.Case04StopAfterBusinessCommitRefiresAsADuplicate` |
| analytics-and-operations | Durable Job Record And Execution | Two snapshot retries for one owner and day | `AnalyticsSnapshotCapturePostgreSqlTests.AFailingCaptureKeepsTheMutationAndSharesOneRetryForTheDay`; `JobIntentPostgreSqlTests.Case06FiftyParallelEnqueuesInOnePartitionCreateOneJob` (conflict flag) |
| delivery-and-operability | Analytics Diagnostics | Log a deduplicated capture | `AnalyticsSnapshotCapturePostgreSqlTests.AnUnchangedRecaptureIsDeduplicatedAndMovesTheUpdateTime`; `AnalyticsSnapshotCapturePostgreSqlTests.RetryListingsShowARedactedPayloadAndNoEventNamesTheOwner`; `DiagnosticEventRegistryTests.AnalyticsEventsCarryOnlyTokensAndNumbers` |
| delivery-and-operability | Analytics Diagnostics | Log a refused product event | `ProductEventHttpPostgreSqlTests.LogsCategoricalFieldsAndFieldKeysOnly` |
| delivery-and-operability | Analytics Diagnostics | Log a product-access update | `ProductAccessHttpPostgreSqlTests.ATierChangeTakesEffectOnTheNextRequest` (event 2051, no email); `ProductAccessHttpPostgreSqlTests.RemovingOnesOwnAdministratorStatusClosesTheConsole` |
| delivery-and-operability | Analytics Diagnostics | Log an analytics shape refusal | `AnalyticsShapePostgreSqlTests.AMismatchedShapeIsRefusedByObjectClassWithoutChanges` (event 2002 with the object class); `DiagnosticEventRegistryTests.AnalyticsEventsReduceHostileValuesToTokens` |
| delivery-and-operability | One-Time Data Import | Back up a stopped source | `tools/data-import/steps.test.mjs › backup of a stopped source copies its volume read-only and dumps from a scratch server on the copy`; `tools/data-import/steps.test.mjs › backup deletes the copy and refuses when the stopped source started or stopped meanwhile`; `tools/data-import/steps.test.mjs › restore-test restores into an unpublished PostgreSQL 16 scratch container and compares counts` |
| delivery-and-operability | One-Time Data Import | Back up a running source | `tools/data-import/steps.test.mjs › backup of a running source counts and dumps one read-only snapshot, sending only allowlisted statements`; `tools/data-import/guard.test.mjs › a running source is reached only by psql over stdin and pg_dump of the snapshot, both read-only` |
| delivery-and-operability | One-Time Data Import | Refuse a destination that is not quiet or not fresh | `tools/data-import/steps.test.mjs › import refuses before copying anything when the destination is not quiet or not fresh`; `tools/data-import/sql.test.mjs › every write session checks role, migration lock, other sessions, and marker before anything else`; `tools/data-import/steps.test.mjs › analytics refuses a source column the map does not list, a source-missing user, a non-empty table, a missing shape, and an unverified identity` |
| delivery-and-operability | One-Time Data Import | Refuse a group before its parents | `tools/data-import/steps.test.mjs › import refuses a group before its parents are verified into the same database, naming the parent`; `tools/data-import/state.test.mjs › a group imports only after every parent group passed verification into the same database, and only once` |
| delivery-and-operability | One-Time Data Import | Refuse an unmapped column or table | `tools/data-import/table-map.test.mjs › a source column that is neither copied nor dropped is refused by name`; `tools/data-import/table-map.test.mjs › a source table with rows that is neither mapped, pending, nor skipped is refused; an empty one is not`; `tools/data-import/table-map.test.mjs › an analytics source column the map does not list is refused by name, as is an analytics column the source lacks` |
| delivery-and-operability | One-Time Data Import | Report rows whose parent is missing | `tools/data-import/steps.test.mjs › import reports source rows with a missing parent by table and refuses before copying`; `tools/data-import/sql.test.mjs › the missing-parent report counts, per reference, source rows whose parent is missing`; `tools/data-import/table-map.test.mjs › missing parents refuse the import for this change's groups, and are reported either way` |
| delivery-and-operability | One-Time Data Import | Discard a group that failed verification | `tools/data-import/steps.test.mjs › discard deletes a group that failed verification so it can be imported again, and refuses one that passed`; `tools/data-import/steps.test.mjs › discard removes child groups imported after the group first, and refuses a child that passed`; `tools/data-import/sql.test.mjs › discard deletes children before parents inside the guarded transaction` |
| delivery-and-operability | One-Time Data Import | Roll back a failed copy | `tools/data-import/steps.test.mjs › a refusal or failure inside the session rolls the group back and records nothing`; `tools/data-import/runner.test.mjs › a failed producer stops the stream before COMMIT is written` |
| delivery-and-operability | One-Time Data Import | Verify an import | `tools/data-import/steps.test.mjs › verify compares counts and row-hash digests once, and records counts and digests only`; `tools/data-import/steps.test.mjs › spot-check reads catalog readiness, and checks that a copied bcrypt hash verifies and is rehashed on sign-in`; `tools/data-import/steps.test.mjs › spot-check checks an account without a password by an emailed-link sign-in the owner makes` |
| delivery-and-operability | One-Time Data Import | Rehearse without touching owner data | `tools/data-import/steps.test.mjs › --rehearsal is accepted only for grimoire-validate and replaces one account's password in the restored copy`; `tools/data-import/steps.test.mjs › a full rehearsal touches the source only through inspect and the read-only copy`; `tools/data-import/steps.test.mjs › import refuses a rehearsal run into grimoire-app, any other destination, pending groups, and a run that was cleaned up` |
| delivery-and-operability | One-Time Data Import | Leave no copy behind | `tools/data-import/steps.test.mjs › cleanup removes only labelled scratch containers and volumes and keeps the dump and reports`; `tools/data-import/guard.test.mjs › removal is limited to scratch objects found by their label, and the destination only gets psql as the migration role` |
| delivery-and-operability | One-Time Data Import | Restore a cleaned run for a later group | `tools/data-import/steps.test.mjs › a cleaned run is restored again from its kept dump, and the later groups import and verify from the new copy`; `tools/data-import/state.test.mjs › a cleaned run is restored again only with --destination, for a database holding this run's groups alone and lacking a group` |
| delivery-and-operability | One-Time Data Import | Refuse to restore a cleaned run again | `tools/data-import/steps.test.mjs › restoring a cleaned run again needs --destination, and each refusal changes nothing`; `tools/data-import/steps.test.mjs › --destination without --rehearsal is only for a cleaned run`; `tools/data-import/state.test.mjs › a cleaned run is restored again only with --destination, for a database holding this run's groups alone and lacking a group` |
| delivery-and-operability | One-Time Data Import | Apply delete actions for parents missing from the destination | `tools/data-import/steps.test.mjs › import drops and nulls rows whose parents are missing from the destination, records their keys, and verify digests the adjusted rows`; `tools/data-import/sql.test.mjs › the decks session applies each declared delete action to the staged rows, drops before nulls, in foreign-key order`; `tools/data-import/steps.test.mjs › analytics drops a user missing from the destination with that user's snapshots, positions, and events, reports their keys, and verify passes`; `tools/data-import/table-map.test.mjs › the adjustment report lists every table of the group with its dropped and nulled counts and keys` |
| delivery-and-operability | One-Time Data Import | Refuse a print-null collision | `tools/data-import/steps.test.mjs › a nulled print that collides with a no-print entry refuses, naming the deck and the constraint, and imports nothing`; `tools/data-import/sql.test.mjs › a unique violation is an adjustment collision only when the adjustment nulled a column in that table` |
| delivery-and-operability | One-Time Data Import | Verify adjusted rows | `tools/data-import/steps.test.mjs › import drops and nulls rows whose parents are missing from the destination, records their keys, and verify digests the adjusted rows`; `tools/data-import/sql.test.mjs › a digest replays a recorded adjustment: dropped keys are left out and nulled columns digest as null`; `tools/data-import/steps.test.mjs › an import whose adjustment report was not read is recorded, and verify refuses it until it is discarded` |
| identity-and-access | Identity Persistence And Database Guard | Create the identity shape on an empty database | `DatabaseGuardPostgreSqlTests.CreateOnAnEmptyDatabaseBuildsTheShapeAndStampsAndRerunVerifiesWithoutChanges` |
| identity-and-access | Identity Persistence And Database Guard | Verify an existing matching shape | `DatabaseGuardPostgreSqlTests.CreateOnAnEmptyDatabaseBuildsTheShapeAndStampsAndRerunVerifiesWithoutChanges` |
| identity-and-access | Identity Persistence And Database Guard | Refuse a drifted or partial shape | `DatabaseGuardPostgreSqlTests.DriftedOrPartialIdentityShapeIsRefusedWithoutChanges`; `WebReadinessPostgreSqlTests.ReachableDatabaseThatFailsTheGuardRefusesStartup` |
| identity-and-access | Identity Persistence And Database Guard | Refuse an unmarked database with relations | `DatabaseGuardPostgreSqlTests.UnmarkedPublicSchemaWithARelationIsRefusedByEveryModeWithoutChanges` |
| identity-and-access | Identity Persistence And Database Guard | Refuse a superuser migration role | `DatabaseGuardPostgreSqlTests.SuperuserMigrationRoleIsRefusedWithoutChanges` |
| identity-and-access | Identity Persistence And Database Guard | Retry an interrupted first run | `DatabaseGuardPostgreSqlTests.InterruptedFirstRunLeavesNoUnmarkedRelation` |
| identity-and-access | Identity Persistence And Database Guard | Run a writing one-shot mode against an unmarked database | `DatabaseGuardPostgreSqlTests.WritingOneShotModeIsRefusedWithoutAMarker` (every writing mode, `grant-analytics` included); `DatabaseGuardPostgreSqlTests.DatabaseRestoredFromAnotherServerIsRefusedUntilRestamped` (mismatch); `GrantAnalyticsCommandPostgreSqlTests.GuardRefusalExitsOneBeforeAnyWrite` |
| identity-and-access | Identity Persistence And Database Guard | Start the web process before the database is ready | `WebReadinessPostgreSqlTests.PendingDatabaseKeepsIdentityClosedAndOpensAfterMigrateWithoutARestart`; `WebReadinessPostgreSqlTests.HeldMigrationLockKeepsTheGateClosedUntilReleased`; `WebReadinessPostgreSqlTests.MissingCredentialStartsNotReadyAndOpensOnceMigrateProvisionsIt`; `HealthEndpointTests.LivenessNeverInvokesPersistence` |
| identity-and-access | Identity Persistence And Database Guard | Start the web process against a failing database | `WebReadinessPostgreSqlTests.ReachableDatabaseThatFailsTheGuardRefusesStartup`; `WebReadinessPostgreSqlTests.RefusalFoundAfterStartupExitsTheWebProcessNonZero`; `AccountsPostgreSqlTests.TamperedCredentialRefusesWebReadiness` |
| identity-and-access | Identity Persistence And Database Guard | Serve a session cookie before the gate opens | `AccountSessionPostgreSqlTests.ValidSessionCookieIsAnonymousAndWritesNothingWhileMigrationsArePending` |
| identity-and-access | Identity Persistence And Database Guard | Open the gate after migration | `WebReadinessPostgreSqlTests.PendingDatabaseKeepsIdentityClosedAndOpensAfterMigrateWithoutARestart` (discovery, JWKS, and an authorization-code flow) |
| identity-and-access | Identity Persistence And Database Guard | Print the identity of an unmarked or restored database | `DatabaseGuardPostgreSqlTests.PreflightPrintsOnlyTheIdentityAndWritesNothing` |
| identity-and-access | Identity Persistence And Database Guard | Re-stamp a restored database | `DatabaseGuardPostgreSqlTests.RestoredCopyIsRefusedUntilRestamped`; `DatabaseGuardPostgreSqlTests.DatabaseRestoredFromAnotherServerIsRefusedUntilRestamped` |
| identity-and-access | Identity Persistence And Database Guard | Re-stamp without a valid basis | `DatabaseGuardPostgreSqlTests.RestampWithoutAMarkerIsRefusedWithoutChanges`; `DatabaseGuardPostgreSqlTests.RestoredCopyIsRefusedUntilRestamped` (`restamp_identity_mismatch`); `DatabaseGuardPostgreSqlTests.RestampIsRefusedWhileAnotherSessionIsConnected` |
| identity-and-access | Identity Persistence And Database Guard | Keep a user's identifier through the data import | `AccountPasswordSettingsPostgreSqlTests.ManifestFixtureUserKeepsItsIdentifierAndProductReferencesAcrossPasswordAndMagicLinkSignIn` |
| modern-dotnet-platform | Analytics Feature And Analytics Tables | Create the analytics tables | `AnalyticsShapePostgreSqlTests.CleanDatabaseGetsTheV1ShapeAndIsStamped`; `AnalyticsShapePostgreSqlTests.TheManifestDeclaresTheCascadesAndNamedIndexes` |
| modern-dotnet-platform | Analytics Feature And Analytics Tables | Verify existing analytics tables | `AnalyticsShapePostgreSqlTests.ASecondRunVerifiesTheShapeAndKeepsEveryRow` |
| modern-dotnet-platform | Analytics Feature And Analytics Tables | Refuse a partial analytics table set | `AnalyticsShapePostgreSqlTests.APartialTableSetIsRefusedWithoutChanges` (case: both snapshot tables dropped) |
| modern-dotnet-platform | Analytics Feature And Analytics Tables | Refuse a mismatched analytics table | `AnalyticsShapePostgreSqlTests.AMismatchedShapeIsRefusedByObjectClassWithoutChanges` (case: the snapshot-and-position-key unique index dropped, object class `index`) |
| modern-dotnet-platform | Analytics Feature And Analytics Tables | Refuse analytics tables the migration role does not own | `AnalyticsShapePostgreSqlTests.ATableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership`; `AnalyticsShapePostgreSqlTests.OwnershipIsCheckedBeforeThePartialSet` |
| modern-dotnet-platform | Analytics Feature And Analytics Tables | Analytics shape not current | `DashboardAccessPostgreSqlTests.AClosedGateAnswersUnavailableWithItsState`; `ProductEventHttpPostgreSqlTests.AnswersUnavailableWhileTheGateIsClosed`; `UsageHttpPostgreSqlTests.AnswersUnavailableWhileTheGateIsClosed`; `AnalyticsSnapshotCapturePostgreSqlTests.AClosedGateSkipsThePostMutationCaptureWithEvent2013`; `EntitlementUngatedPostgreSqlTests.ProductAccessAnswersWhileAnalyticsIsUnavailable`; `AnalyticsStateProbePostgreSqlTests.ApplicationReadinessIsUnchangedWhileAnalyticsIsUnavailable` |
| modern-dotnet-platform | Analytics Feature And Analytics Tables | Grant the web role an analytics privilege it must not hold | `AnalyticsShapePostgreSqlTests.AForbiddenPrivilegeFailsTheFactCheck` (case `DELETE` on `product_events`) |
| modern-dotnet-platform | Analytics Feature And Analytics Tables | Compose the retry handler on the worker | `AnalyticsCaptureWorkerCompositionTests.AWorkerHostDeclaresTheRetryKindAndResolvesItsWholeCaptureGraph`; `AnalyticsCaptureWorkerCompositionTests.TheComposedHostRegistersTheCaptureAndOneSubscriber` |
| modern-dotnet-platform | Analytics Feature And Analytics Tables | Reach other features only through contracts | `ArchitectureBoundaryTests.AnalyticsNeverDependsOnAnotherFeaturesInternals` (unit); `ArchitectureBoundaryTests.NothingDependsOnAnalytics` (unit) |
| modern-dotnet-platform | Accounts Feature Owns Identity | Reference Accounts internals from another feature | `ArchitectureBoundaryTests.ExternalAndCrossFeatureCodeDependsOnlyOnExplicitContracts` (unit); `ArchitectureBoundaryTests.DependencyRulesReportExactlyTheProbeViolations` (unit, names the offending reference) |
| modern-dotnet-platform | Accounts Feature Owns Identity | Read the current user from another feature | `AccountPolicyPostgreSqlTests.PoliciesReadTheAdministratorFlagAndTierFromThePersistedUser`; `DashboardContractPostgreSqlTests.AnEnGbOwnerSeesLocalizedDatesAndCurrencyAndTheSameShareDisplay` (locale); `DashboardAccessPostgreSqlTests.AnOwnerNamedInTheRequestIsIgnored` |
| modern-dotnet-platform | Accounts Feature Owns Identity | Grant a product tier from another feature | `GrantAnalyticsCommandPostgreSqlTests.IdentityShapeRefusalExitsOneBeforeAnyWrite`; `GrantAnalyticsCommandPostgreSqlTests.TheGrantRunsOnlyBehindTheGuardInItsOwnMode`; `ArchitectureBoundaryTests.AnalyticsNeverDependsOnAnotherFeaturesInternals` (unit, case `Accounts`) |
| modern-dotnet-platform | Explicit Persistence Ownership | Boot against a clean database | `PersistencePostgreSqlTests.MigrationCreatesOnlyOwnedObjectsAndIsIdempotent` (the analytics tables among the owned ones); `PersistencePostgreSqlTests.ReadinessReportsReadyAfterMigrationAndRuntimeGrants`; `PersistencePostgreSqlTests.CleanMigratedDatabaseReportsNotReady`; `AnalyticsShapePostgreSqlTests.CleanDatabaseGetsTheV1ShapeAndIsStamped` |
| modern-dotnet-platform | Explicit Persistence Ownership | Create the catalog shape | `CatalogShapePostgreSqlTests.CleanDatabaseGetsTheV1ShapeAndExtensionsAndIsStamped` |
| modern-dotnet-platform | Explicit Persistence Ownership | Refuse catalog tables the migration role does not own | `CatalogShapePostgreSqlTests.ACatalogTableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership` |
| modern-dotnet-platform | Explicit Persistence Ownership | Run Operations migrations before the catalog shape step | `CatalogShapePostgreSqlTests.TheCatalogStepRunsAfterTheOperationsStep`; `CatalogShapePostgreSqlTests.CleanDatabaseGetsTheV1ShapeAndExtensionsAndIsStamped` |
| modern-dotnet-platform | Explicit Persistence Ownership | Refuse a partial or mismatched catalog table set | `CatalogShapePostgreSqlTests.AMismatchedShapeIsRefusedByObjectClassWithoutChanges` (its theory data includes the five-of-six partial set) |
| modern-dotnet-platform | Explicit Persistence Ownership | Verify a current catalog shape without change | `CatalogShapePostgreSqlTests.VerifyOfTheCurrentShapeWritesNothing` |
| modern-dotnet-platform | Explicit Persistence Ownership | Refuse catalog access on a shape version mismatch | `PersistencePostgreSqlTests.ShapeVersionRowGatesTheCatalogUntilMigrateStampsItAgain`; `CatalogShapeVersionGatePostgreSqlTests.SeedAndSnapshotImportsAreRefusedWithoutChangingTheSixTables`; `CatalogShapeVersionGatePostgreSqlTests.APricingRefreshRefusesWithoutWritingTheSixTables` |
| modern-dotnet-platform | Explicit Persistence Ownership | Grant the web role an excess privilege | `CatalogShapePostgreSqlTests.AForbiddenWebPrivilegeFailsTheFactCheck`; `OperationsSchemaPostgreSqlTests.EachForbiddenOperationsPrivilegeTripsTheFactCheck`; `DatabaseGuardPostgreSqlTests.PublicGrantOnAnUnownedPublicTableTripsTheFactCheck`; `AnalyticsShapePostgreSqlTests.AForbiddenPrivilegeFailsTheFactCheck` |
| modern-dotnet-platform | Explicit Persistence Ownership | Prove the web role's catalog and job privileges | `CatalogShapePostgreSqlTests.TheWebRoleHasCatalogDmlAndTemporaryButNoDdl`; `OperationsSchemaPostgreSqlTests.WebRoleHoldsExactlyDmlOnTheJobRecordAndEveryQuartzTable`; `SchedulerRolesPostgreSqlTests.UnstartedWebSchedulesButNeverExecutesAndOneStartedWorkerRunsEachTriggerOnce`; `AnalyticsShapePostgreSqlTests.TheWebRoleHoldsLeastPrivilegeOnTheThreeTables` |
| modern-dotnet-platform | Explicit Persistence Ownership | Use only the application database | `FeatureContextConnectionPostgreSqlTests.EveryFeatureContextResolvesTheModesConnection` (all seven contexts, `AnalyticsDbContext` included, in every platform mode, `grant-analytics` included); `ConnectionSettingTests.TheServerReadsOnlyThePlatformConnectionSettings` and `ConnectionSettingTests.ShippedSettingsNameOnlyThePlatformConnection` (unit); `RuntimeModeParserTests.UnknownPositionalModeFailsClosed` (unit, no `inspect` mode) |
| modern-dotnet-platform | Explicit Persistence Ownership | Run migration steps as the migration role | `FeatureContextConnectionPostgreSqlTests.EveryFeatureContextResolvesTheModesConnection`; `PersistencePostgreSqlTests.MigrationCreatesOnlyOwnedObjectsAndIsIdempotent`; `DeckShapePostgreSqlTests.CleanDatabaseGetsTheV1ShapeAndIsStamped`; `AnalyticsShapePostgreSqlTests.CleanDatabaseGetsTheV1ShapeAndIsStamped` (analytics tables owned by the migration role) |
| vue-frontend-application | Analytics Dashboard Experience | Open the dashboard as a premium user | `analytics-dashboard.e2e.ts › the header link opens the dashboard: tiles, history, movement, and concentration`; `app/analytics.test.ts › shows the header Analytics link only with the analytics capability` |
| vue-frontend-application | Analytics Dashboard Experience | Open the dashboard for the first time today | `AnalyticsDashboardView.test.ts › labels a %s snapshot status “%s”` (case `captured`); `admin-analytics.e2e.ts › a lookup by email loads the subject, and saving Premium grants the analytics capability` ("Captured now") |
| vue-frontend-application | Analytics Dashboard Experience | Open the dashboard as a free user | `analytics-dashboard.e2e.ts › a direct visit goes to the collection with the denial and sends no dashboard request`; `app/analytics.test.ts › sends a signed-in user without the capability to the collection with the denial, and no analytics request` |
| vue-frontend-application | Analytics Dashboard Experience | Lose the capability while signed in | `AnalyticsDashboardView.test.ts › on a 403, rechecks the session and leaves for the collection with the denial announced`; `app/analytics.test.ts › on a reported 403, rechecks the session and leaves for the collection with the denial`; `analytics-dashboard.e2e.ts › a 403 while the cached status still reports the capability leaves for the collection with the denial` |
| vue-frontend-application | Analytics Dashboard Experience | Show a single-snapshot dashboard | `analytics-dashboard.e2e.ts › one snapshot: both movement empty messages, and concentration of the two priced groups`; `accessibility-matrix.e2e.ts › analytics dashboard, single snapshot`; `AnalyticsDashboardView.test.ts › shows both movement empty messages for a single snapshot, with concentration still listed` |
| vue-frontend-application | Analytics Entry And Product Instrumentation Experience | Show the panel to an entitled user | `collection-analytics.e2e.ts › shows the available message and the Open analytics link`; `productEvents.test.ts › tells an entitled user analytics are available, with a link to the dashboard and no lock` |
| vue-frontend-application | Analytics Entry And Product Instrumentation Experience | Show the panel to a free user | `collection-analytics.e2e.ts › shows the locked message and a non-interactive label`; `productEvents.test.ts › tells a free user analytics are locked, without a control or a link to the dashboard` |
| vue-frontend-application | Analytics Entry And Product Instrumentation Experience | Submit events at their moments | `collection-analytics.e2e.ts › entering, sorting, and creating at 700 pixels records each moment as a tablet`; `productEvents.test.ts › records the scenario: entering, sorting, creating at 700 pixels, and returning` |
| vue-frontend-application | Analytics Entry And Product Instrumentation Experience | Survive a failed event submission | `collection-analytics.e2e.ts › a failing events route changes nothing on the page`; `productEvents.test.ts › leaves the page exactly as it is when every submission fails` |
| vue-frontend-application | Administrator Product Access And Usage Experience | Change a tier from the console | `admin-analytics.e2e.ts › a lookup by email loads the subject, and saving Premium grants the analytics capability`; `adminAnalytics.test.ts › saves Premium and Internal admin, and shows the analytics capability` |
| vue-frontend-application | Administrator Product Access And Usage Experience | Close the console after self-demotion | `admin-analytics.e2e.ts › a second administrator who removes their own admin access is told why and sent home`; `adminAnalytics.test.ts › after a self-demotion, announces the closing console, rereads the session, and leaves for home` |
| vue-frontend-application | Administrator Product Access And Usage Experience | Show a degraded usage source | `admin-analytics.e2e.ts › a failed product-event source is named as degraded, not zero, and the snapshot source and retries remain`; `adminAnalytics.test.ts › names a failed product-event source as degraded, never zero, and still shows snapshots and retries`; `accessibility-matrix.e2e.ts › usage, degraded source` |
| vue-frontend-application | Bounded Frontend Payload And Browser Storage | Check release bundle budgets | `src/frontend/scripts/check-bundle-budgets.mjs` (`pnpm budget:check`, run by the frontend `check` script in validate; the `analytics` group is 60 KiB, and it fails on JavaScript outside every budget group) |
| vue-frontend-application | Bounded Frontend Payload And Browser Storage | Inspect browser storage | `support/fixtures.ts › storageGuard` (auto fixture after every Playwright test, the analytics journeys included); `admin-analytics.e2e.ts › a lookup by email loads the subject, and saving Premium grants the analytics capability` (`expectNoClientSecrets`) |
| analytics-and-operations | Tier-Derived Analytics Entitlement (baseline) | Premium user opens personal analytics | `DashboardAccessPostgreSqlTests.ThePolicyMatrixDecidesBeforeTheLoad`; `DashboardAccessPostgreSqlTests.TheDashboardHoldsOnlyTheCallersRows`; `analytics-dashboard.e2e.ts › the header link opens the dashboard: tiles, history, movement, and concentration` |
| analytics-and-operations | Tier-Derived Analytics Entitlement (baseline) | Free user attempts direct analytics access | `DashboardAccessPostgreSqlTests.ThePolicyMatrixDecidesBeforeTheLoad`; `analytics-dashboard.e2e.ts › a direct visit goes to the collection with the denial and sends no dashboard request` |
| analytics-and-operations | Tier-Derived Analytics Entitlement (baseline) | Administrator and analytics entitlement differ | `DashboardAccessPostgreSqlTests.ThePolicyMatrixDecidesBeforeTheLoad` (free administrator `403`, premium non-administrator loads); `ProductAccessHttpPostgreSqlTests.PolicyMatrixAdmitsOnlyInternalAdministrators`; `SessionCapabilityFlagPostgreSqlTests.SessionStatusFollowsThePersistedTierOnEveryRequest` |
| analytics-and-operations | Tier-Derived Analytics Entitlement (baseline) | Operator changes analytics entitlement | `ProductAccessHttpPostgreSqlTests.ATierChangeTakesEffectOnTheNextRequest` (including an unchanged repeat); `GrantAnalyticsCommandPostgreSqlTests.GrantsPremiumOnceAndThenWritesNothing` (normalized email) |
| analytics-and-operations | Tier-Derived Analytics Entitlement (baseline) | Entitlement target or tier is invalid | `ProductAccessHttpPostgreSqlTests.UpdateRefusesInvalidRequestsWithoutAChange`; `ProductAccessHttpPostgreSqlTests.LookupRefusesAnInvalidEmailUnderEmail`; `ProductAccessHttpPostgreSqlTests.LookupOfAnUnknownEmailIsNotFoundWithoutEchoingIt`; `GrantAnalyticsCommandPostgreSqlTests.UnknownEmailExitsTwoAndChangesNothing` |
| analytics-and-operations | Durable Daily Collection Value Snapshots (baseline) | First capture for a user and date succeeds | `AnalyticsSnapshotCapturePostgreSqlTests.ACreateCapturesTodaysSnapshotFromTheGroupedCollection`; `AnalyticsSnapshotCapturePostgreSqlTests.AFaultPartwayThroughLeavesTheSnapshotExactlyAsItWas` |
| analytics-and-operations | Durable Daily Collection Value Snapshots (baseline) | Same-day capture runs again | `AnalyticsSnapshotCapturePostgreSqlTests.ALaterUpdateRefreshesTheSameHeaderInPlace`; `AnalyticsSnapshotCapturePostgreSqlTests.AnUnchangedRecaptureIsDeduplicatedAndMovesTheUpdateTime` |
| analytics-and-operations | Durable Daily Collection Value Snapshots (baseline) | Collection mutation refreshes today's snapshot | `AnalyticsActivationPostgreSqlTests.EachBrowserCollectionWriteCapturesTheOwnersSnapshot` (a free-tier owner: create, update, delete, and a public API create) |
| analytics-and-operations | Durable Daily Collection Value Snapshots (baseline) | Post-mutation snapshot capture fails | `AnalyticsSnapshotCapturePostgreSqlTests.AFailingCaptureKeepsTheMutationAndSharesOneRetryForTheDay`; `AnalyticsSnapshotCapturePostgreSqlTests.ARetryEnqueueFailureIsOnlyLogged` |
| analytics-and-operations | Durable Daily Collection Value Snapshots (baseline) | Analytics load finds no current-day snapshot | `DashboardRealCapturePostgreSqlTests.TheFirstLoadOfTheDayCapturesThroughTheRealServiceAndTheNextFindsIt`; `DashboardAccessPostgreSqlTests.AFailedLoadCaptureAnswersUnavailableWithItsState`; `AnalyticsDashboardView.test.ts › on %s, leaves for the collection with the load-failure message` |
| analytics-and-operations | Durable Daily Collection Value Snapshots (baseline) | Analytics load finds an existing current-day snapshot | `DashboardSnapshotStatusAndFreshnessPostgreSqlTests.ALoadWithTodaysSnapshotWritesNothingAndReportsPresent` |
| analytics-and-operations | Owner-Scoped Snapshot Analytics (baseline) | Two valued snapshots are available | `DashboardContractPostgreSqlTests.ALoadWithoutTodaysSnapshotCapturesItAndComparesWithThePriorDay`; `DashboardContractPostgreSqlTests.TheHistoryIsTheThirtyNewestSnapshotsInChronologicalOrder`; `analytics-dashboard.e2e.ts › the header link opens the dashboard: tiles, history, movement, and concentration` |
| analytics-and-operations | Owner-Scoped Snapshot Analytics (baseline) | Position identity survives representative-copy changes | `AnalyticsPositionRuleTests.PositionKeysMatchTheVectors` (the key from a group equals the key from its identity alone); `DashboardContractPostgreSqlTests.MovementComparesAgainstTheNewestPriorSnapshot` (matching by key) |
| analytics-and-operations | Owner-Scoped Snapshot Analytics (baseline) | History has fewer than two snapshots | `DashboardContractPostgreSqlTests.ASingleSnapshotHasNoComparisonWindow`; `AnalyticsDashboardView.test.ts › shows both movement empty messages for a single snapshot, with concentration still listed` |
| analytics-and-operations | Owner-Scoped Snapshot Analytics (baseline) | Latest snapshot contains unpriced positions | `DashboardContractPostgreSqlTests.AZeroValueDayStaysInTheHistoryAndRanksNothing`; `DashboardContractPostgreSqlTests.MovementComparesAgainstTheNewestPriorSnapshot`; `AnalyticsDashboardView.test.ts › gives an unpriced collection stable empty states and no signed amounts` |
| analytics-and-operations | Owner-Scoped Snapshot Analytics (baseline) | Another user has snapshots | `DashboardAccessPostgreSqlTests.TheDashboardHoldsOnlyTheCallersRows` |
| analytics-and-operations | Durable Product-Usage Evidence (baseline) | Implemented product interaction is recorded | `ProductEventHttpPostgreSqlTests.EveryVocabularyRowIsStoredWithItsNormalizedShape`; `ProductEventHttpPostgreSqlTests.LogsCategoricalFieldsAndFieldKeysOnly` |
| analytics-and-operations | Durable Product-Usage Evidence (baseline) | Unknown product event is submitted | `ProductEventHttpPostgreSqlTests.RefusesEachRuleUnderItsFieldKeyAndStoresNothing` (unknown and miscased event names, event 2041) |
| analytics-and-operations | Durable Product-Usage Evidence (baseline) | Operator requests the current usage projection | `UsageHttpPostgreSqlTests.ShowsRecentUsageFromBothSources` |
| analytics-and-operations | Durable Product-Usage Evidence (baseline) | One usage source fails | `UsageHttpPostgreSqlTests.DegradesAFailingSourceAlone` (event 2060); `adminAnalytics.test.ts › names a failed product-event source as degraded, never zero, and still shows snapshots and retries` |
| analytics-and-operations | Internal-Admin Diagnostics And Recovery (baseline) | Internal administrator opens the operator console (product-access and usage parts) | `adminAnalytics.test.ts › starts empty, looks a user up by email in the body, and shows the subject`; `adminAnalytics.test.ts › shows a loading state, then both sources, the retry counts, and the feed newest first`; `admin-analytics.e2e.ts › the usage section loads on its own read with both sources and the activity feed`; `UsageHttpPostgreSqlTests.ShowsRecentUsageFromBothSources` |
| analytics-and-operations | Internal-Admin Diagnostics And Recovery (baseline) | Diagnostic source fails (product-event and analytics-snapshot sources) | `UsageHttpPostgreSqlTests.DegradesAFailingSourceAlone` (each source); `adminAnalytics.test.ts › names a failed product-event source as degraded, never zero, and still shows snapshots and retries` ("Inspect server logs"); `adminAnalytics.test.ts › names both sources when both fail, with their retry counts unknown`; `adminAnalytics.test.ts › renders the section degraded while analytics is unavailable, and the console still renders` ("Retry the page or inspect the server logs") |
| identity-and-access | Internal Roles And Product Tiers (console route) | Remove the final administrator | `ProductAccessHttpPostgreSqlTests.RemovingTheFinalAdministratorIsRefused` |
| identity-and-access | Server-Side Authorization Policies (console route) | Deny an administrator or premium feature | `ProductAccessHttpPostgreSqlTests.PolicyMatrixAdmitsOnlyInternalAdministrators`; `DashboardAccessPostgreSqlTests.ThePolicyMatrixDecidesBeforeTheLoad`; `AccountPolicyPostgreSqlTests.PoliciesReadTheAdministratorFlagAndTierFromThePersistedUser` (forged headers and cookies); `AccountPolicyClaimTests.ClaimsNeverGrantOrDenyWhatThePersistedUserDecides` (forged claims) |
| identity-and-access | Server-Side Authorization Policies (console route) | Demote two administrators concurrently | `ProductAccessHttpPostgreSqlTests.ConcurrentDemotionsOfTheLastTwoAdministratorsLeaveOne` |
| public-api | Bounded Public REST Surface (unchanged; the public document lists no analytics operation) | Enumerate the public REST operations | `PublicOpenApiDocumentTests.DocumentsAreSeparate`; `PublicOpenApiDocumentTests.DocumentHasNoBrowserProtocolOrDocumentationRoute`; `PublicOpenApiDocumentTests.ServedDocumentIsTheCommittedFile` |
