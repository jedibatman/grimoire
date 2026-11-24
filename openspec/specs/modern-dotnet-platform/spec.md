# modern-dotnet-platform Specification

## Purpose
TBD - created by archiving change bootstrap-dotnet-platform. Update Purpose after archive.
## Requirements
### Requirement: Feature-First .NET Modular Monolith
The target backend SHALL use the pinned .NET 11 SDK, target the `net11.0` framework, and use one ASP.NET Core composition root organized by feature. Feature internals MUST NOT be referenced by another feature, infrastructure MUST NOT contain product rules, and architecture tests SHALL enforce those dependency boundaries. The target SHALL NOT add a mediator, generic repository, object mapper, or independently deployed service.

#### Scenario: Enforce feature boundaries
- **WHEN** the architecture test suite examines compiled target assemblies
- **THEN** it fails for a cross-feature reference to another feature's internal namespace or for product rules placed in an infrastructure namespace

#### Scenario: Build with the pinned SDK
- **WHEN** a developer or CI builds the target solution with the repository SDK policy
- **THEN** the build uses .NET 11 and produces the single ASP.NET Core host without requiring a workload installation

### Requirement: Direct Target Runtime Boundary
The target application SHALL run directly against its configured PostgreSQL database and MUST NOT proxy requests through Phoenix or accept Phoenix cookies, sessions, Boruta tokens, authorization codes, or refresh tokens. Target authentication SHALL use only target browser-session cookies, upstream OpenID Connect sign-in, and target-issued bearer tokens. A fixed, configuration-selected, or environment-selected principal MUST NOT authenticate a request. Startup MUST fail in every environment when any obsolete `Target:BootstrapPrincipal` configuration key is present.

#### Scenario: Run without Phoenix
- **WHEN** the target application starts with PostgreSQL available and no Phoenix process running
- **THEN** its shell, health endpoints, sign-in, provider endpoints, and available application endpoints operate without contacting Phoenix

#### Scenario: Reject an obsolete development identity setting
- **WHEN** any `Target:BootstrapPrincipal` key is configured in any environment, including Development
- **THEN** startup fails with a configuration error before accepting requests

#### Scenario: Start without a target section
- **WHEN** the web process starts with no `Target` configuration section
- **THEN** startup succeeds, because no required target section remains after the bootstrap principal is removed

#### Scenario: Request a protected endpoint without target credentials
- **WHEN** a Development or non-Development target receives a request to a protected endpoint without a target session or bearer token
- **THEN** the request is unauthenticated and no principal is synthesized

### Requirement: Target-Owned OpenAPI and Failure Contract
ASP.NET Core SHALL generate two deterministic OpenAPI documents. The application document covers every target-owned `/app-api` operation and the `/health/live` and `/health/ready` operations, and is the source of the generated browser contract. The public document covers `GET /api/health` and every implemented `/api/v1/**` operation and declares the bearer authorization-code security scheme. The target serves the committed, drift-checked public document at `/api/openapi` rather than generating it per request, and serves no other OpenAPI document. Neither document may contain an operation that belongs in the other. Target application API and health failures MUST use RFC 9457 Problem Details with a trace identifier. Target `/api/v1/**` failures MUST use the public API `errors` envelope. OAuth and OpenID Connect protocol endpoints MUST use their protocol error formats and SHALL be excluded from both documents. The one exception is the closed identity readiness gate: the browser-facing authorization endpoints and `/auth/**` then return `urn:grimoire:problem:identity-unavailable` Problem Details with status `503`, because no client has been validated for a protocol redirect. The upstream sign-in and link starts and their completion endpoint are top-level browser navigations, so they instead redirect with `303` to a fixed first-party page carrying a `reason`, never to a provider. Every upstream start refusal likewise redirects to a fixed page with a `reason` instead of returning a problem body. The build MUST detect drift in either document or in the generated browser contract.

#### Scenario: Regenerate an unchanged contract
- **WHEN** contract generation runs twice against unchanged target source
- **THEN** both OpenAPI documents and the generated browser schema are byte-for-byte stable

#### Scenario: Return an unexpected target failure
- **WHEN** a target endpoint outside `/api/v1/**` encounters an unhandled exception outside the developer exception page
- **THEN** it returns Problem Details with a trace identifier and does not expose a stack trace, secret, connection string, or request body

