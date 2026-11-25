## ADDED Requirements

### Requirement: Analytics Feature And Analytics Tables

The application backend SHALL implement analytics in one `Analytics` feature that owns snapshot capture, the snapshot retry job kind, the dashboard, product events, usage diagnostics, product-access administration, and the `grant-analytics` command. The feature MUST reach collection, catalog, account, and job data only through published contracts: the collection reader and mutation observer, catalog pricing freshness and display formatting, the display-locale resolver, the current-user accessor, the Accounts policies and access service, a read-only Accounts access directory, an Accounts product-tier grant command, and the Operations enqueuer, handler, registration, and reader contracts. It publishes no contract of its own.

- **Access directory:** the Accounts feature SHALL publish a read-only access directory that finds an account by normalized email or by identifier and returns its identifier, email, administrator status, and product tier, whatever its confirmation state. It MUST NOT write and MUST NOT be exposed on a transport by Accounts.
- **Product-tier grant command:** the Accounts feature SHALL publish a one-shot command that verifies the identity shape read-only, then sets a product tier on the account found by normalized email, whatever its confirmation state, and reports granted, unchanged, or not found. It MUST NOT create users or change administrator status.
- **Session status:** the browser session status SHALL report `hasAnalyticsCapability`, always present, computed from the persisted tier with the same rule as the analytics capability policy. The server MUST still authorize every analytics call.
- **Mapping:** the feature SHALL map `public.collection_value_snapshots`, `public.collection_value_snapshot_positions`, and `public.product_events` in its own database context, excluded from EF Core migrations and `EnsureCreated`.
- **Manifest:** an exact analytics shape manifest, version 1, SHALL describe the three tables: every column, type, default, and nullability; the primary keys; the `user_id` keys to `users` and the `snapshot_id` key to the snapshot table, all `ON DELETE CASCADE`; no foreign key on the position's `catalog_print_id`, so catalog replacement never touches snapshot history; and every index with its name, including the unique indexes on owner and snapshot date and on snapshot and position key.
- **Migration step:** an analytics shape step, ordered after the identity and collection shape steps and before grants, SHALL create the version 1 shape when none of the three tables exists, or verify all three exactly when all exist and change nothing. A partial set or a mismatch MUST refuse with the differing object class and change nothing. Its read-only preflight MUST refuse with `ownership` when any existing analytics table is not owned by the migration role, or when the step would create the tables and the migration role neither owns nor holds `REFERENCES` on `users`, before any step writes. The step SHALL record an `analytics` row in `grimoire_platform.shape_versions` with version 1.
- **Gating:** analytics reads and writes (the dashboard, event, and usage routes, post-mutation capture, and the retry handler) MUST require the database marker to match and the `analytics` row to name version 1. The product-access routes and the `grant-analytics` command do not touch analytics tables and are not gated by it. The gate MUST NOT hold application readiness.
- **Worker composition:** every runtime mode that composes feature modules, including the worker, SHALL register the analytics services, the collection reader, and the catalog valuation and pricing services the reader depends on, so the snapshot retry handler runs on the worker.
- **Grants:** the web role SHALL receive `SELECT`, `INSERT`, and `UPDATE` on the snapshot table, `SELECT`, `INSERT`, and `DELETE` on the position table, and `SELECT` and `INSERT` on the product-event table, each registered as an owned table. The privilege fact check MUST fail if the web role owns any of them, holds `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of them, holds `DELETE` on the snapshot or product-event table, or holds `UPDATE` on the position or product-event table.
- **Runtime mode:** `grant-analytics` SHALL be a one-shot runtime mode that runs as the web role behind the database guard and refuses before writing against a database whose marker is missing or does not match.

#### Scenario: Create the analytics tables

- **WHEN** `migrate` runs on a marked database without any analytics table
- **THEN** the analytics step creates the version 1 shape of all three tables and stamps the `analytics` row with version 1

#### Scenario: Verify existing analytics tables

- **WHEN** `migrate` runs again on a database whose three analytics tables match version 1 and hold rows
- **THEN** the analytics step verifies them, applies no DDL, changes no row, and leaves the `analytics` row naming version 1

#### Scenario: Refuse a partial analytics table set

- **WHEN** `migrate` finds `product_events` but no snapshot tables
- **THEN** the step refuses with object class `table` and changes nothing

#### Scenario: Refuse a mismatched analytics table

- **WHEN** `migrate` finds the position table without its unique index on snapshot and position key
- **THEN** the step refuses with object class `index` and changes nothing

#### Scenario: Refuse analytics tables the migration role does not own

- **WHEN** `migrate` finds the three analytics tables and one of them is owned by another role
- **THEN** the preflight refuses with `ownership` before any step writes, and nothing changes

#### Scenario: Analytics shape not current

- **WHEN** a request reaches the dashboard, event, or usage route while the `analytics` row is missing or names another version
- **THEN** the route answers `503` `analytics-unavailable`, the post-mutation capture is skipped, the product-access routes still answer, and application readiness is unaffected

#### Scenario: Grant the web role an analytics privilege it must not hold

- **WHEN** the web role is granted `DELETE` on `product_events`
- **THEN** the privilege fact check fails, names the table and privilege, and rolls back the grants

#### Scenario: Compose the retry handler on the worker

- **WHEN** a host is built in the worker mode
- **THEN** the snapshot retry handler and its collection reader resolve without a web-only registration

#### Scenario: Reach other features only through contracts

- **WHEN** the architecture tests inspect the `Analytics` feature
- **THEN** it references no other feature's internal types or database contexts, and the access directory and the product-tier grant command are the only new Accounts contracts it uses

## MODIFIED Requirements

### Requirement: Accounts Feature Owns Identity
The application backend SHALL implement identity in one `Accounts` feature that owns users, external identities, browser sessions, one-time tokens, passwords, settings, upstream OpenID Connect, the first-party provider, clients, credentials, and authorization policies. Other features MUST use only the published Accounts contracts: the current-user accessor, policy names, the `/api/v1` failure writer, the account access service, the read-only account access directory, and the product-tier grant command. Architecture tests MUST fail on any other cross-feature reference to Accounts internals. The application SHALL NOT use ASP.NET Core Identity user or sign-in managers or their default tables.

#### Scenario: Reference Accounts internals from another feature
- **WHEN** a non-Accounts feature type references an Accounts internal namespace or persistence type
- **THEN** the architecture test suite fails and names the offending reference

#### Scenario: Read the current user from another feature
- **WHEN** a feature endpoint needs the caller's identifier, administrator status, product tier, or locale
- **THEN** it obtains them through the Accounts current-user contract resolved from the current persisted user

#### Scenario: Grant a product tier from another feature
- **WHEN** the analytics `grant-analytics` mode grants the premium tier
- **THEN** it calls the Accounts product-tier grant command, which verifies the identity shape read-only before writing, and the mode references no Accounts internal type

### Requirement: Explicit Persistence Ownership
The application SHALL use seven separately owned database contexts, all connected only to the application database: the platform context, the Accounts identity context, the Catalog context (`CatalogDbContext`), the Operations context (`OperationsDbContext`), the Collection context (`CollectionDbContext`), the Decks context (`DecksDbContext`), and the Analytics context (`AnalyticsDbContext`). In the migration mode, every context, the Data Protection key repository, and the provider stores MUST use the migration-role connection. In the web, worker, administrator-promotion, `grant-analytics`, `catalog-bootstrap`, `catalog-sync`, and `jobs` modes, they MUST use the platform connection, which authenticates as the web role. No runtime mode connects to any other database, and the application SHALL have no inspection mode, inspection connection, or second database connection setting.

- **Owned identity tables:** the Accounts context MAY write `users` and `external_identities` only on a database whose database marker matches the current server identity and database. The identity shape step of the migration role MUST be the only code that creates or verifies them, as the Identity Persistence And Database Guard requirement specifies, and they MUST be excluded from EF Core migrations and `EnsureCreated`.
- **Owned catalog tables:** `CatalogDbContext` maps `catalog_imports`, `catalog_sets`, `catalog_oracle_cards`, `catalog_prints`, `catalog_pricing_refreshes`, and `catalog_refresh_signal_evaluations` in `public`, and MUST exclude them from EF Core migrations and `EnsureCreated`. Only the migration role's catalog shape step MAY create or verify them. Application code MAY read or write them only while the database marker matches the current server identity and database and the `catalog` row of `grimoire_platform.shape_versions` names the current catalog manifest version.
- **Catalog shape manifest v1:** one checked-in exact manifest (`CatalogShape.v1.json`) MUST describe each of the six tables' columns, types, nullability, defaults, primary key, declared foreign keys, checks, and indexes, and require `pg_trgm` and `fuzzystrmatch` in `public`. It MUST include a nullable `job_id bigint` on `catalog_imports` and `catalog_pricing_refreshes` and a nullable `snapshot_job_id bigint` on `catalog_refresh_signal_evaluations`, each referencing `grimoire_operations.jobs(id) ON DELETE SET NULL` with an index of its own, and the `ix_catalog_*` read indexes that the read evidence admits. The manifest has no optional element.
- **Create and verify:** the catalog shape step MUST run in `migrate` under the existing advisory lock and preflight, after the platform migrations (including `shape_versions`), the identity shape step, and the Operations migration step, and before grants. On a database that has none of the six tables, it MUST create the v1 shape. When all six exist, it MUST verify v1 exactly. A partial table set, or a full set that does not match v1, MUST be refused with the differing object class, and the refusal MUST change nothing.
- **Catalog preflight:** the step's read-only preflight MUST tolerate a missing `shape_versions` table and a missing `grimoire_operations` schema on a first run. When any of the six tables exists, it MUST require the migration role to own all six, and refuse otherwise with the object class `ownership`. Every refusal of an existing catalog shape MUST happen in preflight, before any step of the run writes. A successful step MUST stamp the `catalog` row with the manifest version and the time. A later catalog shape change MUST ship as the next manifest version with a versioned upgrade step in `migrate`.
- **Owned collection table:** `CollectionDbContext` maps `public.cards` and MUST exclude it from EF Core migrations and `EnsureCreated`. Only the migration role's collection shape step, ordered after the catalog shape step, MAY create or verify it, as the Collection Feature And Collection Table requirement specifies, and the step SHALL stamp the `collection` row of `grimoire_platform.shape_versions`.
- **Owned deck tables:** `DecksDbContext` maps `decks`, `deck_entries`, `deck_commanders`, `mtg_banlist_snapshots`, and `mtg_banlist_entries` in `public` and MUST exclude them from EF Core migrations and `EnsureCreated`. Only the migration role's deck shape step, ordered after the collection shape step, MAY create or verify them, as the Decks Feature Owns Deck Persistence requirement specifies, and the step SHALL stamp the `decks` row of `grimoire_platform.shape_versions`.
- **Owned analytics tables:** `AnalyticsDbContext` maps `collection_value_snapshots`, `collection_value_snapshot_positions`, and `product_events` in `public` and MUST exclude them from EF Core migrations and `EnsureCreated`. Only the migration role's analytics shape step, ordered after the collection and deck shape steps, MAY create or verify them, as the Analytics Feature And Analytics Tables requirement specifies, and the step SHALL stamp the `analytics` row of `grimoire_platform.shape_versions`.
- **Shape versions:** a platform migration MUST create `grimoire_platform.shape_versions` (`shape text` primary key, `manifest_version text`, `stamped_at timestamptz`). The identity shape keeps its version in the database marker.
- **Extensions:** extensions are per database. The migration role MUST install `pg_trgm` and `fuzzystrmatch` in `public` when the database does not have them, and MUST only verify them when the database already has them. The web role MUST NOT install an extension.
- **Operations schema:** `OperationsDbContext` MUST own the `grimoire_operations` schema through ordinary EF Core migrations applied by the migration role in an Operations migration step that runs after the identity steps and before the catalog shape step. Those migrations MUST also create the Quartz.NET tables from the pinned 4.7.3 PostgreSQL script with the `qrtz_` prefix. No runtime mode MAY provision the scheduler schema.
- **Web-role privileges:** after granting, the migration role MUST prove that the web role, which the web, worker, and command modes share, holds every privilege those processes need. That includes `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the six catalog tables, on `public.cards`, on `decks`, `deck_entries`, and `deck_commanders`, and on `grimoire_operations.jobs`, `SELECT` on `mtg_banlist_snapshots` and `mtg_banlist_entries`, `SELECT`, `INSERT`, and `UPDATE` on `collection_value_snapshots`, `SELECT`, `INSERT`, and `DELETE` on `collection_value_snapshot_positions`, `SELECT` and `INSERT` on `product_events`, `TEMPORARY` on the application database for import staging, and `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the `qrtz_` tables. It MUST also prove that the web role has no DDL on `public`, `grimoire_identity`, or `grimoire_operations` (no `CREATE` on those schemas and ownership of no object in them), no `TRUNCATE` on any table, no `REFERENCES` or `TRIGGER` on the `qrtz_` tables, `public.cards`, the five deck tables, or the three analytics tables, no `UPDATE` or `DELETE` on either banlist table, no `DELETE` on `collection_value_snapshots` or `product_events`, no `UPDATE` on `collection_value_snapshot_positions` or `product_events`, only `SELECT` on the shape-version record, from which the grants explicitly revoke `INSERT`, `UPDATE`, and `DELETE`, no `DELETE` on `users`, no write on credentials, client and scope registrations, the marker, or migration history, no update or delete on the Data Protection key ring, and no privilege on any `public` table that is not registered as an owned table. A violation MUST roll back the grants.
- **Migrations:** EF Core migrations, the shape-version record, the Data Protection key ring, and the `grimoire_identity` and `grimoire_operations` schemas MUST live in the application database. The platform and Accounts contexts each start from a single baseline migration.

#### Scenario: Boot against a clean database
- **WHEN** the migration role and the web process start against an empty PostgreSQL 16 database
- **THEN** the platform objects, the identity tables, the identity schema, the v1 catalog shape, the v1 collection shape, the v1 deck shape, the v1 analytics shape, the `grimoire_operations` schema, the provider credentials, and the declared clients are created, the application becomes ready, and catalog state is reported as `not_ready`

#### Scenario: Create the catalog shape
- **WHEN** `migrate` runs on a marked database that has none of the six catalog tables
- **THEN** the migration role creates the six tables exactly as manifest v1 describes, installs `pg_trgm` and `fuzzystrmatch` in `public` when they are absent, and stamps the `catalog` shape row with the v1 manifest version

#### Scenario: Refuse catalog tables the migration role does not own
- **WHEN** `migrate` finds the six catalog tables but the migration role does not own one of them
- **THEN** the catalog preflight refuses with the object class `ownership` before any step writes, and nothing changes

#### Scenario: Run Operations migrations before the catalog shape step
- **WHEN** `migrate` runs on a clean database
- **THEN** the platform migrations create `shape_versions`, the Operations step creates `grimoire_operations.jobs`, and only then does the catalog shape step create the tables whose job links reference it

#### Scenario: Refuse a partial or mismatched catalog table set
- **WHEN** `migrate` finds only some of the six catalog tables, or a full set that does not match manifest v1
- **THEN** the catalog shape step refuses with the differing object class before grants, and no table, index, constraint, extension, or shape-version row changes

#### Scenario: Verify a current catalog shape without change
- **WHEN** `migrate` runs again on a database whose six catalog tables already match manifest v1
- **THEN** the catalog shape step verifies them, applies no DDL, and leaves the `catalog` shape row naming the v1 manifest version

#### Scenario: Refuse catalog access on a shape version mismatch
- **WHEN** the `catalog` shape row is missing or names a manifest version other than the one the running code expects
- **THEN** catalog state is `absent` or `incompatible` respectively, and no catalog read or write reaches the six tables until `migrate` stamps the current version

#### Scenario: Grant the web role an excess privilege
- **WHEN** a test grant gives the web role any privilege the fact check forbids, such as `TRUNCATE` on a catalog table, `CREATE` on `grimoire_operations`, or any privilege on a `public` table that is not registered as owned
- **THEN** the migration role reports the violation by object class and rolls back the grants

#### Scenario: Prove the web role's catalog and job privileges
- **WHEN** the integration suite connects as the web role after `migrate`
- **THEN** it can select, insert, update, and delete catalog and job rows, create a temporary staging table, and schedule and fire a Quartz trigger, and it cannot create, alter, drop, or truncate any object in `public` or `grimoire_operations`

#### Scenario: Use only the application database
- **WHEN** the architecture and integration suites examine the runtime mode table, the configuration binding, and the Accounts, Catalog, Operations, Collection, Decks, and Analytics persistence configuration
- **THEN** each context resolves only the application database connection for its runtime mode, and no inspection mode, inspection connection, or second database connection setting exists

#### Scenario: Run migration steps as the migration role
- **WHEN** the migration mode applies platform, identity, and Operations migrations, runs the catalog, collection, deck, and analytics shape steps, provisions credentials, and reconciles clients
- **THEN** each step runs as the migration role, while the web, worker, administrator-promotion, `grant-analytics`, `catalog-bootstrap`, `catalog-sync`, and `jobs` modes run as the web role
