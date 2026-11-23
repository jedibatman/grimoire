## ADDED Requirements

### Requirement: Collection Feature And Target-Owned Collection Table

The target backend SHALL implement the collection in one `Collection` feature with one collection service serving two transports: `/api/v1/cards/**` for bearer clients, under the `cards:read` and `cards:write` scope policies and the public `errors` envelope, and `/app-api/collection/cards/**` for the Vue application, under the authenticated-user policy, the application request protection on unsafe methods, and Problem Details. Both transports MUST take the owner only from the current-user contract and MUST return identical card representations. The feature MUST reach catalog data only through published Catalog contracts, and SHALL publish a collection reader contract, a post-commit mutation observer contract whose failures never undo a committed mutation, and an owned-copy count contract for the deck report.

- **Mapping:** the feature SHALL map `public.cards` in its own database context, excluded from target-owned migrations.
- **Manifest:** an exact collection shape manifest, version 1, SHALL describe `public.cards` as the reference application's migrations leave a table created as `cards`: every column, type, default, and nullability; the `user_id` key to `users` with `ON DELETE CASCADE`; the `catalog_print_id` key to `catalog_prints` with `ON DELETE SET NULL`; and the exact `cards_*` constraint and index names. Verification MUST NOT tolerate other names, including the `items_pkey` and `items_user_id_fkey` names a table renamed from `items` keeps.
- **Migration step:** a collection shape step, ordered after the catalog shape step, SHALL create the version 1 shape when the table is absent and stamp origin `created`, or verify an existing table exactly and stamp origin `adopted`. A mismatch MUST refuse with the differing object class and change nothing. Its read-only preflight MUST refuse with `ownership` when an existing table is not owned by the migration role, or when the step would create the table and the migration role neither owns nor holds `REFERENCES` on `users` and `catalog_prints`, before any adoption stamp. The catalog shape step's preflight, which runs first, already refuses a migration role that does not own `catalog_prints`, so in practice that case refuses there. The step SHALL record a `collection` row in the target shape-version table.
- **Gating:** collection reads and writes MUST require the target-database marker to match, the `collection` row to name version 1, and the `catalog` row to name the version the running code expects. Catalog readiness MUST NOT gate the collection.
- **Owned-copy counts:** the owned-copy count contract SHALL return, for an owner and a set of Oracle card identifiers, the number of the owner's copies whose catalog print belongs to each Oracle card, counting every finish and condition and no print-less copy, and zero for an identifier with no copies. While the collection gate fails it MUST answer unavailable rather than fail, so that a consumer shows ownership as unknown rather than zero.
- **Grants:** the web role SHALL receive `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on `public.cards`, registered as an adopted table, and the privilege fact check MUST fail if the web role owns it or holds `TRUNCATE`, `REFERENCES`, or `TRIGGER` on it.

#### Scenario: Create the collection table

- **WHEN** `migrate` runs on a target database without `public.cards`
- **THEN** the collection step creates the version 1 shape with both foreign keys and stamps the `collection` row with origin `created`

#### Scenario: Adopt a Phoenix-migrated collection table

- **WHEN** `migrate` runs on a database whose `public.cards` was built by the reference application's migrations and is owned by the migration role
- **THEN** the collection step verifies the shape, changes nothing, and stamps the `collection` row with origin `adopted`

#### Scenario: Refuse a mismatched collection table

- **WHEN** `migrate` finds `public.cards` with a catalog reference that does not set null on delete
- **THEN** the step refuses with object class `constraint` and changes nothing

#### Scenario: Refuse a table renamed from items

- **WHEN** `migrate` finds `public.cards` whose primary key is still named `items_pkey`
- **THEN** the step refuses with object class `index`, because the primary key's index carries the same name and indexes are checked before constraints, and changes nothing

#### Scenario: Refuse creation without a reference privilege

- **WHEN** `migrate` would create `public.cards` and the migration role neither owns nor holds `REFERENCES` on `users`
- **THEN** the preflight refuses with `ownership` before any step writes

#### Scenario: Collection shape not current

- **WHEN** a collection request arrives while the `collection` row is missing or names another version
- **THEN** both transports answer with the collection-unavailable outcome and nothing is written

#### Scenario: Same representation on both transports

- **WHEN** the same owner reads the same group through `/api/v1/cards/{id}` and `/app-api/collection/cards/{id}`
- **THEN** the card representations are identical

#### Scenario: Count owned copies for a deck

- **WHEN** the deck report asks for an owner's copies of two Oracle cards, one held as a foil copy and an `unknown`-finish copy of different prints, the other not held
- **THEN** the contract answers two for the first and zero for the second

#### Scenario: Count owned copies while the collection is unavailable

- **WHEN** the deck report asks for owned copies while the `collection` shape row is missing
- **THEN** the contract answers unavailable without an error, so a consumer can show ownership as unknown rather than zero

#### Scenario: Observer failure after commit

- **WHEN** a registered mutation observer throws after a collection mutation commits
- **THEN** the mutation stays committed and the request succeeds

## MODIFIED Requirements

### Requirement: Explicit Target Persistence and Identity Inspection Ownership
The target SHALL use five separately owned contexts, all connected only to the target database: the target platform context, the Accounts identity context, the Catalog context (`CatalogDbContext`), the Operations context (`OperationsDbContext`), and the Collection context (`CollectionDbContext`). In the migration mode, every context, the Data Protection key repository, and the provider stores MUST use the migration-role connection. In the web, worker, administrator-promotion, `catalog-bootstrap`, `catalog-sync`, and `jobs` modes, they MUST use the target platform connection, which authenticates as the web role. Only the identity inspection command connects to the preserved database, through its own read-only connection. The target SHALL have no legacy catalog context, legacy catalog connection, `ConnectionStrings:LegacyCatalog` setting, `inspect-legacy` mode, or legacy catalog verification record.

- **Adopted identity tables:** the Accounts context MAY write `users` and `external_identities` only through a target-database connection, and only on a database whose target-database marker matches the current server identity and database. It MUST NOT use the identity inspection connection for writes. The adopted tables MUST be created or verified only by the migration role's manifest step and MUST be excluded from EF Core migrations and `EnsureCreated`.
- **Target-owned catalog tables:** `CatalogDbContext` maps `catalog_imports`, `catalog_sets`, `catalog_oracle_cards`, `catalog_prints`, `catalog_pricing_refreshes`, and `catalog_refresh_signal_evaluations` in `public`, and MUST exclude them from EF Core migrations and `EnsureCreated`. Only the migration role's catalog shape step MAY create, upgrade, or verify them. Target code MAY read or write them only while the target-database marker matches the current server identity and database and the `catalog` row of `grimoire_platform.target_shape_versions` names the current catalog manifest version.
- **Catalog shape manifest v3:** one checked-in exact manifest (`CatalogShape.v3.json`) MUST describe each of the six tables' columns, types, nullability, defaults, primary key, declared foreign keys, checks, and indexes, and require `pg_trgm` and `fuzzystrmatch` in `public`. Beyond the Phoenix shape it MUST add only a nullable `target_job_id bigint` on `catalog_imports` and `catalog_pricing_refreshes`, a nullable `target_snapshot_job_id bigint` on `catalog_refresh_signal_evaluations`, each referencing `grimoire_operations.jobs(id) ON DELETE SET NULL` with an index of its own, and the `ix_catalog_*` read indexes that the read evidence admits. The Phoenix columns `oban_job_id` and `snapshot_job_id` MUST remain, and the target MUST NOT write them. The manifest's only optional element is the three foreign keys from those columns to `public.oban_jobs`: they MUST be present, with `ON DELETE SET NULL`, exactly when `public.oban_jobs` exists, and absent otherwise.
- **Create, upgrade, and verify:** the catalog shape step MUST run in `migrate` under the existing advisory lock and preflight, after the platform migrations (including `target_shape_versions`), the identity manifest step, and the Operations migration step, and before grants. On a database that has none of the six tables, it MUST create the v3 shape and stamp origin `created`, whether the database is created (a create run, or marker origin `created`) or adopted; when `public.oban_jobs` exists, the create path MUST also add the three optional `oban_jobs` foreign keys. On a database stamped `adopted` whose six tables match the Phoenix shape, meaning v3 without the target additions, it MUST apply the additions in one transaction. Otherwise it MUST verify v3 exactly. Only a partial table set, or a full set that matches neither form, MUST be refused with the differing object class, and the refusal MUST change nothing.
- **Catalog preflight:** the step's read-only preflight MUST tolerate a missing `target_shape_versions` table and a missing `grimoire_operations` schema on a first run. When any of the six tables exists, it MUST require the migration role to own all six. When `public.oban_jobs` exists and the step will add or keep foreign keys to it, it MUST require the migration role to own `oban_jobs` or hold `REFERENCES` on it. Either failure MUST refuse with the object class `ownership`. On an adoption run, every catalog refusal MUST happen in preflight, before the identity step stamps the marker. A successful step MUST stamp the `catalog` row with the manifest version, its origin, and the time. A later catalog shape change MUST ship as the next manifest version with a versioned upgrade step in `migrate`.
- **Target-owned collection table:** `CollectionDbContext` maps `public.cards` and MUST exclude it from EF Core migrations and `EnsureCreated`. Only the migration role's collection shape step, ordered after the catalog shape step, MAY create or verify it, as the Collection Feature And Target-Owned Collection Table requirement specifies, and the step SHALL stamp the `collection` row of `grimoire_platform.target_shape_versions`.
- **Shape versions:** a platform migration MUST add `grimoire_platform.target_shape_versions` (`shape text` primary key, `manifest_version text`, `origin text`, `stamped_at timestamptz`). The identity shape MUST keep its version in the target-database marker, unchanged.
- **Extensions:** extensions are per database. The migration role MUST install `pg_trgm` and `fuzzystrmatch` in `public` when the database does not have them, and MUST only verify them when the database already has them. The web role MUST NOT install an extension.
- **Operations schema:** `OperationsDbContext` MUST own the `grimoire_operations` schema through ordinary EF Core migrations applied by the migration role in an Operations migration step that runs after the identity steps and before the catalog shape step. Those migrations MUST also create the Quartz.NET tables from the pinned 4.7.3 PostgreSQL script with the `qrtz_` prefix. No runtime mode MAY provision the scheduler schema.
- **Web-role privileges:** after granting, the migration role MUST prove that the web role, which the web, worker, and command modes share, holds every privilege those processes need. That includes `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the six catalog tables, on `public.cards`, and on `grimoire_operations.jobs`, `TEMPORARY` on the target database for import staging, and `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the `qrtz_` tables. It MUST also prove that the web role has no DDL on `public`, `grimoire_identity`, or `grimoire_operations` (no `CREATE` on those schemas and ownership of no object in them), no `TRUNCATE` on any table, no `REFERENCES` or `TRIGGER` on the `qrtz_` tables or `public.cards`, only `SELECT` on the shape-version record, from which the grants explicitly revoke `INSERT`, `UPDATE`, and `DELETE`, no `DELETE` on `users`, no write on credentials, client and scope registrations, the marker, or migration history, no update or delete on the Data Protection key ring, and no privilege on `users_tokens`, `oauth_` tables, or unadopted `public` tables, including `oban_jobs`. A violation MUST roll back the grants.
- **Migrations:** target EF Core migrations, the shape-version record, the Data Protection key ring, and the `grimoire_identity` and `grimoire_operations` schemas MUST remain in the target database and MUST NOT modify the preserved database.
- **Identity inspection:** an explicit identity inspection command MAY read the preserved database's adopted identity shape and secret-free aggregate inventory through its own read-only connection, and it MUST write to no database. That connection MUST request read-only transactions and check every statement against the read-only command policy, and the command MUST neither require nor resolve the platform connection. When an identity inspection connection is configured, the guard's same-database refusal MUST compare the target database with that connection's database.

#### Scenario: Boot against a clean database
- **WHEN** the migration role and target web start against an empty PostgreSQL 16 database
- **THEN** target-owned platform objects, the adopted identity shape, the identity schema, the v3 catalog shape, the v1 collection shape, the `grimoire_operations` schema, the target credentials, and the declared clients are created, the application becomes ready, and catalog state is reported as `not_ready`

#### Scenario: Create the catalog shape on a created database
- **WHEN** `migrate` runs on a database stamped `created` that has none of the six catalog tables and no `public.oban_jobs`
- **THEN** the migration role creates the six tables exactly as manifest v3 describes, without the optional `oban_jobs` foreign keys, installs `pg_trgm` and `fuzzystrmatch` in `public` when they are absent, and stamps the `catalog` shape row with the v3 manifest version

#### Scenario: Upgrade an adopted Phoenix-shaped catalog in one transaction
- **WHEN** `migrate` runs on a database stamped `adopted` whose six catalog tables match the Phoenix shape, including one built by Phoenix's own migrations
- **THEN** one transaction adds the target job columns, their foreign keys and indexes, and the admitted read indexes, keeps every existing row, Phoenix column value, and `oban_jobs` foreign key, and stamps the `catalog` shape row, and a failure partway leaves the tables and the shape-version record as they were

#### Scenario: Create the catalog shape on an adopted identity-only database
- **WHEN** `migrate` runs on a database stamped `adopted` that has the identity tables but none of the six catalog tables
- **THEN** the migration role creates the v3 catalog shape and stamps the `catalog` shape row with origin `created`

#### Scenario: Create the catalog shape beside a Phoenix job table
- **WHEN** `migrate` runs on a database stamped `adopted` that has `public.oban_jobs` but none of the six catalog tables, and the migration role holds `REFERENCES` on `oban_jobs`
- **THEN** the migration role creates the v3 catalog shape with the three `ON DELETE SET NULL` foreign keys to `oban_jobs` and stamps origin `created`; without that privilege or ownership, the preflight refuses with the object class `ownership` and nothing changes

#### Scenario: Refuse catalog tables the migration role does not own
- **WHEN** `migrate` finds the six catalog tables but the migration role does not own one of them
- **THEN** the catalog preflight refuses with the object class `ownership` before any step writes, and nothing changes

#### Scenario: Run Operations migrations before the catalog shape step
- **WHEN** `migrate` runs on a clean database
- **THEN** the platform migrations create `target_shape_versions`, the Operations step creates `grimoire_operations.jobs`, and only then does the catalog shape step create the tables whose job links reference it

#### Scenario: Refuse a partial or mismatched catalog table set
- **WHEN** `migrate` finds only some of the six catalog tables, or a full set that matches neither manifest v3 nor the Phoenix shape
- **THEN** the catalog shape step refuses with the differing object class before grants, and no table, index, constraint, extension, or shape-version row changes

#### Scenario: Match the optional Phoenix job foreign keys
- **WHEN** the catalog shape step verifies a database where `public.oban_jobs` exists but an audit table lacks its `ON DELETE SET NULL` foreign key to it, or a database without `public.oban_jobs` whose audit table has such a key
- **THEN** the step refuses the shape as a mismatch and changes nothing

#### Scenario: Verify a current catalog shape without change
- **WHEN** `migrate` runs again on a database whose six catalog tables already match manifest v3
- **THEN** the catalog shape step verifies them, applies no DDL, and leaves the `catalog` shape row naming the v3 manifest version

#### Scenario: Refuse catalog access on a shape version mismatch
- **WHEN** the `catalog` shape row is missing or names a manifest version other than the one the running code expects
- **THEN** catalog state is `absent` or `incompatible` respectively, and no catalog read or write reaches the six tables until `migrate` stamps the current version

#### Scenario: Inspect the preserved identity shape read-only
- **WHEN** the owner runs the identity inspection command against the preserved database
- **THEN** it reports the manifest comparison and aggregate counts only, and before-and-after snapshots of that database are identical

#### Scenario: Run identity inspection without a platform connection
- **WHEN** the identity inspection command runs with no platform connection configured
- **THEN** it completes against the inspection connection alone, and a statement other than a read is refused before it reaches the database

#### Scenario: Refuse the identity inspection database as the target
- **WHEN** an identity inspection connection is configured and the platform connection reaches the same server identity and database, under any host alias
- **THEN** the guard refuses before any DDL or DML in every runtime mode that opens the platform connection

#### Scenario: Grant the web role an excess privilege
- **WHEN** a test grant gives the web role any privilege the fact check forbids, such as `TRUNCATE` on a catalog table, `CREATE` on `grimoire_operations`, or any privilege on `public.oban_jobs`
- **THEN** the migration role reports the violation by object class and rolls back the grants

#### Scenario: Prove the web role's catalog and job privileges
- **WHEN** the integration suite connects as the web role after `migrate`
- **THEN** it can select, insert, update, and delete catalog and job rows, create a temporary staging table, and schedule and fire a Quartz trigger, and it cannot create, alter, drop, or truncate any object in `public` or `grimoire_operations`

#### Scenario: Keep target writes off the inspection connection
- **WHEN** the architecture and integration suites examine the Accounts, Catalog, Operations, and Collection persistence configuration
- **THEN** each context resolves only the target-database connection for its runtime mode and never the identity inspection connection

#### Scenario: Run migration steps as the migration role
- **WHEN** the migration mode applies platform, identity, and Operations migrations, runs the catalog and collection shape steps, provisions credentials, and reconciles clients
- **THEN** each step runs as the migration role, while the web, worker, administrator-promotion, `catalog-bootstrap`, `catalog-sync`, and `jobs` modes run as the web role

#### Scenario: Leave no legacy catalog path
- **WHEN** the runtime mode table, configuration binding, architecture tests, and a migrated target database are examined
- **THEN** no `inspect-legacy` mode, `ConnectionStrings:LegacyCatalog` binding, legacy catalog context or connection, or `grimoire_platform.legacy_catalog_verifications` table remains