#### Scenario: Return an unexpected public API failure
- **WHEN** an `/api/v1/**` endpoint encounters an unhandled exception outside the developer exception page
- **THEN** it returns `500` with the `errors` envelope and an `X-Trace-Id` header matching the request log, and does not expose a stack trace, secret, connection string, or request body

#### Scenario: Return a protocol error
- **WHEN** the target token endpoint rejects a request
- **THEN** it returns the OAuth `error` and `error_description` JSON body with no-store caching instead of Problem Details, and the operation is absent from both OpenAPI documents

#### Scenario: Keep the documents separate
- **WHEN** the contract tests examine both committed documents
- **THEN** the application document contains no `/api/v1` operation and the public document contains no `/app-api`, browser, or protocol operation

### Requirement: Accounts Feature Owns Target Identity
The target backend SHALL implement identity in one `Accounts` feature that owns users, external identities, browser sessions, one-time tokens, passwords, settings, upstream OpenID Connect, the first-party provider, clients, credentials, and authorization policies. Other features MUST use only the published Accounts contracts: the current-user accessor, policy names, and the `/api/v1` failure writer. Architecture tests MUST fail on any other cross-feature reference to Accounts internals. The target SHALL NOT use ASP.NET Core Identity user or sign-in managers or their default tables.

#### Scenario: Reference Accounts internals from another feature
- **WHEN** a non-Accounts feature type references an Accounts internal namespace or persistence type
- **THEN** the architecture test suite fails and names the offending reference

#### Scenario: Read the current user from another feature
- **WHEN** a feature endpoint needs the caller's identifier, administrator status, product tier, or locale
- **THEN** it obtains them through the Accounts current-user contract resolved from the current persisted user

### Requirement: Catalog Read Feature
The target SHALL implement catalog reads in one `Catalog` feature with one read service behind two transports:

- `/api/v1/catalog/mtg/**` for bearer clients, through the shared `catalog:read` bearer policy and the public `errors` envelope;
- `/app-api/catalog/mtg/cards`, `/cards/{id}`, `/cards/{id}/prints`, `/prints/{id}`, and `/filter-options` for the browser application, through the authenticated-session policy and Problem Details.

Both transports MUST return the same representations for the same request and locale. The `/api/v1` catalog routes MUST be mapped as literal routes that take precedence over the anonymous `/api/v1/{**path}` `404` fallback. Catalog reads MUST use `CatalogDbContext` on the target platform connection without change tracking and honor request cancellation. They MUST also refuse service with the catalog-unavailable outcome while the catalog state is `absent`, `incompatible`, or `not_ready`.

Reads MUST be enabled only while the target-database marker matches the current server identity and database and the `catalog` shape-version row names the current manifest version. A row that names another manifest version MUST leave the catalog `incompatible` until `migrate` runs again. A permission failure (`42501`) during a read MUST produce the catalog-unavailable outcome, never an unexpected error. The read path MUST issue no write. The feature MUST publish a readiness contract reporting general and Commander catalog readiness for other features. Presentation that depends on the date MUST use an injectable clock.

#### Scenario: Serve the same result to both transports
- **WHEN** a signed-in browser and a bearer client with `catalog:read` request the same catalog search, detail, grouped prints, or print with the same locale
- **THEN** both receive identical representations, wrapped in each transport's success shape

#### Scenario: Refuse a bearer token on the browser transport
- **WHEN** a caller with a valid bearer token and no target session requests an `/app-api/catalog/mtg/**` route
- **THEN** the target returns `401` Problem Details without reading the catalog

#### Scenario: Prefer a literal catalog route over the fallback
- **WHEN** a caller requests an `/api/v1/catalog/mtg/**` operation with any credentials
- **THEN** the catalog endpoint answers with its own outcome, and only paths without a literal route reach the `/api/v1` `404` fallback

#### Scenario: Read through an outdated catalog shape version
- **WHEN** the `catalog` shape-version row names an earlier manifest version
- **THEN** catalog state is `incompatible` with a reason requiring `migrate`, and catalog reads return the catalog-unavailable outcome

#### Scenario: Leave no bootstrap catalog route
- **WHEN** the route table and both OpenAPI documents are examined
- **THEN** no `/app-api/bootstrap/**` route, bootstrap tag, or bootstrap operation remains

