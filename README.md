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
- `cards:read`
- `cards:write`

## Collection model

The first domain slice is intentionally narrow:

- `Card`
  - `game`
  - `name`
  - `set_code`
  - `collector_number`
  - `quantity`
  - `condition`
  - `notes`

All cards are owned by a single internal user. Authorization is based on card ownership and OAuth scopes.

## REST API

The public API is versioned under `/api/v1`.

Current endpoints:

- `GET /api/health`
- `GET /api/openapi`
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

## Running locally

### Docker-first workflow

1. Copy `.env.example` to `.env` if you want local overrides.
2. Start the app and database:

```bash
docker compose up --build
```

3. Visit [http://localhost:4000](http://localhost:4000).
4. Open the API docs at [http://localhost:4000/api/docs](http://localhost:4000/api/docs).

The `web` container runs database creation and migrations before starting Phoenix.
It also installs asset tooling, builds the Tailwind/esbuild bundles, and uses
`GRIMOIRE_DATABASE_URL` inside the container so the app talks to the `db`
service rather than inheriting a host-level `DATABASE_URL` that points at
`localhost`.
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

## Database bootstrap

Database setup is part of the standard aliases:

```bash
mix ecto.setup
mix run src/priv/repo/seeds.exs
```

The seed script creates:

- the initial OAuth scopes
- the first-party Grimoire public PKCE client used by Swagger UI and future first-party OIDC clients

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
- sync jobs and import pipelines
- dynamic client registration
- non-auth-code OAuth grants
