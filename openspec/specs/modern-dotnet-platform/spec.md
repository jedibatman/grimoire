# modern-dotnet-platform Specification

## Purpose
TBD - created by archiving change bootstrap-dotnet-platform. Update Purpose after archive.
## Requirements
### Requirement: Feature-First .NET Modular Monolith
The target backend SHALL use the pinned .NET 11 SDK, target the `net11.0` framework, and use one ASP.NET Core composition root organized by feature. Feature internals MUST NOT be referenced by another feature, infrastructure MUST NOT contain product rules, and architecture tests SHALL enforce those dependency boundaries. The bootstrap SHALL NOT add a mediator, generic repository, object mapper, or independently deployed service.

#### Scenario: Enforce feature boundaries
- **WHEN** the architecture test suite examines compiled target assemblies
- **THEN** it fails for a cross-feature reference to another feature's internal namespace or for product rules placed in an infrastructure namespace

#### Scenario: Build with the pinned SDK
- **WHEN** a developer or CI builds the target solution with the repository SDK policy
- **THEN** the build uses .NET 11 and produces the single ASP.NET Core host without requiring a workload installation

### Requirement: Direct Target Runtime Boundary
The target application SHALL run directly against its configured PostgreSQL database and MUST NOT proxy requests through Phoenix or accept Phoenix cookies, sessions, Boruta tokens, authorization codes, or refresh tokens. A bootstrap identity MAY be enabled only in the ASP.NET Core Development environment, and startup MUST fail if that switch is enabled in any other environment.

#### Scenario: Run without Phoenix
- **WHEN** the target application starts with PostgreSQL available and no Phoenix process running
- **THEN** its shell, health endpoints, and available bootstrap endpoints operate without contacting Phoenix

#### Scenario: Reject a misplaced development identity
- **WHEN** bootstrap identity is enabled while the ASP.NET Core environment is not Development
- **THEN** startup fails with a configuration error before accepting requests

### Requirement: Explicit Legacy and Platform Persistence Ownership
The target SHALL use a read-only legacy catalog context and a separately migrated target platform context on the target database. Every save path on the legacy context MUST fail and its separate connection MUST request read-only transactions. Target EF Core migrations and verification metadata MUST remain in the target database and MUST NOT modify the preserved database. The target SHALL compare only the required catalog table/column/key shape with a checked-in canonical fingerprint before enabling legacy reads.

#### Scenario: Boot against a clean database
- **WHEN** the migration role and target web start against an empty PostgreSQL 16 database
- **THEN** only target-owned platform objects are created, the application becomes ready, and legacy catalog state is reported as `absent`

#### Scenario: Inspect a matching legacy catalog
- **WHEN** the explicit inspection command evaluates a legacy database whose required catalog objects match the checked-in fingerprint
- **THEN** it records the fingerprint in the separate target platform database and enables read-only catalog access without modifying the legacy database

#### Scenario: Refuse an incompatible legacy catalog
- **WHEN** a required legacy catalog object differs from the checked-in fingerprint
- **THEN** inspection stops before recording a successful verification, catalog access remains disabled, and diagnostics identify the incompatible object class without exposing data values

#### Scenario: Reject a legacy write
- **WHEN** target code attempts to add, update, delete, migrate, or save through the legacy catalog context
- **THEN** application and PostgreSQL permission guards reject the operation and the integration test proves no legacy row or schema object changed

### Requirement: Representative Catalog Vertical Slice
The target SHALL expose bootstrap-only list and detail endpoints under `/app-api/bootstrap/catalog/cards` that read existing catalog data using stable identifiers and no tracking. The list MUST accept optional `q` text and a positive `page`, return at most 20 deterministic results in a `data` array plus pagination `meta`, and use bounded name or face-name matching. Both endpoints MUST honor request cancellation and return Problem Details with status `503` when the compatible catalog schema or completed catalog-import readiness evidence is unavailable. These endpoints SHALL NOT claim `/api/v1` ownership or full catalog parity.

#### Scenario: Browse verified catalog data
- **WHEN** a Development bootstrap principal requests the catalog endpoint against a verified ready legacy connection without search text
- **THEN** the target returns stable existing card identifiers, bounded summaries, and pagination metadata without changing product data

#### Scenario: Search verified catalog data
- **WHEN** a Development bootstrap principal supplies nonblank search text and a positive page
- **THEN** the target applies the bounded legacy search projection and returns the requested result page

#### Scenario: Read a verified catalog detail
- **WHEN** a Development bootstrap principal requests a stable Oracle-card identifier returned by the list endpoint
- **THEN** the target returns the bounded read-only concept and featured-print projection for that identifier

#### Scenario: Request catalog data before connection or readiness
- **WHEN** a catalog endpoint is requested while legacy catalog state is `absent`, `incompatible`, or `not_ready`
- **THEN** the target returns `503` Problem Details with a trace identifier and no catalog payload

### Requirement: Target-Owned OpenAPI and Failure Contract
ASP.NET Core SHALL generate a deterministic OpenAPI document for every target-owned API and health operation. Target API failures MUST use RFC 9457 Problem Details with a trace identifier, and the build MUST detect document or generated-client drift. Bootstrap-only operations MUST be identified as such in the document.

#### Scenario: Regenerate an unchanged contract
- **WHEN** contract generation runs twice against unchanged target source
- **THEN** the resulting OpenAPI document and generated browser schema are byte-for-byte stable

#### Scenario: Return an unexpected target failure
- **WHEN** a target endpoint encounters an unhandled exception outside the developer exception page
- **THEN** it returns Problem Details with a trace identifier and does not expose a stack trace, secret, connection string, or request body
