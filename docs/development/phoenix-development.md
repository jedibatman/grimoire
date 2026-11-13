# Phoenix Development

This guide covers only the Phoenix reference app: the canonical local runtime and data writer on `http://localhost:4000`, frozen as reference behavior. It does not cover the .NET and Vue target; see [Target Development](target-development.md) for that. Operator tasks, such as admin recovery, catalog and pricing operations, and signing-key rotation, are in [Phoenix Operations](../operations/phoenix-operations.md).

Phoenix source lives under `src/`: application code in `src/lib`, configuration in `src/config`, tests in `src/test`, assets in `src/assets`, and seeds and migrations in `src/priv`.

## Prerequisites

- Docker with Compose, for the Compose loop and the browser tests.
- For the native loop: Elixir matching the `~> 1.15` requirement in `mix.exs`, and a local PostgreSQL server.
- For host-run browser tests (`pnpm test:e2e:local` and `pnpm test:e2e:headed`): pnpm, enabled with `corepack enable pnpm`, then `pnpm install` once at the repository root and `pnpm exec playwright install` for the browsers. `pnpm test:e2e` installs its own dependencies inside the Compose `e2e` container.

## Compose Loop

`docker-compose.yml` is the Phoenix Compose project.

1. Copy `.env.example` to `.env` if you want local overrides.
2. Start the app and its dependencies:

   ```bash
   docker compose up --build
   ```

3. Visit `http://localhost:4000`. Interactive API docs are at `http://localhost:4000/api/docs`.

The default stack starts four services:

- `app-init`, a one-shot setup service that runs `./scripts/prepare_mix_env.sh && mix assets.setup && mix assets.build && mix ecto.setup`. That creates and migrates the database, seeds the OAuth foundation, and builds assets.
- `web`, which runs only Phoenix and starts after `app-init` succeeds. Its health check is `/api/health`.
- `db`, PostgreSQL 16, with data in the `postgres-data` Compose volume.
- `oidc`, the Keycloak sidecar described below.

Inside the containers, `DATABASE_URL` comes from `GRIMOIRE_DATABASE_URL`, which points at the `db` service rather than a host `localhost`. If something on your host already uses the PostgreSQL port, set `POSTGRES_PORT` in `.env` before starting the stack.

The default stack does not import the MTG catalog, so the web app can start without waiting for a large import. Load catalog data with the one-shot `catalog` profile services:

```bash
docker compose --profile catalog run --rm catalog-bootstrap   # the committed development seed
docker compose --profile catalog run --rm catalog-sync        # queue a full snapshot refresh
```

### Keycloak Sidecar

The `oidc` service is a local Keycloak for external-OIDC interoperability checks. It is part of the default project, so `docker compose stop` stops it with the rest of the stack, and it is published on host port 8081. Its bootstrap admin login comes from `KC_BOOTSTRAP_ADMIN_USERNAME` and `KC_BOOTSTRAP_ADMIN_PASSWORD`; the local defaults are in `docker-compose.yml`.

To offer a sign-in button for an external provider against that sidecar, set:

- `OIDC_INTEROP_ISSUER` (`.env.example` shows the local Keycloak realm URL)
- `OIDC_INTEROP_CLIENT_ID`
- `OIDC_INTEROP_CLIENT_SECRET` (optional; blank means none)
- `OIDC_INTEROP_LABEL` (optional)
- `OIDC_INTEROP_SCOPE` (optional)

The provider appears only when both the issuer and the client ID are set. `OIDC_PROVIDERS_JSON` adds other third-party providers as JSON and is merged with the interop provider. Grimoire's own first-party provider is never configured there.

## Native Loop

With PostgreSQL running locally:

```bash
mix setup
mix phx.server
```

- `mix setup` fetches dependencies, runs `mix ecto.setup`, imports the committed MTG catalog seed (`mix catalog.bootstrap mtg`), and sets up and builds assets.
- Without `DATABASE_URL`, the dev config connects to `grimoire_dev` on `localhost` with the credentials in `src/config/dev.exs`. To use another server, export `DATABASE_URL` as `ecto://<user>:<password>@<host>/<database>`.
- The native server listens on `127.0.0.1:4000` unless `GRIMOIRE_HTTP_IP` or `PORT` says otherwise.

## Database Bootstrap And Seeded Defaults

`mix ecto.setup` creates the database, runs migrations, and runs `src/priv/repo/seeds.exs`. `mix ecto.reset` drops the database and runs `mix ecto.setup` again.

