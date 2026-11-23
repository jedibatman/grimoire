# Collection Parity Harness

TL;DR: this directory holds the `migrate-collection` differential against Phoenix (Task 4.1) and the collection performance budgets (Task 4.3), both under design Decision 13 in `openspec/changes/archive/2026-11-23-migrate-collection/design.md`, plus the Task 2.5 dispatch spike they grew from.

- **Differential, 2026-11-23:** 423 steps in 36 scenarios. 395 identical, 28 sanctioned by Decision 11 or Decision 7, and 0 unsanctioned, with both sides' records made from the same corpus digest, so `compare-results.mjs` exits 0. See [Differential Result](#differential-result).
- **Performance, 2026-11-23:** every workload passed its budget at every concurrency-1 repetition, with zero errors at concurrency 1 and 5, on containers limited to 2 CPUs and 2 GiB. The worst concurrency-1 p95 was 32.3 ms against a 500 ms list budget. See [Performance Result](#performance-result).
- No target fix was needed. Nothing here changes Phoenix. The harness writes only the disposable parity database and the target's own database, and all output goes under the ignored `.tmp/` directory.

## Files

| File | Description |
| --- | --- |
| `corpus.json` | The differential corpus: 36 scenarios, 423 steps, 14 named seed prints. Each scenario starts from empty collections for users `a` and `b`. Steps are requests, `set-locale`, or `sql` fixtures. Bodies use `{print:KEY}` placeholders and paths use `{ref:STEP}`. A step may declare the Decision 11 row it expects (`sanction`). |
| `reference.exs` | The Phoenix side. `--corpus`/`--out` runs the corpus through `GrimoireWeb.Endpoint`. `--explain` times Phoenix's grouped list on the fixture owner. With neither, it runs the spike (`--mode endpoint` or `--mode controller`). |
| `reference.sh` | Phoenix driver. It creates the labelled container (2 CPUs, 2 GiB), adds the owner role, migrates, seeds the committed MTG catalog offline, runs the corpus and the EXPLAIN timing, and removes the container on exit. |
| `run-target.mjs` | The target side. It signs in users `a` and `b` with PKCE, runs the corpus against `http://localhost:4100`, and reads state after every step. |
| `state.sql` | The state digest both sides read after each step: one user's rows grouped by shape, with copy counts and sorted ids. |
| `compare-results.mjs` | Compares `reference.jsonl` with `target.jsonl`, classifies each difference against Decision 11, writes `comparison.json`, and exits 1 on any unsanctioned difference, a different UTC day, or records made from another corpus (each side records a digest of the request-defining corpus content). A difference is sanctioned only where the step declares the row, every row the request qualifies for has its promised target outcome, a refusal leaves the target's state unchanged, and neither side failed in the harness; a sanctioned state divergence carries to later steps only while it stays exactly the same. |
| `fixture.sql` | The synthetic owner for performance: 1,000 groups of 5 copies (5,000 rows), 333 of them catalog-backed. |
| `workloads.json` | The seven Decision 13 workloads, budgets, and the Gate-0 client shape. |
| `perf.mjs` | The target performance client. It refuses unlimited containers, seeds the fixture, checks it through both lists, runs the workloads, and deletes the fixture afterwards. |
| `lib/` | `corpus.mjs` (placeholders, requests), `compare.mjs` (Decision 11 predicates, id ordinals, state shapes), `perf.mjs` (request sources, limits, verdicts), `target-session.mjs` (PKCE sign-in, keeping the session cookies for `/app-api`). |
| `collection-parity.test.mjs` | `node:test` coverage for `lib/`. |
| `spike.sh` | The Task 2.5 spike driver, kept as run. |

These reuse `scripts/target/catalog-parity/lib/` read-only, for Docker and psql access, the cookie jar, JSON diffing, and latency statistics.

## Rerun The Differential And Performance

Prerequisites: Docker, `mise`, `openssl`, Node, `pnpm install`, and fetched Mix dependencies (`mix deps.get`). Run from the repository root. Never source the repository `.env`, and clear `PHX_SERVER` first. Both sides must run on the same UTC day, because valuations carry the day.

1. **Phoenix side:**

   ```sh
   scripts/target/collection-parity/reference.sh        # add --keep to keep the container
   ```

   This writes `.tmp/collection-parity/run/reference.jsonl` and `explain.json`. The first run builds a scratch dev build under `.tmp/collection-parity/_build_dev`, which is used only for `mix catalog.bootstrap`. `COLLECTION_PARITY_PORT` overrides the port (default `55472`).

2. **Target side.** Start from a fresh target with the same seed:

   ```sh
   node scripts/target/stack.mjs reset
   node scripts/target/stack.mjs start
   pnpm target:catalog-bootstrap
   node scripts/target/collection-parity/run-target.mjs --out .tmp/collection-parity/run/target.jsonl
   node scripts/target/collection-parity/compare-results.mjs --dir .tmp/collection-parity/run
   ```

3. **Performance.** Limit the containers as Decision 13 requires, then restart web: .NET sizes its GC from the cgroup limits at start.

   ```sh
   docker update --cpus 2 --memory 2g --memory-swap 2g grimoire-target-target-db-1
   docker update --cpus 2 --memory 2g --memory-swap 2g --pids-limit 256 grimoire-target-target-web-1
   docker restart grimoire-target-target-web-1
   node scripts/target/collection-parity/perf.mjs --out .tmp/collection-parity/run/perf.json
   ```

   `--only id,id` and `--concurrency 1,5` narrow the run. `--keep-fixture` leaves the 5,000 rows in place.

4. **Clean up:** `node scripts/target/stack.mjs stop`. A later `start` recreates the containers, which also drops the `docker update` limits. `reference.sh` has already removed its own container. Confirm with `docker ps -a --filter label=grimoire.lane=collection-parity`.

5. **Unit tests:** `node --test scripts/target/collection-parity/collection-parity.test.mjs`.

## Differential Result

Run on 2026-11-23. The Phoenix side ran on the parity container; the target was the `grimoire-target:local` release image. Both used the committed MTG seed (114,166 prints) and `en_US.utf8` collation.

**Corpus size by area:**

| Area | Scenarios | What They Cover |
| --- | --- | --- |
| Create | 10 | Catalog identity overrides, every finish availability shape (28 steps), unknown finish, manual games, normalization, defaults, quantity and finish casting, identity errors, create into an existing group |
| Update | 10 | Every field by PATCH and PUT (32 steps each), empty `card`, quantity on an addressed copy, merging groups, print changes, an unknown finish kept on update, a printless MTG group; the print-change and unknown-finish scenarios run again through PUT |
| Delete and envelope | 4 | Group deletes, envelope and identifier errors, `card` as `null` or a string on update, `card` as an array |
| List | 2 | Ties on every sort key, locale-dependent output |
| Sanctioned rows | 8 | Each visible Decision 11 row, plus the accepted quantity bound |
| Probes | 2 | Missing `Content-Type`, 16-byte identifiers |

**Outcome:** 423 steps, 395 identical, 28 sanctioned, 0 unsanctioned. Both session records carry the corpus digest `5eef33a2…`, which `compare-results.mjs` checks.

| Sanctioned Row | Steps | Phoenix | Target |
| --- | --- | --- | --- |
| Malformed print reference (Decision 11) | 7 | `400` from a raised cast error, 16 bytes included | `422` |
| Overlong text (Decision 11) | 6 | `500` (Postgrex 22001) | `422` |
| Quantity bound 5000 (Decision 11) | 3 | `201`/`200` at 5001; `500` at 6000 (78,000 bind parameters exceed 65,535) | `422` |
| Non-JSON media type (Decision 11) | 5 | `400`, or `201` for the form-encoded create | `415` |
| Unstorable text (Decision 11) | 3 | `400` (NUL from Postgrex, unpaired surrogate from the parser) | `422` |
| Array `card` (Decision 7) | 3 | `500` (`:badarg`) for a string array | `400` |
| Body without a `Content-Type` (Decisions 7 and 11) | 1 | `400`: `Plug.Parsers` leaves the body unread, so there is no `card` | `201`: read as JSON |

Two more steps declared the array `card` row but matched Phoenix exactly (both `400`).

**Missing `Content-Type`.** The first comparison left this one step unsanctioned. Decision 7 already reads a missing content type as JSON, so Decision 11 now lists it as a sanctioned row, and the comparer accepts it only when the target answers `201` (or `200` for an update) and echoes every manual-entry field the body sent. On the Phoenix side the body is dropped and the record is marked `body_dropped`, because the Plug test adapter refuses a body without a content type, while `Plug.Parsers` would ignore it anyway.

**16-byte print references.** Through the API, Phoenix answers `400` for a 16-byte `catalog_print_id`, because `Catalog.fetch_mtg_print` raises `Ecto.Query.CastError` before the changeset's raw-UUID cast matters. A 16-byte card id in the path is also `400` on Phoenix, the same as the target. Decision 11 says so.

**Not visible through the API**, so not covered here: re-resolving an unchanged print, resize order, concurrent writes, an owner deleted mid-request, and a print removed after validation. The integration tests own these. The seed has no print without an advertised finish, so that case is not exercised. List ties use rows that tie on each sort key in turn, not on every key at once, because a full tie is ordered by id, which differs between sides by construction.

**How ids compare.** Each side's ids map to first-seen ordinals per scenario. A list group's representative id becomes `#rep` when it equals the lowest id of that group in the same side's state. State compares as a multiset of row shapes with copy counts.

## Performance Result

Run on 2026-11-23 against the release image, with web and db each limited to 2 CPUs and 2 GiB (no extra swap). The fixture owner had 1,000 groups and 5,000 copies. Each cell is p50/p95/p99 in ms for repetitions 1, 2, and 3, with 50 requests each after 10 warm-ups. The budget applies to every concurrency-1 p95. Errors were 0 everywhere. Full numbers are in `.tmp/collection-parity/run/perf.json`.

| Workload | Budget | Concurrency 1 | Concurrency 5 | Verdict |
| --- | --- | --- | --- | --- |
| `api-list` | 500 | 19.1/32.3/36.1 · 16.6/19.5/23.5 · 17.1/20.6/24.8 | 25.8/69.0/70.5 · 30.5/65.9/71.1 · 31.4/38.0/41.3 | Pass |
| `browser-list-name` | 500 | 17.1/19.4/21.0 · 15.6/19.5/27.9 · 14.8/17.6/19.1 | 17.0/47.0/47.4 · 20.6/26.2/27.3 · 21.3/30.9/35.7 | Pass |
| `browser-list-value` | 500 | 22.1/25.0/27.3 · 21.5/22.9/23.5 · 20.5/25.3/27.8 | 14.8/26.4/29.9 · 17.0/20.6/21.4 · 16.0/19.2/19.7 | Pass |
| `item-read` | 250 | 2.5/2.9/3.1 · 2.5/3.1/3.3 · 2.6/3.6/3.7 | 4.0/6.3/6.3 · 3.5/5.0/5.5 · 2.6/4.5/5.2 | Pass |
| `update-quantity` | 250 | 4.0/4.9/5.0 · 4.1/5.5/5.6 · 4.2/6.6/7.0 | 8.7/11.7/15.6 · 9.5/12.7/12.8 · 10.9/13.8/14.3 | Pass |
| `create-one` | 250 | 2.8/3.6/4.3 · 3.0/4.0/7.6 · 3.0/3.8/3.9 | 5.0/7.4/10.1 · 5.7/27.5/31.9 · 4.9/19.1/19.5 | Pass |
| `delete` | 250 | 2.2/2.8/3.2 · 2.3/3.0/3.2 · 2.6/5.0/5.6 | 4.4/8.8/8.9 · 4.2/5.7/6.5 · 4.9/12.7/13.9 | Pass |

**Phoenix EXPLAIN timing (context only, not a budget).** On the parity database with the same fixture, 7 runs of `EXPLAIN (ANALYZE, BUFFERS)` after two warm-ups. Three runs on 2026-11-23; the last is the `reference.sh` run that produced the recorded differential:

| Statement | Median Range Across Runs | Last Run, Median | Plan |
| --- | --- | --- | --- |
| Grouped list | 3.53–3.76 ms | 3.75 ms (planning 0.084 ms) | Sort over HashAggregate over a sequential scan of `cards` |
| Prints load | 0.32–0.38 ms | 0.377 ms | Bitmap heap scan on `catalog_prints_pkey` |
| Summed | 3.85–4.13 ms | 4.13 ms | |

Output is in `.tmp/collection-parity/run/explain.json`.

## Why `MIX_ENV=test`

`catalog-parity` runs in `dev`, but that does not work here. `src/config/dev.exs` sets `debug_errors: true`, and Phoenix reads that setting at compile time (`Application.compile_env` in `Phoenix.Endpoint`). So the dev endpoint renders a raised `Ecto.Query.CastError` as a `Plug.Debugger` Markdown page instead of `GrimoireWeb.ErrorJSON`.

`src/config/test.exs` sets neither `debug_errors` nor `code_reloader`, and it sets `server: false`. The test build also compiles `src/test/support`, so `Grimoire.OauthFixtures.access_token_fixture/2` is available, the same function `GrimoireWeb.CardControllerTest` uses. Production would need `SECRET_KEY_BASE`, and its `force_ssl` would redirect test connections, whose host is `www.example.com`.

The test config's SQL sandbox pool is replaced at start with `DBConnection.ConnectionPool` (two connections), so writes commit normally. `DATABASE_URL` overrides the test database name through `src/config/runtime.exs`. The script refuses to run unless the current database is `grimoire_collection_parity` and the role is not a superuser.

## Run The Spike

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

The Task 2.5 spike, kept for reference. Its steps are in [Run The Spike](#run-the-spike); `reference.sh` covers the differential.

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
