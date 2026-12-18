# modern-dotnet-platform Specification

## Purpose
TBD - created by archiving change bootstrap-dotnet-platform. Update Purpose after archive.
## Requirements
### Requirement: Feature-First .NET Modular Monolith
The application backend SHALL use the pinned .NET 11 SDK, target the `net11.0` framework, and use one ASP.NET Core composition root organized by feature. Feature internals MUST NOT be referenced by another feature, infrastructure MUST NOT contain product rules, and architecture tests SHALL enforce those dependency boundaries. The application SHALL NOT add a mediator, generic repository, object mapper, or independently deployed service.

#### Scenario: Enforce feature boundaries
- **WHEN** the architecture test suite examines the compiled application assemblies
- **THEN** it fails for a cross-feature reference to another feature's internal namespace or for product rules placed in an infrastructure namespace

#### Scenario: Build with the pinned SDK
- **WHEN** a developer or CI builds the solution with the repository SDK policy
- **THEN** the build uses .NET 11 and produces the single ASP.NET Core host without requiring a workload installation

### Requirement: Catalog Read Feature
The application SHALL implement catalog reads in one `Catalog` feature with one read service behind two transports:

- `/api/v1/catalog/mtg/**` for bearer clients, through the shared `catalog:read` bearer policy and the public `errors` envelope;
- `/app-api/catalog/mtg/cards`, `/cards/{id}`, `/cards/{id}/prints`, `/cards/{id}/rules-support`, `/prints/{id}`, `/filter-options`, `/rules-support/formats`, `/rules-support/formats/{format}`, and `/rules-support/formats/{format}/cards` for the browser application, through the authenticated-session policy and Problem Details.

Both transports MUST return the same representations for the same request and locale. The `/api/v1` catalog routes MUST be mapped as literal routes that take precedence over the anonymous `/api/v1/{**path}` `404` fallback. Catalog reads MUST use `CatalogDbContext` on the platform connection without change tracking and honor request cancellation, except that a shared rules support snapshot build and a shared keyword browse index build (catalog-management "Keyword Browse Index") are exempt: a cancelled request stops waiting for the build, and the build continues until the host stops. They MUST also refuse service with the catalog-unavailable outcome while the catalog state is `absent`, `incompatible`, or `not_ready`. Rules support reads MUST additionally refuse service with the rules-support-unavailable outcome, `503` with the `urn:grimoire:problem:rules-support-unavailable` problem type and its `reason` on the browser transport and with `errors.reason` on the bearer transport, while catalog-management "Card Rules Support Read Model" reports rules support unavailable.

Reads MUST be enabled only while the database marker matches the current server identity and database and the `catalog` shape-version row names the current manifest version. A row that names another manifest version MUST leave the catalog `incompatible` until `migrate` runs again. A permission failure (`42501`) during a read MUST produce the catalog-unavailable outcome, never an unexpected error. The read path MUST issue no write. The feature MUST publish a readiness contract reporting general and Commander catalog readiness for other features, and a mechanic support contract with three reads. Capability presence answers every capability of the embedded taxonomy, in taxonomy order, with its present flag and its rule anchors. Keyword coverage answers, for each given set of catalog keyword names, the card rules support state (`available` or `unavailable`) and, while `available`, the number of distinct Oracle cards legal or restricted in Commander whose stored keyword list holds a keyword equal to any name in the set and the number of those counted as covered under catalog-management "Card Rules Support Read Model"; it MUST be computed from the same snapshot as the rules support reads, awaiting the same shared build and reporting a remembered build failure or an unavailable support manifest as `unavailable`. Keyword coverage MUST also answer `unavailable` while the catalog state is `absent`, `incompatible`, or `not_ready`, and when a permission failure (`42501`) ends its read. Keyword equality here, and in the keyword filter, means equal after both names are lowercased in .NET with `ToLowerInvariant`, as the Oracle compiler lowers catalog keywords, and compared ordinally; catalog search text keeps its own case mapping. Keyword cards answers, given catalog keyword names and a limit of at most 24, the catalog state and, while the catalog is `available`, the total number of concepts the keyword-filtered browse matches and that browse's first concepts up to the limit, in browse order, each with its identifier, name, type line, mana cost, and thumbnail image address; it MUST apply exactly the keyword filter of "Print-Aware Catalog Filtering" and the same browse exclusions as the list operation. Presentation that depends on the date MUST use an injectable clock.

#### Scenario: Serve the same result to both transports
- **WHEN** a signed-in browser and a bearer client with `catalog:read` request the same catalog search, detail, grouped prints, print, or rules support read with the same locale
- **THEN** both receive identical representations, wrapped in each transport's success shape

#### Scenario: Refuse a bearer token on the browser transport
- **WHEN** a caller with a valid bearer token and no browser session requests an `/app-api/catalog/mtg/**` route
- **THEN** the application returns `401` Problem Details without reading the catalog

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
- **WHEN** the integration suite runs every catalog read operation, rules support reads included, on both transports while capturing the statements issued on the platform connection
- **THEN** every statement is a read, and no catalog, job, or audit row changes

#### Scenario: Cancel a request that waits for a snapshot build
- **WHEN** a browser cancels a format request while it waits for a rules support snapshot build
- **THEN** the request ends, the build continues, and a later request is served from the built snapshot

#### Scenario: Read rules support from a misconfigured seed directory
- **WHEN** a signed-in browser requests a rules support route while `Catalog:SeedDirectory` holds no support manifest
- **THEN** the application returns `503` Problem Details of type `urn:grimoire:problem:rules-support-unavailable` with reason `manifest_missing`, and the other catalog routes still answer normally

#### Scenario: Read keyword cards through the published contract
- **WHEN** another feature asks the mechanic support contract for the keyword cards of two catalog keyword names with a limit of 12 while the catalog is `available`
- **THEN** it receives the same total and the same first 12 concepts, in the same order, as the list operation filtered by those two keywords returns on its first page

#### Scenario: Count a keyword set once per card
- **WHEN** another feature asks for the keyword coverage of a set of two keyword names while the support data is `available`, and one Commander-legal card holds both, one of them with different letter case
- **THEN** that card is counted once in the total, and once in the covered count when it counts as covered

#### Scenario: Ask for keyword coverage while rules support is unavailable
- **WHEN** another feature asks for keyword coverage while the support manifest is unavailable, the snapshot build for the current import has failed, or the catalog is `not_ready`
- **THEN** the contract answers `unavailable` without counts, and the keyword cards read still answers

#### Scenario: Read keyword cards before the catalog is ready
- **WHEN** another feature asks the mechanic support contract for keyword cards while the catalog is `absent`, `incompatible`, or `not_ready`
- **THEN** it receives that catalog state and no total or concepts, and no catalog table is read

#### Scenario: Cancel a request that waits for a keyword browse index build
- **WHEN** a glossary detail request is cancelled while its example cards wait for a keyword browse index build
- **THEN** the request ends, the build continues, and a later request is served from the built index

### Requirement: Operations Feature Owns Durable Execution
The application backend SHALL implement durable execution in one `Operations` feature. It owns the job record `grimoire_operations.jobs`, the Quartz.NET scheduler and its store, job dispatch, recovery, reconciliation, and retention, and it MUST contain no catalog or other product rules. Other features MUST use only the published Operations contracts:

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
- **WHEN** the solution restores and builds under the warnings-as-errors and NuGet audit policy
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

### Requirement: Pure Game Rules Library
The application SHALL host its MTG rules kernel in one pure class library, `Grimoire.GameRules`, beside the single ASP.NET Core composition root. The library is the only backend project that is not the composition root, and it SHALL NOT be a feature, a feature module, or an independently deployed service.

