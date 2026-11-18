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

### Requirement: Explicit Legacy and Platform Persistence Ownership
The target SHALL use a read-only legacy catalog context, a separately migrated target platform context, and a separately migrated Accounts identity context. The platform and Accounts contexts connect only to the target database. In the migration mode, they, the Data Protection key repository, and the provider stores MUST use the migration-role connection. In the web, administrator-promotion, and catalog inspection modes, they MUST use the target platform connection, which authenticates as the web role. The legacy catalog context and the identity inspection command each use their own read-only connection to the preserved database, never to the target database.

- **Legacy catalog context:** every save path MUST fail, and its separate connection MUST request read-only transactions.
- **Adopted identity tables:** the Accounts context MAY write `users` and `external_identities` only through a target-database connection, and only on a database whose target-database marker matches the current server identity and database. It MUST NOT use a legacy connection for writes. The adopted tables MUST be created or verified only by the migration role's manifest step and MUST be excluded from EF Core migrations and `EnsureCreated`.
- **Web-role privileges:** after granting, the migration role MUST prove that the web role holds every privilege the web process needs and has no `CREATE` on `public` or `grimoire_identity`, no `DELETE` on `users`, no write on credentials, client and scope registrations, the marker, or migration history, no update or delete on the Data Protection key ring, and no privilege on `users_tokens`, `oauth_` tables, or unadopted `public` tables. A violation MUST roll back the grants.
- **Migrations:** target EF Core migrations, verification metadata, the Data Protection key ring, and the `grimoire_identity` schema MUST remain in the target database and MUST NOT modify the preserved database.
- **Fingerprints:** the target SHALL compare only the required catalog table/column/key shape and the presence and schema of the extensions catalog reads call with a checked-in canonical fingerprint before enabling legacy reads. Before enabling them, it MUST also confirm that the legacy connection can select every fingerprinted table and execute every extension function catalog reads call.
- **Identity inspection:** an explicit identity inspection command MAY read the preserved database's adopted identity shape and secret-free aggregate inventory through its own read-only connection, and it MUST write to no database. That connection MUST carry the same hardening as the legacy catalog connection and check every statement against the read-only command policy, and the command MUST neither require nor resolve the platform connection.

#### Scenario: Boot against a clean database
- **WHEN** the migration role and target web start against an empty PostgreSQL 16 database
- **THEN** target-owned platform objects, the adopted identity shape, the identity schema, the target credentials, and the declared clients are created, the application becomes ready, and legacy catalog state is reported as `absent`

#### Scenario: Inspect a matching legacy catalog
- **WHEN** the explicit inspection command evaluates a legacy database whose required catalog objects match the checked-in fingerprint
- **THEN** it records the fingerprint in the separate target platform database and enables read-only catalog access without modifying the legacy database

#### Scenario: Refuse an incompatible legacy catalog
- **WHEN** a required legacy catalog object differs from the checked-in fingerprint
- **THEN** inspection stops before recording a successful verification, catalog access remains disabled, and diagnostics identify the incompatible object class without exposing data values

#### Scenario: Reject a legacy write
- **WHEN** target code attempts to add, update, delete, migrate, or save through the legacy catalog context
- **THEN** application and PostgreSQL permission guards reject the operation and the integration test proves no legacy row or schema object changed

#### Scenario: Inspect the preserved identity shape read-only
- **WHEN** the owner runs the identity inspection command against the preserved database
- **THEN** it reports the manifest comparison and aggregate counts only, and before-and-after snapshots of that database are identical

#### Scenario: Run identity inspection without a platform connection
- **WHEN** the identity inspection command runs with no platform connection configured
- **THEN** it completes against the inspection connection alone, and a statement other than a read is refused before it reaches the database

#### Scenario: Grant the web role an excess privilege
- **WHEN** a test grant gives the web role any privilege the fact check forbids
- **THEN** the migration role reports the violation by object class and rolls back the grants

#### Scenario: Keep identity writes off the legacy connection
- **WHEN** the architecture and integration suites examine the Accounts persistence configuration
- **THEN** the Accounts context resolves only the target-database connection for its runtime mode and never the legacy catalog or inspection connection

#### Scenario: Run migration steps as the migration role
- **WHEN** the migration mode applies identity migrations, provisions credentials, and reconciles clients
- **THEN** each step runs as the migration role, while the web, administrator-promotion, and catalog inspection modes run as the web role

#### Scenario: Inspect a legacy catalog the reader cannot fully read
- **WHEN** inspection evaluates a legacy database whose catalog shape matches but whose legacy connection lacks `SELECT` on a fingerprinted table or `EXECUTE` on a required extension function
- **THEN** inspection refuses with the privilege object class, catalog access remains disabled, and no catalog read reaches the database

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

Both transports MUST return the same representations for the same request and locale. The `/api/v1` catalog routes MUST be mapped as literal routes that take precedence over the anonymous `/api/v1/{**path}` `404` fallback. Catalog reads MUST use the read-only legacy catalog connection without change tracking and honor request cancellation. They MUST also refuse service with the catalog-unavailable outcome while the catalog state is `absent`, `incompatible`, or `not_ready`.

Before enabling reads, the target MUST verify the v2 legacy catalog shape: the read columns of `catalog_imports`, `catalog_oracle_cards`, `catalog_prints`, and `catalog_sets`, the `pg_trgm` and `fuzzystrmatch` extensions with the schema their functions are called from, and the reader's privileges on them. A verification recorded against an earlier manifest version MUST leave the catalog `incompatible` until inspection runs again. A permission failure during a read MUST produce the catalog-unavailable outcome, never an unexpected error. The feature MUST publish a readiness contract reporting general and Commander catalog readiness for other features. Presentation that depends on the date MUST use an injectable clock.

#### Scenario: Serve the same result to both transports
- **WHEN** a signed-in browser and a bearer client with `catalog:read` request the same catalog search, detail, grouped prints, or print with the same locale
- **THEN** both receive identical representations, wrapped in each transport's success shape

#### Scenario: Refuse a bearer token on the browser transport
- **WHEN** a caller with a valid bearer token and no target session requests an `/app-api/catalog/mtg/**` route
- **THEN** the target returns `401` Problem Details without reading the catalog

#### Scenario: Prefer a literal catalog route over the fallback
- **WHEN** a caller requests an `/api/v1/catalog/mtg/**` operation with any credentials
- **THEN** the catalog endpoint answers with its own outcome, and only paths without a literal route reach the `/api/v1` `404` fallback

#### Scenario: Read through an outdated verification
- **WHEN** the recorded legacy catalog verification names an earlier manifest version
- **THEN** catalog state is `incompatible` with a reason requiring inspection, and catalog reads return the catalog-unavailable outcome

#### Scenario: Leave no bootstrap catalog route
- **WHEN** the route table and both OpenAPI documents are examined
- **THEN** no `/app-api/bootstrap/**` route, bootstrap tag, or bootstrap operation remains

#### Scenario: Lose a catalog privilege after verification
- **WHEN** the legacy reader loses `SELECT` on a catalog table after a successful verification and a catalog read runs
- **THEN** the read returns the catalog-unavailable outcome with a trace identifier instead of an unexpected-error response

#### Scenario: Prove read-only catalog access
- **WHEN** the integration suite runs every catalog operation while capturing the statements issued on the legacy catalog connection
- **THEN** every statement is a read inside a read-only transaction and no legacy row or schema object changes
