## Status

**Re-scoped 2026-11-24; re-scope review closed with no material feedback (Rounds 4 and 5, task 1.6).** This change archives after `migrate-decks-and-import`, whose import-tool changes it relies on. Every upstream dependency has archived: `migrate-catalog-ingestion-operations` and `migrate-collection` on 2026-11-23, and `establish-canonical-app` on 2026-11-24. The pure analytics rules landed on 2026-11-23 (tasks 2.1 to 2.3). The only remaining outside dependency is `migrate-decks-and-import` task 7.1, which the `analytics` import lane waits for. The Repository Owner's OD-1 decision of 2026-11-21 (drop `users.analytics_access`) is already met by canonical identity v1 and the import tool, so identity persistence is untouched (design Decision 15). An independent review of the re-scope (Round 4) found six material and four minor items, all incorporated; the Round 5 rereview closed it with no material feedback.

## Why

The app has no analytics yet: no daily collection value snapshots, no premium dashboard at `/analytics`, no product events from the collection and catalog pages, no product-access or usage sections in the console, and no `grant-analytics` recovery command. The old app (readable at the `phoenix-final` tag) had all of them, and the owner's database holds their rows. Umbrella task 5.4 adds them, carrying these handoffs:

- **From `migrate-catalog-read-api`:** own the catalog instrumentation events.
- **From `migrate-catalog-ingestion-operations`:** add product access, usage, and the analytics-snapshot diagnostics to the console; register analytics-snapshot jobs as Operations job kinds; own valuation freshness; and prove the product-access and usage parts of "Internal administrator opens the operator console" and the product-event and analytics-snapshot sources of "Diagnostic source fails".
- **From `migrate-collection`:** capture snapshots through an `ICollectionMutationObserver` subscriber, read grouped positions through `ICollectionReader`, add the collection and catalog product events, and add the collection-index analytics panel behind the `AnalyticsCapability` policy.
- **From `establish-canonical-app`:** map the `analytics` table group in `tools/data-import/tables.json` and import the owner's rows once.

## What Changes

- Own three tables (`collection_value_snapshots`, `collection_value_snapshot_positions`, and `product_events`):
  - an exact manifest, `AnalyticsShape.v1.json`, written from the old migrations so the owner's rows import unchanged;
  - a `migrate` step at order 850 that creates the tables or verifies them exactly, refuses anything else, and records an `analytics` row in `grimoire_platform.shape_versions`;
  - least-privilege web-role grants with fact checks. Product events are insert-only, and snapshot headers are never deleted by the web role.
- Add an `Analytics` feature: snapshot capture, the stable position key, the dashboard read model (30-snapshot history, movers and losers, concentration), the product-event vocabulary, and the usage projections.
- Capture the current-day snapshot after every committed collection change, synchronously, through the collection observer. Serialize captures per owner and read the collection after taking the lock, so a later capture never writes an older state. Merge groups that share a position key. A failed capture leaves the change committed and enqueues one `analytics.snapshot_capture` Operations job, which retries only while its UTC date is current and whose payload is redacted in job views.
- Serve the dashboard over session-protected `POST /app-api/analytics/dashboard` under `AnalyticsCapability`. A load with no current-day snapshot captures one first. The response adds valuation freshness.
- Record product events through `POST /app-api/analytics/events` from the Vue collection and catalog pages, validated against a closed per-event vocabulary.
- Add product access (lookup by email, then tier and administrator updates) and usage diagnostics to the console as their own routes, and modify "Operator Console And Recovery" so the console response no longer promises their absence.
- Add `grant-analytics --email <address>`, a one-shot runtime mode shaped like `promote-admin`, with exit `0` granted or unchanged, `2` no such user, and `1` process failure. It writes through a new published Accounts product-tier grant command, which checks the identity shape before writing.
- Add `hasAnalyticsCapability` to the browser session status; the server still authorizes every call.
- Add the Vue `analytics` feature at `/analytics`, the collection-index panel, the product-event emitters, and the admin sections, with a 60 KiB lazy `analytics` budget.
- Import the owner's analytics rows once through an `analytics` group in `tools/data-import/` (parent `identity`), or record the owner's explicit skip, before the capture subscriber, the Vue dashboard route, and the product-event switch are turned on. Everything else integrates early, with the event emitters inert until then.
- Fix old-app defects deliberately and list each in design Decision 16, including unserialized concurrent captures, a position insert that failed above 4,095 groups, a capture that failed on duplicate position keys, and empty snapshots written while the collection is unavailable.
- Add analytics diagnostics in event block 2000–2099.
- Clean up Slice 2's migration-era leftovers: delete the vector generator script, rename `ElixirDecimal` to `ContextDecimal`, and keep the three vector files as app-owned expectations.