- **References:** the library MUST have no package or project references, MUST reference only assemblies of the shared .NET framework, and MUST use only allowlisted framework types and members. It therefore cannot reference ASP.NET Core, EF Core, Npgsql, `Microsoft.Extensions.*`, or `Grimoire.Server`.
- **Ambient state:** it MUST NOT read a clock, a random source, the environment, the file system, or the network. It MUST NOT convert to or from local time. It MUST NOT hold mutable static state, and a static array counts as mutable.
- **Culture:** it MUST NOT use the current culture. Culture-sensitive comparison, formatting, and case-mapping calls SHALL fail the build, and no library source, project setting, or applicable analyzer configuration MAY suppress or lower those rules. Numbers SHALL be formatted only with the invariant culture, and case-insensitive regular expressions SHALL NOT be used.
- **Ordering:** no hash code SHALL decide an order or an output. The library MUST NOT use a hash-ordered collection (a hashed dictionary or set, whether immutable, frozen, concurrent, or mutable), because such collections enumerate in an order that varies by process. Every keyed collection SHALL be a sorted collection with ordinal string comparison. Ordinal comparison through the framework's ordinal comparer SHALL be the only string ordering. Every sort SHALL be stable and SHALL name its comparer; unstable sorts, and sorts or minimums or maximums that fall back to a default comparer for strings or generic keys, are forbidden.
- **Vocabulary:** the identifiers and comments of the library's and its tests' sources SHALL NOT name an earlier implementation, its languages or runtimes, or migration-only vocabulary. String literals and test data are exempt, so card and format names stay usable.
- **Public surface:** its public types and members SHALL be pinned by a checked-in surface list, so that every change to them is reviewed.
- **Consumers:** only the `Catalog`, `Decks`, and `Playtesting` features MAY reference the library, through its public surface. `Catalog` MAY use only the library's read surface: the support manifest model (`SupportManifest` and `SupportManifestParse`), to read, parse, and hold the committed support manifest, excluding `SupportManifest.Assess` and `SupportManifest.FromRows`; the `CatalogCardFacts` and `CatalogCardFace` records, which it MAY construct; `CapabilityBundle.Decide` and its `CardSupportDecision`, to show one card's support exactly as a bundle would grant it; the published reason sets `CapabilityUnsupportedReasons.All`, `SupportTierReasons.All`, and `CompilationReasons.All`; and, read-only, the public types reachable from those members' signatures, such as `SupportAssessment` and `CardCapability` with its records. `Catalog` MUST NOT assess, compile, or grant a card except by calling `CapabilityBundle.Decide`, MUST NOT build a capability bundle, and MUST NOT construct a reachable type. The reference rule SHALL inspect method bodies, including asynchronous methods and top-level statements, as well as signatures.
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
- **WHEN** a feature other than `Catalog`, `Decks`, or `Playtesting` references a type from `Grimoire.GameRules`, in a signature, a method body, or an asynchronous method
- **THEN** the architecture tests fail

#### Scenario: A scan misses a probe
- **WHEN** a purity, vocabulary, or reference-boundary scan runs over its probes
- **THEN** it reports exactly the violations the probes contain, or the tests fail

#### Scenario: Catalog reads the support manifest through the library
- **WHEN** the architecture suite examines the `Catalog` feature's references to `Grimoire.GameRules`
- **THEN** it passes for the read surface, including construction of the card facts and face records and member reads of the types reachable from the read surface's signatures, and fails on a call to `SupportManifest.Assess`, on construction of a reachable type such as `CardCapability`, and on any other library type or member

### Requirement: Self-Contained Runtime Boundary
The application SHALL run directly against its configured PostgreSQL database and MUST NOT proxy requests to another application or accept cookies, sessions, bearer tokens, authorization codes, or refresh tokens that it did not issue. Authentication SHALL use only the application's own browser-session cookies, upstream OpenID Connect sign-in, and bearer tokens the application issued. A fixed, configuration-selected, or environment-selected principal MUST NOT authenticate a request.

#### Scenario: Run with only its own database
- **WHEN** the application starts with its PostgreSQL database available and no other application running
- **THEN** its shell, health endpoints, sign-in, provider endpoints, and available application endpoints operate without contacting another application

#### Scenario: Request a protected endpoint without credentials
- **WHEN** the application, in Development or any other environment, receives a request to a protected endpoint without a browser session or bearer token
- **THEN** the request is unauthenticated and no principal is synthesized

#### Scenario: Configure a principal by name
- **WHEN** a configuration key or environment variable names a user or principal in any environment
- **THEN** a request without a browser session or bearer token stays unauthenticated

### Requirement: OpenAPI and Failure Contract
ASP.NET Core SHALL generate two deterministic OpenAPI documents. The application document covers every `/app-api` operation and the `/health/live` and `/health/ready` operations, and is the source of the generated browser contract. The public document covers `GET /api/health` and every implemented `/api/v1/**` operation and declares the bearer authorization-code security scheme. The application serves the committed, drift-checked public document at `/api/openapi` rather than generating it per request, and serves no other OpenAPI document. Neither document may contain an operation that belongs in the other. Application API and health failures MUST use RFC 9457 Problem Details with a trace identifier. `/api/v1/**` failures MUST use the public API `errors` envelope. OAuth and OpenID Connect protocol endpoints MUST use their protocol error formats and SHALL be excluded from both documents. The one exception is the closed identity readiness gate: the browser-facing authorization endpoints and `/auth/**` then return `urn:grimoire:problem:identity-unavailable` Problem Details with status `503`, because no client has been validated for a protocol redirect. The upstream sign-in and link starts and their completion endpoint are top-level browser navigations, so they instead redirect with `303` to a fixed first-party page carrying a `reason`, never to a provider. Every upstream start refusal likewise redirects to a fixed page with a `reason` instead of returning a problem body. The build MUST detect drift in either document or in the generated browser contract.

#### Scenario: Regenerate an unchanged contract
- **WHEN** contract generation runs twice against unchanged source
- **THEN** both OpenAPI documents and the generated browser schema are byte-for-byte stable

#### Scenario: Return an unexpected application failure
- **WHEN** an endpoint outside `/api/v1/**` encounters an unhandled exception outside the developer exception page
- **THEN** it returns Problem Details with a trace identifier and does not expose a stack trace, secret, connection string, or request body

#### Scenario: Return an unexpected public API failure
- **WHEN** an `/api/v1/**` endpoint encounters an unhandled exception outside the developer exception page
- **THEN** it returns `500` with the `errors` envelope and an `X-Trace-Id` header matching the request log, and does not expose a stack trace, secret, connection string, or request body

#### Scenario: Return a protocol error
- **WHEN** the token endpoint rejects a request
- **THEN** it returns the OAuth `error` and `error_description` JSON body with no-store caching instead of Problem Details, and the operation is absent from both OpenAPI documents

#### Scenario: Keep the documents separate
- **WHEN** the contract tests examine both committed documents
- **THEN** the application document contains no `/api/v1` operation and the public document contains no `/app-api`, browser, or protocol operation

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
The application SHALL use eight separately owned database contexts, all connected only to the application database: the platform context, the Accounts identity context, the Catalog context (`CatalogDbContext`), the Operations context (`OperationsDbContext`), the Collection context (`CollectionDbContext`), the Decks context (`DecksDbContext`), the Analytics context (`AnalyticsDbContext`), and the Playtesting context (`PlaytestingDbContext`). In the migration mode, every context, the Data Protection key repository, and the provider stores MUST use the migration-role connection. In the web, worker, administrator-promotion, `grant-analytics`, `catalog-bootstrap`, `catalog-sync`, `jobs`, `rules-ingest`, `banlist-ingest`, and `playtest-coverage` modes, they MUST use the platform connection, which authenticates as the web role; `playtest-coverage` uses it only through read-only database sessions. No runtime mode connects to any other database, and the application SHALL have no inspection mode, inspection connection, or second database connection setting.

