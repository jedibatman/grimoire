# Grimoire

Grimoire is a personal trading-card collection manager built in Elixir and Phoenix, with Magic: The Gathering as the primary initial use case. The project foundation is intentionally LiveView-first, Postgres-first, Docker-first, and OIDC-first.

The core bet is simple: keep the app as one Phoenix system for browser UI, REST API, and identity provider responsibilities, and avoid a separate frontend until LiveView is no longer enough.

## Foundation goals

- Manage a personal card collection through a server-rendered, LiveView-first UI.
- Keep `User` as the canonical internal principal for authN and authZ decisions.
- Support a unified native magic-link access flow and external OIDC sign-in from the start.
- Expose Grimoire itself as an OIDC-compatible provider for API clients and future integrations.
- Publish a versioned REST API with a formal OpenAPI definition.
- Keep Docker, CI, docs, and code moving together instead of drifting apart.

## Tech stack

- Elixir
- Phoenix 1.8
- Phoenix LiveView
- Ecto
- PostgreSQL
- Boruta for the first-party OAuth2/OIDC provider surface
- Assent for external OIDC relying-party flows
- OpenApiSpex for the generated OpenAPI contract
- Docker Compose for local development
- GitHub Actions for CI

## Identity model

Grimoire is intentionally OIDC-first.

- Native browser auth uses Phoenix magic links through one unified sign-in/sign-up page.
- Real external OIDC providers are available on that same anonymous page and can seed new internal accounts.
- If an external provider returns a verified email that already belongs to a Grimoire account, Grimoire sends a confirmation email to approve the link and complete sign-in.
- The same Phoenix app exposes its own OAuth2/OIDC endpoints for Swagger UI and future PKCE clients.
- External identities authenticate users, but authorization remains internal.
- Email alone is never enough to auto-link an external identity to an existing account.

Canonical auth-related records:

- `User`
- `ExternalIdentity`
- Boruta OIDC client records

Initial scopes:

- `openid`
- `profile`
- `email`
- `catalog:read`
- `catalog:admin`
- `cards:read`
- `cards:write`

## Collection model

The collection layer now sits on top of a local MTG catalog:

- `CatalogCard`
  - canonical MTG printing row keyed by the Scryfall card UUID
  - stores normalized search fields plus the full Scryfall card payload
- `CatalogImport`
  - tracks local Scryfall bulk-data imports and no-op syncs
  - records whether the source was the committed development seed or a full snapshot import
  - records skipped-row counts and warning summaries for partial imports
- `Card`
  - `catalog_card_id`
  - `game`
  - `name`
  - `set_code`
  - `collector_number`
  - `quantity`
  - `condition`
  - `notes`

For MTG, new collection entries are expected to reference a local catalog printing through `catalog_card_id`. The catalog-backed flow derives `name`, `set_code`, and `collector_number` from that printing. Manual entries remain available for non-MTG and fallback records.

## MTG catalog and Scryfall sync

Grimoire uses Scryfall's bulk data as the canonical MTG metadata source.

- End-user MTG search and detail views read from the local Postgres catalog, not from live per-request Scryfall search traffic.
- The first implementation imports Scryfall's `default_cards` dataset only.
- Local development starts from a committed MTG seed under `src/priv/catalog/mtg`.
- That committed seed is the full set of printings from Scryfall `core` and `expansion` sets, so local MTG search/detail works immediately without a live sync.
- Full snapshot refreshes use the same `default_cards` dataset, but keep the downloaded file outside git in a host cache shared by native and Docker workflows.
- The full Scryfall card payload is stored as JSONB so the app keeps print-level detail without over-normalizing the first slice.
- Bulk metadata and downloads use `Req` with an explicit `User-Agent` and `Accept` header.

Planning size reference from Scryfall's bulk metadata on March 26, 2026:

- `default_cards`: `528,734,484` bytes
- `oracle_cards`: `169,899,038` bytes
- `all_cards`: `2,479,692,213` bytes
- `rulings`: `24,961,398` bytes

The local MTG browser/API flow uses only `default_cards` in this phase. That gives print-level identity and detail without paying the `all_cards` storage and import cost.

Catalog commands:

```bash
mix catalog.bootstrap mtg
mix catalog.sync mtg
mix catalog.sync mtg --force
mix catalog.sync mtg --from-file /path/to/default-cards.json[.gz]
mix catalog.seed.refresh mtg
mix catalog.seed.refresh mtg --from-file /path/to/default-cards.json[.gz]
```

Use `mix catalog.bootstrap mtg` for the committed development seed and `mix catalog.sync mtg` for the full snapshot path. Downloaded full snapshot files are cached outside git under `~/.cache/grimoire/catalog` by default. Override that with `GRIMOIRE_CATALOG_CACHE_DIR` if needed.

The app now auto-bootstraps the committed development seed in the default local workflows, so MTG lookup/search/detail work immediately after local setup unless you explicitly clear the database and skip bootstrap.

## REST API

The public API is versioned under `/api/v1`.

Current endpoints:

- `GET /api/health`
- `GET /api/openapi`
- `GET /api/v1/catalog/mtg/cards`
- `GET /api/v1/catalog/mtg/cards/:id`
- `POST /api/v1/admin/catalog/mtg/import`
- `GET /api/v1/cards`
- `POST /api/v1/cards`
- `GET /api/v1/cards/:id`
- `PATCH /api/v1/cards/:id`
- `DELETE /api/v1/cards/:id`

