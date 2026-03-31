# Stack

## Runtime

- Elixir `~> 1.15`
- Phoenix `~> 1.8.5`
- Phoenix LiveView `~> 1.1.0`
- Bandit HTTP server
- PostgreSQL via Ecto

## Auth and API

- Assent for external OIDC relying-party flows
- Boruta for the first-party OAuth2/OIDC provider
- OpenApiSpex for OpenAPI generation and Swagger UI
- Swoosh for mail

## Frontend

- Tailwind CSS
- esbuild
- LiveView-first server-rendered UI

## Repo Layout

- `src/lib` — app code, contexts, LiveViews, controllers, plugs
- `src/test` — ExUnit tests and fixtures
- `src/config` — environment/runtime config
- `src/priv` — migrations, seeds, catalog artifacts
- `docs` — architecture and supporting docs
- `e2e` — Playwright tests

## Local Topology

`docker-compose.yml` is the primary local entrypoint with:

- `db`
- `app-init`
- `web`
- `catalog-bootstrap`
- `catalog-sync`
- `oidc`
- `e2e`

Notable operational choice:

- app startup is separated from long-running catalog import

## Current External Data Shape

Current MTG source path:

- Scryfall bulk metadata
- Scryfall set data
- committed local seed files under `src/priv/catalog/mtg`

The runtime product reads normalized MTG data from Postgres rather than calling
live upstream APIs during normal use.
