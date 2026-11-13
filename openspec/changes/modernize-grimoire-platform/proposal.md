## Why

Grimoire's current Phoenix system has grown into a capable but tightly coupled application whose browser UI, public API, identity provider, background work, and a large deterministic MTG rules engine all migrate together. Its 7,500-line bespoke planning corpus also mixes active intent, stale status, implementation evidence, and history, so the repository needs an OpenSpec-governed modernization program before a safe stack replacement can begin.

## What Changes

- Establish OpenSpec as the sole structured change-lifecycle and active-work authority before any implementation child merges; Git remains raw implementation history, and only authentic OpenSpec changes enter the OpenSpec archive.
- Baseline the current product behavior from code, schemas, tests, and generated contracts before using it as the migration parity oracle.
- **BREAKING** Replace the Elixir/Phoenix/LiveView runtime with a .NET 11 modular-monolith backend and a Vue 3 + Vite TypeScript application, delivered from one same-origin Docker artifact run by local Compose and shaped for a future release.
- Preserve PostgreSQL 16 and stable data identifiers while the bootstrap inspects required legacy shapes read-only, target features evolve against isolated data, and reviewed EF Core migrations touch the canonical database only at final cutover.
- Preserve the canonical user, ownership, entitlement, OAuth scope, and no-email-auto-merge invariants while replacing the browser session and first-party OAuth/OIDC implementation.
- Expand explicit target browser/API contracts for behavior that currently exists only inside LiveView, while retaining the versioned bearer-token `/api/v1` boundary for parity, local automation, and future clients; no external compatibility population is currently known.
- Build independently archivable target-stack vertical slices on an isolated local target database, compare them with the normative capabilities and Phoenix reference offline, and perform one deliberate owner-operated local cutover with forced reauthentication after the target is complete.
- Replace roadmap/owner-plan documentation with current-state architecture, development, operations, security, API, and accepted-decision documentation; retain raw implementation history in Git and OpenSpec archives.
- **BREAKING** Remove the bespoke `docs/planning/**` owner-plan corpus and the standalone future-work roadmap only after verified requirements, durable decisions, active work, and explicit dispositions have OpenSpec homes.

## Capabilities

### New Capabilities

- `modernization-program-contract`: A transient, active-change-only contract for characterization, child ownership, one-writer migration, review, rollback, identity point-of-no-return, legacy disposition, and archive gates. This delta is intentionally archived with `--skip-specs`; each child owns and syncs the enduring capabilities it makes true.

### Modified Capabilities

<!-- No main OpenSpec capabilities exist yet. Current product behavior will first be
     baselined from executable evidence, then later slice changes will modify those
     capabilities rather than treating the bespoke plans as requirements. -->

## Impact

- Affected runtime surfaces: `src/lib/**`, `src/config/**`, `src/priv/**`, `src/assets/**`, Mix tasks, Phoenix routes/LiveViews/controllers, Oban workers, and the deterministic MTG rules engine.
- Affected contracts: browser routes, browser-only LiveView behavior, `/api/v1`, OpenAPI 3.1, OAuth 2.0/OpenID Connect endpoints, session behavior, job semantics, and PostgreSQL schema ownership.
- Affected delivery surfaces: `Dockerfile*`, `docker-compose.yml`, `.github/workflows/**`, Playwright, local setup, a CI-built release-shape image, health checks, and local diagnostics with optional telemetry export.
- Affected documentation: `README.md`, `AGENTS.md`, `docs/architecture.md`, `docs/catalog-source-roadmap.md`, and `docs/planning/**`.
- Repository-owner approval to execute this task graph was recorded on 2026-07-20. Remote hosting, deployment infrastructure, and production operations remain out of scope and require a later OpenSpec proposal if they become relevant.
