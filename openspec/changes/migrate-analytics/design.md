## Context

`migrate-analytics` is umbrella child 5.4 (`openspec/changes/modernize-grimoire-platform/`, Decision 2, the "persisted `analytics_access`" and "admin/analytics recovery Mix tasks" compatibility rows, and task 5.4). It builds on the archived `bootstrap-dotnet-platform`, `establish-dotnet-identity`, and `migrate-catalog-read-api` children, and on two active children: `migrate-catalog-ingestion-operations` (the Operations job seam and the `/admin` console) and `migrate-collection` (the `cards` table and its published contracts). This is a draft. Its apply is gated as Decision 2 describes.

**What exists today (2026-11-21):**

- **Target features:** `Accounts`, `Catalog`, and `Operations`, with `Collection` and `Decks` planned. There is no `Analytics` feature, no analytics table mapping, and no `/analytics` or `/app-api/analytics/**` route.
- **Accounts:**
  - `ICurrentUserAccessor.GetRequired()` returns `CurrentUser(UserId, IsAdministrator, ProductTier, Locale)`, read from the persisted user on every request.
  - `AccountsPolicies.AnalyticsCapability` (`ProductCapability:analytics`) is registered and requires the `premium` tier of the persisted user. `AccountsPolicies.InternalAdministrator` reads administrator status the same way.
  - `IAccountAccessService.UpdateAsync(userId, AccountAccessChange(IsAdministrator?, ProductTier?))` takes the administrators advisory lock, refuses a change that would remove the final administrator (`FinalAdministrator`), refuses an unknown tier (`UnknownProductTier`), and reports `Updated`, `Unchanged`, or `UserNotFound`. It has no browser caller yet. There is no published lookup by email.
  - `public.users` is adopted through `LegacyIdentityShape.v1.json`. `analytics_access` stays in that shape, unmapped, "and `migrate-analytics` owns its removal" (archived identity design). `LegacyIdentityShapeDdl.CreateSql` creates it, so every developer, test, and e2e target database today is at identity v1 with a `created` marker.
  - Four places compare the identity manifest version: `IdentityShapeStep` (`RequireSupportedMarkerVersion`, then `run.StampMarkerAsync`, which writes nothing on a `Verify` run), `AccountsReadinessCheck` (refuses a marker naming another version), `AdministratorPromotionCommand` (refuses the same), and `LegacyIdentityInspectionRunner`, which compares the preserved Phoenix database with the current manifest.