- **Owned identity tables:** the Accounts context MAY write `users` and `external_identities` only on a database whose database marker matches the current server identity and database. The identity shape step of the migration role MUST be the only code that creates or verifies them, as the Identity Persistence And Database Guard requirement specifies, and they MUST be excluded from EF Core migrations and `EnsureCreated`.
- **Owned catalog tables:** `CatalogDbContext` maps `catalog_imports`, `catalog_sets`, `catalog_oracle_cards`, `catalog_prints`, `catalog_pricing_refreshes`, and `catalog_refresh_signal_evaluations` in `public`, and MUST exclude them from EF Core migrations and `EnsureCreated`. Only the migration role's catalog shape step MAY create or verify them. Application code MAY read or write them only while the database marker matches the current server identity and database and the `catalog` row of `grimoire_platform.shape_versions` names the current catalog manifest version.
- **Catalog shape manifest v1:** one checked-in exact manifest (`CatalogShape.v1.json`) MUST describe each of the six tables' columns, types, nullability, defaults, primary key, declared foreign keys, checks, and indexes, and require `pg_trgm` and `fuzzystrmatch` in `public`. It MUST include a nullable `job_id bigint` on `catalog_imports` and `catalog_pricing_refreshes` and a nullable `snapshot_job_id bigint` on `catalog_refresh_signal_evaluations`, each referencing `grimoire_operations.jobs(id) ON DELETE SET NULL` with an index of its own, and the `ix_catalog_*` read indexes that the read evidence admits. The manifest has no optional element.
- **Create and verify:** the catalog shape step MUST run in `migrate` under the existing advisory lock and preflight, after the platform migrations (including `shape_versions`), the identity shape step, and the Operations migration step, and before grants. On a database that has none of the six tables, it MUST create the v1 shape. When all six exist, it MUST verify v1 exactly. A partial table set, or a full set that does not match v1, MUST be refused with the differing object class, and the refusal MUST change nothing.
- **Catalog preflight:** the step's read-only preflight MUST tolerate a missing `shape_versions` table and a missing `grimoire_operations` schema on a first run. When any of the six tables exists, it MUST require the migration role to own all six, and refuse otherwise with the object class `ownership`. Every refusal of an existing catalog shape MUST happen in preflight, before any step of the run writes. A successful step MUST stamp the `catalog` row with the manifest version and the time. A later catalog shape change MUST ship as the next manifest version with a versioned upgrade step in `migrate`.
- **Owned collection table:** `CollectionDbContext` maps `public.cards` and MUST exclude it from EF Core migrations and `EnsureCreated`. Only the migration role's collection shape step, ordered after the catalog shape step, MAY create or verify it, as the Collection Feature And Collection Table requirement specifies, and the step SHALL stamp the `collection` row of `grimoire_platform.shape_versions`.
- **Owned deck tables:** `DecksDbContext` maps `decks`, `deck_entries`, `deck_commanders`, `mtg_banlist_snapshots`, and `mtg_banlist_entries` in `public` and MUST exclude them from EF Core migrations and `EnsureCreated`. Only the migration role's deck shape step, ordered after the collection shape step, MAY create or verify them, as the Decks Feature Owns Deck Persistence requirement specifies, and the step SHALL stamp the `decks` row of `grimoire_platform.shape_versions`.
- **Owned analytics tables:** `AnalyticsDbContext` maps `collection_value_snapshots`, `collection_value_snapshot_positions`, and `product_events` in `public` and MUST exclude them from EF Core migrations and `EnsureCreated`. Only the migration role's analytics shape step, ordered after the collection and deck shape steps, MAY create or verify them, as the Analytics Feature And Analytics Tables requirement specifies, and the step SHALL stamp the `analytics` row of `grimoire_platform.shape_versions`.
- **Owned ruleset tables:** `PlaytestingDbContext` maps `mtg_rulesets`, `mtg_rule_entries`, and `mtg_rule_texts` in `public`, and a write mapping of `mtg_banlist_snapshots` and `mtg_banlist_entries`, and MUST exclude all five from EF Core migrations and `EnsureCreated`. Only the migration role's rules shape step, ordered after the deck shape step, MAY create or verify the two ruleset tables, and only the rules text shape step, ordered after the rules shape step, MAY create or verify `mtg_rule_texts`, as the Playtesting Feature Owns Sessions And Rules Persistence requirement specifies. The steps SHALL stamp the `rules` and `rules_text` rows of `grimoire_platform.shape_versions`. The banlist tables stay in the deck shape, and `PlaytestingDbContext` only adds their rows through the `Playtesting` banlist writer.
- **Shape versions:** a platform migration MUST create `grimoire_platform.shape_versions` (`shape text` primary key, `manifest_version text`, `stamped_at timestamptz`). The identity shape keeps its version in the database marker.
- **Extensions:** extensions are per database. The migration role MUST install `pg_trgm` and `fuzzystrmatch` in `public` when the database does not have them, and MUST only verify them when the database already has them. The web role MUST NOT install an extension.
- **Operations schema:** `OperationsDbContext` MUST own the `grimoire_operations` schema through ordinary EF Core migrations applied by the migration role in an Operations migration step that runs after the identity steps and before the catalog shape step. Those migrations MUST also create the Quartz.NET tables from the pinned 4.7.3 PostgreSQL script with the `qrtz_` prefix. No runtime mode MAY provision the scheduler schema.
- **Web-role privileges:** after granting, the migration role MUST prove that the web role, which the web, worker, and command modes share, holds every privilege those processes need. That includes `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the six catalog tables, on `public.cards`, on `decks`, `deck_entries`, and `deck_commanders`, and on `grimoire_operations.jobs`, `SELECT` and `INSERT` on `mtg_banlist_snapshots`, `mtg_banlist_entries`, `mtg_rulesets`, `mtg_rule_entries`, and `mtg_rule_texts`, `SELECT`, `INSERT`, and `UPDATE` on `collection_value_snapshots`, `SELECT`, `INSERT`, and `DELETE` on `collection_value_snapshot_positions`, `SELECT` and `INSERT` on `product_events`, `TEMPORARY` on the application database for import staging, and `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on the `qrtz_` tables. It MUST also prove that the web role has no DDL on `public`, `grimoire_identity`, or `grimoire_operations` (no `CREATE` on those schemas and ownership of no object in them), no `TRUNCATE` on any table, no `REFERENCES` or `TRIGGER` on the `qrtz_` tables, `public.cards`, the five deck tables, the three analytics tables, or the three ruleset tables, no `UPDATE` or `DELETE` on either banlist table or any ruleset table, no `DELETE` on `collection_value_snapshots` or `product_events`, no `UPDATE` on `collection_value_snapshot_positions` or `product_events`, only `SELECT` on the shape-version record, from which the grants explicitly revoke `INSERT`, `UPDATE`, and `DELETE`, no `DELETE` on `users`, no write on credentials, client and scope registrations, the marker, or migration history, no update or delete on the Data Protection key ring, and no privilege on any `public` table that is not registered as an owned table. A violation MUST roll back the grants.
- **Migrations:** EF Core migrations, the shape-version record, the Data Protection key ring, and the `grimoire_identity` and `grimoire_operations` schemas MUST live in the application database. The platform and Accounts contexts each start from a single baseline migration.