The seed script first audits the persisted OIDC signing credentials and refuses to continue if they are noncompliant. It then creates:

- the initial OAuth scopes: `openid`, `profile`, `email`, `cards:read`, `cards:write`, `catalog:read`, and `catalog:admin`;
- the first-party public PKCE client used by the API docs at `/api/docs`.

It creates no users and no admins. [Phoenix Operations](../operations/phoenix-operations.md#admin-bootstrap-and-recovery) covers the first admin.

## Catalog Data

The local MTG catalog comes from Scryfall bulk data. Its normative behavior is in the `catalog-management` main spec, including [Reproducible Local Catalog Seed](../../openspec/specs/catalog-management/spec.md#requirement-reproducible-local-catalog-seed).

### Catalog Commands

| Command | What It Does |
| --- | --- |
| `mix catalog.bootstrap mtg` | Imports the committed development seed. It does nothing when the latest successful import is a full snapshot or already matches the committed seed, and reimports when the committed seed changes. `--force` reimports anyway. |
| `mix catalog.sync mtg` | Queues a persisted snapshot-refresh job instead of importing inline. If one is already queued, it reports that job. `--force` refreshes even when the upstream dataset has not changed. `--from-file` and `--sets-from-file` import local `default_cards` (`.json` or `.json.gz`) and sets files. |
| `mix catalog.seed.refresh mtg` | Regenerates the committed seed files under `src/priv/catalog/mtg/`: the card seed, its manifest, `sets_seed.json`, and `symbology_seed.json`. It downloads the current `default_cards` file unless `--from-file` names a local one, and always fetches sets and symbology from Scryfall. |

With the committed sets and symbology seeds, `mix catalog.bootstrap mtg` and seed loading need no network. Browsing still loads card images and mana-symbol SVGs from Scryfall URIs (see `src/lib/grimoire_web/live/catalog_live/show.ex` and `src/lib/grimoire_web/components/catalog_components.ex`).

### Seed Manifest

`src/priv/catalog/mtg/default_cards_seed_manifest.json` records what the committed seed contains: its source and selection, and its Oracle-card, print, set, and symbol counts. Read the current values there, and regenerate them with `mix catalog.seed.refresh mtg`.

### Download Cache

Snapshot refreshes, seed regeneration, and pricing refreshes download Scryfall bulk files into a local cache outside Git. The cache is `GRIMOIRE_CATALOG_CACHE_DIR`, which defaults to `~/.cache/grimoire/catalog`. Compose sets it to `/catalog-cache` and bind-mounts that same host directory, so native and Docker commands share one cache.

The cache is not authoritative. When a file it needs is missing, it is refilled on demand from Scryfall's current bulk file. It is not needed for bootstrap or recovery: `mix catalog.bootstrap mtg` loads the committed seed, and database recovery restores PostgreSQL backups.

## Playtest Coverage Report

`mix grimoire.playtest.coverage` prints which rules capabilities a Commander table needs and which cards the playtester does not support yet. It runs in one of two modes:

- One table: `--user-email` names the deck owner, `--human-deck-id` names that user's deck, and `--opponent-deck-id` is given exactly three times.
- The whole catalog: `--commander-catalog` reports every Commander-legal card in the local catalog.

Either mode accepts `--json` with a file path to also write the detailed report. The normative behavior is in [Regeneratable Deterministic Capability Coverage Inventory](../../openspec/specs/mtg-rules-capabilities/spec.md#requirement-regeneratable-deterministic-capability-coverage-inventory).

## Quality Gates

Run the combined gate before handing off Phoenix changes:

```bash
mix precommit
```

`mix precommit` formats the code, then runs `mix check` in the test environment. `mix check` runs `mix format --check-formatted`, `mix compile --warnings-as-errors`, `mix credo --strict`, and `mix test`. Two further checks are separate:

```bash
mix docs
docker build -t grimoire:local .
```

## Browser Tests

The Playwright suite in `e2e/` runs against the Phoenix app:

```bash
pnpm test:e2e
```

That command runs the `e2e` Compose profile. It waits for `web`, the catalog seed bootstrap, and the Keycloak sidecar, then runs Playwright in its own container against `http://web:4000` on the Compose network.

To run the suite from the host against a server that is already up, use `pnpm test:e2e:local` (it targets `PLAYWRIGHT_BASE_URL`, or `http://127.0.0.1:4000` by default) or `pnpm test:e2e:headed`.
