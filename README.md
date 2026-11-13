# Grimoire

Grimoire is a personal trading-card collection manager, with Magic: The Gathering as the primary use case. The product is being rewritten from Phoenix to a .NET backend with a Vue frontend, so the repository holds two independent local apps.

## Status

| Stack | Source | Origin | Database | Role | Implemented scope |
| --- | --- | --- | --- | --- | --- |
| Phoenix reference | `src/lib`, `src/assets`, `src/priv`, `docker-compose.yml` | `http://localhost:4000` | Phoenix PostgreSQL (Compose volume `postgres-data`) | Canonical local runtime and data writer; frozen reference | The working product: catalog, collection, decks and playtester, analytics, operator console, REST API, and first-party OIDC provider |
| .NET and Vue target | `src/backend`, `src/frontend`, `compose.target.yml` | `http://localhost:4100` | Its own PostgreSQL 16 (volume `grimoire-target-pgdata`) | Noncanonical bootstrap | Shell, health, one read-only catalog slice, Development-only principal |

Grimoire is local-only: there is no hosted environment, deployment pipeline, or external user, and CI validates without deploying anything.

The apps never call each other. The target does not proxy Phoenix, accept Phoenix sessions or tokens, or serve `/api/v1`. It reads Phoenix data only through an optional, explicitly configured read-only catalog connection. Phoenix owns every product route until one deliberate local cutover at the end of the rewrite. Target work in progress is scoped by the [`modernize-grimoire-platform`](openspec/changes/modernize-grimoire-platform/) umbrella change and its [child changes](openspec/changes/modernize-grimoire-platform/design.md#2-child-contract-dependencies-and-write-ownership).

## Stacks

- **Phoenix reference:** Elixir, Phoenix 1.8 with LiveView, Ecto, and PostgreSQL. Boruta provides the first-party OAuth2/OIDC provider, Assent the external OIDC sign-in, OpenApiSpex the generated OpenAPI contract, and Oban the background jobs.
- **Target:** .NET 11 (SDK pinned in `global.json`), ASP.NET Core Minimal APIs, EF Core with Npgsql on the 10.x line, and PostgreSQL 16 ([decision record 0004](docs/decisions/0004-dotnet-feature-first-modular-monolith.md)). The frontend is Vue 3, Vite, strict TypeScript, Vue Router, and TanStack Query, with a generated `openapi-typescript` and `openapi-fetch` contract ([decision record 0003](docs/decisions/0003-vue-frontend-for-target.md)). Tests use Vitest, Testing Library, MSW, Playwright, and axe.
- **Shared:** Docker Compose for local development, one Compose file per stack, and GitHub Actions for CI.

## Quick Start

### Phoenix Reference Quick Start

```bash
docker compose up --build
docker compose --profile catalog run --rm catalog-bootstrap
```

The first command starts Phoenix on `http://localhost:4000`, with interactive API docs at `/api/docs`. The second loads the committed catalog seed. [Phoenix Development](docs/development/phoenix-development.md) covers prerequisites, the native loop, catalog commands, and quality gates. [Phoenix Operations](docs/operations/phoenix-operations.md) covers admin bootstrap and operator tasks.

### Target Quick Start

```bash
pnpm install
pnpm target:start
```

This builds the target image and serves the target on `http://localhost:4100`, ready with catalog state `absent`. It needs Docker with Compose, Node 24.11 or later, and pnpm 10.17.1. [Target Development](docs/development/target-development.md) covers the native loop, connecting a legacy catalog, and validation. [Target Operations](docs/operations/target-operations.md) covers health states, diagnostics, and reset.

## Identity

### Phoenix Reference Identity

Phoenix signs users in with passwordless magic links or a configured external OIDC provider, both from one page at `/users/log-in`. `User` is the canonical principal, and an external identity is never linked to an existing account by email alone. Phoenix is also a first-party OAuth2/OIDC provider for API clients and the API docs. Authorization stays internal: scopes, ownership, and the admin flag decide access, never upstream provider roles. [Phoenix Identity And Access](docs/architecture.md#phoenix-identity-and-access) has the model, and the [`identity-and-access`](openspec/specs/identity-and-access/spec.md) main spec has the rules.

### Target Identity

The target has no sign-in yet; its only principal is the Development-only bootstrap principal described in [Target Identity](docs/architecture.md#target-identity).

## Documentation

Each kind of information has one owner:

| Information | Owner |
| --- | --- |
| Normative current behavior | [`openspec/specs/`](openspec/specs/) (synced main specs) |
| Active scope, design, tasks, status | [`openspec/changes/`](openspec/changes/) |
| Wire syntax | Phoenix: the generated `/api/openapi` document; target: [`grimoire-target.json`](src/backend/Grimoire.Server/openapi/grimoire-target.json) |
| Implemented architecture and current local topology | [Architecture Overview](docs/architecture.md) |
| Local development and validation | `docs/development/`: [Phoenix Development](docs/development/phoenix-development.md), [Target Development](docs/development/target-development.md) |
| Health, diagnostics, operator tasks, reset, recovery | `docs/operations/`: [Phoenix Operations](docs/operations/phoenix-operations.md), [Target Operations](docs/operations/target-operations.md) |
| Accepted costly rationale | [Decision records](docs/decisions/decision-index.md) |
| Contributor and agent working rules | [AGENTS.md](AGENTS.md) |
| History | Git and [`openspec/changes/archive/`](openspec/changes/archive/) |

When a current document conflicts with a synced main spec or a generated OpenAPI document, the spec or generated contract governs and the document is a defect. A mechanical correction with no requirement or task effect is a trivial fix; any other correction goes through an OpenSpec change. A current document never introduces, widens, or relaxes a requirement. Documents summarize a capability and link its spec rather than restating it.

## Known Gaps

Each item names the stack it applies to. Phoenix is frozen, so its gaps stay unbuilt there.

- Target: the target implements no product feature beyond the read-only bootstrap catalog slice, and it has no sign-in.
- Phoenix: there is no billing-backed plan catalog, self-serve plan change, checkout, or subscription synchronization. Admins set the free or premium tier by hand.
- Phoenix: pricing covers the daily refresh and freshness reporting only; there is no wider market intelligence, and pricing refresh has no public API or Mix task.
- Both stacks: Scryfall is the only catalog source for metadata, prices, and images; there are no provider-specific boundaries ([decision record 0001](docs/decisions/0001-scryfall-current-catalog-source.md)).
- Phoenix: deck import accepts text decklists only: there is no CSV, MTGO `.dek`, or URL import, and no import API.
- Phoenix: the Commander playtester has no saved sessions, replay browser, public API, or remote players.
- Phoenix: rules coverage is partial and explicit: the playtester reports unsupported cards as readiness blockers rather than approximating them, and the Commander decks used to measure coverage are not fully supported.
- Phoenix: there are no marketplace integrations, organizations or team-level authorization, mobile-native clients, or dynamic OAuth client registration.
