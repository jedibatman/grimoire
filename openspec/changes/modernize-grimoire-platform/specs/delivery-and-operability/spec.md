## ADDED Requirements

### Requirement: Production uses immutable least-privilege images
The target SHALL build Vue in a pinned Node/pnpm stage, publish .NET in an SDK stage, and run the combined web assets and backend in an ASP.NET runtime image with no source mounts, SDK, package manager, runtime install, or root requirement.

#### Scenario: The production image is tested
- **WHEN** CI starts the built image
- **THEN** it runs as non-root with an immutable filesystem where practical and serves reserved endpoints plus direct SPA routes without a production Node process

### Requirement: Schema deployment is a controlled role
Database adoption and migrations SHALL run as a reviewed one-shot deployment job with schema-owner credentials distinct from ordinary runtime DML credentials.

#### Scenario: The web process starts on an old schema
- **WHEN** required migration/adoption state is absent
- **THEN** readiness fails and the web process does not silently mutate the database at startup

### Requirement: CI validates every contract dimension
Required PR checks SHALL cover OpenSpec/docs, locked .NET restore/static/unit tests, frozen frontend lint/type/unit/build, PostgreSQL greenfield and Ecto-to-EF adoption, public/BFF OpenAPI and OIDC contracts, production image security, and integrated Playwright journeys.

#### Scenario: Generated contract output drifts
- **WHEN** backend OpenAPI or frontend generated types differ from committed expected output
- **THEN** CI fails until the contract change and its compatibility disposition are reviewed together

### Requirement: Runtime health separates liveness and readiness
The target SHALL provide process liveness, startup, and readiness probes while preserving `/api/health` compatibility; readiness SHALL verify PostgreSQL, expected schema, required signing/key storage, and durable job storage but SHALL NOT depend on Scryfall or an external identity provider.

#### Scenario: Scryfall is unavailable
- **WHEN** the application can safely serve existing data but cannot refresh upstream catalog data
- **THEN** readiness remains healthy and the dependency failure is exposed through job/operation telemetry

### Requirement: Observability is present before feature traffic
Web and worker roles SHALL emit structured redacted logs, OTLP traces, runtime/HTTP/Npgsql/job metrics, service version, commit identity, correlation IDs, and product-specific catalog/pricing/auth signals without exposing secrets, PII, collection notes, or hidden game state.

#### Scenario: An authentication or job failure occurs
- **WHEN** operators investigate the failure
- **THEN** logs and traces correlate the request/job and identify the failing boundary without containing tokens, codes, magic links, connection strings, or private data

### Requirement: Supply-chain and release evidence is retained
CI/CD SHALL restore provenance and SBOM generation, scan dependencies and images, sign or attest the immutable image, promote the same digest through environments, and retain failure diagnostics and release evidence.

#### Scenario: A production release is approved
- **WHEN** staging migrations, contracts, OIDC interoperability, critical Playwright journeys, readiness, and security gates pass
- **THEN** production promotes the exact tested image digest behind an explicit approval and retains the prior compatible revision for routing rollback

### Requirement: Recovery and scheduler ownership are rehearsed
The release process SHALL prove backup restoration, application routing rollback, job drain/reconciliation, and exactly-one scheduler ownership before the affected production cutover.

#### Scenario: Scheduler ownership changes
- **WHEN** target recurring jobs are enabled
- **THEN** Phoenix schedules are disabled, active Oban work is drained or explicitly dispositioned, audit rows reconcile, and duplicate target scheduling is prevented

### Requirement: Broader quality gates run at appropriate cadence
PRs SHALL run a focused Chromium critical path, while nightly or release gates SHALL cover Firefox, WebKit, mobile, accessibility, performance, DAST, and restore/migration rehearsal.

#### Scenario: Automated accessibility checks pass
- **WHEN** a representative route is considered release-ready
- **THEN** it also passes defined manual keyboard, focus, and screen-reader checks because automated scans alone are insufficient

