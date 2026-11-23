# Grimoire

Grimoire is a personal trading-card collection manager, with Magic: The Gathering as the primary use case. The product is being rewritten from Phoenix to a .NET backend with a Vue frontend, so the repository holds two independent local apps.

## Status

| Stack | Source | Origin | Database | Role | Implemented scope |
| --- | --- | --- | --- | --- | --- |
| Phoenix reference | `src/lib`, `src/assets`, `src/priv`, `docker-compose.yml` | `http://localhost:4000` | Phoenix PostgreSQL (Compose volume `postgres-data`) | Canonical local runtime and data writer; frozen reference | The working product: catalog, collection, decks and playtester, analytics, operator console, REST API, and first-party OIDC provider |
| .NET and Vue target | `src/backend`, `src/frontend`, `compose.target.yml` | `http://localhost:4100` | Its own PostgreSQL 16 (volume `grimoire-target-pgdata`), which also holds its catalog | Noncanonical rewrite | Shell, health, magic-link, password, and external OIDC sign-in, account settings, its own OAuth2/OIDC provider, catalog search and detail in the browser and over `/api/v1`, the collection in the browser at `/cards` (including the add, pack, and re-identification controls on the catalog pages) and over `/api/v1/cards`, catalog import from the committed seed, Scryfall, or a server-local file, weekly snapshot and daily pricing and refresh-signal jobs run by `target-worker`, the administrator import API, the catalog and pricing operator console at `/admin`, and the API docs page |

Grimoire is local-only: there is no hosted environment, deployment pipeline, or external user, and CI validates without deploying anything.

