# delivery-and-operability Specification

## Purpose
TBD - created by archiving change bootstrap-dotnet-platform. Update Purpose after archive.
## Requirements
### Requirement: Repeatable Target Local Topology
The repository SHALL provide a target-specific Docker Compose topology containing PostgreSQL 16, a one-shot platform migration role, and the target web role. The default target database volume MUST be distinct from the preserved Phoenix volume. An optional separate legacy catalog connection MUST affect only the read-only legacy context and MUST require an explicit connection string plus inspection command; target platform and migration connections MUST remain on the target database. The clean target SHALL be reachable at `http://localhost:4100` without a Phoenix process.

#### Scenario: Start the clean target
- **WHEN** a developer runs the documented target Compose start command with no target volume present
- **THEN** PostgreSQL becomes healthy, platform migrations complete once, target web becomes ready, and the shell is reachable on port 4100

#### Scenario: Preserve the Phoenix database by default
- **WHEN** the target Compose topology starts with default configuration
- **THEN** it creates or reuses only the target-specific volume and does not attach to, delete, migrate, or reset the Phoenix database volume

#### Scenario: Connect a legacy catalog explicitly
- **WHEN** a developer supplies a separate legacy catalog connection string and runs inspection
- **THEN** the target verifies compatibility before enabling reads, keeps all platform migrations on the target database, and identifies the legacy connection in redacted diagnostics without exposing credentials

### Requirement: Release-Shaped Target Image
The target Dockerfile SHALL build the Vue application and .NET server in separate build stages and produce one runtime image containing only published output. The runtime image MUST run as a non-root user, include no .NET SDK or Node runtime, and support both migration and web modes from the same immutable image.

#### Scenario: Inspect the runtime image
- **WHEN** validation starts the built target image and inspects its user and installed executables
- **THEN** the process is non-root, ASP.NET Core serves the Vue build, and SDK and Node build tools are absent

#### Scenario: Reuse one image for migration and web
- **WHEN** Compose runs migration and web roles for the same source revision
- **THEN** both roles use the same image digest with different explicit commands

### Requirement: Separate Liveness, Readiness, and Catalog Compatibility
The target SHALL expose `/health/live` for process liveness and `/health/ready` for target platform readiness. Readiness MUST verify target-database reachability and applied target migrations and MUST report catalog state as `available`, `absent`, `incompatible`, or `not_ready`. `not_ready` MUST mean the required legacy shape is compatible but completed-import readiness evidence is missing. An absent or not-ready legacy catalog SHALL NOT make the target shell unready.

#### Scenario: Report clean target readiness
- **WHEN** the target platform database is reachable and migrated but has no legacy catalog schema
- **THEN** liveness and readiness succeed while readiness reports catalog state `absent`

#### Scenario: Report target database failure
- **WHEN** the target cannot reach its platform database or required target migrations are missing
- **THEN** liveness continues to report the process while readiness fails with a redacted reason

#### Scenario: Report incompatible catalog schema
- **WHEN** platform readiness succeeds but the required legacy catalog fingerprint differs
- **THEN** readiness reports catalog state `incompatible` and the catalog endpoint remains unavailable

#### Scenario: Report compatible but not-ready catalog data
- **WHEN** the required legacy shape matches but completed catalog-import readiness evidence is missing
- **THEN** readiness reports catalog state `not_ready` and the catalog endpoint remains unavailable

### Requirement: Structured Redacted Local Diagnostics
Target request and lifecycle logs SHALL be structured JSON containing UTC time, severity, event identifier, trace identifier, route, outcome, elapsed time, and relevant compatibility state. Logs and Problem Details MUST NOT include request bodies, cookies, tokens, passwords, connection strings, private keys, or catalog payloads.

#### Scenario: Correlate a failed request
- **WHEN** a target application or `/api/v1` request fails
- **THEN** the response and structured log share a trace identifier while the log contains no prohibited value

#### Scenario: Diagnose inspection refusal
- **WHEN** legacy catalog inspection refuses an incompatible database
- **THEN** structured diagnostics identify the incompatible schema-object class and expected fingerprint version without emitting row data or credentials

#### Scenario: Log a catalog read
- **WHEN** a catalog read completes or is refused on either transport
- **THEN** one structured event records the route template, outcome, elapsed time, and, once readiness has been consulted, the catalog state, without the search text, filter values, identifiers, or any catalog payload

### Requirement: Compact Target Validation Gate
The repository SHALL provide one documented validation command that runs .NET formatting, build, unit, integration, and architecture tests; frontend lint, typecheck, unit, component, generated-contract, and bundle-budget checks; release-mode Playwright accessibility and responsive smoke checks; and target image construction. CI SHALL run the same logical gate without requiring a hosted service.

#### Scenario: Validate a correct target slice
- **WHEN** the complete target validation command runs with Docker available
- **THEN** every backend, database, frontend, browser, accessibility, contract, budget, and image check passes using local resources

#### Scenario: Reject generated drift
- **WHEN** source changes make the committed OpenAPI or generated browser contract stale
- **THEN** validation fails and identifies the artifact that must be regenerated

### Requirement: Local Reset and Recovery Boundaries
The repository SHALL document a one-command reset for the disposable target database and a non-destructive stop when a legacy catalog connection is configured. Reset automation MUST affect only the target Compose project and MUST refuse to delete an externally selected or preserved Phoenix volume. Rolling back a target change that only reads legacy catalog data SHALL require no product-data reversal, because target code performs no legacy product DML.

#### Scenario: Reset disposable target state
- **WHEN** a developer invokes the documented reset against the default target Compose project
- **THEN** only target containers and the target-specific volume are recreated

#### Scenario: Stop a legacy-connected target safely
- **WHEN** a developer stops a target configured with a separate legacy catalog connection
- **THEN** target processes stop without dropping a schema, deleting a volume, or changing a legacy product row
