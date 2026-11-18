## Why

The target serves every catalog read, but it reads them from the preserved Phoenix database through a separate read-only connection, and it cannot import, refresh, price, or schedule anything. Phoenix still owns the catalog bulk import, the committed seed, pricing refresh, the daily refresh signals, the Oban jobs behind them, the administrator import endpoint, and the `/admin` console. Umbrella task 5.2 moves all of that to the target on isolated target data. It also inherits three handoffs: the administrator browser route and its non-administrator denial from `establish-dotnet-identity`; adopting or creating the catalog tables, switching reads onto them, adding the indexes the read evidence calls for, and refreshing the symbology copy from `migrate-catalog-read-api`; and the scheduler choice, gate G7, as its entry task.

## What Changes

- Make the catalog tables target-owned:
  - a full, exact catalog shape manifest (v3) covering `catalog_imports`, `catalog_sets`, `catalog_oracle_cards`, `catalog_prints`, `catalog_pricing_refreshes`, and `catalog_refresh_signal_evaluations`;
  - a `migrate` step that creates them on a target-created database, or verifies the Phoenix shape and upgrades it in one transaction on an adopted one;
  - a per-shape version record, so the catalog shape versions independently of the identity shape.
- Switch every catalog read to the target-owned tables through the web role, and remove the legacy catalog connection, its context, `inspect-legacy`, and the legacy verification record. Add read indexes only where `EXPLAIN` evidence and the read budgets justify them.
- Add an `Operations` feature for durable work: an app-owned job table holds the job identity, state, attempts, errors, and uniqueness partitions that operators see, and Quartz.NET 4.7 with its PostgreSQL ADO.NET store triggers, schedules, and recovers execution. Business writes, the job row, and its trigger commit in one transaction through Quartz transaction enlistment. A new `worker` runtime mode and Compose service executes jobs; the web process only enqueues.
- Port catalog ingestion to the target `Catalog` feature: the snapshot import from Scryfall `default_cards`, the offline seed bootstrap, pricing refresh, the daily refresh signals, and seed regeneration with the symbology copy. The import streams the source once, binary-COPYs it into staging tables, and applies the replacement set-based in one transaction.
- Add the administrator surfaces on the target:
  - `POST /api/v1/admin/catalog/mtg/import` with the baseline contract;
  - session-protected `/app-api/admin/**` endpoints for the console, job detail, enqueue, retry, and cancel;
  - the Vue `/admin` console and `/admin/jobs/:id` detail, denied to non-administrators, with an administrator flag on the session status.
- Add operator commands: `catalog-bootstrap`, `catalog-sync` (enqueue only), `catalog-seed-refresh`, and `jobs list`, `jobs retry`, and `jobs cancel`.
- Fix four Phoenix defects deliberately rather than copying them:
  - pricing and import can run concurrently and race on print rows;
  - the set digest is taken over a re-encoding rather than the fetched bytes;
  - a missing source timestamp crashes the unchanged-source check;
  - server-local import paths are not confined.
- **BREAKING** (target only) Remove the legacy catalog connection, `ConnectionStrings:LegacyCatalog`, `pnpm target:inspect-legacy`, and the v2 legacy fingerprint. The catalog state now comes from the target database: a clean target reports `not_ready` until the catalog is bootstrapped.

## Capabilities

### New Capabilities

<!-- None. Every enduring outcome lands in capabilities the umbrella assigns to this child, plus the three named below. -->

### Modified Capabilities

- `catalog-management`: adds target ingestion (single-pass COPY and staging, set-based replacement, equivalence with the reference import, and the four fixes) and the target seed, bootstrap, and symbology refresh.
- `analytics-and-operations`: adds target durable jobs (the app-owned job record, Quartz execution, atomic intent, partitions, retries, timeouts, UTC schedules, recovery, and retention) and the target operator console and recovery controls. The console's product-access and usage sections are handed to `migrate-analytics`.
- `modern-dotnet-platform`:
  - replaces the read-only legacy catalog context with target-owned catalog persistence and the per-shape version record;
  - points the Catalog read feature at the target tables;
  - adds the `Operations` feature and the `worker` runtime mode.
- `delivery-and-operability`:
  - adds the worker service and the catalog and job commands to the target topology and image;
  - redefines the catalog states from the target database;
  - adds job and catalog-operation diagnostics;
  - replaces the legacy-connection reset and stop wording.
- `public-api`: pins the target administrator import contract's job identity, server-local path confinement, and complete documented job summary. The umbrella row for this child gains this capability in the same planning commit.
- `vue-frontend-application`: adds the administrator console experience, its denial redirect, and its lazy route-group budget. The umbrella row for this child gains this capability in the same planning commit.
- `identity-and-access`: narrows the target guard's same-database refusal to the identity inspection connection, because the legacy catalog connection is removed. The umbrella row for this child gains this capability in the same planning commit.

## Impact

- **Backend:**
  - **`Features/Catalog`:** gains target persistence, ingestion, seed, symbology, pricing, signals, and administrator transports, and loses the legacy context.
  - **`Features/Operations`:** new; owns the job table, the Quartz store, the scheduler, the dispatcher, and recovery.
  - **`Features/Accounts`:** gains one additive session-status field.
  - **`Infrastructure/Persistence`:** gains the shape-version record, the catalog `migrate` step, and the `worker` mode.
- **Dependencies:** `Quartz` 4.7.3, pinned centrally. Since 4.0 it contains the hosting, dependency-injection, and System.Text.Json serializer support; the old companion packages ship empty at 4.7.3 and are not referenced. The entry spike confirmed it restores cleanly under the warning-as-error and audit policy. There are no new frontend dependencies.
- **Frontend:** an `admin` feature with two routes, an administrator route guard, and an `admin` bundle group.
- **Data:**
  - **New schema:** a target `grimoire_operations` schema holding the job table and the Quartz tables.
  - **Catalog tables:** created or adopted in the target database's `public` schema, with `pg_trgm` and `fuzzystrmatch` installed by the migration role.
  - **Canonical database:** nothing writes it. Every write lands on target or test databases only.
- **Validation:**
  - an import-equivalence comparison against a Phoenix import of the same committed seed;
  - the differential read harness rerun on a target-imported catalog;
  - a failure-injection suite, including killing a real worker process;
  - a full live snapshot import into an isolated target;
  - a recovery rehearsal.
- **Documentation:** `README.md`, `docs/architecture.md`, `docs/development/target-development.md`, `docs/operations/target-operations.md`, and `scripts/target/catalog-parity/README.md`.
- **Unchanged:** the Phoenix code, its Oban runtime, and the committed seed bundle, which the target reads but does not rewrite in this change.