- **Operations** (ingestion Slices 2–3, landed): `grimoire_operations.jobs`, Quartz, `IJobEnqueuer` (enqueue on the caller's `READ COMMITTED` transaction, schedule as its last statement), `IJobHandler<TArgs>` with `JobExecution.CompleteAsync` on the handler's final transaction, `IJobReader` (including `CountAsync(kind, state)`), and `OperationsRegistration.AddJobKind`, where a feature declares its kind, queue, attempts, and whether administrator recovery applies. `jobs.kind` has no check constraint.
- **Ingestion, not yet landed:** Slice 5 adds the `/admin` console (`POST /app-api/admin/operations/console`), the Vue `admin` feature, and the `isAdministrator` session-status flag. Its synced console requirement says product access, usage, and analytics-snapshot diagnostics stay absent "until the analytics capability provides them on the target".
- **Collection, planned** (approved plan, apply after ingestion archives):
  - `ICollectionReader` serves an owner's grouped summaries and aggregates;
  - `ICollectionMutationObserver` is called after commit with the owner id and the mutation kind (`create`, `update`, `delete`), and an observer exception is logged (event 1712) and never undoes the mutation;
  - `ICatalogPricingFreshness` and `ICatalogDisplayFormatting` become published Catalog contracts;
  - the browser JSON casing convention: a browser-only resource with no public counterpart uses camelCase.
- **Persistence and diagnostics:** step orders 300–650 are in use, plus catalog 700, collection 750, and decks 800. Event blocks 1000–1499 and 1900 are in use, 1500–1699 belong to ingestion, 1700–1799 to collection, and 1800–1899 to decks. This child takes step order 850 and block 2000–2099; `migrate-commander-playtesting` takes order 900 and block 2100–2199 (Decision 2's reservation table).
- **Operations:** a queue exists for every queue a declared kind names (`OperationsScheduler` builds one queue job per `kinds.Queues` entry), and each queue runs one job at a time. The worker composes every feature module; only hosted services are gated by mode. `JobSummary` carries `Args` and `UniqueKey`, which ingestion's planned `jobs list` and console job views would print.
- **Frontend:** features may not import one another and compose in `src/app`. API adapters are reached only through `src/api/index.ts`. Lazy groups have gzip budgets in `scripts/check-bundle-budgets.mjs`, and the script fails on JavaScript outside every group.
- **Phoenix reference** (frozen, read only):
  - **Snapshots and dashboard queries:** `src/lib/grimoire/analytics.ex` and `analytics/{snapshot,snapshot_position}.ex`. Capture reads the grouped collection outside any transaction, then upserts the header (`FOR UPDATE`, then insert with `ON CONFLICT`), deletes the old positions, and inserts all new positions in one `insert_all`.
  - **Post-mutation capture:** `Grimoire.Collection.capture_snapshot_after_write/2`, called synchronously after create, update, and delete, ignoring the result.
  - **Product events:** `src/lib/grimoire/instrumentation.ex` and `instrumentation/product_event.ex`, called server-side from `card_live/{index,show,form}.ex` and `catalog_live/{index,show}.ex`. The device class comes from a browser-computed connect parameter (`classifyDevice` in `src/assets/js/app.js`).
  - **Entitlement:** `Grimoire.Accounts` product-tier capabilities (`premium` grants `:analytics`), `GrimoireWeb.UserAuth.require_product_capability/2` and its LiveView hook, and the layout and collection-index links shown only to entitled users.
  - **Dashboard:** `src/lib/grimoire_web/live/analytics_live/index.ex` (route `/analytics` in `live_session :require_authenticated_user`).
  - **Console:** the product-access and usage sections of `src/lib/grimoire_web/live/admin_live/index.ex`.
  - **Recovery:** `src/lib/mix/tasks/users.grant_analytics.ex`.
  - **Schema:** migrations `20260331193000_create_product_events`, `20260401000000_create_collection_value_snapshots`, `20260401001000_add_analytics_access_to_users`, and `20260402083500_add_product_tier_to_users`.
  - **No analytics Oban worker exists.** Snapshot capture is always synchronous.

**Handed-over obligations** (umbrella task 5.4):

- **From `migrate-catalog-read-api`:** own the Phoenix catalog instrumentation events.
- **From `migrate-catalog-ingestion-operations`:**
  - add the product-access controls, usage summaries, and analytics-snapshot diagnostic section to the target `/admin` console;
  - register analytics-snapshot jobs as Operations job kinds;
  - own valuation freshness;
  - prove the product-access and usage parts of the baseline scenario "Internal administrator opens the operator console", and the product-event and analytics-snapshot sources of "Diagnostic source fails".
- **From `migrate-collection`:**
  - capture snapshots through a subscriber on `ICollectionMutationObserver` and read grouped positions through `ICollectionReader`, proving "Collection mutation refreshes today's snapshot" and "Post-mutation snapshot capture fails";
  - add the collection and catalog product events, with their surfaces and attributes as Phoenix records them, where `collection_card_created` `quantity` is the whole group's count;
  - add the collection-index analytics panel behind `AnalyticsCapability`.
- **From the umbrella compatibility table:**
  - the `analytics_access` disposition (Decision 15; the Repository Owner decided OD-1 on 2026-11-21);
  - a tested .NET replacement for `mix users.grant_analytics` before the Mix task is removed.

**Discovery.** One read-only pass on 2026-11-21 covered the umbrella, the four sibling drafts, the main specs, the Phoenix analytics, instrumentation, entitlement, console, and recovery code and migrations, and the current target Accounts and Operations code. Its findings drive the decisions below and were not committed. No database was read.

## Goals / Non-Goals

**Goals:**

- Move snapshot capture, the dashboard, the entitlement, product events, the console's product-access and usage sections, and the grant command onto the target, matching the normative specs and Phoenix's observed behavior, with every intentional difference named.
- Make the three analytics tables target-owned through a creation path and an adoption path.
- Close every handoff above, and settle the `analytics_access` disposition.
- Prove capture ordering and failure isolation, dashboard parity, entitlement and IDOR handling, accessibility, and performance on isolated target data.

**Non-Goals:**

- **A bearer `/api/v1` analytics, event, or product-access API.** Phoenix has none, and adding one needs a separately approved versioned product and API change.
- **A scheduled all-user capture, backfill, or catch-up of missed days.** Phoenix captures only after a mutation or on a dashboard load, and history density is part of the baseline.
- **Billing, plans, self-service upgrades, or new capabilities beyond `analytics`.**
- **New dashboard features:** charts, longer windows, filters, or exports.
- **Push updates** on the dashboard or console. The baseline promises none.
- **The preserved canonical database:** adopting the analytics tables there, and the identity upgrade that its first adoption run performs, belong to `cut-over-and-retire-phoenix`.
- **Rollback windows and interim compatibility.** The Repository Owner prefers fix-forward (2026-11-21). Nothing here keeps an older target revision working against an upgraded database; transactions stay atomic only where correctness needs it.
- **Collection, catalog, or operations behavior.** This child consumes their published contracts unchanged.

## Decisions

### 1. Capabilities, handoffs, and runtime scope

This child modifies the umbrella-assigned `analytics-and-operations`, and also `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability`, and `identity-and-access`:

- **Why `modern-dotnet-platform`:** a new feature owns three adopted tables, a migration step, a shape row, grants, a gate, and cross-feature contracts. That is platform persistence ownership, as it was for Catalog, Operations, Collection, and Decks.
- **Why `vue-frontend-application`:** a new route group and budget, plus experiences added to the collection, catalog, and admin features.
- **Why `delivery-and-operability`:** analytics adds a diagnostic block with its own redaction rules. It goes in one ADDED requirement, as collection and decks did.
- **Why `identity-and-access`:** "Target Adopted Identity Persistence" says an existing adopted shape is verified "and MUST NOT change". Dropping `analytics_access` (OD-1, decided 2026-11-21) needs a versioned upgrade exception there, and the readiness, writer-mode, and adoption rules must say what a version 1 shape means. The delta is drafted against the text `migrate-catalog-ingestion-operations` leaves behind, because that child modifies the same requirement.
- **Why no `public-api` delta:** the bounded public surface stays exactly as it is. A contract test proves "Enumerate the public REST operations" still holds and the public document is byte-identical.
- **Why no `collection-management` or `catalog-management` delta:** the observer, reader, freshness, and formatting contracts are platform contracts that those children publish, and the instrumentation is analytics behavior.
- **The ingestion console requirement stays unmodified.** Its scenario "An administrator opens the target console" describes the console *response*, which still carries no product-access or usage section; this child adds those sections as separate analytics routes that the Vue console renders (Decision 12). Its "until the analytics capability provides them" clause is then satisfied, not contradicted. Task 7.1 rechecks this against the synced text.
- **Closed lists rebase at archive.** Some synced requirements enumerate closed lists that this child extends: the persistence contexts, runtime modes, and web-role privileges of `modern-dotnet-platform` "Explicit Target Persistence and Identity Inspection Ownership", and the budget groups of `vue-frontend-application` "Bounded Frontend Payload And Browser Storage". Collection, decks, and playtesting modify the same requirements, and their archive order relative to this child is not fixed. So:
  - the budget delta is drafted now against the union of every active child's route groups (`admin`, `collection`, `decks`, `playtest`, and `analytics`) and carries playtesting's storage sentences and storage scenario word for word, including the Session Storage entry `grimoire:playtest` (the settled owner decision that playtests survive a reload). Whichever of this child and `migrate-commander-playtesting` (or `migrate-decks-and-import`) archives later rebases its budget delta onto the union of what has synced by then plus its own. At task 7.1 this child keeps exactly the groups already synced plus `analytics`, and keeps the storage sentences and storage scenario exactly as synced; it drops any group, and playtesting's storage wording, whose child has not archived, because that child adds `analytics` when it rebases;
  - the persistence delta is added at task 7.1 from the then-current text, as decks does at its task 8.1;
  - task 7.1 also checks every other synced closed list (modes, shapes, diagnostic blocks, commands) and adds a MODIFIED delta, with a targeted review, wherever one omits Analytics.
- **Scoped to the target:** every target-only requirement is written "on the target application", so the frozen Phoenix reference stays conformant. Baseline analytics requirements stay as written, and the target proves them.

**Umbrella edits (proposed for the orchestrator to apply in the planning commit):**

| Umbrella location | Edit |
| --- | --- |
| Decision 2 child row | capabilities add `modern-dotnet-platform`, `vue-frontend-application`, `delivery-and-operability`, and `identity-and-access`; prerequisites add `migrate-catalog-ingestion-operations` (the Operations job seam and the console) and name the collection task 3.4 commit for capture and the collection archive for the dashboard and this archive |
| Decision 2 dependency DAG | add an edge from ingestion/operations to analytics (job kinds and console) |
| Enduring requirement handoff table | add an `analytics-and-operations` row naming the baseline, ingestion, and this child |
| Compatibility Surface Disposition | the `analytics_access` row records the decided OD-1 text below; the admin/analytics recovery Mix task row records `pnpm target:grant-analytics` |
| Task 5.4 | append the capability list, sequencing, the step-order and block reservations, and the decided OD-1 as a dated note |
| Task 6.2 | append the cutover handoff below |

**Decided OD-1 text for the umbrella** (compatibility row and task 5.4 note): "OD-1 (Repository Owner, 2026-11-21): drop `users.analytics_access`. Identity manifest v2 omits it. The identity shape step upgrades any version 1 shape it meets in the same transaction that verifies or stamps the marker: developer and test databases at their next `migrate`, and the canonical database once, during its first adoption run at cutover, after the fresh restore-tested backup. No rollback window or interim compatibility is kept."

**Handoff out** (the orchestrator mirrors it in umbrella task 6.2 in the planning commit):

| To | Handoff |
| --- | --- |
| `cut-over-and-retire-phoenix` (6.2) | adopt the canonical `collection_value_snapshots`, `collection_value_snapshot_positions`, and `product_events` through this child's analytics shape step, which requires the migration role to own the three tables, or to own or hold `REFERENCES` on `users` when it creates them; expect the first `migrate --adopt-existing-identity` run to upgrade the identity shape from version 1 to 2 inside its adoption transaction, dropping `users.analytics_access` once, which requires the migration role to own `users`, and take the fresh restore-tested backup before that run, because the backup is the only copy of the column afterwards; replace `mix users.grant_analytics` with `pnpm target:grant-analytics` in current docs |

**Additions this child owns in other features' files.** No other plan carries them. Each lands in an analytics lane only after the file's owning child archives, under this child's plan review and implementation review (Decisions 2 and 20):

| File owner until its archive | Addition | Lands in |
| --- | --- | --- |
| `migrate-catalog-ingestion-operations` (Operations) | `bool RedactPayload = false` on the Operations `JobKind` contract; Operations maps `args` and `unique_key` to `[redacted]` where it builds `JobSummary` behind `IJobReader` and in its own job diagnostics, for a kind that sets it, so the `jobs list` output and the console's job views (both Catalog readers of `JobSummary`) show `[redacted]` with no Catalog file change | lane C (task 4.1). Ingestion archives before collection's apply starts (collection task 2.1), so it has archived before Slice 4 |
| `migrate-collection` (the `ICatalogDisplayFormatting` contract it publishes at its task 2.3) | a date-only member, implemented inside Catalog on the existing `DateDisplayProductRule` (Phoenix `Localization.format_date`), with unit tests on that rule's vectors and no other Catalog behavior change | lane T (task 4.3), after the collection archive |
| `migrate-collection` (Collection and Catalog service registrations) | `ICollectionReader` and the Catalog valuation and pricing services it depends on stay registered in every runtime mode that composes feature modules, including `worker`. The worker composition test (Decision 18, capture item 11) proves it; a registration gated to `web` is fixed in its owning module | task 4.4, after the collection archive |

Collection's own performance evidence measures its mutation budgets with no subscriber, as its plan already says. This child reruns them with the subscriber attached (Decision 18), so that needs no collection edit either.

**Sibling fixtures (no sibling plan edit).** No sibling plan names identity v1 or compares `users` after a successful adoption (checked 2026-11-21). Their Phoenix-migrated fixtures model Phoenix, so `users` keeps `analytics_access` there. Once lane I lands, a successful adoption drops that column, so a success-path assertion compares only its own child's tables, as catalog's `DumpCatalogAsync` already does, and reads the marker at version 2. Refusal-path byte-identical dumps are unaffected, because a refused run writes nothing. A sibling suite already in the tree when lane I rebases is an existing suite that lane I must keep passing; if that needs an edit to the sibling's file, lane I's commit waits for that sibling's archive (Decision 2, file ownership).

### 2. Dependencies and sequencing

| Dependency | What analytics needs | How the plan avoids blocking |
| --- | --- | --- |
| Plan approval | an approved plan (OD-1 is already decided) | Slice 2 (pure rules) starts right after approval |
| `migrate-catalog-ingestion-operations` Slice 3 (landed) | `grimoire_platform.target_shape_versions`, the Operations seam, and the step-order mechanism | already satisfied |
| `migrate-catalog-ingestion-operations` Slice 5 commit | the console conventions and the `InternalAdministrator` console routes | Slice 3 lanes P and E start after it; neither edits a file ingestion owns |
| `migrate-catalog-ingestion-operations` archive | ingestion's hand-back of the Accounts session-status transport, the Vue `admin` feature, the Operations `JobKind` contract and job views, and its synced `identity-and-access` text | lane I, the session-status flag (Slice 5 foundations), lane M, and lane C's `RedactPayload` edit start after it. Collection's apply starts only after this archive (collection task 2.1), so this gate costs nothing for Slices 4 and 5 |
| `migrate-collection` Slice 2 commit (its task 2.5 commit, which lands the task 2.3 contracts) | the frozen `ICollectionReader` and `ICollectionMutationObserver` contracts, and the collection representation records with stubs | lane C can compile against them |
| `migrate-collection` task 3.4 commit (Slice 3 integration) | the real reader and observer, the Vue `collection` feature, and the catalog-embedded controls | lane C (capture), the Slice 5 foundations, and lanes A and M start after it |
| `migrate-collection` archive | collection's hand-back of `src/features/collection/**` and the collection-owned parts of `src/features/catalog/**`, the `ICatalogDisplayFormatting` contract and the Collection and Catalog registrations, synced main specs, and its tables on clean and adopted databases | lane T (the dashboard and the date-only member), task 4.4 (the worker composition test), lane N, task 7.1, and the archive wait for it. Task 7.1 waits for this archive anyway, so the later dashboard gate does not move the archive |
| `migrate-decks-and-import` | nothing at run time | shares only closed-list requirements and shared generated files, serialized by the umbrella rule; decks owns step order 800 |
| `migrate-commander-playtesting` | nothing at run time | playtesting takes step order 900 and block 2100–2199; whichever of the two archives later rebases its budget delta onto the union of the synced route groups (Decision 1) |

**Reservations** (orchestrator decision, 2026-11-21):

| Child | Step order | Diagnostic block |
| --- | --- | --- |
| `migrate-collection` | 750 | 1700–1799 |
| `migrate-decks-and-import` | 800 | 1800–1899 |
| `migrate-analytics` | 850 (`AnalyticsShape`) | 2000–2099 |
| `migrate-commander-playtesting` | 900 (`RulesShape`) | 2100–2199 |

**File ownership.** This child gates each lane that edits a file another active child owns on that owner's archive, rather than sharing files mid-flight. After the owner archives, the file belongs to whichever active child next needs it, serialized by the shared-generated-files rule. No giving plan carries text for these edits; Decision 1 lists the additions this child owns.

**Archive order (orchestrator decision, 2026-11-21).** This change archives after `migrate-catalog-ingestion-operations` and `migrate-collection`. Its order relative to `migrate-decks-and-import` does not matter, because task 7.1 rebases every closed list on whatever has synced.

**Shared generated files (umbrella rule).** Both OpenAPI documents, `schema.ts`, `check-bundle-budgets.mjs`, `TargetDiagnosticEvents*.cs`, `PlatformPersistenceContracts.cs`, `TargetRuntimeMode.cs` and the guard policies, the e2e harness and its allowlists, `src/api/problem.ts`, `src/api/index.ts`, `scripts/target/stack.mjs`, `package.json`, and `LegacyIdentityShape*.json` are edited by one active child at a time, and each slice that touches one rebases it first. Within this child the orchestrator alone edits them (Decision 20).

### 3. Analytics shape manifest and adopt-or-create

**Manifest v1.** One exact manifest, `AnalyticsShape.v1.json`, under `Features/Analytics/Internal/Persistence/`, in the identity manifest's format. It describes the three tables exactly as Phoenix's migrations leave them. Task 3.1 captures the exact file from a Phoenix-migrated database:

| Table | Shape |
| --- | --- |
| `collection_value_snapshots` | `id uuid` primary key; `snapshot_date date` not null; `capture_source varchar(255)` not null default `'system'`; `total_value_usd numeric` not null default `0`; `total_copies`, `unique_cards`, `priced_groups`, `missing_finish_groups`, `missing_price_groups` `integer` not null default `0`; `user_id uuid` not null to `users(id)` `ON DELETE CASCADE`; `inserted_at`, `updated_at` `timestamp(0)` not null; unique index on `(user_id, snapshot_date)`, index on `snapshot_date` |
| `collection_value_snapshot_positions` | `id uuid` primary key; `position_key`, `game`, `name`, `finish`, `condition`, `valuation_status` `varchar(255)` not null; `set_code`, `collector_number`, `notes` `varchar(255)` null; `catalog_print_id uuid` null with no foreign key; `copy_count integer` not null; `unit_price_usd`, `estimated_value_usd` `numeric` null; `snapshot_id uuid` not null to `collection_value_snapshots(id)` `ON DELETE CASCADE`; `inserted_at timestamp(0)` not null; index on `snapshot_id`, unique index on `(snapshot_id, position_key)` |
| `product_events` | `id uuid` primary key; `event_name`, `surface` `varchar(255)` not null; `device_class varchar(255)` not null default `'unknown'`; `acquisition_context`, `value_intent` `varchar(255)` null; `metadata jsonb` not null default `'{}'`; `user_id uuid` not null to `users(id)` `ON DELETE CASCADE`; `inserted_at timestamp(0)` not null; indexes on `user_id`, `event_name`, `surface`, `inserted_at`, and `(user_id, inserted_at)` |

The target adds nothing, so the created and adopted shapes are identical and there is no upgrade path. Positions keep no catalog foreign key, as in Phoenix, so a catalog replacement never touches snapshot history. A later shape change ships as manifest v2 with a versioned upgrade step.

**Create or verify.** An `AnalyticsShapeStep` (`ITargetMigrationStep`, order `TargetMigrationStepOrder.AnalyticsShape = 850`, after decks at 800 and before playtesting at 900) runs under the existing advisory lock:

- **Create:** when none of the three tables exists, it creates the v1 shape exactly, whether the database is created or adopted, and stamps the `analytics` row with origin `created`.
- **Verify:** when all three exist, it verifies v1 exactly and stamps origin `adopted`, or keeps the existing row when it already names v1.
- **Refuse:** a partial set refuses with object class `table`. A mismatch refuses with the differing object class (`table`, `column`, `index`, `constraint`, `trigger`, `rule`, `policy`). Either refusal changes nothing.

**Preflight.** When any of the three tables exists, the read-only preflight requires the migration role to own all three. When the step will create them, it requires the migration role to own, or hold `REFERENCES` on, `users`. Either failure refuses with `ownership`. On an Adopt run, every analytics refusal happens in preflight, before identity stamps the marker. Creation is proven against a clean database; verification against a database built by Phoenix's own migrations, run by `mix ecto.migrate` as the non-superuser migration role on a disposable cluster, as ingestion and collection do.

**Gating.** Analytics reads and writes require the target-database marker to match the current server and database, as `AGENTS.md` requires, and the `analytics` row to name v1. Otherwise the three routes that touch analytics tables (dashboard, events, and usage) answer with the analytics-unavailable outcome (Decision 13), the observer subscriber skips capture, and the retry handler fails the attempt so it retries (Decision 6). The product-access routes and `grant-analytics` read and write only `users` through Accounts, so the analytics gate does not apply to them. The gate never holds application readiness. Capture also needs `ICollectionReader` to answer available; when it does not, the capture fails as `collection-unavailable` and writes nothing (Decision 5).

**Grants and facts.** The three tables become `TargetAdoptedTable` registrations. Least privilege follows what the feature writes:

| Table | Web-role privileges |
| --- | --- |
| `collection_value_snapshots` | `SELECT`, `INSERT`, `UPDATE` |
| `collection_value_snapshot_positions` | `SELECT`, `INSERT`, `DELETE` |
| `product_events` | `SELECT`, `INSERT` |

The fact check also forbids, on all three, `TRUNCATE`, `REFERENCES`, `TRIGGER`, and ownership. Deleting a user still removes that user's rows, because the cascades run with the table owner's rights; that matches "remain durable business evidence until explicitly removed with their owning user".

### 4. Feature structure and contracts

`Features/Analytics` has one module, `AnalyticsModule.cs`, and these internal areas:

- **`Internal/Persistence`:** `AnalyticsDbContext` (maps the three tables, excluded from migrations, gate-aware interceptor), the manifest, `AnalyticsShapeStep`, and `AnalyticsLocks`.
- **`Internal/Rules`**, pure and named `*ProductRule`: the position key, capture assembly (header aggregates from summaries), history, movement and concentration selection, Elixir-compatible decimal division and rounding, the event vocabulary and normalization, and the usage merge.
- **`Internal/Capture`:** the capture service and the observer subscriber.
- **`Internal/Jobs`:** the `analytics.snapshot_capture` kind and handler.
- **`Internal/Dashboard`**, **`Internal/Events`**, **`Internal/Usage`**, and **`Internal/Entitlement`:** the read and write services behind each transport, including the `grant-analytics` command.
- **`Internal/Http`:** one endpoint group per area (`Dashboard`, `Events`, `Usage`, `Admin`).

Analytics publishes no contract. Nothing else needs to read analytics data.

**Contracts consumed.** Analytics uses only published contracts:

| Owner | Contract | Use |
| --- | --- | --- |
| Collection | `ICollectionReader` | the owner's grouped summaries and aggregates, read inside the capture lock |
| Collection | `ICollectionMutationObserver` | the post-commit capture subscriber |
| Catalog | `ICatalogPricingFreshness` | valuation freshness on the dashboard |
| Catalog | `ICatalogDisplayFormatting` and `IDisplayLocaleResolver` | currency, date, and date-time display in the resolved locale; the date-only member matching Phoenix's `Localization.format_date` is added by this child's lane T after the collection archive (Decision 1) |
| Accounts | `ICurrentUserAccessor`, `AccountsPolicies`, `IAccountAccessService` | the caller, the policies, and tier and administrator updates |
| Accounts | `IAccountAccessDirectory` (new) | read-only lookup of an account's access |
| Operations | `IJobEnqueuer`, `IJobHandler<TArgs>`, `OperationsRegistration`, `IJobReader` | the retry job and its diagnostic counts |

**New Accounts contract.** `IAccountAccessDirectory` lives in `Features/Accounts/Contracts/AccountAccessDirectory.cs`, implemented inside Accounts over `AccountsDbContext`, no-tracking:

- `FindByEmailAsync(email, ct)` normalizes the email with Accounts' own rules and returns `AccountAccessSubject(UserId, Email, IsAdministrator, ProductTier)` or `null`. It ignores confirmation state, as Phoenix's lookup and grant task do.
- `GetAsync(userId, ct)` returns the same record or `null`.

It never writes and is never exposed on a transport by Accounts. It is a platform contract, not an identity rule, so it lives in this child's `modern-dotnet-platform` requirement.

**Session flag.** Accounts' browser session status gains `hasAnalyticsCapability`, a boolean that is always present, computed from the persisted tier with the same rule the policy uses. It is an additive Accounts transport change, like ingestion's `isAdministrator`. The Vue guard and header use it only to route the user; the server still authorizes every call. Ingestion owns the session-status transport until it archives, so the orchestrator adds the flag, backend and `src/shared/session.ts` together, in the Slice 5 foundations commit (Decision 20).

### 5. Snapshot capture

**Inline after commit, as Phoenix does.** Analytics registers one `ICollectionMutationObserver` subscriber. After a collection create, update, or delete commits, the subscriber captures the owner's current-day snapshot with source `collection_create`, `collection_update`, or `collection_delete`. It runs whatever the owner's tier, and synchronously, so the collection response follows the capture as it does in Phoenix. The dashboard capture (Decision 8) uses source `analytics_page`. `system` stays in the vocabulary for stored rows; the target writes it from no path.

**Capture algorithm:**

1. Resolve the snapshot date as the UTC calendar date of the injected `TimeProvider`.
2. Open one `READ COMMITTED` transaction on `AnalyticsDbContext` and take `pg_advisory_xact_lock(AnalyticsLocks.Namespace, hashtext(@owner::text))`, a two-integer key whose fixed namespace constant differs from the collection owner lock's. Every capture of one owner serializes here, whatever the source.
3. Only after the lock is held, read the owner's grouped summaries through `ICollectionReader`. The reader runs on its own connection and sees committed state, so a capture that acquires the lock later never reads an older collection than one that acquired it earlier.
4. If the reader answers unavailable, roll back, write nothing, and fail as `collection-unavailable`. An unavailable collection is never captured as an empty collection.
5. Compute the header aggregates from those same summaries (Phoenix's `collection_stats_from_summaries`), so the header and positions always describe one read.
6. Upsert the header with `INSERT … ON CONFLICT (user_id, snapshot_date) DO UPDATE SET capture_source, the six aggregates, updated_at … RETURNING id, (xmax = 0) AS inserted`. A new row is `captured`; an existing row is `deduplicated`. The row's `id` and `inserted_at` never change. Every capture sets `updated_at` to the capture time, even when no value changed (a deliberate fix, Decision 16).
7. Delete the snapshot's positions and insert the new set with binary `COPY`, one row per summary, so any collection size fits. A collection with no groups stores a header and no positions.
8. When the capture runs inside a retry job, mark the job completed on this transaction as its last write (Decision 6).
9. Commit.

**Update time and outcome (deliberate fixes).** Phoenix updates an existing header through an Ecto changeset, which issues no `UPDATE` and keeps `updated_at` when nothing changed, and its insert path reports `captured` even when `ON CONFLICT` hit a row another capture inserted first. The target's single upsert is simpler and states what happened:

- `updated_at` always means "the last time a capture applied prices", so `valuation.capturedAt` and `pricesChangedSinceCapture` (Decision 9) are correct even when a recapture after a pricing refresh produced the same values. In Phoenix that case would keep the old time and keep claiming the prices changed.
- The usage window (Decision 12) counts a snapshot whenever a capture ran in the window, and an unchanged recapture moves the snapshot to the top of the activity feed. In Phoenix only a changed recapture does.
- `inserted` from `xmax = 0` reports `captured` only for a new row. With the per-owner lock the race cannot happen between target captures, but the outcome stays truthful if it ever does.

**Position rows.** Each row copies the summary's `game`, `name`, `set_code`, `collector_number`, `catalog_print_id`, `finish`, `condition`, `notes`, `copy_count`, `valuation_status` (`missing_price` when absent, as Phoenix does), `unit_price_usd`, and `estimated_value_usd`, plus the position key (Decision 7) and a new UUIDv4 `id`. Decimals keep the scale the collection valuation produced. Timestamps are truncated to whole seconds in .NET before writing.

**Failure isolation.** Any failure rolls back the whole capture, so a header never exists without its complete position set. The subscriber catches every exception (the collection's 1712 wrapper is the outer backstop), logs the failure with its stage, never claims a refresh, and then enqueues one retry job (Decision 6). The capture runs on the request's cancellation token, bounded to 30 seconds; a cancelled capture is a failure like any other. The enqueue uses its own short-lived transaction, independent of the request token, bounded to five seconds, and its own failure is only logged.

### 6. Snapshot retry job kind

This is how the target meets the ingestion handoff "register analytics-snapshot jobs as Operations job kinds". Phoenix has no analytics job, so the kind adds durability, not a new capture trigger:

| Property | Value |
| --- | --- |
| Kind and queue | `analytics.snapshot_capture` on a new queue `analytics`, which exists because the kind declares it; it runs one retry at a time across all owners, and never waits behind catalog or pricing jobs |
| Arguments (version 1) | `{user_id, snapshot_date, source}` |
| Partition | `unique_key` `{user_id}:{snapshot_date}`, so repeated failures for one owner and day share one incomplete job |
| Attempts | 5, with the Operations backoff |
| Administrator recovery | off: browser and CLI retry and cancel stay limited to catalog and pricing jobs, as the baseline requires |
| Payload redaction | on (`RedactPayload`, which lane C adds to the Operations `JobKind` contract, Decision 1): Operations redacts its `args` and `unique_key` where it maps job rows to `JobSummary` behind `IJobReader` and in its own job diagnostics, so `jobs list` and the console's job views show `[redacted]` with no Catalog file change, so no owner identifier leaves the database through them. Errors the handler records are fixed stage tokens (`lock`, `read`, `collection-unavailable`, `write`, `cancelled`, `analytics-unavailable`), never exception text |
| Producer | only the capture subscriber, after an inline capture fails |

**Worker composition.** The handler runs in the `worker` mode, which composes every feature module. It needs `AnalyticsDbContext`, the capture service, `ICollectionReader` and the Catalog valuation and pricing services behind it, and `TimeProvider`. Analytics registers its own services in every mode. Collection's and Catalog's registrations must not be gated to `web`; task 4.4 fixes any that is, in its owning module, after the collection archive (Decision 1). A worker-host composition test resolves the handler and a capture graph from a host built in `worker` mode, so a web-only registration fails the build, not a retry.

**Handler:**

- If `snapshot_date` is no longer the current UTC date, it completes without capturing and logs `expired`. A retry never rewrites a past day with a later collection.
- If the user no longer exists, it completes without capturing and logs `user-missing`.
- If the analytics gate fails, the attempt fails and retries, because the gate is expected to reopen once `migrate` runs.
- Otherwise it runs the Decision 5 capture with the original source, completing the job on the capture's final transaction.

Pruning removes final job rows after seven days; snapshots are business rows and are never pruned.

### 7. Stable position key

The key is ported exactly from `Grimoire.Analytics.position_key/1`:

1. Build the fields `v1`, the print id (or `manual`), `game`, `name`, `set_code`, `collector_number`, `notes`, `finish`, and `condition`, in that order. An absent value becomes the empty string, and every string value is trimmed with Elixir's `String.trim/1` semantics (Unicode whitespace).
2. Join them with U+0000.
3. Hash the UTF-8 bytes with SHA-256 and write lowercase hex.

Phoenix trims each value twice; trimming is idempotent, so the port trims once. Golden vectors from the Phoenix reference (`tests/Fixtures/analytics/position-keys.json`) cover manual and catalog groups, absent fields, Unicode whitespace, NUL-free text, and non-ASCII names. Because the key ignores the representative copy, "Position identity survives representative-copy changes" holds by construction.

### 8. Dashboard read model

**Load sequence** (`POST /app-api/analytics/dashboard`, Decision 13):

1. If the owner's latest snapshot is not dated today (UTC), capture with source `analytics_page` (Decision 5). A failure answers analytics-unavailable with state `capture-failed` or `collection-unavailable`, and the browser returns to the collection with Phoenix's message.
2. Otherwise the snapshot status is `present`, and nothing is written. There is no second reconciliation capture.
3. Read the history: the owner's 30 most recent snapshots, ordered by `snapshot_date` descending, then `updated_at` and `id` descending, then reversed to chronological order.

**Movers and losers.** These run only when the history holds at least two snapshots; otherwise both lists are empty and the response sets `comparisonWindowReady` to false.

1. `latest` is the newest snapshot. `prior` is the newest snapshot dated before `latest`.
2. Read `latest`'s positions ordered by `estimated_value_usd` descending (nulls first, as PostgreSQL orders them), then `position_key`, and keep only priced positions (`valuation_status` `priced` with an estimate).
3. For each, `previous` is the prior position with the same key when that one is priced, otherwise none; the delta is `current − previous`, or `current` when there is no previous value.
4. Sort stably by delta, then current value, descending for movers and ascending for losers, take 15, keep rows with a prior snapshot and a positive (movers) or negative (losers) delta, and take 5.

As in Phoenix, a position new since the prior snapshot moves by its whole value, and a position that disappeared appears in neither list.

**Concentration.** When `latest` has a positive total, take its priced positions in the same order, compute `share = estimate ÷ latest.total`, sort stably by estimate descending, and take 5. Otherwise the list is empty.

**Decimal semantics.** Division reproduces Elixir `Decimal`'s default context: 28 significant digits, rounding half up. .NET `decimal` division rounds half to even, so a pinned `ElixirDecimal.Divide` rule does it instead. Shares display exactly as Phoenix's `format_percent` does, independent of the display locale: multiply by 100, round half up to one decimal place, write the decimal in normal notation with a `.` separator and one fractional digit, and append `%` (`12.5%`, `10.0%`); an absent share is `0%`. Deltas display with a leading `+` or `-` before the formatted absolute value, and zero shows no sign. Golden vectors from the reference pin all three, including an `en-GB` case that proves the percent ignores the locale.

**Snapshot status.** `snapshotStatus` reports what this one request did: `captured` or `deduplicated` when step 1 captured, otherwise `present`. Phoenix mounts the LiveView twice; the dead render captures and the connected mount then finds today's snapshot, so a Phoenix user nearly always sees "Already current" even on the load that captured. The target sends one request and shows the real outcome, so a first load of the day shows "Captured now" (a deliberate fix, Decision 16).

**Response** (camelCase, Decision 13): `snapshotStatus` (`captured`, `deduplicated`, or `present`), `history`, `latestSnapshot`, `comparisonWindowReady`, `movers`, `losers`, `concentration`, and `valuation` (Decision 9). Rows carry Phoenix's fields with raw decimal strings and `*Display` strings formatted in the resolved display locale. Positions carry no copy identifier.

### 9. Valuation freshness

The ingestion child owns catalog and pricing freshness; this child owns how fresh a *valuation* is. Like the baseline catalog and pricing freshness, it is computed at read time from persisted rows, never from job history:

- `valuation.capturedAt`: the latest snapshot's `updated_at`, the time its prices were last applied.
- `valuation.snapshotDate` and `valuation.isCurrentDay`.
- `valuation.pricing`: the `ICatalogPricingFreshness` answer at read time (`fresh`, `stale`, or `missing`, with `refreshedAt`). It drives Phoenix's pricing caption verbatim.
- `valuation.pricesChangedSinceCapture`: true when a pricing refresh completed after `capturedAt`.

When `pricesChangedSinceCapture` is true, the dashboard adds one line to the latest-value tile: "Prices were refreshed after this snapshot was captured." This is a sanctioned addition (Decision 16). It does not recapture, because the baseline forbids promising a second reconciliation capture. The owner's next collection change refreshes the snapshot.

### 10. Product events

**Who records.** Phoenix records events server-side inside LiveView handlers. On the target, the Vue pages submit them to `POST /app-api/analytics/events` at the same moments (Decision 14). The owner always comes from the current user, never from the body. Because the browser now submits the events, the target validates more strictly than Phoenix; Phoenix's helpers produce exactly these shapes, so every event Phoenix records stays accepted.

**Vocabulary** (wire values are the stored snake_case strings):

| Event | Allowed surfaces | Context | Metadata (wire member → stored key) |
| --- | --- | --- | --- |
| `collection_add_context_selected` | `collection_index`, `catalog_index` | `acquisitionContext` required | `from` → `from`, only `catalog_index`, only on `catalog_index` |
| `pack_set_selected` | `catalog_index` | stored as `pack`, whatever the body says | `setCode` → `set_code`, trimmed and uppercased, 1–32 characters |
| `collection_card_created` | `card_form`, `catalog_show` | `acquisitionContext` optional | `cardId` → `card_id`, `catalogPrintId` → `catalog_print_id` (or null), `quantity` → `quantity` (the whole group's copy count, 1 to 2,147,483,647), `saveMode` → `save_mode` (`save` or `save_and_add_another`, default `save`) |
| `repeat_maintenance_saved` | `card_form` | `acquisitionContext` optional | `cardId`, `catalogPrintId`, `quantity`, as above |
| `value_surface_engaged` | `collection_index`, `card_show` | `valueIntent` required; `acquisitionContext` optional | `sort` → `sort` (`value_desc`) with `highest_value_sort`; `cardId` → `card_id` with `card_detail` |

The optional contexts match Phoenix, whose `track_collection_card_created`, `track_repeat_maintenance_saved`, and `track_value_surface_engaged` all accept an `acquisition_context` option: the card form passes the normalized `acquisition_context` URL parameter on create and edit (`card_live/form.ex`), and the catalog add-print dialog passes the catalog query state's context (`catalog_live/show.ex`). Phoenix's value-surface callers pass none, but the route accepts one, as Phoenix's function does.

**Normalization and validation:**

- `deviceClass` normalizes to `mobile`, `tablet`, `desktop`, or `unknown`; any other value becomes `unknown`.
- `acquisitionContext` normalizes to `single_card`, `pack`, `manual`, or none, and `valueIntent` to `collection_overview`, `highest_value_sort`, `card_detail`, or none. Any other value becomes none, as in Phoenix.
- These fail with `400` validation, naming the field and persisting nothing: an unknown `eventName`, a surface not allowed for the event, a missing required context, or a known metadata member with an invalid value (identifiers must be 36-character hyphenated UUIDs).
- Unknown metadata members are dropped.
- A body over 4 KiB answers `413`.

**After persistence**, one diagnostic event records the event name, surface, device class, acquisition context, and value intent, and nothing else (Decision 17). That event is the target's "non-payload telemetry notification". A rejected event logs its failing field keys only.

**Client delivery** is fire and forget: a failure never blocks or changes the page, and nothing is retried or queued in browser storage.

### 11. Entitlement and product access

**Policy.** The policy per surface, stated once:

| Surface | Policy |
| --- | --- |
| `POST /app-api/analytics/dashboard`, the only route that serves the owner's analytics data | `AnalyticsCapability` |
| `POST /app-api/analytics/events` | `AuthenticatedUser`, because events are recorded for every signed-in user |
| the two product-access routes and `GET /app-api/admin/analytics/usage` | `InternalAdministrator`, never `AnalyticsCapability` |
| `grant-analytics` | no HTTP policy: a one-shot mode behind its writer guard |

`AnalyticsCapability` reads the persisted tier on each request, so a tier change takes effect on the next request. Administrator status never implies the capability, and the capability never implies administrator status.

**Console product access** (session, `InternalAdministrator`, request protection on unsafe methods; camelCase):

- `POST /app-api/admin/product-access/lookup` with `{email}`. It is a POST so the email never appears in a URL. The email is trimmed and lowercased, then must be present, match Phoenix's lookup format (`^[^@,;\s]+@[^@,;\s]+$`, "must have the @ sign and no spaces"), and be at most 160 characters. Otherwise the answer is `400` validation under `email`.
  - A match returns `{userId, email, productTier, capabilities, isAdministrator}`, where `capabilities` is `["analytics"]` for premium and `[]` for free.
  - No match returns `404` Problem Details `urn:grimoire:problem:account-not-found` with no extension member echoing the email.
- `PATCH /app-api/admin/product-access/users/{userId}` with `{productTier, isAdministrator}`, both required, as Phoenix's form submits both. It calls `IAccountAccessService.UpdateAsync`:

  | Outcome | Answer |
  | --- | --- |
  | `Updated` or `Unchanged` | `200` with the subject |
  | `UnknownProductTier` | `400` validation, `productTier: ["is invalid"]` |
  | `FinalAdministrator` | `400` validation, `isAdministrator: ["must leave at least one internal admin in the system"]` |
  | `UserNotFound`, or a malformed id | `404` `account-not-found` |

  When the actor removed their own administrator status, the `200` body also sets `actorAdministratorRemoved: true`.
- Each update logs the actor's and the target's internal identifiers, the resulting tier and administrator status, and the outcome, as Phoenix's log line does, and never an email.

**Recovery command.** `grant-analytics <email>` is a one-shot runtime mode (`pnpm target:grant-analytics <email>`), with a writer guard policy:

- It finds the user through `IAccountAccessDirectory.FindByEmailAsync` and sets `premium` through `IAccountAccessService`.
- It exits `0` on a grant, and also on an already-premium user, which is idempotent and writes nothing. It exits `1` for a blank, malformed, or unknown email, changing nothing, and `2` for a usage error (no email, or more than one argument). Phoenix's `Mix.raise` exits `1` for every failure, including usage; the separate usage code is a named difference (Decision 16).
- It refuses with `marker` before writing when the target-database marker does not name the current identity manifest version, as `promote-admin` does (Decision 15).
- It reports by internal identifier only. It never creates users or changes administrator status.

It replaces `mix users.grant_analytics` (the umbrella's "admin/analytics recovery Mix tasks" row).

### 12. Usage and analytics-snapshot diagnostics

`GET /app-api/admin/analytics/usage` (session, `InternalAdministrator`) returns two independently loaded sources and one merged feed:

As in Phoenix's `operator_usage_summary`, the seven-day window applies to the counts only; each source's eight recent rows are its newest of all time.

- **`productEvents`:** over a seven-day window measured back from now, the event count, distinct users, and the latest `inserted_at`; plus the eight newest events of all time, ordered by `inserted_at` then `id` descending (`eventName`, `surface`, `deviceClass`, `acquisitionContext`, `valueIntent`, and `occurredAt`; no metadata values and no user identity).
- **`analyticsSnapshots`:**
  - the same window over `updated_at`, with the count, distinct users, and latest time, and the eight newest refreshes of all time by `updated_at` then `id` descending (`captureSource`, `snapshotDate`, `uniqueCards`, `pricedGroups`, `missingPriceGroups`, `totalValueUsd`, and `occurredAt`);
  - `captureRetries`, the analytics-snapshot diagnostic section: `waiting` is the count of `analytics.snapshot_capture` jobs in `available`, `scheduled`, or `retryable`, and `abandoned` the count in `discarded`, both read through `IJobReader.CountAsync`.
- **`recentActivity`:** both lists merged newest first, taking 8, as Phoenix's console does.

Each source carries `status` (`ok` or `error`). A source that throws, or does not answer within 250 ms (the console's signal-evidence bound), is `error` with zeroed fields that the view must not show as zero activity, and the other source still returns. When the analytics gate fails, the route answers `503` analytics-unavailable and the console section renders degraded. The Vue console renders these sections and product access beside ingestion's sections, each with its own loading and degraded states (Decision 14).

### 13. Browser transport

| Route | Policy | Success | Failure |
| --- | --- | --- | --- |
| `POST /app-api/analytics/dashboard` | `AnalyticsCapability` + request protection | `200` dashboard (Decision 8) | `403` (no capability); `503` `analytics-unavailable` with `analyticsState` (`absent`, `incompatible`, `collection-unavailable`, `capture-failed`) |
| `POST /app-api/analytics/events` | `AuthenticatedUser` + request protection | `204` | `400` validation; `413`; `503` `analytics-unavailable` |
| `POST /app-api/admin/product-access/lookup` | `InternalAdministrator` + request protection | `200` subject | `400` validation; `404` `account-not-found` |
| `PATCH /app-api/admin/product-access/users/{userId}` | `InternalAdministrator` + request protection | `200` subject | `400` validation; `404` `account-not-found` |
| `GET /app-api/admin/analytics/usage` | `InternalAdministrator` | `200` usage | `503` `analytics-unavailable` |

**Conventions:**

- Every member is camelCase, because no public resource mirrors these routes (the collection child's casing convention). Decimals are strings through the existing converter.
- Request protection means the expected-user `409 principal-changed`, then antiforgery `400`.
- Routes are literal and outrank the `/app-api/{**path}` fallback.
- Bearer tokens are refused on all of them (`401`), through the shared policies.
- The orchestrator regenerates the application OpenAPI document and `schema.ts`. The public document must stay byte-identical.

**Why the dashboard is a POST.** A load may capture a snapshot, and a GET must not write. The admin console uses POST for its stale scan for the same reason.

### 14. Vue application

**`analytics` feature** (lazy, 60 KiB budget): the `/analytics` route with `requiresSession` and `requiresAnalytics` meta.

- **Denial:**
  - An anonymous visitor goes to sign-in with the return path preserved.
  - A signed-in user whose session reports `hasAnalyticsCapability` false is redirected to `/cards` with the announced message "Premium analytics are not enabled for your account yet. Ask an operator to grant analytics access.", and no dashboard request is sent.
  - A `403` from the dashboard invalidates the cached session status and then applies the same redirect.
  - A `503` or an unexpected error redirects to `/cards` with "Premium analytics could not be loaded right now. Please try again from your collection page."
- **Views**, ported with Phoenix's copy verbatim:
  - the four overview tiles: latest value with the pricing caption and the Decision 9 line, snapshot window, pricing coverage, and today's snapshot with its three status labels;
  - the history table, newest first;
  - movers and losers tables, with Phoenix's two empty messages;
  - the concentration table;
  - a "Back to collection" link.

  Tables have captions and header cells, and a delta badge conveys its sign in text, not color alone.
- **Header:** an "Analytics" link only while `hasAnalyticsCapability` is true.

**Collection-index panel** (in the `collection` feature): the "Premium analytics" panel with Phoenix's entitled and locked copy, an "Open analytics" link for entitled users, and a non-interactive "Locked for this account" label otherwise. The panel reads only the session flag.

**Product-event emitters** (Decision 10's vocabulary). `src/shared/deviceClass.ts` ports `classifyDevice`: below 640 CSS pixels is mobile, below 1024 tablet, otherwise desktop, and unknown when no width is available. `src/api/productEvents.ts` posts events and swallows every failure. Emission points mirror Phoenix:

| Page | Moment | Event |
| --- | --- | --- |
| `/cards` | each navigation into the route (not query changes) | `value_surface_engaged` `collection_overview` |
| `/cards` | the sort control selects highest value | `value_surface_engaged` `highest_value_sort`, `sort: value_desc` |
| `/cards` | an add-context tile is chosen | `collection_add_context_selected` on `collection_index` |
| `/cards/:id` | each navigation into the route | `value_surface_engaged` `card_detail` with `cardId` |
| `/cards/new` | a create succeeds | `collection_card_created` on `card_form`, with the response's group copy count as `quantity`, the submitted save mode, and the route's normalized `acquisition_context` when present |
| `/cards/:id/edit` | an update succeeds | `repeat_maintenance_saved` on `card_form`, with the route's normalized `acquisition_context` when present |
| `/catalog/mtg/cards` | the add context changes to a known value | `collection_add_context_selected` on `catalog_index`, `from: catalog_index` |
| `/catalog/mtg/cards` | a pack set is selected | `pack_set_selected` with `setCode` |
| catalog detail add-print dialog | a create succeeds | `collection_card_created` on `catalog_show`, with the catalog URL's normalized `acquisition_context` when present |

The collection add flow already carries `acquisition_context` in the URL (collection's URL-state rules normalize it on `/cards/new` and the catalog routes), so the emitters read the normalized value from the route; no new state is added.

**Admin sections** (in the `admin` feature, inside its 60 KiB budget):

- **Product access:** lookup form, empty state, subject card (tier, capabilities, administrator), and update form with "Product tier" and "Internal admin" selects, with Phoenix's labels and copy. Field errors appear beside their fields and are announced.
  - A self-demotion announces "Updated product access for {email}. Your admin access was removed, so the admin console is closing.", invalidates the session status, and redirects to `/`, ingestion's admin denial destination.
- **Usage:** both source cards with status badges, the degraded copy naming the failed sources, the activity feed with Phoenix's labels, and the capture-retry counts.

Each section loads with its own request and renders its own loading and degraded states. The views receive no push updates.

### 15. `analytics_access` drop (OD-1, decided 2026-11-21)

Phoenix maps `analytics_access` only as a virtual field. The column's last meaningful use was the one-time migration of `true` values to `premium` in `20260402083500_add_product_tier_to_users`. The baseline says no superseded flag overrides the tier. The Repository Owner decided on 2026-11-21 to drop it at cutover, with no rollback window.

**Manifest v2.** `LegacyIdentityShape.v2.json` omits `analytics_access`. `LegacyIdentityShapeDdl.CreateSql` loses its `analytics_access` line, so a created database is born at v2. `LegacyIdentityShape` loads both manifests; `ManifestVersion` names v2, and v1 is kept only as an upgrade source.

**One rule: the identity shape step upgrades every v1 shape it meets,** whatever the run's intent or the marker's origin:

| Intent | Marker | Tables | The step |
| --- | --- | --- | --- |
| Create | none | none | creates v2 and stamps `created` v2 |
| Verify | v2 | match v2 | writes nothing, as today |
| Verify | v1, `created` or `adopted` | match v1 | upgrades, then records v2 in the marker |
| Adopt | none | match v2 | stamps `adopted` v2 |
| Adopt | none | match v1 | upgrades, then stamps `adopted` v2 |
| Restamp | v1 or v2 | match the marker's version | upgrades a v1 shape, then re-stamps with v2 |
| any | any | match neither version, or a version other than the marker's | refuses before any write (object class, or `marker`) |

**Upgrade.** Inside the step's existing transaction on the lock connection:

1. run `SET LOCAL lock_timeout = '5s'`, so the rest of the step transaction waits at most 5 seconds for any lock;
2. log the count of rows where `analytics_access` is true and `product_tier` is `free` (a count only, event 2002);
3. run `ALTER TABLE public.users DROP COLUMN analytics_access`;
4. verify v2 exactly;
5. stamp or update the marker with v2. `TargetMigrationRun.StampMarkerAsync` gains one behavior: on a `Verify` run it updates `manifest_version` when it differs, and still writes nothing otherwise. `Adopt` and `Restamp` already write the version they are given;
6. commit.

**Lock bound.** The drop takes `ACCESS EXCLUSIVE` on `users`. The adoption opt-in already refuses while another session is connected, but a verify or re-stamp run may overlap a web process or worker that is reading `users`, and a queued `ACCESS EXCLUSIVE` request would stall every later reader behind it. When the 5-second bound expires (SQLSTATE `55P03`, `lock_not_available`), the step rolls back and `migrate` refuses with `identity-upgrade-lock-timeout` (event 2004), exits non-zero, and leaves the tables and the marker at v1. The remedy is to stop the target web process and worker and rerun `pnpm target:migrate`; readiness keeps reporting the upgrade as pending until then.

A failure rolls the whole step back, so the tables and the marker stay as they were and migration stops before later steps. The upgrade is not reversible and needs no reverse path: the fresh backup is the only copy of the column (fix-forward).

**Preflight.** When the tables match v1, the read-only preflight requires the migration role to own `users` and refuses with `ownership` before any write, including before an adoption stamp.

**Why upgrade `created` databases instead of requiring `pnpm target:reset`.** The upgrade must exist anyway, for the first adoption of a Phoenix-migrated database, and nothing in it depends on the marker's origin. Applying it to every v1 shape removes an origin branch and a refusal path, keeps developer data, and needs no reset instruction. `pnpm target:reset` stays the generic recovery for any disposable database.

**Other readers of the version** (all in lane I's write scope, Decision 20):

- **`AccountsReadinessCheck`:** a marker naming v1 reads as pending (`identity-upgrade-pending`): the web process and worker start, fail readiness, keep rechecking, and open without a restart once `migrate` upgrades. That is the baseline's "target migrations not applied". Any other unknown version still refuses.
- **`AdministratorPromotionCommand` and `grant-analytics`:** refuse with `marker` before writing while the marker names v1. The remedy is `pnpm target:migrate`.
- **`LegacyIdentityInspectionRunner`:** compares the preserved database with v1 and with v2 and reports the one that matches as `manifestVersion`, so the preserved Phoenix database keeps reporting `matched` at `v1` until cutover. The inventory is counted only when one version matches.

**When the drop happens:**

- **Developer and test target databases:** at their next `migrate`. Testcontainers and e2e databases are created fresh, so they start at v2.
- **The canonical database:** once, during its first `migrate --adopt-existing-identity` run at cutover, after the fresh restore-tested backup (Decision 1 handoff).

**Fixtures.**

- `PostgreSqlFixture.ApplyTargetMigrationsDirectlyAsync` runs `CreateSql`, so it builds v2 with no edit.
- `PhoenixIdentityDatabase.cs` and `tests/Fixtures/catalog/phoenix-migrated.schema.sql` model Phoenix and keep the column. Adoption tests that use them now exercise the upgrade.
- Assertions that pin `v1` on a target-built database (for example `TargetDatabaseGuardPostgreSqlTests`) change to `v2`. The inspection tests against the Phoenix-shaped `LegacyIdentityFixture` keep `v1`.
- Catalog's success-path comparisons already dump only catalog tables, and refusal-path byte-identical dumps are unaffected because a refused run writes nothing.
- No e2e or data fixture inserts `users` rows positionally, so none changes.
- Sibling children's fixtures: Decision 1, "Sibling fixtures".

### 16. Deliberate fixes and sanctioned differences

| Item | Phoenix | Target |
| --- | --- | --- |
| Concurrent captures of one owner | reads the collection outside the transaction, so a slower capture can overwrite a newer one | a per-owner advisory lock, with the collection read after the lock, so the last capture to commit holds the latest state (Decision 5) |
| Large collections | one `insert_all` of every position, which exceeds PostgreSQL's 65,535 bind parameters above 4,095 groups | binary `COPY`, any size |
| Collection unavailable | n/a (one runtime) | capture fails as `collection-unavailable`; an empty snapshot is never written |
| Failed post-mutation capture | logged and dropped | logged, then one retry job for the same UTC day (Decision 6) |
| Snapshot update time | an unchanged recapture issues no `UPDATE`, so `updated_at` keeps the earlier time | every capture sets `updated_at`, so `valuation.capturedAt` is the last time prices were applied, the usage window counts any captured snapshot, and an unchanged recapture moves to the top of the feed (Decision 5) |
| Capture outcome on an insert race | reports `captured` when `ON CONFLICT` updated another capture's row | `captured` only when the row was inserted (`xmax = 0`) |
| Dashboard snapshot status | the dead render captures and the connected mount reports "Already current" | the single request reports its own outcome, so the capturing load shows "Captured now" (Decision 8) |
| Absent print on an event | a `nil` `catalog_print_id` passes through `normalize_metadata_value/1`, which turns the atom into the text `"nil"` | stored as JSON `null`, as the vocabulary table says; the event vectors map Phoenix's `"nil"` to `null` for that member only |
| Event source | server-side LiveView calls | browser submission with a closed per-event vocabulary, required context, and typed metadata; unknown metadata members dropped |
| Load failure | redirect to `/cards` with a flash | the same redirect and message, from a `503` or unexpected error |
| Dashboard capture transport | LiveView mount | `POST`, because a load may write |
| Product-access lookup | LiveView form event | `POST` body, so the email never appears in a URL |
| Self-demotion destination | `/cards` | `/`, ingestion's admin denial destination |
| Valuation freshness | none | `valuation` response member and one caption line (Decision 9) |
| `analytics_access` | stale unmapped column | dropped through identity manifest v2 by the identity step's v1 upgrade (OD-1, decided 2026-11-21; Decision 15) |
| `grant-analytics` usage error | `Mix.raise`, exit `1` | exit `2`, keeping `1` for a blank, malformed, or unknown email |
| Usage source timeout | none; a slow query blocks the console | 250 ms per source, then degraded |
| Diagnostic content | logs include user identifiers and inspected failure reasons | no owner identifiers, emails, card content, amounts, or metadata values, except actor and target identifiers on product-access updates (Decision 17) |

Everything else matches Phoenix, including:

- capture regardless of tier;
- no catch-up of missed days;
- whole-value movement for new positions;
- vanished positions in neither list;
- the 15-row movement query before filtering;
- the `missing_price` default;
- Elixir decimal division;
- the eight-row usage feed, with each source's recent rows the newest of all time and only the counts windowed;
- the locale-independent percent display (`12.5%`, half up, one fractional digit);
- the denial redirect to `/cards` (Phoenix's `signed_in_path` for a signed-in user), with Phoenix's message;
- retry and cancel limited to catalog and pricing jobs.

### 17. Diagnostics

Block 2000–2099, which the orchestrator reserves in `TargetDiagnosticEvents*.cs` in Slice 2:

| Range | Events |
| --- | --- |
| 2000–2009 | shape step: created (2000), verified (2005), refused by object class (2006), ownership refused (2007); identity v1 to v2 upgrade (2001) and its divergent-row count (2002); identity upgrade pending at readiness (2003); identity upgrade refused by `identity-upgrade-lock-timeout` (2004) |
| 2010–2029 | capture: captured, deduplicated, failed (with stage `lock`, `read`, `collection-unavailable`, `write`, or `cancelled`), skipped (analytics unavailable), retry enqueued, retry enqueue failed, retry expired, retry user missing; each with source, outcome, snapshot date, group count, and elapsed time |
| 2030–2039 | dashboard: loaded (with snapshot status and history length), load failed (with stage), capability denied |
| 2040–2049 | product events: recorded (with the categorical fields only), rejected (with field keys), unavailable |
| 2050–2059 | product access: lookup outcome, update outcome (with actor and target internal identifiers, tier, administrator status), denied |
| 2060–2069 | usage: source failed or timed out, with the source name |
| 2070–2079 | `grant-analytics`: granted, unchanged, not found, with the internal identifier when one exists |
| 2080–2099 | reserved |

**Never logged:** emails, card names, set codes, collector numbers, notes, print, card, or owner identifiers (outside the product-access rows above), monetary amounts, event metadata values, request bodies, or connection details.

### 18. Evidence

| Evidence | Pass condition |
| --- | --- |
| Pure rules | the position-key, movement, concentration, division, and formatting golden vectors from `scripts/target/analytics-parity/reference.exs` match exactly |
| Differential parity | `scripts/target/analytics-parity/` runs Phoenix's `Analytics` functions (`reference.exs` through `mix run --no-start`, starting only `Grimoire.Repo`) and the target services on two disposable databases loaded with the same `tests/Fixtures/analytics/parity-fixture.sql`: users, a catalog, collection groups covering every valuation status, and a dated snapshot history. It captures for fixed dates, then compares headers, positions, history, both movement directions at limit 15, and concentration. Identifiers, `inserted_at`, and `updated_at` are normalized. Zero differences outside Decision 16 |
| Capture concurrency and failure injection | Testcontainers PostgreSQL 16 with `FakeTimeProvider` and a test-only fault-point seam: (1) two concurrent captures of one owner after two mutations leave the later state; (2) a fault after the header upsert leaves no header change and no partial positions; (3) a reader answering unavailable writes nothing; (4) a failing capture after a committed mutation keeps the mutation and enqueues one retry job, and a second failure the same day reuses it; (5) a retry on the next UTC day completes as `expired` with no write; (6) a retry for a deleted user completes as `user-missing`; (7) a successful retry completes its job on the capture transaction; (8) 5,000 groups capture through `COPY`; (9) captures of two owners do not block each other; (10) an unchanged recapture reports `deduplicated` and moves `updated_at` forward; (11) a host built in `worker` mode resolves the retry handler and its capture graph, and runs one retry end to end; (12) `jobs list` and the console's job views show `[redacted]` for the retry's `args` and `unique_key`, and no Operations or analytics event carries the owner identifier |
| Entitlement and IDOR | every route's policy matrix (anonymous, free, premium, administrator, free administrator, premium non-administrator, bearer); a tier change takes effect on the next request; dashboard data, history, and positions contain only the caller's rows while another owner has snapshots; events are stored under the caller whatever the body says |
| Product events | every vocabulary row accepted with Phoenix's normalized shape, and every rejection rule refused with its field key and nothing stored |
| Product access and grant command | lookup, update, final-administrator refusal (including two concurrent demotions), self-demotion, unknown tier, missing user, and the command's three exit codes |
| Usage | both sources, one source failing or timing out, the merged feed, the retry counts, and recent rows older than the window still listed while the counts exclude them |
| Shape | create, adopt from a Phoenix-migrated database, partial-set and mismatch refusals, both ownership refusals before the identity stamp, grants and facts with a violation test per forbidden privilege, and gating (dashboard, events, and usage gated; product access and `grant-analytics` not) |
| Identity v2 | every Decision 15 table row: create at v2; upgrade of a `created` v1 database and of an `adopted` v1 database on a verify run; first adoption of a Phoenix-migrated v1 database upgrading inside the adoption transaction; re-stamp of a restored v1 dump; refusal of a v2 marker beside v1 tables and of a v1 marker beside v2 tables; the ownership refusal before any write; rollback when v2 verification fails; `identity-upgrade-lock-timeout` when another session holds a lock on `users` past the 5-second bound, with the tables and marker left at v1; readiness pending on a v1 marker and opening after `migrate` without a restart; `promote-admin` and `grant-analytics` refusing a v1 marker; inspection of the Phoenix-shaped fixture reporting `matched` at `v1`; and every existing identity, guard, and adoption suite passing |
| Performance | at 2 CPUs and 2 GiB: a capture of 5,000 groups at p95 ≤ 1.5 s; a dashboard load with 30 snapshots of 5,000 positions and a present snapshot at p95 ≤ 750 ms; an event post at p95 ≤ 50 ms; and collection's mutation runs rerun with the analytics subscriber attached (below). Phoenix is measured on 4,000 groups, below its parameter limit, for reference. A miss stops for the Repository Owner |
| Browser | accessibility matrix rows in all three color schemes for the dashboard (results, empty history, single snapshot, unpriced only), the denial redirects, the collection panel in both states, and both admin sections (results, empty, degraded, validation); journeys for premium access, free denial, tier change from the console followed by access, event emission (through a request spy), and self-demotion |
| Recovery rehearsal | a scripted run of `grant-analytics`, a forced capture failure followed by its retry draining on the worker, worker downtime leaving retries `available` until restart, and `migrate` refusing an ownership mismatch, each with its documented command |

**Collection mutation latency with inline capture.** Collection's budget (`migrate-collection` design, Decision 13) is p95 ≤ 250 ms at concurrency 1 for a create of one copy, a quantity update on a five-copy group, and a delete, for a synthetic owner with 5,000 copies in 1,000 groups. That run has no subscriber. With the analytics subscriber attached, the capture adds a grouped read of the same 1,000 groups, a header upsert, and a 1,000-row `COPY` to every response. This child reruns the same three mutations on the same owner, client shape, and limits:

- **Combined budget:** p95 ≤ 600 ms for each mutation, with the capture included and committed before the response; every repetition meets it, with zero errors at concurrency 1 and 5.
- **Recorded alongside:** the capture's own elapsed time from event 2010–2029, so a miss shows whether the mutation or the capture grew.
- **A miss** stops for the Repository Owner. The recorded fallback is to have the subscriber always enqueue the retry job instead of capturing inline, which takes the capture off the response path.

### 19. Validation and acceptance gates

| Gate | Pass condition |
| --- | --- |
| Spec | strict validation of this change, every active change, and every main spec; `pnpm run check:openspec`; `--deltas-only` inspection; an archive rehearsal in a throwaway worktree |
| Scenario map | every added or modified requirement and scenario of the capabilities this child changes; every baseline `analytics-and-operations` scenario of "Tier-Derived Analytics Entitlement", "Durable Daily Collection Value Snapshots", "Owner-Scoped Snapshot Analytics", and "Durable Product-Usage Evidence"; the product-access and usage parts of "Internal administrator opens the operator console"; the product-event and analytics-snapshot sources of "Diagnostic source fails"; the `identity-and-access` scenarios "Remove the final administrator", "Deny an administrator or premium feature", and "Demote two administrators concurrently" on the console route; and "Enumerate the public REST operations", each naming a passing test |
| Contract | every route field by field, the Problem types, the casing, the regenerated application document and `schema.ts` without drift, and the public document byte-identical |
| Evidence | Decision 18 |
| Full | `pnpm target:validate` with `stack.mjs verify` updated (the `analytics` shape row on a clean stack, the dashboard route answering `401` anonymously) and external-mode e2e. `mix precommit` is not required, because no Phoenix file may change |
| Review | independent plan review (data and concurrency; contract, entitlement, and security; Vue, browser, and accessibility) and implementation and evidence review per slice, until no material feedback remains |

### 20. Slices, ownership, and concurrency

- **Slice 1, plan approval:** OD-1 is decided (2026-11-21) and recorded in Decision 15; strict validation, the three plan-review lanes, the umbrella edits in Decision 1, and one commit. It may run now.
- **Slice 2, pure rules** (after approval). The orchestrator creates the `Features/Analytics` skeleton (`AnalyticsModule.cs`, the `Contracts` and `Internal` namespaces, and architecture-test registrations), reserves block 2000–2099, freezes the rule input and output records in the lane brief, and spikes `reference.exs`.
  - **Lane R:** `Features/Analytics/Internal/Rules/**`, `tests/Fixtures/analytics/{position-keys,dashboard-vectors,event-vectors}.json`, and their unit tests.
- **Slice 3, persistence, events, and entitlement backend** (lanes P and E after the ingestion Slice 5 commit; lane I after the ingestion archive), in worktrees reset to the Slice 2 commit:

  | Lane | Owns | Lane-local done criteria |
  | --- | --- | --- |
  | P, persistence and events | `Features/Analytics/Internal/{Persistence,Events,Usage}/**`, `Internal/Http/{Events,Usage}/**`, and their tests | shape create, adopt, refusal, and gating tests pass; event and usage tests pass; registers nothing in `AnalyticsModule.cs` |
  | E, entitlement | `Features/Accounts/Contracts/AccountAccessDirectory.cs` and `Features/Accounts/Internal/Access/AccountAccessDirectory.cs` (both new), `Features/Analytics/Internal/Entitlement/**`, `Internal/Http/Admin/**`, and their tests. Not the session-status transport (Slice 5 foundations) and none of lane I's Accounts files | lookup, update, and command tests pass |
  | I, identity v2 | `Infrastructure/Persistence/LegacyIdentity/**` other than registrations, including `LegacyIdentityShape.v2.json`, `LegacyIdentityShapeDdl.cs`, and `LegacyIdentityInspectionRunner.cs`; the Accounts files that compare marker versions: `Features/Accounts/Internal/Persistence/IdentityShapeStep.cs` (`RequireSupportedMarkerVersion` and the `StampMarkerAsync` call), `Features/Accounts/Internal/AccountsReadinessCheck.cs` (the version check at line 57), and `Features/Accounts/Internal/Access/AdministratorPromotionCommand.cs` (`ManifestVersionSql` and its check, lines 24–73); `Infrastructure/Persistence/TargetMigrationRun.cs` (`StampMarkerAsync` on `Verify`) and the marker store in `Infrastructure/Persistence/TargetDatabase/TargetDatabaseMarker.cs`; `tests/Grimoire.Server.IntegrationTests/LegacyIdentity/**`; and the identity-version assertions in `tests/Grimoire.Server.IntegrationTests/Persistence/TargetDatabaseGuardPostgreSqlTests.cs` | every Decision 18 identity v2 case passes, and every existing identity, guard, and adoption suite passes |

  The orchestrator owns `AnalyticsModule.cs`, `PlatformPersistenceContracts.cs` (`AnalyticsShape = 850`), the adopted-table registrations, grants, and facts, `TargetRuntimeMode.cs` and the `grant-analytics` guard policy, `package.json` (`target:grant-analytics`), `TargetDiagnosticEvents*.cs`, both OpenAPI documents and `schema.ts`, and `tests/Fixtures/analytics/analytics.v1.data.sql` and its loader in `e2e/support/stack.ts`.
- **Slice 4, capture and dashboard** (lane C after the collection task 3.4 commit; lane T and the worker composition test after the collection archive):

  | Lane | Owns | Lane-local done criteria |
  | --- | --- | --- |
  | C, capture | `Features/Analytics/Internal/{Capture,Jobs}/**`, the `JobKind.RedactPayload` member, the `JobSummary` mapping behind `IJobReader`, and Operations job diagnostics in `Features/Operations/**` (ingestion has archived; no Catalog file changes), and their tests, including one that the Catalog console's job views and `jobs list` show `[redacted]` | the Decision 18 capture suite passes, items (1) to (10) and (12) |
  | T, dashboard | `Features/Analytics/Internal/Dashboard/**`, `Internal/Http/Dashboard/**`, the date-only member on `ICatalogDisplayFormatting` and its Catalog implementation (collection has archived), and their tests | the date-only member matches `DateDisplayProductRule`'s vectors; dashboard contract and IDOR tests pass against a seeded history |

  The orchestrator integrates lane C first (task 4.2). After the collection archive it runs capture item (11), the worker composition test, fixing any Collection or Catalog registration gated to `web` in its owning module, and integrates lane T (task 4.4).

- **Slice 5, Vue** (the foundations and lanes A and M after the collection task 3.4 commit, by which time ingestion has archived; lane N after the collection archive):

  | Lane | Owns |
  | --- | --- |
  | A, analytics feature | `src/features/analytics/**`, `src/api/analytics.ts`, their Vitest tests, the dashboard journeys, and matrix rows |
  | N, instrumentation and panel | `src/shared/deviceClass.ts`, `src/api/productEvents.ts`, the emitter calls and the panel in `src/features/collection/**`, the emitter calls in `src/features/catalog/**`, and their tests and journeys |
  | M, admin sections | the product-access and usage sections in `src/features/admin/**`, `src/api/productAccess.ts`, `src/api/usage.ts`, their tests, journeys, and matrix rows |

  The orchestrator owns the foundations commit, made before any lane starts: the `hasAnalyticsCapability` member in the Accounts session-status transport and its test, `src/app/**` (the `requiresAnalytics` guard, the header link, and route registration), `src/shared/session.ts`, `src/api/index.ts`, `src/api/problem.ts` (the `analytics-unavailable` kind; `account-not-found` classifies as `not-found`), `check-bundle-budgets.mjs` (the `analytics` group, added with its placeholder lazy route in one commit), and the e2e allowlists and fixtures.
- **Slice 6, evidence and documentation:** the differential, the performance run, the recovery rehearsal, `README.md`, `docs/architecture.md`, `docs/development/target-development.md`, `docs/operations/target-operations.md`, full validation, broad review, and a commit. The orchestrator owns the documentation.
- **Slice 7, archive:** the closed-list rebase (task 7.1), verification against every scenario, the umbrella 5.4 tick, archive with normal sync, and a commit.

The orchestrator integrates each slice's lanes, compares copied files byte for byte, and commits after review. Only the orchestrator runs `pnpm target:*`, Compose, or the parity databases. Never touch the `grimoire` Compose project, `grimoire-db-1`, or `grimoire_postgres-data`. No step in this change reads or writes the preserved database.

## Risks / Trade-offs

- **Collection write latency.** Inline capture reads and rewrites the owner's whole position set after every mutation, as Phoenix does. The performance run measures the capture at 5,000 groups and the combined mutation budget at 1,000 groups (Decision 18). A miss stops for the Repository Owner, whose fallback is moving the subscriber to always enqueue the retry job instead.
- **Dependence on unfinished children.** Capture and the Vue work wait for collection's integration; the dashboard, the worker composition test, lane N, task 7.1, and the archive wait for collection's archive; lane I, the session flag, and lane M wait for ingestion's archive, which comes before collection's apply. Slices 2 and 3 (lanes P and E) do not wait, and the archive-time rebase absorbs any late text change.
- **Browser-submitted events can be forged by their own owner.** They are business evidence about that owner only, carry no other user's data, and are validated against a closed vocabulary.
- **Decimal drift.** .NET `decimal` division rounds differently from Elixir `Decimal`. The pinned division rule and golden vectors catch drift, and the differential compares exact strings.
- **Identity manifest churn.** Every successful adoption across children now drops one column, and every developer database upgrades at its next `migrate`. Lane I proves the existing suites pass, Decision 1 states what sibling assertions expect without editing their plans, and the shared-generated-files rule serializes the manifest edit. An older target revision refuses a v2 marker; with fix-forward, the remedy is the current revision or `pnpm target:reset`.
- **Admin bundle growth.** The two admin sections join the 60 KiB `admin` group. A budget miss is a material finding that the orchestrator resolves by trimming, or by a reviewed budget change in task 7.1.

## Migration Plan

Target-only and fix-forward. `migrate` on an existing developer target database upgrades its identity shape from v1 to v2 (dropping `users.analytics_access` and recording v2 in the marker), creates the three analytics tables (step 850), and grants the web role. No data is backfilled. No rollback path is planned: a broken disposable database is fixed forward or rebuilt with `pnpm target:reset`. The preserved database is never written. At cutover, `cut-over-and-retire-phoenix` takes the fresh restore-tested backup, then runs the first adoption, which upgrades the identity shape inside its adoption transaction and adopts the canonical analytics tables through the verify path.

## Open Decisions

None. OD-1 is decided (Repository Owner Decisions).

## Repository Owner Decisions

| Date | Decision | Effect |
| --- | --- | --- |
| 2026-11-21 | **OD-1: drop `users.analytics_access` at cutover.** | Identity manifest v2 omits the column. The identity step upgrades every v1 shape it meets (Decision 15); on the canonical database that happens once, in the first adoption run at cutover, after the fresh restore-tested backup |
| 2026-11-21 | **Fix forward.** Prefer fix-forward choices over rollback ability or interim compatibility, unless correctness needs them | no rollback windows, no compatibility with older target revisions, no `purge-legacy-auth-secrets` handoff; step transactions stay atomic for correctness |

## Orchestrator Decisions

Each was decided on 2026-11-21 because the migration implies it.

| Decision | Reason |
| --- | --- |
| Capture inline in the observer subscriber, after commit | Phoenix captures synchronously, and the baseline keeps the mutation committed when capture fails |
| `analytics.snapshot_capture` exists only as a same-day retry | the ingestion handoff asks for analytics-snapshot job kinds, and Phoenix has no other capture trigger; a scheduled or backfill capture would change history density |
| Per-owner advisory lock, with the collection read after the lock | the simplest way to make the last committed capture hold the latest state |
| Never capture an unavailable collection | an empty snapshot would invent a zero-value day |
| Binary `COPY` for positions | removes Phoenix's 4,095-group ceiling |
| Manifest v1 equals the Phoenix shape, at step 850 | nothing the target needs requires a new column or index; the tables reference only `users` |
| Least-privilege grants per table | events are insert-only, and headers are never deleted by the web role |
| Analytics publishes no contract | no other feature reads analytics data |
| New `IAccountAccessDirectory` in Accounts | product access and the grant command need a lookup by email, and features may use only published contracts |
| `hasAnalyticsCapability` on the session status | the router and header need it, as ingestion's `isAdministrator` |
| Product-access routes in Analytics, calling Accounts | the baseline places entitlement in `analytics-and-operations`, while the access rules stay in `IAccountAccessService` |
| Console sections through their own routes | sections load independently, and the ingestion console response stays unmodified |
| Browser-submitted events with a closed per-event vocabulary | the SPA has no server-side handler moment, and a browser-facing endpoint must refuse invented shapes |
| camelCase on every analytics route, including event metadata members | no public resource mirrors them (collection's casing convention) |
| `POST` for the dashboard and the product-access lookup | a load may write; an email never goes in a URL |
| Valuation freshness as read-time fields and one caption line, without recapture | owns the handoff without breaking the baseline's no-second-capture rule |
| `grant-analytics` as a one-shot runtime mode | the identity child's `promote-admin` sets the pattern, and the umbrella requires a tested replacement before the Mix task goes |
| 250 ms bound per usage source | matches ingestion's signal-evidence bound |
| Event block 2000–2099 and step order 850 | the next free block and order after the collection and decks reservations; `migrate-commander-playtesting` takes order 900 and block 2100–2199 (Decision 2's reservation table) |
| 60 KiB `analytics` budget; admin sections stay in the `admin` group | the size of the accounts and admin groups; the sections belong to the admin route |
| No push updates | the umbrella excludes SignalR, and the baseline promises none |
| Upgrade every identity v1 shape, whatever the marker's origin | the upgrade must exist for first adoption, and an origin branch plus a reset instruction would be more code for the same result |
| Every capture sets `updated_at` | one upsert statement, and `capturedAt` then means the last time prices were applied |
| Report the dashboard request's own snapshot outcome | one request has one outcome; Phoenix's "Already current" after capturing is an artifact of its double mount |
| Usage counts windowed, recent rows all-time | matches Phoenix's `operator_usage_summary` |
| Gate each lane that edits another active child's files on that child's archive | no mid-flight file sharing; the gates cost little because collection's apply already waits for ingestion's archive |
| Redact the retry job's payload in Operations views | its arguments and unique key carry the owner identifier, which analytics diagnostics never expose |

## Plan Review Evidence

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