#### Scenario: Lose a catalog privilege at runtime
- **WHEN** the web role loses `SELECT` on a catalog table while the catalog is `available` and a catalog read runs
- **THEN** the read returns the catalog-unavailable outcome with a trace identifier instead of an unexpected-error response

#### Scenario: Read the catalog without writing
- **WHEN** the integration suite runs every catalog read operation on both transports while capturing the statements issued on the platform connection
- **THEN** every statement is a read, and no catalog, job, or audit row changes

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

### Requirement: Operations Feature Owns Durable Execution
The target backend SHALL implement durable execution in one `Operations` feature. It owns the job record `grimoire_operations.jobs`, the Quartz.NET scheduler and its store, job dispatch, recovery, reconciliation, and retention, and it MUST contain no catalog or other product rules. Other features MUST use only the published Operations contracts:

- `IJobEnqueuer`, which enqueues on the caller's open transaction and returns the job and a conflict flag;
- `IJobHandler<TArgs>`, registered once per job kind;
- `IJobReader`, which serves job summaries;
- `IJobRecovery`, which runs administrator retry and cancel.

The administrator console, job-detail, import, pricing, retry, and cancel endpoints are catalog operations and live in the Catalog feature, which reaches Operations only through these contracts.

Architecture tests MUST fail on any other reference to Operations internals, and on any reference from Operations to the Catalog feature. The `Quartz` package MUST be pinned centrally at exactly 4.7.3, and the empty 4.x companion packages (`Quartz.Extensions.DependencyInjection`, `Quartz.Extensions.Hosting`, and `Quartz.Serialization.SystemTextJson`) MUST NOT be referenced. The Quartz store MUST be clustered under scheduler name `grimoire`, in `grimoire_operations` with the `qrtz_` prefix, with schema provisioning set to validate only.

- **Worker mode:** the `worker` runtime mode is a mode of the same host and image, not an independently deployed service, and it MUST follow the web mode's guard policy. It MUST wait for the readiness gate before it reads or changes job state. Then it MUST register the recurring schedules idempotently and start the scheduler. It MUST NOT run web hosted services such as Accounts pruning. Exactly one worker is supported locally.
- **Web and enqueueing command modes:** the web mode, and the `catalog-sync` and `jobs` modes, MUST register an unstarted scheduler, used only to schedule triggers inside enlisted transactions, and MUST resolve it only after the readiness gate opens. Each enlistment scope MUST be disposed after its transaction commits. They MUST never start the scheduler or execute a job.

#### Scenario: Reference Operations internals from another feature
- **WHEN** a non-Operations feature type references an Operations internal namespace, persistence type, or Quartz type
- **THEN** the architecture test suite fails and names the offending reference

#### Scenario: Keep product rules out of Operations
- **WHEN** an Operations type references a Catalog feature type
- **THEN** the architecture test suite fails and names the offending reference

#### Scenario: Restore the pinned scheduler packages
- **WHEN** the target solution restores and builds under the warnings-as-errors and NuGet audit policy
- **THEN** every Quartz package resolves at 4.7.3 from a central pin, and no project declares its own Quartz version

#### Scenario: Start the worker before the readiness gate opens
- **WHEN** the worker starts while the platform database is pending or the guard, shape check, or credential audit has not passed
- **THEN** it registers no schedule, starts no scheduler, and executes no job until the gate opens, and then it proceeds without a restart

#### Scenario: Register schedules on every worker start
- **WHEN** the worker starts twice against the same database
- **THEN** each recurring schedule exists exactly once after the second start

#### Scenario: Never execute a job in the web process
- **WHEN** the web process enqueues a job while a started worker and the web process's unstarted scheduler share the store
- **THEN** the web scheduler is never started, and the job executes once, in the worker

#### Scenario: Provision the scheduler store by migration only
- **WHEN** `migrate` applies the Operations migrations and the worker then starts
- **THEN** the `qrtz_` tables exist in `grimoire_operations` as the pinned 4.7.3 script defines them, and the worker creates and alters no schema object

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

### Requirement: Pure Game Rules Library
The target SHALL host its MTG rules kernel in one pure class library, `Grimoire.GameRules`, beside the single ASP.NET Core composition root. The library is the only backend project that is not the composition root, and it SHALL NOT be a feature, a feature module, or an independently deployed service.

