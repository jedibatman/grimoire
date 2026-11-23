# Collection Parity Harness

TL;DR: this is the Phoenix reference side for the `migrate-collection` differential (Task 2.5, design Decision 13 in `openspec/changes/migrate-collection/design.md`). `reference.exs` runs under `mix run --no-start` with `MIX_ENV=test`. It starts only what request dispatch needs, mints a `cards:read cards:write` token on a disposable database, and sends three requests through `GrimoireWeb.Endpoint`: one create, one list, and one malformed identifier. `spike.sh` does the whole run against a labelled throwaway container.

The spike ran on 2026-11-23 in endpoint mode and passed (see [Spike Result](#spike-result)), so the differential uses endpoint dispatch and the controller-direct fallback stays unused. Nothing here changes Phoenix. The only database it writes is the disposable parity database, and all output goes under the ignored `.tmp/` directory.

## Files

| File | Description |
| --- | --- |
| `reference.exs` | The Phoenix side. `--mode endpoint` (the default) dispatches through the endpoint, and `--mode controller` is the Decision 13 fallback. It prints one JSON object per line (`session`, `auth`, one `response` per request, then `result`), and exits nonzero when a status differs from the expected `201`, `200`, or `400`. |
| `spike.sh` | Driver. It creates the container, adds the owner role, compiles, migrates, runs `reference.exs`, keeps the JSON lines in `.tmp/collection-parity/reference.<mode>.jsonl`, and removes the container on exit. |

## Why `MIX_ENV=test`

`catalog-parity` runs in `dev`, but that does not work here. `src/config/dev.exs` sets `debug_errors: true`, and Phoenix reads that setting at compile time (`Application.compile_env` in `Phoenix.Endpoint`). So the dev endpoint renders a raised `Ecto.Query.CastError` as a `Plug.Debugger` Markdown page instead of `GrimoireWeb.ErrorJSON`.

`src/config/test.exs` sets neither `debug_errors` nor `code_reloader`, and it sets `server: false`. The test build also compiles `src/test/support`, so `Grimoire.OauthFixtures.access_token_fixture/2` is available, the same function `GrimoireWeb.CardControllerTest` uses. Production would need `SECRET_KEY_BASE`, and its `force_ssl` would redirect test connections, whose host is `www.example.com`.

The test config's SQL sandbox pool is replaced at start with `DBConnection.ConnectionPool` (two connections), so writes commit normally. `DATABASE_URL` overrides the test database name through `src/config/runtime.exs`. The script refuses to run unless the current database is `grimoire_collection_parity` and the role is not a superuser.

## Run

Prerequisites: Docker, `mise`, `openssl`, and fetched Mix dependencies (`mix deps.get`). Run from the repository root. Never source the repository `.env`, and clear `PHX_SERVER` first.

**Driver:**

```sh
scripts/target/collection-parity/spike.sh                     # endpoint dispatch
scripts/target/collection-parity/spike.sh --mode controller   # Decision 13 fallback
```

`COLLECTION_PARITY_PORT` overrides the loopback port (default `55472`; `catalog-parity` uses `55471`).

**The same steps by hand.** `$ADMIN_PW` and `$OWNER_PW` are local throwaway passwords, for example from `openssl rand -hex 24`.

1. Create a labelled disposable database. The TCP probe passes only after the image's init server has stopped:

   ```sh
   docker run -d --name grimoire-collection-parity-db --label grimoire.lane=collection-parity \
     -e POSTGRES_USER=postgres -e POSTGRES_PASSWORD="$ADMIN_PW" -e POSTGRES_DB=grimoire_collection_parity \
     -p 127.0.0.1:55472:5432 postgres:16.14-alpine
   until docker exec grimoire-collection-parity-db pg_isready -q -h 127.0.0.1 -U postgres -d grimoire_collection_parity; do sleep 1; done
   ```

2. Add a non-superuser role that owns the database and the `public` schema:

   ```sh
   docker exec -i grimoire-collection-parity-db psql -v ON_ERROR_STOP=1 -U postgres -d grimoire_collection_parity -v pw="$OWNER_PW" <<'SQL'
   CREATE ROLE phoenix_migrator LOGIN PASSWORD :'pw' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
   ALTER DATABASE grimoire_collection_parity OWNER TO phoenix_migrator;
   ALTER SCHEMA public OWNER TO phoenix_migrator;
   SQL
   ```

3. Compile and migrate as that role. The test build lives in `_build/test`, the same build `mix precommit` uses:

   ```sh
   export MIX_ENV=test
   unset PHX_SERVER
   mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- sh -c 'mix deps.compile && mix compile'
   DATABASE_URL="ecto://phoenix_migrator:$OWNER_PW@127.0.0.1:55472/grimoire_collection_parity" \
     mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- mix ecto.migrate
   ```

4. Run the reference as the same role. Lines that start with `{` are the records:

   ```sh
   mkdir -p .tmp/collection-parity
   DATABASE_URL="ecto://phoenix_migrator:$OWNER_PW@127.0.0.1:55472/grimoire_collection_parity" \
     mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- mix run --no-start scripts/target/collection-parity/reference.exs \
     | tee .tmp/collection-parity/reference.endpoint.log
   ```

   For the fallback, add `--mode controller` and write to `reference.controller.log`.

5. Clean up: `docker rm -fv grimoire-collection-parity-db`. This container is the only one the harness creates, and `-v` also removes the image's anonymous data volume. Delete `.tmp/collection-parity/` when you no longer need the records.

**Expected records.** The create step returns `201`, with `location` `/api/v1/cards/<id>` and a `data` summary whose `quantity` and `copy_count` are `2`. The list step returns `200`, with that one summary in `data`. The malformed-identifier step returns `400` with body `{"errors":{"detail":"Bad Request"}}`, `raised.exception` set to `Ecto.Query.CastError`, and `rendered_by` set to `phoenix` in endpoint mode or `harness` in controller mode. The `session` record lists the started applications and harness children: the evidence for Task 2.5's "record any further process" step.

## Spike Result

Run on 2026-11-23 with `spike.sh` (endpoint mode), as the non-superuser `phoenix_migrator` role on `grimoire_collection_parity`. The container was removed on exit.

| Step | Request | Expected | Observed | Notes |
| --- | --- | --- | --- | --- |
| create | `POST /api/v1/cards` | `201` | `201` | `Location` `/api/v1/cards/<id>`; `quantity` and `copy_count` `2`; `valuation_status` `missing_price` |
| list | `GET /api/v1/cards` | `200` | `200` | The one created summary |
| malformed-id | `GET /api/v1/cards/not-a-uuid` | `400` | `400` | `{"errors":{"detail":"Bad Request"}}`, rendered by Phoenix from `Ecto.Query.CastError` |

The `session` record's harness children were `Grimoire.Repo`, `GrimoireWeb.Endpoint`, and `Phoenix.PubSub.Supervisor`, with Boruta started as an application, exactly the processes in the table below. Dispatch needed no further process. The token was minted with `cards:read cards:write`, and its subject was the harness user.

## What Dispatch Needs

`Grimoire.Application` (`src/lib/grimoire/application.ex`) starts Telemetry, the Repo, the signing-credential gate, Oban, DNSCluster, PubSub, and the Endpoint. The harness starts only the rows below.

| Process | How It Starts | Why Dispatch Needs It | Evidence |
| --- | --- | --- | --- |
| `Grimoire.Repo`, with 2 `DBConnection.ConnectionPool` connections | Harness supervisor | The token's user lookup, every collection read and write, and the analytics snapshot written after create | `src/lib/grimoire_web/plugs/fetch_api_actor.ex` (`Accounts.get_user/1`), `src/lib/grimoire/collection.ex` (`create_card/2`, `list_cards/1`, `get_card_copy!/2`), `src/lib/grimoire/analytics.ex` (`capture_current_day/2`) |
| `Phoenix.PubSub` named `Grimoire.PubSub` | Harness supervisor | `create_card/2` calls `broadcast_cards_changed/1`, which raises without a registered PubSub | `src/lib/grimoire/collection.ex` |
| Boruta application: `Boruta.Cache` (Nebulex), plus a `Finch` pool named `OpenIDHttpClient` that dispatch does not use | `Application.ensure_all_started(:boruta)` | Minting caches the token (`TokenStore.put`), `FetchApiActor` reads it back (`Boruta.Oauth.Authorization.AccessToken.authorize/1`), and the fixture invalidates the scope cache | The `boruta` dependency's `Boruta.Application` and `Boruta.Ecto.AccessTokens`; `src/test/support/fixtures/oauth_fixtures.ex` |
| `GrimoireWeb.Endpoint`, with `server: false` | Harness supervisor; `server: false` is also pinned in the app env, because `Phoenix.Config.from_env/3` lets app env override start options such as `PHX_SERVER` | `Endpoint.call/2` reads `secret_key_base` and `render_errors` from the endpoint's config table. `Phoenix.Endpoint.RenderErrors` sends the `400` before re-raising. The controller's `~p` `Location` path needs the endpoint's config | `src/lib/grimoire_web/endpoint.ex`, `src/lib/grimoire_web/controllers/card_controller.ex`, `src/config/config.exs` (`render_errors`) |
| Applications `ecto_sql`, `postgrex`, and `phoenix` (with `plug`, `phoenix_pubsub`, `telemetry`, and `crypto`) | `Application.ensure_all_started/1` | Drivers, Phoenix's own logger handlers, and `Plug.RequestId` | `reference.exs` `start!/0` |

These are left off, with the reason each is safe to skip:

- **Oban:** nothing on the create, list, or show path enqueues a job. `src/lib/grimoire/collection.ex`, `src/lib/grimoire/analytics.ex`, and `src/lib/grimoire_web/plugs/` never call `Oban`.
- **`Grimoire.Oauth.SigningCredentialGate`:** a startup-only audit (`src/lib/grimoire/oauth/signing_credential_gate.ex`); no request consults it.
- **DNSCluster and `GrimoireWeb.Telemetry`:** the second only runs a periodic poller.
- **Bandit:** `server: false`, so no port is opened.
- **Swoosh:** the harness user comes from `Accounts.register_user_from_verified_identity/1`, a confirmed user with no email sent, not from the magic-link fixture.
- **Rate limiters:** none exist in `src/lib`.
- **Req and Finch for Scryfall:** not on the path.
- **Code reloader and live reload:** not configured in `test`.

`Plug.Exception.status/1` maps `Ecto.Query.CastError` to `400` through `phoenix_ecto`'s implementation. The implementation is consolidated into the build, so `phoenix_ecto` does not need to be started.

## Controller-Direct Fallback

Use the fallback if full endpoint dispatch proves impractical, either because minting fails or because the endpoint will not start or dispatch. Run `--mode controller` (Decision 13). It mints no token. It:

1. resolves the action and path parameters with `Phoenix.Router.route_info/4` against `GrimoireWeb.Router`;
2. builds the connection with `Phoenix.ConnTest.build_conn/3` and runs `Plug.Parsers`, configured as in the endpoint;
3. runs `Phoenix.Controller.accepts(["json"])`, as the `:api` pipeline does;
4. assigns `current_scope` (`Scope.for_user/1`), `current_oauth_token` (`nil`), and `current_oauth_scopes` (`cards:read`, `cards:write`), as `FetchApiActor` would, and runs the real `AssignCurrentLocale` plug;
5. calls `GrimoireWeb.CardController.call/2`.

The controller's own `RequireOauthScopes` plugs and `FallbackController` still run. A raised exception arrives wrapped in `Plug.Conn.WrapperError`. The harness unwraps it and answers with `Plug.Exception.status/1` and `GrimoireWeb.ErrorJSON.render/2`, marked `rendered_by: "harness"`. The endpoint still starts in this mode, because `~p` reads the endpoint's config. If the endpoint itself cannot start, give `Location` a fixed `/api/v1/cards/<id>` instead.

What the fallback does not exercise: the `401` and `403` token paths, `OpenApiSpex.Plug.PutApiSpec`, the endpoint's `Plug.Head` and `Plug.MethodOverride`, and the router's `NoRouteError`. Corpus rows that depend on these need endpoint mode, or a sanctioned note.

## Risks

- **Test build.** The first `mix deps.compile` with `MIX_ENV=test` builds the test-only dependencies (`bypass`, and `lazy_html`, which fetches or builds a NIF) if `_build/test` lacks them.
- **Fixture coupling.** Endpoint mode calls `Grimoire.OauthFixtures`, which is test support code. Each call creates a public client with a fresh 3072-bit RSA key, about a second each.
- **Mailbox protocol.** In endpoint mode, an error response is read from the Plug test adapter's `{ref, {status, headers, body}}` message, the protocol `Phoenix.ConnTest.assert_error_sent/2` relies on.
- **Stdout sharing.** Compiler and logger output share stdout with the records. The logger is set to `:error`, and the driver keeps only lines that start with `{`.
- **Owner role.** The reference connects as the owner role, not a least-privilege role, so its writes, including analytics snapshots, can touch any table in the parity database. The database guard keeps it off every other database.
