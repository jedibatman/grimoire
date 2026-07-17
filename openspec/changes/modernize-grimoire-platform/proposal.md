## Why

Grimoire's current Phoenix system has grown into a capable but tightly coupled application whose browser UI, public API, identity provider, background work, and a large deterministic MTG rules engine all migrate together. Its 7,500-line bespoke planning corpus also mixes active intent, stale status, implementation evidence, and history, so the repository needs an OpenSpec-governed modernization program before a safe stack replacement can begin.

## What Changes

- Make OpenSpec the only source of truth for active change scope, requirements, design decisions, implementation tasks, and archived change history.
- Baseline the current product behavior from code, schemas, tests, and generated contracts before using it as the migration parity oracle.
- **BREAKING** Replace the Elixir/Phoenix/LiveView runtime with a .NET 10 modular-monolith backend and a Vue 3 + Vite TypeScript application, delivered from one same-origin production image.
- Preserve PostgreSQL 16 and stable data identifiers while adopting the existing schema through additive, fingerprint-gated EF Core migrations.
- Preserve the canonical user, ownership, entitlement, OAuth scope, and no-email-auto-merge invariants while replacing the browser session and first-party OAuth/OIDC implementation.
- Expand explicit browser/BFF contracts for behavior that currently exists only inside LiveView, while retaining the versioned bearer-token `/api/v1` boundary for external clients.
- Migrate through independently archivable vertical-slice OpenSpec changes with one writer per aggregate, differential parity tests, reversible routing, and a late identity-provider/scheduler cutover.
- Replace roadmap/owner-plan documentation with current-state architecture, development, operations, security, API, and accepted-decision documentation; retain raw implementation history in Git and OpenSpec archives.
- **BREAKING** Remove the bespoke `docs/planning/**` owner-plan corpus and the standalone future-work roadmap only after verified requirements, durable decisions, active work, and explicit dispositions have OpenSpec homes.

## Capabilities

### New Capabilities

- `openspec-change-governance`: OpenSpec authority, lifecycle, legacy-plan disposition, child-change boundaries, validation, and review requirements.
- `current-state-documentation`: A current-state-first documentation model with explicit authority, accepted-decision, historical-curation, and staleness rules.
- `modern-dotnet-platform`: The target .NET backend, modular boundaries, browser/API hosting model, persistence approach, background work, and dependency constraints.
- `vue-frontend-application`: The selected Vue application architecture, state ownership, accessibility, generated-contract, testing, and delivery requirements.
- `data-and-identity-continuity`: Preservation and cutover requirements for PostgreSQL data, canonical principals, external identities, browser sessions, OAuth/OIDC clients, scopes, and keys.
- `behavioral-parity-and-cutover`: Characterization, differential verification, vertical-slice ownership, rollout, rollback, and legacy-runtime retirement requirements.
- `delivery-and-operability`: CI, containers, schema deployment, health, observability, supply-chain, interoperability, performance, and release evidence requirements.

### Modified Capabilities

<!-- No main OpenSpec capabilities exist yet. Current product behavior will first be
     baselined from executable evidence, then later slice changes will modify those
     capabilities rather than treating the bespoke plans as requirements. -->

## Impact

- Affected runtime surfaces: `src/lib/**`, `src/config/**`, `src/priv/**`, `src/assets/**`, Mix tasks, Phoenix routes/LiveViews/controllers, Oban workers, and the deterministic MTG rules engine.
- Affected contracts: browser routes, browser-only LiveView behavior, `/api/v1`, OpenAPI 3.1, OAuth 2.0/OpenID Connect endpoints, session behavior, job semantics, and PostgreSQL schema ownership.
- Affected delivery surfaces: `Dockerfile*`, `docker-compose.yml`, `.github/workflows/**`, Playwright, local setup, production image/release workflow, health checks, and telemetry.
- Affected documentation: `README.md`, `AGENTS.md`, `docs/architecture.md`, `docs/catalog-source-roadmap.md`, and `docs/planning/**`.
- Migration implementation is intentionally out of scope for this proposal-generation turn. The resulting task graph requires explicit approval before application code, schema, routing, or runtime ownership changes begin.