- **References:** the library MUST have no package or project references, MUST reference only assemblies of the shared .NET framework, and MUST use only allowlisted framework types and members. It therefore cannot reference ASP.NET Core, EF Core, Npgsql, `Microsoft.Extensions.*`, or `Grimoire.Server`.
- **Ambient state:** it MUST NOT read a clock, a random source, the environment, the file system, or the network. It MUST NOT convert to or from local time. It MUST NOT hold mutable static state, and a static array counts as mutable.
- **Culture:** it MUST NOT use the current culture. Culture-sensitive comparison, formatting, and case-mapping calls SHALL fail the build, and no library source, project setting, or applicable analyzer configuration MAY suppress or lower those rules. Numbers SHALL be formatted only with the invariant culture, and case-insensitive regular expressions SHALL NOT be used.
- **Ordering:** no hash code SHALL decide an order or an output. The library MUST NOT use a hash-ordered collection (a hashed dictionary or set, whether immutable, frozen, concurrent, or mutable), because such collections enumerate in an order that varies by process. Every keyed collection SHALL be a sorted collection with ordinal string comparison. Ordinal comparison through the framework's ordinal comparer SHALL be the only string ordering. Every sort SHALL be stable and SHALL name its comparer; unstable sorts, and sorts or minimums or maximums that fall back to a default comparer for strings or generic keys, are forbidden.
- **Vocabulary:** the identifiers and comments of the library's and its tests' sources SHALL NOT name an earlier implementation, its languages or runtimes, or migration-only vocabulary. String literals and test data are exempt, so card and format names stay usable.
- **Public surface:** its public types and members SHALL be pinned by a checked-in surface list, so that every change to them is reviewed.
- **Consumers:** only the `Decks` and `Playtesting` features MAY reference the library, through its public surface. The reference rule SHALL inspect method bodies, including asynchronous methods and top-level statements, as well as signatures.
- **Enforcement:** architecture tests SHALL enforce each rule. The scans SHALL read every metadata table that can name a type or member, include compiler-generated code, and fall back to source scans where compiled metadata cannot show a rule. Each scan SHALL be proven against probe types or files that it must report exactly.

#### Scenario: The library references a forbidden assembly
- **WHEN** the architecture tests find a package or project reference in the library project, a referenced assembly outside the shared framework, or a referenced type or member outside the allowlist
- **THEN** the tests fail and name the reference

#### Scenario: The library calls an ambient source
- **WHEN** the IL scan finds a member reference to a clock, local-time conversion, random source, environment, file, network, thread, current-culture, or hash-code API
- **THEN** the tests fail and name the calling type and member

#### Scenario: The library uses a hash-ordered collection or a non-ordinal string order
- **WHEN** the scans find any of these:
  - a reference to a hashed dictionary or set type;
  - a sorted collection created without the library's ordinal comparer;
  - an unstable sort;
  - a comparer-less sort, minimum, maximum, or binary search over strings or generic keys;
  - a string comparison other than the ordinal comparer;
  - a case-insensitive regular expression.
- **THEN** the tests fail and name the calling type and member or the source file

#### Scenario: A build setting weakens the analyzers
- **WHEN** the library project, a library source file, or an analyzer configuration file that applies to the library suppresses a warning, stops treating warnings as errors, overrides the analysis level or mode, lowers a diagnostic's severity, or sets a code-quality option
- **THEN** the tests fail and name the file and setting

#### Scenario: Sources use replaced-technology vocabulary
- **WHEN** the vocabulary scan finds a banned word in an identifier or comment of a library or library-test source file
- **THEN** the tests fail and name the file, line, and word

#### Scenario: The public surface changes
- **WHEN** a public type or member of the library is added, removed, or changed without updating the checked-in surface list
- **THEN** the surface test fails until the list is updated in a reviewed change

#### Scenario: Another feature references the library
- **WHEN** a feature other than `Decks` or `Playtesting` references a type from `Grimoire.GameRules`, in a signature, a method body, or an asynchronous method
- **THEN** the architecture tests fail

#### Scenario: A scan misses a probe
- **WHEN** a purity, vocabulary, or reference-boundary scan runs over its probes
- **THEN** it reports exactly the violations the probes contain, or the tests fail