The apps never call each other. The target does not proxy Phoenix or accept Phoenix sessions or tokens. It serves the `/api/v1` catalog reads and collection cards on its own origin with its own tokens, while Phoenix's `/api/v1` stays the canonical API until cutover. It keeps its catalog and its collection's `cards` table in its own database, and imports the catalog from the committed seed or from Scryfall, never from Phoenix. Its collection starts empty. Its only path to Phoenix data is one optional, explicitly configured read-only connection for identity, `ConnectionStrings:LegacyIdentityInspection`, used by the one-shot `inspect-legacy-identity` mode. Phoenix owns every product route until one deliberate local cutover at the end of the rewrite. Target work in progress is scoped by the [`modernize-grimoire-platform`](openspec/changes/modernize-grimoire-platform/) umbrella change and its [child changes](openspec/changes/modernize-grimoire-platform/design.md#2-child-contract-dependencies-and-write-ownership).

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
pnpm target:catalog-bootstrap
```

`pnpm target:start` builds the target image, starts `target-web` and `target-worker`, the job runner, and serves the target on `http://localhost:4100`, ready with catalog state `not_ready` (empty catalog tables), with interactive API docs at `/api/docs`. `pnpm target:catalog-bootstrap` then imports the committed seed bundle, and the catalog becomes `available`. The collection at `/cards` is ready as soon as `migrate` has run, before any import, though adding an MTG card needs the imported catalog to pick its print. After that, `pnpm target:catalog-sync` queues a Scryfall snapshot refresh for the worker, and `pnpm target:jobs` lists, retries, and cancels jobs or runs a schedule now. It needs Docker with Compose, Node 24.11 or later, and pnpm 10.17.1. [Target Development](docs/development/target-development.md) covers the native loop, the worker and import mounts, catalog data, and validation. [Target Operations](docs/operations/target-operations.md) covers health, catalog, and collection states, collection shape refusals, the worker, the catalog and job commands, diagnostics, job and import recovery, reset, identity credentials and their recovery, and administrator promotion.

## Identity

### Phoenix Reference Identity

Phoenix signs users in with passwordless magic links or a configured external OIDC provider, both from one page at `/users/log-in`. `User` is the canonical principal, and an external identity is never linked to an existing account by email alone. Phoenix is also a first-party OAuth2/OIDC provider for API clients and the API docs. Authorization stays internal: scopes, ownership, and the admin flag decide access, never upstream provider roles. [Phoenix Identity And Access](docs/architecture.md#phoenix-identity-and-access) has the model, and the [`identity-and-access`](openspec/specs/identity-and-access/spec.md) main spec has the rules.

### Target Identity

The target signs users in with emailed magic links from `/users/log-in`, accepts existing passwords through a JSON compatibility endpoint with no browser form, and keeps server-side browser sessions in its own database. Users can also sign in with a configured external OpenID Connect provider (none is configured by default). Signed-in users manage their email, locale, and linked identities at `/users/settings`, and the one-shot `promote-admin` mode grants administrator status, which opens the operator console at `/admin`. It ships no mail adapter: in Development, account mail goes to an in-memory preview at `/dev/mailbox`. The browser catalog and collection need a signed-in session. The target is also Grimoire's own OAuth2/OIDC provider, at the same paths as Phoenix's, and `migrate` registers its clients, today only the API documentation client, from a checked-in manifest. Its access tokens with `catalog:read` call the `/api/v1` catalog reads, and those with `cards:read` or `cards:write` the `/api/v1/cards` collection operations, including from the `/api/docs` page. Mail delivery outside the Development preview is not built; the archived [`establish-dotnet-identity`](openspec/changes/archive/2026-11-17-establish-dotnet-identity/) change leaves it to cutover ([OD-7](openspec/changes/archive/2026-11-17-establish-dotnet-identity/design.md#open-decisions)). [Target Identity](docs/architecture.md#target-identity) and [Target Identity Provider](docs/architecture.md#target-identity-provider) have the model.

Every user signs in again at the final cutover: the target honors only what it issued itself, so Phoenix cookies, magic links, and Boruta tokens stop working, while passwords carry over ([Target Identity](docs/architecture.md#target-identity)).

## Documentation

Each kind of information has one owner:

| Information | Owner |
| --- | --- |
| Normative current behavior | [`openspec/specs/`](openspec/specs/) (synced main specs) |
| Active scope, design, tasks, status | [`openspec/changes/`](openspec/changes/) |
| Wire syntax | Phoenix: the generated `/api/openapi` document; target: [`grimoire-target.json`](src/backend/Grimoire.Server/openapi/grimoire-target.json) for the application routes and [`grimoire-public.json`](src/backend/Grimoire.Server/openapi/grimoire-public.json), served at `/api/openapi`, for `/api/health` and `/api/v1` |
| Implemented architecture and current local topology | [Architecture Overview](docs/architecture.md) |
| Local development and validation | `docs/development/`: [Phoenix Development](docs/development/phoenix-development.md), [Target Development](docs/development/target-development.md) |
| Health, diagnostics, operator tasks, reset, recovery | `docs/operations/`: [Phoenix Operations](docs/operations/phoenix-operations.md), [Target Operations](docs/operations/target-operations.md) |
| Accepted costly rationale | [Decision records](docs/decisions/decision-index.md) |
| Contributor and agent working rules | [AGENTS.md](AGENTS.md) |
| History | Git and [`openspec/changes/archive/`](openspec/changes/archive/) |

When a current document conflicts with a synced main spec or a generated OpenAPI document, the spec or generated contract governs and the document is a defect. A mechanical correction with no requirement or task effect is a trivial fix; any other correction goes through an OpenSpec change. A current document never introduces, widens, or relaxes a requirement. Documents summarize a capability and link its spec rather than restating it.

## Known Gaps

Each item names the stack it applies to. Phoenix is frozen, so its gaps stay unbuilt there.

- Target: its product features are the catalog (search and detail, import, and the weekly snapshot, daily pricing, and daily refresh-signal jobs), the collection, and the operator console's catalog and pricing sections. Decks, analytics (including the collection page's analytics panel and the collection product events), and the console's product-access and usage sections exist only in Phoenix. The archived [`migrate-collection`](openspec/changes/archive/2026-11-23-migrate-collection/) change ported the collection. Its identity is complete apart from these gaps: it has no mail delivery outside the Development preview, and the cutover that adopts Phoenix's users, after which each signs in again, has not happened ([Target Identity](#target-identity)).
- Phoenix: there is no billing-backed plan catalog, self-serve plan change, checkout, or subscription synchronization. Admins set the free or premium tier by hand.
- Phoenix: pricing covers the daily refresh and freshness reporting only; there is no wider market intelligence, and pricing refresh has no public API or Mix task.
- Both stacks: Scryfall is the only catalog source for metadata, prices, and images; there are no provider-specific boundaries ([decision record 0001](docs/decisions/0001-scryfall-current-catalog-source.md)).
- Phoenix: deck import accepts text decklists only: there is no CSV, MTGO `.dek`, or URL import, and no import API.
- Phoenix: the Commander playtester has no saved sessions, replay browser, public API, or remote players.
- Phoenix: rules coverage is partial and explicit: the playtester reports unsupported cards as readiness blockers rather than approximating them, and the Commander decks used to measure coverage are not fully supported.
- Phoenix: there are no marketplace integrations, organizations or team-level authorization, mobile-native clients, or dynamic OAuth client registration.
