## ADDED Requirements

### Requirement: The target is a right-sized .NET modular monolith
The target backend SHALL use the current supported .NET 10 LTS line as one feature-first ASP.NET Core deployable with explicit Accounts, Catalog, Collection, Analytics, Decks, Operations, Instrumentation, and infrastructure boundaries.

#### Scenario: A feature is added to the target backend
- **WHEN** code belongs to one product capability
- **THEN** its endpoints, use cases, validation, persistence configuration, and tests are co-located by feature without mandatory mediator, generic repository, or multi-project ceremony

### Requirement: The deterministic game kernel is isolated
The MTG rules engine SHALL be a pure independently compiled library with immutable inputs/outputs, deterministic replay vectors, state hashes, capability-provider boundaries, and no database, web, scheduler, or configuration dependencies.

#### Scenario: A rules behavior is ported
- **WHEN** a C# implementation claims parity with the Elixir kernel
- **THEN** shared golden scenarios produce equivalent legal actions, viewer projections, state hashes or explicitly versioned hash replacements, replay outcomes, and unsupported-capability results

### Requirement: Browser and public API surfaces remain distinct
ASP.NET Core SHALL expose cookie-authenticated same-origin browser/BFF endpoints separately from the bearer-token `/api/v1` compatibility surface and SHALL map API, auth, OAuth/OIDC, health, and documentation routes before SPA fallback.

#### Scenario: A browser route is refreshed directly
- **WHEN** the route is not an API, auth, protocol, health, or documentation endpoint
- **THEN** ASP.NET Core serves the Vue application while reserved endpoints can never fall through to `index.html`

### Requirement: PostgreSQL-specific behavior is preserved deliberately
The .NET data layer SHALL use EF Core 10 and Npgsql for ordinary persistence while retaining explicit PostgreSQL types, extensions, indexes, locks, fuzzy search, arrays, JSONB, UUIDs, and set-based catalog-import behavior.

#### Scenario: The full catalog is imported
- **WHEN** hundreds of megabytes of source data are processed
- **THEN** the implementation uses streaming, staging, COPY, set-based upserts, bounded memory, and audited transactions rather than tracked per-row EF insertion

### Requirement: Transport and failure contracts are explicit
The platform SHALL generate OpenAPI 3.1 documents at build time, use typed request/response DTOs, propagate cancellation, centralize unexpected failure handling, and preserve legacy `/api/v1` envelopes while using Problem Details for new browser contracts.

#### Scenario: Browser input fails business validation
- **WHEN** the backend rejects a BFF command
- **THEN** it returns a stable machine-readable problem with field and global errors that the Vue form can render without parsing prose

### Requirement: Durable jobs preserve business semantics
The target SHALL use a PostgreSQL-backed durable job engine selected by a bounded acceptance spike and SHALL preserve app-owned operation audits, retry limits, timeouts, uniqueness, cancellation, stale-job handling, queue isolation, and operator visibility.

#### Scenario: Candidate scheduler behavior is insufficient
- **WHEN** Hangfire PostgreSQL cannot meet .NET 10 support, maintenance, licensing, uniqueness, cancellation, or operational requirements
- **THEN** the implementation evaluates the documented Quartz.NET fallback without introducing two target schedulers

### Requirement: Additional infrastructure is evidence-gated
The initial target SHALL NOT introduce microservices, Redis, a distributed event bus, runtime SSR, SignalR, Native AOT, or a separate frontend server unless measured requirements in a later OpenSpec change justify them.

#### Scenario: Multi-instance playtest state is not required
- **WHEN** the deployment remains a single web instance for this personal application
- **THEN** ephemeral playtest state uses bounded owner-scoped server memory rather than a distributed cache

