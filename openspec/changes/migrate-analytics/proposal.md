## Status

**Draft, not approved.** Apply is gated on its prerequisites (design Decision 2). The change archives only after `migrate-catalog-ingestion-operations` and `migrate-collection` have both archived. Two slices may start earlier: the pure analytics rules right after plan approval, and the analytics persistence, product-event, and entitlement backend after the ingestion child's Slice 5 commit. The identity upgrade, the session flag, and the admin sections wait for the ingestion archive. Snapshot capture, the dashboard, and the Vue work wait for the `migrate-collection` task 3.4 commit, which lands the real `ICollectionReader` and `ICollectionMutationObserver`; the collection and catalog emitters and panel wait for the collection archive. The Repository Owner decided OD-1 on 2026-11-21: drop `users.analytics_access` at cutover (design Decision 15).

## Why

Phoenix still owns everything analytics does: the daily collection value snapshots and their positions, the premium analytics dashboard at `/analytics`, the tier-derived analytics entitlement, the product events recorded from the collection and catalog pages, the `/admin` product-access and usage sections, and the `users.grant_analytics` recovery task. The target has none of it. Umbrella task 5.4 moves it to the target on isolated target data. It also inherits four handoffs:

- **From `migrate-catalog-read-api`:** own the Phoenix catalog instrumentation events.
- **From `migrate-catalog-ingestion-operations`:** add product access, usage, and the analytics-snapshot diagnostics to the target `/admin` console; register analytics-snapshot jobs as Operations job kinds; own valuation freshness; and prove the product-access and usage parts of "Internal administrator opens the operator console" and the product-event and analytics-snapshot sources of "Diagnostic source fails".
- **From `migrate-collection`:** capture snapshots through an `ICollectionMutationObserver` subscriber, read grouped positions through `ICollectionReader`, add the collection and catalog product events, and add the collection-index analytics panel behind the `AnalyticsCapability` policy.
- **From `establish-dotnet-identity`:** decide what happens to the stale `users.analytics_access` column, which identity kept unmapped and left to this child.

## What Changes

- Make the three Phoenix analytics tables (`collection_value_snapshots`, `collection_value_snapshot_positions`, and `product_events`) target-owned:
  - an exact manifest, `AnalyticsShape.v1.json`, that matches the Phoenix shape with no target additions;
  - a `migrate` step at order 850 that creates the tables or verifies them, and stamps an `analytics` shape row;
  - least-privilege web-role grants with fact checks. Product events are insert-only, and snapshot headers are never deleted by the web role.
- Add an `Analytics` feature that ports the snapshot capture, the stable position key, the dashboard read model (30-snapshot history, movers and losers, concentration), the product-event vocabulary, and the operator usage projections.
- Capture the current-day snapshot after every committed collection mutation, synchronously, through the collection observer, as Phoenix does. Serialize captures per owner and read the collection after taking the lock, so a later capture never writes an older collection state. A failed capture leaves the mutation committed and enqueues one `analytics.snapshot_capture` Operations job, which retries the capture only while its UTC date is still the current date.
- Serve the dashboard over session-protected `/app-api/analytics/dashboard` under the `AnalyticsCapability` policy. A load with no current-day snapshot captures one first. The response adds valuation freshness: when the snapshot was captured, the pricing freshness at read time, and whether prices were refreshed after the snapshot.
- Record product events through `POST /app-api/analytics/events`, from the Vue collection and catalog pages at the points where Phoenix records them. The browser now submits the events, so the target validates each one against a closed vocabulary: allowed surfaces, required context, and typed metadata.
- Add the product-access controls (lookup by email, then tier and administrator updates) and the usage and analytics-snapshot sections to the `/admin` console as their own policy-protected routes. Add a `grant-analytics` one-shot command in place of `mix users.grant_analytics`.
- Add `hasAnalyticsCapability` to the browser session status, so the Vue router and header can route the user. The server still authorizes every call.
- Add the Vue `analytics` feature at `/analytics`, the collection-index analytics panel, the product-event emitters, and the admin sections, with a 60 KiB lazy `analytics` budget.
- Remove the stale `users.analytics_access` column (OD-1, decided 2026-11-21): identity manifest v2 omits it, and the identity shape step upgrades every version 1 shape it meets, in the same transaction that verifies, adopts, or re-stamps the database. Developer and test databases upgrade at their next `migrate`; a Phoenix-migrated database upgrades during its first adoption run. On the canonical database that happens once, at cutover, after the fresh restore-tested backup. No rollback window is kept.
- Fix Phoenix defects deliberately rather than copying them, including unserialized concurrent captures, a position insert that fails above 4,095 groups, and empty snapshots written while the collection is unavailable.
- Add analytics diagnostics in event block 2000–2099.