#### Scenario: Boot against a clean database
- **WHEN** the migration role and the web process start against an empty PostgreSQL 16 database
- **THEN** the platform objects, the identity tables, the identity schema, the v1 catalog shape, the v1 collection shape, the v1 deck shape, the v1 analytics shape, the v1 rules shape, the v1 rules text shape, the `grimoire_operations` schema, the provider credentials, and the declared clients are created, the application becomes ready, and catalog state is reported as `not_ready`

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
- **WHEN** the architecture and integration suites examine the runtime mode table, the configuration binding, and the Accounts, Catalog, Operations, Collection, Decks, Analytics, and Playtesting persistence configuration
- **THEN** each context resolves only the application database connection for its runtime mode, and no inspection mode, inspection connection, or second database connection setting exists

#### Scenario: Run migration steps as the migration role
- **WHEN** the migration mode applies platform, identity, and Operations migrations, runs the catalog, collection, deck, analytics, rules, and rules text shape steps, provisions credentials, and reconciles clients
- **THEN** each step runs as the migration role, while the web, worker, administrator-promotion, `grant-analytics`, `catalog-bootstrap`, `catalog-sync`, `jobs`, `rules-ingest`, `banlist-ingest`, and `playtest-coverage` modes run as the web role

### Requirement: Collection Feature And Collection Table

The application backend SHALL implement the collection in one `Collection` feature with one collection service serving two transports: `/api/v1/cards/**` for bearer clients, under the `cards:read` and `cards:write` scope policies and the public `errors` envelope, `/app-api/collection/cards/**` for the Vue application, under the authenticated-user policy, the application request protection on unsafe methods, and Problem Details. The same feature SHALL serve the browser-only import routes `/app-api/collection/import/**`, the owned count route `GET /app-api/collection/owned-counts`, and the exact add undo route `POST /app-api/collection/undo-add`, which have no bearer transport, under the authenticated-user policy, the application request protection on unsafe methods, and Problem Details. Both card transports MUST take the owner only from the current-user contract and MUST return identical card representations; the browser create MAY carry the inserted copy identifiers and the print's copy count beside its representation. The feature MUST reach catalog data only through published Catalog contracts; for an import, the print lookup contract SHALL resolve every requested print identifier and every requested set-code-and-collector-number pair, and the import resolver's reference lock SHALL hold every referenced print against concurrent removal, each with a bounded number of queries independent of the row count. For the owned count route, a catalog contract named for the collection SHALL answer every print of the requested Oracle cards in one query. The feature SHALL publish a collection reader contract, a post-commit mutation observer contract whose failures never undo a committed mutation, and an owned-copy count contract for the deck report.