Current OIDC/OAuth surface:

- `GET /.well-known/openid-configuration`
- `GET /openid/authorize`
- `GET|POST /openid/userinfo`
- `GET /openid/jwks`
- `POST /oauth/token`
- `POST /oauth/revoke`
- `POST /oauth/introspect`

Interactive API docs are served at `/api/docs`.

The MTG catalog search uses local name/face-name matching with progressive browser updates and token-aware fuzzy matching for typo recovery.

## Running locally

### Docker-first workflow

1. Copy `.env.example` to `.env` if you want local overrides.
2. Start the app and database:

```bash
docker compose up --build
```

3. Visit [http://localhost:4000](http://localhost:4000).
4. Open the API docs at [http://localhost:4000/api/docs](http://localhost:4000/api/docs).

The default Docker workflow now seeds the local MTG catalog automatically from the committed development snapshot. If you want the full local snapshot instead, run:

```bash
docker compose exec web mix catalog.sync mtg
```

The `web` container runs database creation and migrations before starting Phoenix.
It also seeds the OAuth/OIDC defaults, bootstraps the committed MTG catalog seed when the catalog is empty, installs asset tooling, builds the Tailwind/esbuild bundles, and uses
`GRIMOIRE_DATABASE_URL` inside the container so the app talks to the `db`
service rather than inheriting a host-level `DATABASE_URL` that points at
`localhost`. The full snapshot cache is mounted from `~/.cache/grimoire/catalog`
on the host into `/catalog-cache` inside the container so Docker and native
commands can share the same Scryfall bulk download.
The OIDC sidecar is part of the default compose project so `docker compose stop`
shuts it down together with the app stack.

If you already have something bound to Postgres on your host, override
`POSTGRES_PORT` in `.env` before starting the stack.

### Local OIDC interoperability sidecar

A local Keycloak sidecar is included in the default compose stack for discovery-level interoperability checks:

```bash
docker compose up --build
```

The sidecar defaults to `admin` / `admin` for local bootstrap access. Override those
with `KC_BOOTSTRAP_ADMIN_USERNAME` and `KC_BOOTSTRAP_ADMIN_PASSWORD` if you need
different local credentials.

If you want Grimoire to offer an external-provider sign-in button against that profile, configure these variables:

- `OIDC_INTEROP_ISSUER`
- `OIDC_INTEROP_CLIENT_ID`
- `OIDC_INTEROP_CLIENT_SECRET`
- `OIDC_INTEROP_LABEL` (optional)
- `OIDC_INTEROP_SCOPE` (optional)

You can also bypass those individual variables and provide `OIDC_PROVIDERS_JSON` directly.
That variable is only for third-party providers. Grimoire's own internal Boruta provider is not configured there.

### Native Elixir workflow

If you already have a local Postgres instance available:

```bash
export DATABASE_URL=ecto://postgres:postgres@127.0.0.1:5432/grimoire_dev
mix setup
mix phx.server
```

`mix setup` now bootstraps the committed MTG catalog seed after database setup. Run `mix catalog.sync mtg` separately if you want the full local snapshot.

## Database bootstrap

Database setup is part of the standard aliases:

```bash
mix ecto.setup
mix run src/priv/repo/seeds.exs
```

The seed script creates:

- the initial OAuth scopes
- the first-party Grimoire public PKCE client used by Swagger UI and future first-party OIDC clients

It does not create admin users. Promote an existing user with:

```bash
mix users.promote_admin user@example.com
```

Admin users can then request the `catalog:admin` scope and call `POST /api/v1/admin/catalog/mtg/import` to bootstrap the committed seed or trigger a full snapshot import through the versioned API.

## Quality gates

Use these commands before handing work off:

```bash
mix format --check-formatted
mix compile --warnings-as-errors
mix credo --strict
mix test
mix docs
docker build -t grimoire:local .
```

Or run the combined checks:

```bash
mix check
```

Browser-level regression coverage is available through a dedicated Playwright container:

```bash
corepack enable pnpm
pnpm test:e2e
```

That command starts the app dependencies through Docker Compose and runs the
browser checks from the Playwright container against `http://web:4000` on the
compose network.

## CI

GitHub Actions verifies:

- formatting
- compilation with warnings as errors
- Credo
- docs generation
- migrations and tests against Postgres
- Playwright integration coverage for local asset serving and OpenAPI docs loading
- Docker image build
- a local OIDC interoperability smoke check

## Documentation

- Architecture notes: [docs/architecture.md](docs/architecture.md)
- Working rules for agentic/codegen collaboration: [AGENTS.md](AGENTS.md)

## Current product shape

The foundation is intentionally opinionated:

- single Phoenix app with source living under `src/`
- no umbrella split
- no separate SPA
- Postgres only
- LiveView as the primary UI
- `/users/log-in` as the canonical browser access page
- `/users/register` kept only as a compatibility redirect to `/users/log-in`
- versioned REST from day one
- large early-stage refactors are acceptable when the shape improves

Repository layout highlights:

- `src/lib` for application code
- `src/config` for Phoenix and runtime configuration
- `src/test` for tests and fixtures
- `src/assets` for frontend assets
- `src/priv` for seeds, migrations, gettext, and static output

## Deferred work

Not part of the current foundation pass:

- pricing ingestion
- deckbuilding
- marketplace integrations
- organizations and team-level authorization
- scheduled sync jobs and background imports
- dynamic client registration
- non-auth-code OAuth grants