## Capabilities

### New Capabilities

<!-- None. Every enduring outcome lands in the umbrella-assigned capability plus the four named below. -->

### Modified Capabilities

- `analytics-and-operations`: adds target requirements for snapshot capture and its retry job, the dashboard contract, valuation freshness, product-event recording, product-access administration and the grant command, and the usage and analytics-snapshot diagnostics. The baseline requirements are stack-neutral and stay as written.
- `modern-dotnet-platform`: adds the `Analytics` feature, its consumed contracts (including a new Accounts access-directory contract), and its target-owned tables with their manifest, step, gating, and grants. The archive-time rebase adds the MODIFIED persistence-ownership delta from its then-current text (design Decision 1). The umbrella row for this child gains this capability in the planning commit.
- `vue-frontend-application`: adds the analytics dashboard, the collection-index panel and product-event emitters, and the admin product-access and usage sections, and modifies the bundle-budget requirement to add the `analytics` group. The umbrella row for this child gains this capability in the planning commit.
- `delivery-and-operability`: adds analytics diagnostics. The umbrella row for this child gains this capability in the planning commit.
- `identity-and-access`: modifies "Target Adopted Identity Persistence" so the identity manifest moves to version 2 through a versioned upgrade that drops `analytics_access`, and says how readiness, writer modes, adoption, re-stamp, and inspection treat a version 1 shape. The umbrella row for this child gains this capability in the planning commit.

## Impact

- **Backend:**
  - **`Features/Analytics`:** new. It owns persistence, capture, the retry job kind, the dashboard, product events, usage, product-access administration, and the `grant-analytics` command.
  - **`Features/Accounts`:** gains a published read-only `IAccountAccessDirectory` (find an account's access by email or identifier) and the `hasAnalyticsCapability` session-status flag. The identity shape step, readiness check, and promotion command learn identity manifest v2 and the v1 upgrade.
  - **`Features/Catalog`:** gains one date-only member on the `ICatalogDisplayFormatting` contract that `migrate-collection` publishes, built on the existing `DateDisplayProductRule` and added by this child after the collection archive. No other Catalog behavior changes.
  - **`Features/Collection`:** consumed through `ICollectionReader` and `ICollectionMutationObserver`, unchanged, except that a Collection or Catalog registration found gated to `web` is moved to every mode, after the collection archive.
  - **`Features/Operations`:** consumed through `IJobEnqueuer`, `IJobHandler`, and `IJobReader`. The retry kind declares the new `analytics` queue and sets a `RedactPayload` flag that this child adds to the `JobKind` contract after the ingestion archive, so job views never show its owner identifier.
  - **`Infrastructure/Persistence`:** gains `AnalyticsShape = 850` (playtesting takes 900), the grants, the fact-check entries, the `grant-analytics` mode, identity manifest v2, and the marker version update on a verify run.
- **Dependencies:** none, backend or frontend. The dashboard uses tables, not a chart library.
- **Frontend:** an `analytics` feature with one route, a header link, the collection-index panel, product-event emitters in the collection and catalog features, product-access and usage sections in the admin feature, and an `analytics` bundle group.
- **Data:** three tables created or adopted in the target database's `public` schema. `users.analytics_access` is dropped on target databases at their next `migrate`, and on the canonical database at cutover. The preserved database is never read or written by this change.
- **Validation:** a differential parity harness against Phoenix for capture, position keys, and dashboard queries; concurrency and failure-injection tests for capture; shape create, adopt, and refusal tests against a Phoenix-migrated database; contract tests for every route; accessibility matrix rows; and a performance run.
- **Documentation:** `README.md`, `docs/architecture.md` (the analytics and admin routes, their pipelines, and the session and capability boundary), `docs/development/target-development.md` (the analytics parity flow), and `docs/operations/target-operations.md` (`grant-analytics`, snapshot retry diagnostics, and shape refusals).
- **Unchanged:** the Phoenix code, the public `/api/v1` surface, and the canonical runtime.