## Capabilities

### New Capabilities

<!-- None. Every enduring outcome lands in the umbrella-assigned capability plus the four named below. -->

### Modified Capabilities

- `analytics-and-operations`: adds requirements for snapshot capture and its retry job, the dashboard contract, valuation freshness, product-event recording, product-access administration and the grant command, and usage and analytics-snapshot diagnostics; modifies "Operator Console And Recovery" to hand product access and usage to their own routes. The baseline requirements are stack-neutral and stay as written. Modifies "Durable Job Record And Execution" to add the `analytics.snapshot_capture` kind, its partition key, and completion inside the capture transaction.
- `modern-dotnet-platform`: adds the `Analytics` feature, its consumed contracts (including a new Accounts access-directory contract), and its tables with their manifest, step, gating, grants, and the `grant-analytics` mode; modifies "Accounts Feature Owns Identity" so other features may also use the access service, the access directory, and the product-tier grant command. At archive it rebases "Explicit Persistence Ownership" from its then-current text.
- `vue-frontend-application`: adds the analytics dashboard, the collection-index panel and product-event emitters, and the admin product-access and usage sections, and modifies the bundle-budget requirement to add the `analytics` group.
- `delivery-and-operability`: adds analytics diagnostics. If this change is the last import owner to archive, it also removes "One-Time Data Import" and rewrites the requirements that name the tool.
- `identity-and-access`: modifies "Identity Persistence And Database Guard" only to name `grant-analytics` among the writing one-shot modes that refuse an unmarked database.

## Impact

- **Backend:**
  - **`Features/Analytics`:** persistence, capture, the retry job kind, the dashboard, product events, usage, product-access administration, and the `grant-analytics` command.
  - **`Features/Accounts`:** gains a published read-only `IAccountAccessDirectory`, a published `IProductTierGrantCommand` (the identity-shape check moves into a helper it shares with administrator promotion), and the `hasAnalyticsCapability` session-status flag. Identity persistence is unchanged.
  - **`Features/Catalog`:** gains one date-only member on `ICatalogDisplayFormatting`, built on the existing `DateDisplayProductRule`.
  - **`Features/Collection`:** consumed through `ICollectionReader` and `ICollectionMutationObserver`, unchanged.
  - **`Features/Operations`:** gains a `RedactPayload` member on `JobKind`, applied where job summaries and job diagnostics are built. The retry kind declares the `analytics` queue.
  - **`Infrastructure`:** `MigrationStepOrder.AnalyticsShape = 850`, the diagnostic block 2000–2099, and the `grant-analytics` runtime mode and guard policy.
- **Dependencies:** none, backend or frontend. The dashboard uses tables, not a chart library.
- **Frontend:** an `analytics` feature with one route, a header link, the collection-index panel, product-event emitters in the collection and catalog features, product-access and usage sections in the admin feature, and an `analytics` bundle group.
- **Data:** three tables created by `migrate`; the owner's 3 snapshots, 631 positions, and 607 product events imported once into `grimoire-app` with the owner's go-ahead, or skipped by the owner (design Decision 21, OD-2).
- **Tools:** the `analytics` entries in `tools/data-import/tables.json` and its README; `scripts/target/analytics-parity/` is deleted; a performance client under `scripts/perf/analytics/`.
- **Validation:** behavior tests ported from the old app's tests, the committed vector files, capture concurrency and failure-injection tests, shape and grant tests, contract and entitlement tests for every route, the import rehearsal, accessibility matrix rows, journeys, a performance run, and a recovery rehearsal.
- **Documentation:** `README.md`, `docs/architecture.md` (the analytics and product-access routes, their pipelines, and the session and capability boundary), `docs/development/development.md`, and `docs/operations/operations.md` (`grant-analytics`, snapshot retry diagnostics, and shape refusals).
- **Unchanged:** the public `/api/v1` surface and identity persistence.