- **Mapping:** the feature SHALL map `public.cards` in its own database context, excluded from EF Core migrations.
- **Manifest:** an exact collection shape manifest, version 1, SHALL describe `public.cards`: every column, type, default, and nullability; the `user_id` key to `users` with `ON DELETE CASCADE`; the `catalog_print_id` key to `catalog_prints` with `ON DELETE SET NULL`; and the exact `cards_*` constraint and index names.
- **Migration step:** a collection shape step, ordered after the catalog shape step, SHALL create the version 1 shape when the table is absent, or verify an existing table exactly. A mismatch MUST refuse with the differing object class and change nothing. Its read-only preflight MUST refuse with `ownership` when an existing table is not owned by the migration role, or when the step would create the table and the migration role neither owns nor holds `REFERENCES` on `users` and `catalog_prints`, before any step writes. The catalog shape step's preflight, which runs first, already refuses a migration role that does not own `catalog_prints`, so in practice that case refuses there. The step SHALL record a `collection` row in the shape-version table.
- **Gating:** collection reads and writes MUST require the database marker to match, the `collection` row to name version 1, and the `catalog` row to name the version the running code expects. Catalog readiness MUST NOT gate the collection; an import's resolution alone reports `catalog_not_synced` when the catalog is not generally ready, without gating any other collection read or write.
- **Owned-copy counts:** the owned-copy count contract SHALL return, for an owner and a set of Oracle card identifiers, the number of the owner's copies whose catalog print belongs to each Oracle card, counting every finish and condition and no print-less copy, and zero for an identifier with no copies. While the collection gate fails it MUST answer unavailable rather than fail, so that a consumer shows ownership as unknown rather than zero.
- **Grants:** the web role SHALL receive `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on `public.cards`, registered as an owned table, and the privilege fact check MUST fail if the web role owns it or holds `TRUNCATE`, `REFERENCES`, or `TRIGGER` on it.

#### Scenario: Create the collection table

- **WHEN** `migrate` runs on a marked database without `public.cards`
- **THEN** the collection step creates the version 1 shape with both foreign keys and stamps the `collection` row with version 1

#### Scenario: Verify an existing collection table

- **WHEN** `migrate` runs again on a database whose `public.cards` matches version 1
- **THEN** the collection step verifies the shape, changes nothing, and leaves the `collection` row naming version 1

#### Scenario: Refuse a mismatched collection table

- **WHEN** `migrate` finds `public.cards` with a catalog reference that does not set null on delete
- **THEN** the step refuses with object class `constraint` and changes nothing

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

#### Scenario: Import routes have no bearer transport

- **WHEN** a bearer client calls `POST /api/v1/cards/import/preview`
- **THEN** no import route answers it, and the import is reachable only through `/app-api/collection/import/**` with an authenticated session

#### Scenario: Lookup and undo routes have no bearer transport

- **WHEN** a bearer client calls `GET /api/v1/cards/owned-counts` or `POST /api/v1/cards/undo-add`
- **THEN** no owned count or undo route answers it, and both are reachable only under `/app-api/collection/` with an authenticated session

#### Scenario: Count owned prints with one catalog query

- **WHEN** the owned count route is asked for 50 Oracle cards
- **THEN** the collection's catalog contract answers their prints with one catalog query, and the owner's copies are counted with one more

#### Scenario: Resolve a maximum-size import with bounded catalog queries

- **WHEN** a 10,000-row import is previewed or applied against an available catalog
- **THEN** print resolution and the reference hold issue a bounded number of catalog queries independent of the row count, and each row resolves as it would alone

### Requirement: Decks Feature Owns Deck Persistence
The application backend SHALL implement decks in one `Decks` feature that owns `DecksDbContext`, which maps `decks`, `deck_entries`, `deck_commanders`, `mtg_banlist_snapshots`, and `mtg_banlist_entries` in `public` on the platform connection and excludes them from EF Core migrations and `EnsureCreated`. In the migration mode the context MUST use the migration-role connection, and in every other mode that resolves it, the web role. Application code MAY read the five tables, write the three deck tables, and insert into the two banlist tables, the last only through the `Playtesting` feature's banlist writer, only while the database marker matches the current server identity and database, the `decks` row of `grimoire_platform.shape_versions` names version 1, and the `catalog` row names the catalog manifest version the running code expects.

- **Deck shape manifest v1:** one checked-in exact manifest (`DeckShape.v1.json`) MUST describe each of the five tables' columns, types, nullability, defaults, primary key, declared foreign keys with their delete actions, checks, and indexes, including the partial unique indexes on `deck_entries`. The manifest has no optional element. Its declared foreign keys MUST be `decks.user_id` to `users` cascading; `deck_entries.deck_id` and `deck_commanders.deck_id` to `decks` cascading; `deck_entries.oracle_card_id` and `deck_commanders.oracle_card_id` to `catalog_oracle_cards` cascading; `deck_entries.catalog_print_id` and `deck_commanders.catalog_print_id` to `catalog_prints` setting null; `mtg_banlist_entries.banlist_snapshot_id` to `mtg_banlist_snapshots` cascading; and `mtg_banlist_entries.oracle_card_id` to `catalog_oracle_cards` setting null.
- **Create and verify:** a deck shape step MUST run in `migrate` under the existing advisory lock at order `DeckShape = 800`, after the catalog and collection shape steps and before grants. On a database with none of the five tables it MUST create the version 1 shape; when all five exist it MUST verify version 1 exactly. It MUST record a `decks` row naming version 1 in the shape-version table. A partial table set or a mismatch MUST be refused with the differing object class, and the refusal MUST change nothing. The step never alters a shape it finds.
- **Preflight:** the step's read-only preflight MUST run with the other preflights, before any step writes. When any of the five tables exists, it MUST require the migration role to own all five. It MUST also require the migration role to own, or hold `REFERENCES` on, `users`, `catalog_oracle_cards`, and `catalog_prints`. Either failure MUST refuse with the object class `ownership`.
- **Grants and facts:** the five tables MUST be registered as owned tables. The migration role MUST grant the web role `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on `decks`, `deck_entries`, and `deck_commanders`, and only `SELECT` on `mtg_banlist_snapshots` and `mtg_banlist_entries`. The post-grant fact check MUST prove those privileges and MUST fail on `UPDATE` or `DELETE` on either banlist table and on `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the five. While no Commander playtesting rules shape step is registered, it MUST also fail on `INSERT` on either banlist table. It MUST detect that rules shape step as a registered migration step whose order is `MigrationStepOrder.RulesShape`, from the registered step orders that the migration runner passes to it, without referencing `Playtesting` types. From that registration onward it MUST require exactly that step's one grant list of four entries, `SELECT` and `INSERT` on `mtg_rulesets`, `SELECT` and `INSERT` on `mtg_rule_entries`, `INSERT` on `mtg_banlist_snapshots`, and `INSERT` on `mtg_banlist_entries`, and still fail on every other privilege named here. That step, not the `Decks` feature, grants the banlist `INSERT`.
- **Feature-local availability:** when the marker or either shape row does not match, every deck browser operation and published deck contract MUST answer a deck-unavailable outcome without touching the five tables, and the deck shape MUST NOT be an input to the application readiness gate, as for the Catalog and Collection features. Catalog import readiness MUST NOT gate deck reads or construction.
- **Contracts consumed:** the `Decks` feature MUST reach other features only through published contracts: the Accounts current-user contract and policy names; the Catalog readiness contract and two Catalog contracts published for it, one for exact import resolution, including ordered `FOR KEY SHARE` locks on the caller's transaction, and one for deck card facts and display prints whose facts mirror the `Grimoire.GameRules` `CatalogCardFacts` record member for member, and the Catalog support manifest contract, which holds the process's parsed support manifest; and the Collection owned-copy count contract. The `Catalog` feature MAY reference `Grimoire.GameRules` only for the read surface "Pure Game Rules Library" allows it, and its deck card facts contract MUST stay free of library types; the `Decks` feature maps the Catalog facts onto the library record. Architecture tests MUST fail on a `Decks` reference to another feature's internals or persistence, on any other feature's reference to `Decks` internals, and on a `Decks` query of catalog or collection tables.
- **Rules library:** `Grimoire.Server` MUST reference the pure `Grimoire.GameRules` library for Commander validation, and the image build MUST restore and publish it.
- **Contracts published:** the `Decks` feature SHALL publish, for other features, the deck construction reader with the caller's Commander deck summaries, the Commander validation contract with its default and explicit-input forms, the Commander banlist reader, and the card capability support contract, which builds a capability bundle from card facts and a build time, and returns each card's support decision with its tier, both through the rules library's compiled grants, and no other `Decks` type. These are the contracts the Commander playtester consumes.

#### Scenario: Create the deck shape on a clean database
- **WHEN** `migrate` runs on an empty PostgreSQL 16 database
- **THEN** the deck shape step runs after the catalog and collection shape steps, creates the five tables exactly as manifest version 1 describes, records the `decks` row with version 1, and the readiness gate opens

#### Scenario: Verify an existing deck shape
- **WHEN** `migrate` runs again on a database whose five tables match version 1 and hold rows
- **THEN** the step verifies them without DDL, keeps every row, and leaves the `decks` row naming version 1

#### Scenario: Refuse a partial or mismatched deck table set
- **WHEN** `migrate` finds only some of the five tables, a changed delete action on a catalog foreign key, or a missing partial unique index
- **THEN** the step refuses with the differing object class before grants, and no table, index, constraint, or shape-version row changes

#### Scenario: Refuse deck tables the migration role does not own
- **WHEN** `migrate` finds the five tables but the migration role does not own one of them
- **THEN** the preflight refuses with the object class `ownership` before any step writes, and nothing changes

#### Scenario: Refuse deck access on a shape version mismatch
- **WHEN** the `decks` shape row is missing or names another manifest version, or the `catalog` row names another catalog manifest version
- **THEN** every deck operation answers the deck-unavailable outcome, no deck request reaches the five tables, and the application readiness result is unchanged

#### Scenario: Grant the web role an excess deck privilege
- **WHEN** a test grant gives the web role `INSERT` or `DELETE` on `mtg_banlist_entries`, `UPDATE` on `mtg_banlist_snapshots`, or `TRUNCATE` on `deck_entries`, with no Commander playtesting rules shape step registered
- **THEN** the fact check reports the violation by object class and rolls back the grants

#### Scenario: Register the playtesting rules shape step
- **WHEN** a migration step at order `MigrationStepOrder.RulesShape` is registered with its four-entry grant list, and a test grant then adds `UPDATE` on `mtg_rule_entries` or `DELETE` on `mtg_banlist_entries`
- **THEN** the check passes with exactly `SELECT` and `INSERT` on both ruleset tables and `INSERT` on both banlist tables, and fails on the extra privilege by object class

#### Scenario: Register the rules shape step with an incomplete grant list
- **WHEN** a migration step at order `MigrationStepOrder.RulesShape` is registered but the web role lacks `INSERT` on `mtg_banlist_entries` or `SELECT` on `mtg_rulesets`
- **THEN** the fact check reports the missing privilege by object class and rolls back the grants

#### Scenario: Query catalog tables from the Decks feature
- **WHEN** the architecture suite examines the `Decks` assembly types
- **THEN** it fails on any `Decks` reference to Catalog or Collection internals or persistence types, and on any other feature's reference to `Decks` internals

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

### Requirement: Playtesting Feature Owns Sessions And Rules Persistence
The application backend SHALL implement Commander playtesting in one `Playtesting` feature that owns the in-process session store, the ruleset tables, the banlist writer, the `rules-ingest`, `banlist-ingest`, and `playtest-coverage` runtime modes, the playtest `/app-api` operations, and the mechanic glossary operations. It MUST own `PlaytestingDbContext`, which maps `mtg_rulesets`, `mtg_rule_entries`, and `mtg_rule_texts` in `public`, and a write mapping of `mtg_banlist_snapshots` and `mtg_banlist_entries`, on the platform connection, excluded from EF Core migrations and `EnsureCreated`. In the migration mode the context MUST use the migration-role connection, and in every other mode that resolves it, the web role. Ruleset reads and writes MUST require the database marker to match the current server identity and database and the `rules` row of `grimoire_platform.shape_versions` to name version 1, and rule text reads and writes MUST also require the `rules_text` row to name version 1. Banlist writes MUST also require the `decks` row to name the deck manifest version, because the deck shape step creates or verifies the banlist tables, and the `catalog` row to name the catalog manifest version the running code expects, because banlist entries reference catalog Oracle cards and resolution reads catalog names; a missing or mismatched row MUST refuse before any read or write.

- **Rules shape manifest v1:** one checked-in exact manifest (`RulesShape.v1.json`) MUST describe both ruleset tables' columns, types, nullability, defaults, primary keys, the `mtg_rule_entries.ruleset_id` foreign key to `mtg_rulesets` cascading, checks, and indexes, including the unique `(source_sha256, parser_version)` index on `mtg_rulesets` and the unique `(ruleset_id, number)` index on `mtg_rule_entries`. The manifest has no optional element. The banlist tables stay in the deck shape manifest.
- **Rules text shape manifest v1:** one checked-in exact manifest (`RulesTextShape.v1.json`) MUST describe `mtg_rule_texts`: `id uuid` primary key, `ruleset_id uuid NOT NULL` with a foreign key to `mtg_rulesets(id)` cascading on delete, `number character varying(255) NOT NULL`, `body text NOT NULL`, `examples jsonb NOT NULL` with a check that it is a JSON array, `inserted_at timestamp(0) without time zone NOT NULL`, a unique `(ruleset_id, number)` index, and nothing else. The manifest has no optional element. Adding this shape MUST NOT change `RulesShape.v1.json` or either ruleset table.
- **Create and verify:** a rules shape step MUST run in `migrate` under the existing advisory lock at order `RulesShape = 900`, after the deck shape step at 800, and before grants. On a database with neither table it MUST create the version 1 shape; when both exist it MUST verify version 1 exactly. It MUST record a `rules` row naming version 1 in the shape-version table. A partial table set or a mismatch MUST be refused with the differing object class, and the refusal MUST change nothing. The step never alters a shape it finds. A rules text shape step MUST run likewise at order `RulesTextShape = 950`, after the rules shape step, and MUST be registered only together with it, because its foreign key needs `mtg_rulesets`: on a database without `mtg_rule_texts` it MUST create the version 1 shape, including on a database whose ruleset tables already hold rows; when the table exists it MUST verify version 1 exactly; it MUST record a `rules_text` row naming version 1; and a mismatch MUST be refused with the differing object class and change nothing.
- **Preflight:** each step's read-only preflight MUST run with the other preflights, before any step writes, and when any of its tables exists MUST require the migration role to own all of them, refusing otherwise with the object class `ownership`.
- **Grants and facts:** the three ruleset tables MUST be registered as owned tables. The rules shape step's grant list MUST be the only source of the web role's privileges on `mtg_rulesets` and `mtg_rule_entries` and of its write privileges on the two banlist tables, and MUST contain exactly four entries: `SELECT` and `INSERT` on `mtg_rulesets`, `SELECT` and `INSERT` on `mtg_rule_entries`, `INSERT` on `mtg_banlist_snapshots`, and `INSERT` on `mtg_banlist_entries`. The rules text shape step's grant list MUST be the only source of the web role's privileges on `mtg_rule_texts`, and MUST contain exactly `SELECT` and `INSERT` on it. The fact check MUST fail on `UPDATE`, `DELETE`, `TRUNCATE`, `REFERENCES`, or `TRIGGER` on any of the five tables, and the deck shape step's fact check MUST require exactly the rules shape step's entries once that step is registered.
- **Feature-local availability:** when the marker or the `rules` row does not match, every playtest operation MUST answer `503` `playtest-unavailable` with `playtestState` of `absent` or `incompatible`, without touching the ruleset tables, and the rules shape and the rules text shape MUST NOT be inputs to the application readiness gate. The glossary operations MUST NOT answer `503` for the rules or rules text shape: they report the rules state `unavailable` and serve the rest of the glossary.
- **Glossary operations:** the feature MUST serve the mechanic glossary only through the browser operations of "Mechanic Glossary Browser Operations". It MUST NOT map a glossary route under `/api/v1`, and no bearer policy MUST reach stored rule text. Glossary reads MUST issue no write, MUST honor request cancellation, and MUST compute the model of "Mechanic Glossary Read Model" through the rules library. The service MAY keep the rule-dependent part of the model in memory keyed by the latest ruleset identifier once that ruleset has text rows, because entries are never updated and a ruleset's text rows are all added in one transaction.
- **Contracts consumed:** the feature MUST reach other features only through published contracts: the Accounts current-user contract and policy names; the Catalog readiness contract, the deck card facts contract, a Commander-legal card facts contract, an exact Oracle-name lookup, and the mechanic support contract; and the Decks construction reader, Commander validation contract, banlist reader, and card capability support contract, through which it builds every capability bundle. It MUST map the Catalog facts onto the rules library's `CatalogCardFacts` itself, and a test MUST prove its mapping equals the `Decks` mapping for the fixture catalog. Architecture tests MUST fail on a `Playtesting` reference to another feature's internals or persistence, on any other feature's reference to `Playtesting` internals, and on a `Playtesting` query of a deck, collection, or catalog table. The one exception to "a feature context maps only its own tables" MUST be exact: `PlaytestingDbContext` and `DecksDbContext` both map `mtg_banlist_snapshots` and `mtg_banlist_entries`, `DecksDbContext` owning their shape and reads, and `PlaytestingDbContext` only adding rows inside its banlist writer; any `Playtesting` LINQ query, raw SQL, find, update, or remove against those two entity types MUST fail the suite.
- **Session host:** the session store MUST be registered only in the `web` runtime mode, and the feature MUST publish no type for other features.

#### Scenario: Create the rules shape on a clean database
- **WHEN** `migrate` runs on an empty PostgreSQL 16 database
- **THEN** the rules shape step runs after the deck shape step, creates both tables exactly as manifest version 1 describes, and records the `rules` row with version 1

#### Scenario: Verify an existing rules shape
- **WHEN** `migrate` runs again on a database whose ruleset tables match version 1 and hold rows
- **THEN** the step verifies them without DDL, keeps every row, and leaves the `rules` row naming version 1

#### Scenario: Refuse a partial or mismatched ruleset table set
- **WHEN** `migrate` finds only one of the two ruleset tables, or a changed column, index, or delete action
- **THEN** the step refuses with the differing object class before grants, and no table, index, constraint, or shape-version row changes

#### Scenario: Refuse ruleset tables the migration role does not own
- **WHEN** `migrate` finds the ruleset tables owned by another role
- **THEN** the preflight refuses with the object class `ownership` before any step writes, and nothing changes

#### Scenario: Grant the web role an excess ruleset privilege
- **WHEN** a test grant gives the web role `UPDATE` or `DELETE` on `mtg_rule_entries`
- **THEN** the fact check reports the violation by object class and rolls back the grants

#### Scenario: Reach into another feature
- **WHEN** the architecture suite examines the `Playtesting` types
- **THEN** it fails on any reference to Decks, Catalog, Collection, or Accounts internals or persistence types

#### Scenario: Query a banlist table from Playtesting
- **WHEN** a `Playtesting` type queries, updates, or removes a banlist row through `PlaytestingDbContext`, or a third context maps a banlist table
- **THEN** the architecture suite fails, while the banlist writer's inserts and the `DecksDbContext` reads pass

#### Scenario: Ingest a banlist without the deck or catalog shape
- **WHEN** `banlist-ingest` runs while the `decks` or `catalog` shape row is missing or names another version
- **THEN** it exits `3`, reads no catalog name, and writes no banlist row

#### Scenario: Add the rules text shape to an existing database
- **WHEN** `migrate` runs on a database whose ruleset tables match version 1, hold rows, and have no `mtg_rule_texts` table
- **THEN** the rules shape step verifies the ruleset tables without DDL, the rules text shape step creates `mtg_rule_texts` as manifest version 1 describes and records the `rules_text` row, and every existing ruleset and entry row is kept

#### Scenario: Refuse a mismatched rules text table
- **WHEN** `migrate` finds `mtg_rule_texts` with a changed column, index, check, or delete action
- **THEN** the rules text shape step refuses with the differing object class before grants, and no table, index, constraint, or shape-version row changes

#### Scenario: Grant the web role an excess rule text privilege
- **WHEN** a test grant gives the web role `UPDATE` or `DELETE` on `mtg_rule_texts`
- **THEN** the fact check reports the violation by object class and rolls back the grants

#### Scenario: Look for a bearer glossary route
- **WHEN** the route table and the public OpenAPI document are examined
- **THEN** no `/api/v1` route or public operation serves the glossary or any stored rule text

#### Scenario: Refuse a bearer token on the browser glossary route
- **WHEN** a caller with a valid bearer token and no browser session requests an `/app-api/rules/mtg/mechanics` route
- **THEN** the application returns `401` Problem Details without reading any ruleset

#### Scenario: Read the glossary while the rules text shape is unavailable
- **WHEN** the `rules_text` shape row is missing or names another version and a signed-in user reads the glossary
- **THEN** the operation returns `200` with the rules state `unavailable` and no mechanics, and issues no query against `mtg_rule_texts`

#### Scenario: Read the glossary without writing
- **WHEN** the integration suite runs every glossary operation while capturing the statements issued on the platform connection
- **THEN** every statement is a read, and no ruleset, entry, text, or catalog row changes

### Requirement: Mechanic Glossary Browser Operations
The `Playtesting` feature SHALL serve the mechanic glossary through `GET /app-api/rules/mtg/mechanics` and `GET /app-api/rules/mtg/mechanics/{id}`, under the authenticated-session policy, with Problem Details failures, in the application OpenAPI document only. Each operation MUST authenticate first, then validate its input. The operations MUST NOT answer `503` because rules, rule text, card rules support data, or the catalog is unavailable; each reports that state in its body. Content follows "Mechanic Glossary Read Model"; this requirement governs the representation.

The list operation MUST accept the optional query keys `q`, `kind`, and `engine_status`. `q` is trimmed, and a blank `q` means no query. `q` longer than 100 Unicode code points after trimming, a `kind` other than `keyword_ability` or `keyword_action`, and an `engine_status` other than `implemented`, `partial`, `no_capability_needed`, or `not_implemented` MUST return `400` Problem Details. The `200` response MUST contain `data`, an array of every matching mechanic summary in the model's order, unpaginated, and `meta`. Each summary MUST contain: string `id`, `name`, `kind`, and `rule_number`; `engine_status`; `parser_recognition` of `lowerable`, `recognized`, or `catalog_only`; string array `catalog_keywords`; object-or-null `coverage` with integers `covered` and `total`; and string-or-null `match`, which is `name`, `keyword`, `rule_number`, or `rule_text` when `q` is present and null otherwise. `meta` MUST contain integer `total_entries`, the number of summaries in `data` after the query and filters are applied, which with no query or filter is every mechanic of the edition read; object `rules` with `state` (`available`, `no_text`, `no_ruleset`, or `unavailable`) and string-or-null `rules_version`, `effective_date`, and `parser_version` describing the edition read; and object `coverage` with `state` (`available` or `unavailable`).

The detail operation's `{id}` is a mechanic identifier of the edition read. An identifier that names no mechanic of that edition, including a malformed one and any identifier while the rules state is not `available`, MUST return `404` Problem Details of type `urn:grimoire:problem:mechanic-not-found` carrying the rules state. The `200` response MUST contain `data` with every summary field except `match`, plus: `rules`, an array of objects with string `number`, integer `depth`, string `text`, and string array `examples`; `capabilities`, an array of objects with string `id` and boolean `present`; and `examples`, an object with `catalog_state` (`available`, `absent`, `incompatible`, or `not_ready`), integer-or-null `total`, and an array `cards` of at most 12 objects with UUID-string `id`, string `name`, and string-or-null `type_line`, `mana_cost`, and `thumbnail_uri`, in catalog browse order. It MUST also contain the list's `meta` without `total_entries`.

#### Scenario: List the glossary with an edition
- **WHEN** a signed-in user lists mechanics after a synthetic edition with text was ingested
- **THEN** the operation returns `200` with one summary per keyword rule of that edition, and `meta.rules.state` of `available` with the edition's version and date

#### Scenario: List the glossary before any rules ingest
- **WHEN** a signed-in user lists mechanics while no completed ruleset exists
- **THEN** the operation returns `200` with an empty `data` array and `meta.rules.state` of `no_ruleset`

#### Scenario: Search the glossary
- **WHEN** a signed-in user sends `q` that matches one mechanic by name and another only by rule text
- **THEN** both are returned, the name match first with `match` of `name`, and the other with `match` of `rule_text`

#### Scenario: Refuse an overlong glossary query
- **WHEN** a signed-in user sends `q` longer than 100 Unicode code points
- **THEN** the operation returns `400` Problem Details and reads no ruleset

#### Scenario: Read one mechanic
- **WHEN** a signed-in user requests a mechanic while the catalog is `available`
- **THEN** the operation returns its rules in source order with their examples, its capabilities with presence, and up to 12 example cards with the total that the keyword-filtered catalog browse reports

#### Scenario: Read a mechanic before the catalog is ready
- **WHEN** a signed-in user requests a mechanic while the catalog is `not_ready`
- **THEN** the operation returns `200` with `examples.catalog_state` of `not_ready`, `examples.total` null, and no example cards

#### Scenario: Request an unknown mechanic
- **WHEN** a signed-in user requests `not-a-mechanic`, or any identifier while no edition with text is loaded
- **THEN** the operation returns `404` Problem Details of type `urn:grimoire:problem:mechanic-not-found` with the rules state

### Requirement: Feature-Owned Contract And Diagnostic Expectations
The application OpenAPI contract tests SHALL read their per-area expectations from one expectations type per API area, each in its own file and discovered by reflection over the test assembly, so that a change adding or changing an area's operations edits only that area's file. Each expectations type SHALL declare its area's path prefixes, its operation tag, its expected paths, its per-operation problem types, and any area-specific operation rule (such as having no `security` or always declaring a `503` response). The tests SHALL fail when the union of the declared paths, in ordinal order, differs from the document's paths; when two areas declare the same path, overlapping prefixes, or the same operation-status key; when a document path matches no area's prefixes; when an operation's tags differ from its area's tag or break its area's rule; when the declared problem types differ from the document's; or when fewer areas are discovered than the test's stated minimum. The diagnostic event registry tests SHALL be one partial test class with the cross-feature checks (id and name uniqueness) in its main file and each feature's block checks in a file named for that feature.

#### Scenario: Add an area's operations
- **WHEN** a change adds collection import operations and their problem types
- **THEN** it edits only the collection area's expectations file, and the contract tests pass

#### Scenario: Add a new area
- **WHEN** a change adds a `/app-api/rules/` area with its own tag
- **THEN** it adds one expectations file for that area and edits no other contract test file

#### Scenario: Two areas claim the same path
- **WHEN** two expectations types both declare the same path or overlapping prefixes
- **THEN** the contract tests fail and name both types

#### Scenario: An operation is undeclared
- **WHEN** the document contains a path no expectations type declares or covers by prefix
- **THEN** the contract tests fail and name the path

### Requirement: Per-Consumer Catalog Contracts
A feature that newly consumes Catalog SHALL reach it through a contract declared in its own file under `Features/Catalog/Contracts/`, named for the consumer, and implemented under a Catalog internal area named `<Consumer>Support`. That area SHALL register its services through its own type implementing the Catalog-internal registration interface in the `Composition` area, which `CatalogModule` discovers by reflection in ordinal type-name order, so that the feature keeps exactly one `IFeatureModule` and a new consumer adds no line to `CatalogModule.cs`. The architecture tests SHALL accept any Catalog internal area whose name ends in `Support` in addition to their named areas. A change SHALL NOT widen another consumer's contract to serve a new consumer. Existing contracts and registrations MAY stay as they are until a change needs to edit them.

#### Scenario: A new feature needs catalog prints
- **WHEN** a change adds a consumer that needs a catalog read no existing contract offers it
- **THEN** it adds a consumer-named contract file, an implementation and a registration type under that consumer's support area, and edits neither another consumer's contract, `CatalogModule.cs`, nor the architecture tests

#### Scenario: The support registration is discovered
- **WHEN** the host composes feature modules
- **THEN** the support area's registrations are present, Catalog still has exactly one `IFeatureModule`, and the architecture tests still prove that no feature references Catalog internals

### Requirement: Mechanic Glossary Resource Budget
With the app and database each limited to 2 CPUs and 2 GiB, the full catalog seed bootstrapped, a completed ruleset with text ingested, and a 1-minute load under the client's load ceiling (5 by default on the 14-core development machine) when the run and each restart round start, the glossary perf client under `scripts/perf/glossary/` SHALL measure the glossary operations and the glossary SHALL meet these budgets:

- **Warm reads.** On one signed-in session at concurrency 1, after 5 warm-up requests, in each of 3 repetitions of 20 requests: the list at or below 50 ms p95; a search, cycling fixed queries, at or below 50 ms p95; a detail cycling five fixed mechanics at or below 150 ms p95; and a detail of a different mechanic on every request, in list order, at or below 150 ms p95.
- **First read after a start.** In each of 3 rounds that restart the web container, wait until readiness reports the catalog `available`, and sign in: the first list at or below 5,000 ms, and in 3 further rounds the first detail at or below 5,000 ms.

The client SHALL refuse any Compose project but `grimoire-validate`, any origin but `grimoire-validate`'s, and containers not limited as stated unless told to record an unlimited run; SHALL hold the validate-profile lock for its run; SHALL wait a bounded time for the load ceiling before the run and before each restart round and refuse when it is not reached; SHALL ingest nothing; and SHALL record per-repetition percentiles, errors, the load at each start, the rules version and mechanic count, and the rules support snapshot build times logged during the run. A missed budget MUST NOT be relaxed without the Repository Owner's decision.

#### Scenario: Measure the glossary budgets
- **WHEN** the glossary perf client runs under the stated limits
- **THEN** every warm p95 and every first-read round is within its budget, and the results are recorded as evidence

#### Scenario: Refuse an unprepared stack
- **WHEN** the client runs while no completed ruleset with text exists
- **THEN** it refuses before measuring and names the setup commands, and it ingests nothing

### Requirement: Operations Test Check-In Waits Wake A Parked Check-In Loop
An operations integration test that waits on real time for a node's cluster check-in SHALL NOT depend on the fake clock having stood still between the check-in's clock read and the check-in loop's next sleep. The wait SHALL accept a check-in that read the fake clock no earlier than one second before the fake time at which the wait began. While the check-in stays stale for half a second of real time, the wait SHALL move the fake clock by one check-in interval, at most five times per wait, and keep waiting within the harness's real-time ceiling, so the fake clock stays inside the reconciler's liveness bound of the check-in it accepts.

#### Scenario: The clock jumps while a check-in is being written
- **WHEN** a worker's check-in has read the fake clock and is blocked writing its row, the test moves the fake clock a minute, and the row is then released
- **THEN** the check-in lands with the time it read before the jump, and the check-in wait still finishes with a later check-in instead of timing out at the real-time ceiling

### Requirement: Listed Response Compression
The web host SHALL compress responses with ASP.NET Core's response compression middleware, offering Brotli first and gzip second, on HTTP and HTTPS alike, only for requests whose percent-decoded path starts, by whole segment and ignoring letter case, with one of `/app-assets/assets`, `/app-api/collection/cards`, `/app-api/decks`, `/app-api/catalog/mtg/cards`, or `/app-api/playtests/sessions`. Every other response MUST be sent without a content coding, whatever the client's `Accept-Encoding`. A route whose responses carry a credential MUST NOT be added to the list.

#### Scenario: A listed response is compressed when the client asks
- **WHEN** a client requests a hashed bundle or a listed data route with `Accept-Encoding: br, gzip`, then with `Accept-Encoding: gzip`, then with no `Accept-Encoding`
- **THEN** the responses carry `Content-Encoding: br`, then `gzip`, then no content coding, and each compressed body decodes to the plain bytes

#### Scenario: A secret-bearing response stays plain
- **WHEN** a client that sends `Accept-Encoding: br, gzip` reads the antiforgery token or exchanges a code at `/oauth/token`
- **THEN** each response is sent without a content coding

### Requirement: Collection Import And Export Routes

The `Collection` feature SHALL serve the collection import and export routes of the `collection-portability` capability through one import pipeline and one export pipeline shared by every format and transport, with each format a provider registered once in the feature's composition: `GET /api/v1/collection/export/{format}` for bearer clients under the `cards:read` scope policy and the public `errors` envelope, and `GET /app-api/collection/export/{format}`, `GET /app-api/collection/export/{format}/summary`, `POST /app-api/collection/import/{format}/preview`, and `POST /app-api/collection/import/{format}/apply` for the Vue application under the authenticated-user policy, the application request protection on unsafe methods, and Problem Details. Each `{format}` segment SHALL be bound by a route constraint built from the registered providers of that direction, so an unregistered id matches no route. Imports have no bearer transport. Every route MUST take the owner only from the current-user contract, and both export transports MUST send identical bytes for the same format, collection, and instant. Imports and exports MUST reach catalog data only through the published Catalog contracts: the print lookup contract SHALL resolve every requested print identifier and read the ManaBox CSV export's set names and rarities on the caller's transaction, and the import resolver's reference lock SHALL hold every referenced print, each with a bounded number of queries independent of the copy count. Every import or export statement on `public.cards` MUST carry the owner predicate, except that a backup insert may conflict on another owner's copy identifier. The pipelines, provider contracts, registry, and the ManaBox CSV export SHALL live in the feature's own `Internal/Portability` area, the ManaBox CSV import in `Internal/Import`, and the Grimoire backup in `Internal/Backup`.

#### Scenario: Same export on both transports

- **WHEN** the same owner exports `grimoire-backup` through `/api/v1/collection/export/grimoire-backup` and `/app-api/collection/export/grimoire-backup` at the same instant
- **THEN** the two bodies are byte-identical

#### Scenario: Imports have no bearer transport

- **WHEN** a bearer client calls `POST /api/v1/collection/import/grimoire-backup/preview`
- **THEN** no import route answers it, and the import is reachable only under `/app-api/collection/import/` with an authenticated session

#### Scenario: Unregistered format on the public export

- **WHEN** a caller with `cards:read` sends `GET /api/v1/collection/export/zip`
- **THEN** the `/api/v1` fallback answers `404` with the `errors` envelope and no collection data is read

#### Scenario: Resolve a maximum-size backup with bounded catalog queries

- **WHEN** a 100,000-copy backup is previewed or applied against an available catalog
- **THEN** print resolution and the reference hold issue a bounded number of catalog queries independent of the copy count
