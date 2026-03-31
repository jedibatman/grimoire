# Technical Stack Map

## Runtime and Framework

- Language/runtime
  - Elixir `~> 1.15`
  - Erlang/OTP through standard Mix application boot
- Web framework
  - Phoenix `~> 1.8.5`
  - Phoenix LiveView `~> 1.1.0`
  - Bandit as the HTTP server
- Database
  - PostgreSQL via `ecto_sql` and `postgrex`
- Auth / identity
  - Assent for external OIDC relying-party flows
  - Boruta for the first-party OAuth2/OIDC provider surface
- API/docs
  - OpenApiSpex for generated OpenAPI and Swagger UI
- Mail
  - Swoosh

Primary project definition: `mix.exs`

## Frontend and Assets

- Tailwind for CSS
- esbuild for JavaScript bundling
- Heroicons vendored through Mix dependency config
- LiveView-first UI with server-rendered templates and stateful LiveViews

Asset aliases are in `mix.exs`:

- `mix assets.setup`
- `mix assets.build`
- `mix assets.deploy`

## Repository Layout

- `src/lib`
  - application, contexts, LiveViews, controllers, plugs
- `src/test`
  - ExUnit tests, fixtures, controller/live/unit coverage
- `src/config`
  - runtime and environment config
- `src/priv`
  - Ecto migrations, repo seeds, MTG catalog seed artifacts
- `docs`
  - architecture and roadmap docs
- `e2e`
  - Playwright coverage

## Main Contexts and Modules

- `Grimoire.Accounts`
  - users, magic-link login, external identity linking, locale preference,
    session tokens, account email notifications
- `Grimoire.Catalog`
  - MTG import, search, print grouping, featured-print selection, filter
    options, bootstrap/sync lifecycle
- `Grimoire.Collection`
  - per-copy collection persistence, grouped summaries, create/update/delete,
    PubSub refresh, valuation attachment
- `Grimoire.OIDC`
  - provider configuration used by browser and API-facing auth flows
- `Grimoire.Localization`
  - locale resolution and display-only date/currency formatting

## MTG Data and External Dependencies

Current upstreams:

- Scryfall bulk card metadata (`default_cards`)
- Scryfall `/sets`
- committed local seed files under `src/priv/catalog/mtg`

Catalog-related helper modules:

- `src/lib/grimoire/catalog/scryfall.ex`
- `src/lib/grimoire/catalog/seed_builder.ex`
- `src/lib/grimoire/catalog/dataset.ex`
- `src/lib/grimoire/catalog/card_presentation.ex`

Important note:

- the runtime product reads MTG catalog data from Postgres
- it does not hit live Scryfall search endpoints during normal browsing

## Docker and Local Topology

Primary local entrypoint: `docker-compose.yml`

Services:

- `db`
  - PostgreSQL
- `app-init`
  - one-shot local setup via `mix dev.init`
- `web`
  - Phoenix app via `mix phx.server`
- `catalog-bootstrap`
  - one-shot committed-seed import
- `catalog-sync`
  - one-shot full snapshot import
- `oidc`
  - Keycloak-based external OIDC test provider
- `e2e`
  - Playwright runner

Notable choices:

- app startup is separated from long catalog import
- catalog bootstrap/sync use isolated `MIX_BUILD_PATH` values to avoid build
  lock contention with `web`
- host cache for catalog downloads is mounted into the container

## Mix Aliases and Delivery Workflow

Important aliases from `mix.exs`:

- `mix setup`
- `mix dev.init`
- `mix ecto.setup`
- `mix ecto.reset`
- `mix check`
- `mix precommit`

`mix precommit` currently runs:

- formatting
- compile with warnings as errors
- Credo strict
- full test suite

## Test and Verification Tooling

- ExUnit for application tests
- Phoenix controller and LiveView tests
- Bypass for HTTP isolation in test
- Playwright for browser/e2e
- Credo for linting
- ExDoc for generated documentation

## Operational Shape

One Phoenix app currently owns:

- browser sessions and LiveView UX
- JSON REST API
- first-party OAuth2/OIDC provider endpoints
- external OIDC login/linking callbacks
- catalog import orchestration

That single-app topology is deliberate and visible throughout:

- router boundaries in `src/lib/grimoire_web/router.ex`
- auth/session helpers in `src/lib/grimoire_web/user_auth.ex`
- domain contexts directly called from LiveViews and controllers
