# Development

TL;DR: run the app with `pnpm start` and open `http://localhost:4100`. That starts the `grimoire-app` Compose project, which holds your real data. Validation, native host runs, and the test tools use the separate, disposable `grimoire-validate` project on `http://localhost:4110`. Run `pnpm validate` before handing work off. [Operations](../operations/operations.md) covers health states, diagnostics, reset, backups, and recovery.

The web process is one ASP.NET Core process that serves the Vue build, its browser API under `/app-api/`, `/health/*`, the public `/api/v1` routes, `/api/health`, the public OpenAPI document at `/api/openapi`, and the API documentation page at `/api/docs`. A separate `worker` process runs the queued and scheduled jobs. A clean database has empty catalog tables: readiness passes, catalog state is `not_ready`, and once you sign in ([Identity In Development](#identity-in-development)) the catalog page says how to import the catalog. [Catalog Data In Development](#catalog-data-in-development) covers loading it.

## Prerequisites

- Docker with Compose.
- Node 24.11 or later and pnpm 10.17.1 (`corepack enable pnpm`). Run `pnpm install` once at the repository root.
- For the native loop and `pnpm validate` only: the .NET SDK pinned in `global.json` (11.0.101, latest patch), then `dotnet tool restore`.

The Compose loop needs only the first two; the SDK and Node build tools run inside the image build. The iPhone app also needs a Mac with Xcode; [iOS Development](ios.md#prerequisites) lists what it needs.

## Compose Loop

`compose.yml` defines four services: `db` (PostgreSQL 16), a one-shot `migrate`, `web`, and `worker`. The three app services run the same image, built from `Dockerfile`, with the commands `migrate`, `web`, and `worker`. Drive the stack through `scripts/stack/stack.mjs`, using the root `pnpm` scripts below, rather than raw Compose: the Compose file requires the project name, ports, volumes, issuer, and image tag that the script sets, so a raw `docker compose` call fails.

### Profiles

Every stack command runs against one of two Compose projects. The `app` profile is the default; add `--profile validate` to use the other.

| Profile | Project | Web | Database | Volumes | Use |
| --- | --- | --- | --- | --- | --- |
| `app` | `grimoire-app` | `http://localhost:4100` | `127.0.0.1:55433` | `grimoire-app-pgdata` and `grimoire-app-catalog-cache`, labelled `grimoire.disposable=false` | Day-to-day use. It holds your real collection and accounts. |
| `validate` | `grimoire-validate` | `http://localhost:4110` | `127.0.0.1:55434` | `grimoire-validate-pgdata` and `grimoire-validate-catalog-cache`, labelled `grimoire.disposable=true` | `pnpm validate`, the restart gates, the native loop, the performance tools, and the operations evidence. Its data is always disposable. |

Each profile builds its own image tag, `grimoire-app:local` or `grimoire-validate:local`, so validation never replaces the image the app runs.

- The worker uses the web role's database login, serves no HTTP, and its health check only checks that the process is alive. Web never runs jobs, and its readiness does not depend on the worker. Its stop grace period is 30 seconds.
- The worker keeps downloaded catalog files in the profile's catalog cache volume, mounted at `Catalog:CacheDirectory`. Only the worker mounts it.
- Web and worker both mount the repository's `.tmp/catalog-imports` directory read-only at `/imports`, their `Catalog:ImportDirectory`, for server-local import files. Web also uses it as `Playtesting:ImportDirectory` for the ruleset and banlist files ([Playtest Data In Development](#playtest-data-in-development)). `pnpm start` creates the directory if it is missing, and no stack command deletes or changes anything in it. `.tmp` is excluded from the image build context.
- Web runs as exactly one instance, because playtest sessions live in its memory; restarting it ends every playtest.

### Commands

Every command below except `validate` takes `--profile app` or `--profile validate`.

| Command | What It Does |
| --- | --- |
| `pnpm start` | Builds the profile's image, creates `.tmp/catalog-imports` if missing, starts `db`, runs `migrate`, then waits for `web` to be ready and `worker` to be healthy. Add `--no-build` to reuse the existing image. |
| `pnpm stop` | Stops and removes the project's containers, the worker included. Keeps both volumes. |
| `pnpm status` | Shows the project's containers, the worker's state, and the current `/health/ready` response. |
| `pnpm logs` | Prints every project container's logs, with timestamps. |
| `pnpm reset` | Deletes the project's two volumes, then starts clean. In the `app` profile it refuses while the database has users unless you add `--discard-data`, which backs it up first. Leaves `.tmp/catalog-imports` alone. Accepts `--no-build`. See [Reset And Recovery](../operations/operations.md#reset-and-recovery). |
| `pnpm verify` | Checks a freshly started stack before any catalog import; meant for `--profile validate`, since it expects catalog state `not_ready`. See [What Verify Checks](#what-verify-checks). |
| `pnpm validate` | The full gate, always in the `validate` profile. See [Validation](#validation). |
| `pnpm catalog:bootstrap` | Imports the committed seed bundle into the catalog in a one-shot `web` container, after starting `db` and `migrate`. Builds the image first unless `--no-build` is given; `--force` reimports. See [Catalog Bootstrap](../operations/operations.md#catalog-bootstrap). |
| `pnpm catalog:sync` | Queues one snapshot catalog refresh, from Scryfall or from files under `/imports`, in a one-shot `web` container; the worker runs it. See [Catalog Sync](../operations/operations.md#catalog-sync). |
| `pnpm jobs` | Lists, retries, or cancels jobs, or runs a registered schedule now, in a one-shot `web` container. See [Job Commands](../operations/operations.md#job-commands). |
| `pnpm rules:ingest` | Stores one Comprehensive Rules source, from a file under `/imports` or an HTTPS URL, in a one-shot `web` container. See [Rules And Banlist Ingest](../operations/operations.md#rules-and-banlist-ingest). |
| `pnpm banlist:ingest` | Stores one banlist snapshot file from `/imports` in a one-shot `web` container. See [Rules And Banlist Ingest](../operations/operations.md#rules-and-banlist-ingest). |
| `pnpm playtest:coverage` | Prints the read-only capability coverage report for one playtest table or the Commander-legal catalog in a one-shot `web` container; `--json <path>` also writes the report to a host file. See [Playtest Coverage](../operations/operations.md#playtest-coverage). |

Repository checks that need no stack:

| Command | What It Does |
| --- | --- |
| `pnpm test:scripts` | Runs every `*.test.mjs` under a `scripts/` subfolder (`scripts/*/**/*.test.mjs`): the stack script and its feature checks, restart gate, performance tool, operations-evidence, rules coverage tracking, contract merge, and iPhone app script (`scripts/ios`) tests. A new test file there joins the run with no list to edit. They start no containers; when Docker is available, some cases render the Compose config with `docker compose config`, and `GRIMOIRE_SKIP_DOCKER_TESTS=1` skips them. |
| `pnpm check:naming` | Scans the repository for retired names and terms, using `scripts/naming/terms.json`. |
| `pnpm test:naming` | Runs the naming checker's own tests. |
| `pnpm check:docs` and `pnpm test:docs` | Run the documentation checker and its tests. |
| `pnpm check:openspec` and `pnpm test:openspec-governance` | Run the OpenSpec governance checker and its tests. |
| `pnpm change:claim <name>` and `pnpm check:write-set` | Commit a change's `write-set.json` on `main`, and prove a `change/<name>/<part>` branch stays inside it. See [Parallel Changes](parallel-changes.md). |
| `pnpm check:rules-coverage` | Regenerates the rules coverage tracking outputs from the committed data and seed, and fails if they differ from the committed files. See [`scripts/rules-coverage/README.md`](../../scripts/rules-coverage/README.md). |
| `pnpm rules-coverage <mode>` | Runs the rules coverage tracking tool: `rank`, `deck`, `pin`, and the refresh modes. See [`scripts/rules-coverage/README.md`](../../scripts/rules-coverage/README.md). |

### What Verify Checks

`pnpm verify` runs against a freshly started stack, before any catalog import, and fails on the first broken check. After `pnpm catalog:bootstrap` the readiness check below fails by design, so run it with `--profile validate` on a reset stack:

- the image runs as non-root UID 1654 and holds no .NET SDK, Node, npm, pnpm, Corepack, or Yarn, and its copy of the seed bundle matches the committed one;
- the Vue shell, a direct refresh of a client route, and the assets are served on the same origin, with the shell's CSP, framing, and referrer headers, and account responses are `no-store`;
- every browser and public catalog and collection route, and the analytics dashboard route, answers an anonymous caller `401` without revealing catalog, collection, or analytics state;
- `/api/health`, `/api/openapi` (OpenAPI 3.1 with only `/api/health` and `/api/v1` paths and the OAuth2 scheme), and the `/api/docs` page, callback, and guard, with the documentation CSP;
- `404` responses for unknown `/api` and `/app-api` paths;
- readiness with catalog state `not_ready`, the `catalog` and `collection` shape rows the collection gate needs, and the `analytics` shape row the analytics gate needs;
- a running, healthy worker whose scheduler has a current check-in in `qrtz_scheduler_state`;
- read-only `/imports` mounts on web and worker, with the cache volume on the worker only;
- one image digest for `migrate`, `web`, and `worker`, a `migrate` that exited `0`, and a rerun that changes nothing.

Each feature's checks live in `scripts/stack/checks/<feature>.mjs`, which exports `checks(context)` answering `[{ name, run }]`; `verify` runs every module there in file-name order, so a feature adds its probes without editing `stack.mjs`. A module without a `checks` function, or two checks with one name, fails `verify`.

### Stack Guards

The guards exist so a stack command can only ever touch its own profile's project:

- Every Compose call pins the project, the file, and an empty env file (`scripts/stack/compose.env`), and gets the profile's values in its own environment only. `COMPOSE_*` variables are stripped, and the repository `.env` is never read. A profile variable such as `GRIMOIRE_PROJECT` already set in your shell is refused.
- Every start checks the resolved Compose config: exactly the profile's two volumes, each service mounting only what it is allowed (the database volume and init scripts on `db`, the cache volume on `worker`, and the read-only import directory on web and worker), and platform and migration connections that point at `db` with the expected users, with no migration credential on `web` or `worker`. Password variables may not contain `;`, `=`, quotes, braces, or whitespace, so they cannot rewrite a connection string.
- `reset`, `validate`, and `restart-gates` also refuse when any `COMPOSE_*` variable is set, when `DOCKER_HOST` is set, or when the Docker context (or `DOCKER_CONTEXT`) is not `default` or `desktop-linux`. Before deleting, they confirm that each volume carries the project's Compose labels and the profile's `grimoire.disposable` value, that no other container uses it, and that it did not change while the stack stopped.
- The `validate` profile refuses any volume whose name starts with `grimoire-app-`, so a validation run cannot reach your data.

### Overrides

The three password variables, `GRIMOIRE_DB_ADMIN_PASSWORD`, `GRIMOIRE_MIGRATOR_PASSWORD`, and `GRIMOIRE_WEB_PASSWORD`, override the local-only defaults defined in `compose.yml`. Every port binds to `127.0.0.1`.

The database init script, `scripts/postgres-init/10-roles.sh`, creates the roles only when the volume is empty, so a password change needs a reset. The native launch profiles hard-code the default passwords, so keep the defaults for the `validate` profile when you use the native loop.

## Native Loop

The native loop is faster for backend and frontend changes. It runs the backend and Vite on the host against the `validate` profile's database, so it never touches your data. Run these from the repository root:

```bash
pnpm start --profile validate
docker stop grimoire-validate-web-1 grimoire-validate-worker-1

dotnet run --project src/backend/Grimoire.Server --launch-profile migrate
dotnet run --project src/backend/Grimoire.Server --launch-profile http
pnpm frontend:dev
```

- `pnpm start --profile validate` starts the database on `127.0.0.1:55434` and migrates it. Stopping its `web` container frees port 4110 for the native backend; stop the worker too if you want only your own process to run jobs. `pnpm stop --profile validate` removes the containers when you are done, and keeps the data.
- The `migrate` and `http` launch profiles in `src/backend/Grimoire.Server/Properties/launchSettings.json` connect to `127.0.0.1:55434` with the same default credentials as Compose. `migrate` also grants the web role its table privileges.
- The `http` profile serves the API and health endpoints on `http://localhost:4110` in the Development environment, which turns on the `/dev/mailbox` mail preview ([Identity In Development](#identity-in-development)). Its issuer is also `http://localhost:4110`.
- `pnpm frontend:dev` runs Vite on `http://127.0.0.1:5173` and proxies `/app-api`, `/health`, `/dev/mailbox`, and the `/api/`, `/auth/`, `/openid/`, `/oauth/`, and `/.well-known/` prefixes to `GRIMOIRE_DEV_PROXY_ORIGIN`, which defaults to `http://localhost:4110`. Use the Vite URL during native development; for external sign-in, open it as `http://localhost:5173` instead ([Configuring A Local Provider](#configuring-a-local-provider)). The source `src/backend/Grimoire.Server/wwwroot` holds only a placeholder, so the native backend has no built shell to serve.
- The native loop and the `validate` Compose project share the same volume, so platform and catalog data carry over between them. With the worker stopped, queued jobs wait until a worker runs.
- Every build checks both OpenAPI documents. After changing an endpoint, run the commands under [Contract Regeneration](#contract-regeneration), or `dotnet run` fails with a drift error.

## Catalog Data In Development

A clean database has empty catalog tables and reports catalog state `not_ready`. To load the catalog:

- **Seed bootstrap.** `pnpm catalog:bootstrap` imports the committed seed bundle inline, with no worker needed, and the state becomes `available`. In the native loop, run `dotnet run --project src/backend/Grimoire.Server --launch-profile http -- catalog-bootstrap`, which reads `src/catalog-seed/mtg` directly. [Catalog Bootstrap](../operations/operations.md#catalog-bootstrap) has the no-op rules, `--force`, and exit codes.
- **Snapshot from Scryfall.** `pnpm catalog:sync` queues a refresh of the full `default_cards` dataset, which the running worker downloads into its cache volume and imports. It needs network access to Scryfall.
- **Snapshot from a local file.** Put a card file, and optionally a sets file, under `.tmp/catalog-imports` on the host, then name them by their container paths: `pnpm catalog:sync --from-file /imports/cards.json.gz --sets-from-file /imports/sets.json`. A card file is a JSON array unless its name ends in `.jsonl` or `.jsonl.gz`, which is read as JSON Lines, the format Scryfall now publishes. Without `--sets-from-file`, the import pairs the cards with the committed set seed. The native loop sets no `Catalog:ImportDirectory`, so it refuses every server-local path.
- **From the browser.** After `promote-admin` ([Identity Administration](../operations/operations.md#identity-administration)), sign in and open `/admin`. The console queues the same snapshot, seed, local-file, and pricing jobs, and its job pages offer retry and cancel.

`pnpm jobs list` shows what the worker has queued, run, or failed, and [Job And Import Recovery](../operations/operations.md#job-and-import-recovery) covers what to do when a job fails or stalls.

### Rules Support In Development

Once the catalog is `available`, sign in, open **Account** in the header, and choose **Engine Coverage** (`/catalog/mtg/rules-support`) for each format's counts and blockers, or open any card's detail page for its badge and Engine Coverage region. Both read the committed support manifest, `src/catalog-seed/mtg/rules_support_manifest.jsonl`: the image's copy under Compose, and the file itself in the native loop.

- **Format pages can wait.** `web` builds the format snapshot in the background after it starts, and the first format request after a completed import builds a new one. A build of the full seed takes about 4 seconds in the image on 2 CPUs, and a format page opened meanwhile waits for it; card detail never waits. Set `Catalog__RulesSupport__BuildAtStartup=false` to skip the startup build, and the first format request builds it instead. The integration test host turns it off.
- **Regenerating the manifest changes what the app shows.** A manifest written by [Rules Library Tests](#rules-library-tests) moves tiers, counts, reasons, and blockers on these pages. The server reads the manifest only at start, so rebuild and restart (`pnpm start`) or restart the native backend to see it.
- **Stale cards.** A `pnpm catalog:sync` that brings newer Scryfall text than the committed seed shows the reworded cards as `stale`, with no reasons, until a reviewed seed refresh regenerates the manifest.
- **Unavailable.** The pages and the region show rules support as unavailable with one of four reasons: `manifest_missing`, `manifest_malformed`, or `manifest_version_mismatch` when the manifest cannot be used, and `snapshot_failed` when the format snapshot build failed. [Rules Support Manifest](../operations/operations.md#rules-support-manifest) and [Rules Support Snapshot](../operations/operations.md#rules-support-snapshot) have the causes and fixes.

### Regenerating The Seed Bundle

`catalog-seed-refresh` is a host-only command that rebuilds a seed bundle from Scryfall. It needs no database. It writes the gzipped cards, `sets_seed.json`, `symbology_seed.json`, and, last, the manifest into `--output`. Run it from the repository root:

```bash
dotnet run --project src/backend/Grimoire.Server --no-launch-profile -- \
  catalog-seed-refresh --output "$PWD/.tmp/catalog-seed" [--from-file <cards.json>] [--update-symbology-copy]
```

- Give `--output` and `--from-file` as absolute paths. `dotnet run` starts the command in the server project folder, so a relative path resolves against `src/backend/Grimoire.Server`, where `.tmp` is not ignored.
- `--from-file` reads the cards from a local file instead of downloading `default_cards`; `/sets` and `/symbology` are still fetched. `Catalog:Scryfall:ApiBaseUrl` selects the API host.
- `--update-symbology-copy` also rewrites the server's embedded `symbology.v1.json` from the new bundle.
- It exits `0` once written, `1` on failure (event `1555`), and `2` for invalid arguments.
- Write to a scratch directory. Replace the committed bundle under `src/catalog-seed/mtg` only in a deliberate, reviewed change, and only with the command's unedited output: the image, `verify`, and the performance corpus all read it.
- The same change re-pins and regenerates the rules coverage tracking data, following the Seed Refresh steps in [`scripts/rules-coverage/README.md`](../../scripts/rules-coverage/README.md). Until it does, `pnpm check:rules-coverage` fails with `seed-mismatch`.
- The same change regenerates the rules support manifest, `src/catalog-seed/mtg/rules_support_manifest.jsonl`, with the command in [Rules Library Tests](#rules-library-tests). Until it does, `SupportManifestTests.ManifestsPinTheirSources` fails with its source-mismatch message.
- The same change runs `pnpm ios:symbols` and commits its output, the iPhone app's symbol images and their lock ([Symbol Images](ios.md#symbol-images)). Until it does, `pnpm test:scripts` fails with a message naming the command.
- This differs from the console's seed refresh, which reimports the committed bundle through the worker and writes no file.

### Performance, Evidence, And Coverage Tools

The first two tool sets exercise a started `grimoire-validate` stack and never touch `grimoire-app`. The third needs a stack only to refresh its coverage report. Each README has its prerequisites, commands, and pass conditions:

- [`scripts/perf/README.md`](../../scripts/perf/README.md): catalog read, collection, deck, analytics, and playtest timing against fixed budgets, the playtest session memory budget, query plan capture, and index admission.
- [`scripts/operations-evidence/README.md`](../../scripts/operations-evidence/README.md): worker fault injection, the limited live Scryfall import and signal check, and the recovery rehearsal.
- [`scripts/rules-coverage/README.md`](../../scripts/rules-coverage/README.md): rules coverage tracking, which ranks the capabilities the Commander staples and milestone precon decks need, from committed data, and the refresh each capability, support, or seed change owes it.

`pnpm test:scripts` runs their own tests along with the stack-script tests.

## Playtest Data In Development

The playtester at `/decks/:id/playtest` starts a table only when its readiness check passes: the catalog is `available`, a completed ruleset and a Commander banlist snapshot exist, and the deck and three opponents are your own valid Commander decks. A clean database has no ruleset or banlist, so readiness shows the `ruleset_missing` and `banlist_snapshot_missing` blockers until you load them. Both commands below run in a one-shot `web` container, read files from `/imports` (the host's `.tmp/catalog-imports`), and take `--no-build` and `--profile`:

```bash
pnpm rules:ingest --profile validate --file <name> [--rules-version <v>] [--effective-date <yyyy-mm-dd>]
pnpm rules:ingest --profile validate --url <https-url>
pnpm banlist:ingest --profile validate --file <name>
```

- `--file` names a file relative to `/imports`, usually its base name; an absolute path must lie inside it. Files over 10 MiB are refused.
- The rules source is the Comprehensive Rules text. A `--file` source stores its structure (rule numbers, titles, and depth) and each rule's text and examples, which the glossary shows ([Glossary In Development](#glossary-in-development)); a `--url` source stores the structure only. Without `--rules-version`, the version is the source's SHA-256. The same source cannot be stored twice, except that a `--file` of the same bytes fills in the text of a ruleset stored from `--url`.
- The banlist file is `banlist-snapshot-v1` JSON. `tests/Fixtures/playtest/e2e-ingest/` holds the small synthetic rules and banlist files the browser suite loads through these commands; they show both formats.
- The native loop sets no `Playtesting:ImportDirectory`, so it refuses every `--file`; `--url` still works there, as `dotnet run --project src/backend/Grimoire.Server --launch-profile http -- rules-ingest --url <https-url>`.

The coverage report shows which cards the rules engine supports, for one table or for every Commander-legal card in the catalog. It is read-only:

```bash
pnpm playtest:coverage --profile validate --user-email <e> --human-deck-id <id> \
  --opponent-deck-id <id> --opponent-deck-id <id> --opponent-deck-id <id> [--json <path>]
pnpm playtest:coverage --profile validate --commander-catalog [--json <path>]
```

It prints a compact summary; with `--json <path>`, the wrapper also writes the full report JSON to that host path, and the container writes no file. In the native loop, pass a bare `--json` and the report goes to standard output.

Sessions live in the backend's memory. A page reload resumes the game, but restarting the backend, a `dotnet watch` reload or a `web` container restart included, ends every session, and the page returns to setup with "This playtest has ended. Check readiness and start again." Each user holds at most 3 sessions and the process 16, so a fourth start ends your least recently used one.

### Glossary In Development

The glossary at `/glossary` lists the keyword abilities and keyword actions of the latest completed ruleset that has rules text. A clean database has none, so both glossary routes say how to load one. Rules text comes only from a file the owner downloads by hand: Wizards of the Coast's terms bar agents and scripts from its sites, so no agent, test, or CI job fetches it, and it is never committed.

1. Download the Comprehensive Rules text file in a browser and save or copy it, never link it, into `.tmp/catalog-imports/` of the checkout that runs the stack.
2. Load it with the edition's version and date:

   ```bash
   pnpm rules:ingest --file <name> --rules-version <version> --effective-date <yyyy-mm-dd>
   ```

   Add `--profile validate` to load it into the disposable stack instead.

3. Sign in, open **Account** in the header, and choose **Glossary**.

When the latest ruleset came from `--url`, or from the previous parser version (`structural-v1`), the glossary shows "Rules Text Not Loaded". Ingest the same file with `--file`, repeating the version and date given the first time: that fills in the text of a ruleset fetched by URL, and stores a previous-parser ruleset again as a new, latest one ([Rules And Banlist Ingest](../operations/operations.md#rules-and-banlist-ingest)). Engine status and coverage counts need an `available` catalog (`pnpm catalog:bootstrap`); until then the glossary shows the rules text with coverage unknown. The first glossary read after a start or a catalog import waits for the rules support snapshot build, several seconds on the committed seed.

**Tests use synthetic rules only.** Every glossary, parser, and ingest test reads invented text: `tests/Fixtures/glossary/rules-edition.txt`, its renumbered copy, and a file with no table of contents for the library tests, and `tests/Fixtures/playtest/e2e-ingest/rules.txt`, which the browser suite ingests and which holds one keyword rule, `702.9. Flying`, with placeholder subrules and example. Keyword-rule names and rule numbers may be committed; rule bodies and examples may not. Only two explicit checks read the owner's real file, and they print numbers, identifiers, digests, and seed keyword names, never rules text:

- the local rules anchor check, and
- the glossary drift check, which checks the committed alias table (`src/backend/Grimoire.GameRules/Glossary/KeywordAliases.cs`) and the engine's keyword table against the local edition and lists seed keywords that may be missing aliases.

[`scripts/rules-coverage/README.md`](../../scripts/rules-coverage/README.md), "Local Rules Reference", has both commands and when to run them. To run the glossary's default tests while iterating:

| Tests | Where | Command |
| --- | --- | --- |
| Library | `tests/Grimoire.GameRules.Tests/Glossary/**` | `dotnet test --project tests/Grimoire.GameRules.Tests -c Release --filter-namespace '*Glossary*'` |
| Backend | `tests/Grimoire.Server.IntegrationTests/Playtesting/Glossary/**`; the rules text shape and ingest tests run with the Playtest Tests below | `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-namespace '*Glossary*'` |
| Vitest | `src/frontend/src/features/glossary/**`, `src/frontend/src/api/glossary.test.ts`, and `src/frontend/src/app/glossary.test.ts` | `pnpm --filter @grimoire/frontend exec vitest run src/features/glossary src/api/glossary.test.ts src/app/glossary.test.ts` |
| Browser | `src/frontend/e2e/glossary.e2e.ts` and `glossary-accessibility.e2e.ts` | `pnpm --filter @grimoire/frontend run release:prepare`, then `pnpm --filter @grimoire/frontend exec playwright test glossary` |

## Identity In Development

The catalog, collection, and settings pages need a signed-in session. The app delivers no real mail; in Development, account mail goes to an in-memory preview at `/dev/mailbox`. To sign in:

1. Open `/users/log-in`: `http://localhost:4100/users/log-in` in the Compose loop, or `http://127.0.0.1:5173/users/log-in` in the native loop. Enter any email; a new one creates an account.
2. Open `/dev/mailbox` on the same origin (Vite proxies it). Messages are plain text, newest first, so copy the newest link into the address bar. For scripts, the endpoint answers `Accept: application/json` with the list oldest first.
3. On the confirm page, choose whether this browser stays signed in.

- Mailed links use the `Identity:Issuer` origin: `http://localhost:4100` in the `app` profile, and `http://localhost:4110` in the `validate` profile and the native loop. In the native loop that origin is the backend, which has no built shell, so open the link's path on the Vite origin instead.
- The mailbox lives in process memory: a restart empties it, and it keeps the newest 500 messages.
- If no new mail arrives, the per-email mail cap ([Identity Limits](#identity-limits)) may have suppressed it: the page still says to check your email. Reuse a link already in the mailbox, wait, or restart the backend.
- `Identity:MailPreview:Enabled` is on in `appsettings.Development.json`, and Compose sets `Identity__MailPreview__Enabled` and `Identity__Issuer` on `web`. [Local Security Boundary](../operations/operations.md#local-security-boundary) covers who can reach the preview and where it is refused.

To test settings and email change:

1. Sign in, then open **Account** in the header and choose **Settings** to open `/users/settings`. Settings need a sign-in from the last 10 minutes; after that the app sends you to `/users/log-in` to confirm it is you, which mails a fresh link.
2. Enter a new address under the email section. The confirmation goes to the new address, so open `/dev/mailbox`, copy the newest link (`/users/settings/confirm-email/<token>`), and open it in the same browser, still signed in as the same user and within the 10 minutes.
3. Confirm on the page it opens. Your sessions stay signed in, and the next magic link must go to the new address.

- If the confirm page sends you to sign in first, it drops the token without using it; after signing in, open the same link again. The link stays valid for 7 days.
- The SPA has no password form. To exercise password sign-in or replacement, call `POST /app-api/account/password-sessions` or `POST /app-api/account/password` directly, keeping a cookie jar. `GET /app-api/account/antiforgery` sets the `grimoire_antiforgery` cookie and returns the token to send as `X-XSRF-TOKEN`; the token is bound to the current user, so fetch a new one after signing in. Replacement also needs the `grimoire_session` cookie, `X-Grimoire-Expected-User` set to the `userId` from `GET /app-api/account/session`, and a sign-in from the last 20 minutes. The generated OpenAPI document has the request shapes.
- To make an administrator, see [Identity Administration](../operations/operations.md#identity-administration). To open the analytics dashboard at `/analytics`, give the account the premium tier with `grant-analytics` ([Analytics Grant](../operations/operations.md#analytics-grant)) or from the console's product-access section. Administrator status alone does not open it.
- The app keeps two things in browser storage. The theme control (in the account menu when signed in) keeps the Local Storage key `grimoire:theme`, holding `light` or `dark`; choosing the system theme removes it, so clear that key to reset the theme. The playtester keeps its session handle in the Session Storage key `grimoire:playtest` for one tab, and removes it when you leave the page or the session ends.

### API Documentation In Development

`/api/docs` is the interactive page for the public `/api/v1` operations, rendered from `/api/openapi` ([API Documentation](../architecture.md#api-documentation)). To call an operation from it:

1. Sign in first, in the same browser: a mailed sign-in link opens in another tab and cannot finish the page's authorization popup. The page says the same and links to `/users/log-in`.
2. Open `http://localhost:4100/api/docs`, choose **Authorize**, select `catalog:read` or the `cards` scopes, and sign in if asked; the manifest client needs no consent step. The page uses the registered documentation client with PKCE and no secret, and keeps the token only in memory, so a reload asks you to authorize again.
3. Use **Try it out** on an operation. Until the catalog is imported, catalog reads answer `503`.

On the Vite server the page loads and reads through the `/api/` proxy, but authorizing needs the issuer origin, because the callback, `{Identity:Issuer}/api/docs/oauth2-redirect`, resolves against it. Use a Compose stack to authorize: it serves both the sign-in page and `/api/docs` on its issuer origin.

### Identity Limits

Every limit lives under `Identity:RateLimits`, is held in process memory (a restart resets it), and refuses with `429` `rate-limited` unless noted. Under Compose every host client shares one client IP.

| Limit | Default | Settings |
| --- | --- | --- |
| Access requests per client IP | 10 per minute | `AccessRequestsPerMinute` |
| Sign-in mails per email | 3 per 15 minutes; a further request still gets `202` and sends nothing | `AccessRequestMailsPerEmail`, `AccessRequestMailWindow` |
| External-approval mails per email | 3 per 15 minutes, counted apart from sign-in mails; a further approval sends nothing and the browser still gets the approval-sent page | `AccessRequestMailsPerEmail`, `AccessRequestMailWindow` |
| Password sign-in attempts per client IP | 10 per minute | `PasswordSessionsPerMinute` |
| Failed password verifications per (client IP, email) | 5 per 15 minutes | `PasswordFailuresPerClientAndEmail`, `PasswordFailureWindow` |
| Password delay per email, from any address | After 10 failures in the failure window, 250 ms, doubling per further failure up to 4 seconds; a delay, never a refusal | `PasswordDelayAfterFailures`, `PasswordDelayBase`, `PasswordDelayCap` |
| Email-change requests per user | 3 per 15 minutes | `EmailChangeRequestsPerUser`, `EmailChangeRequestWindow` |
| External sign-in and link starts per client IP | 20 per minute; a refused start redirects to the sign-in or settings page with `reason=external-rate-limited` | `ExternalStartsPerMinute` |
| External-approval previews per client IP | 10 per minute | `ExternalApprovalPreviewsPerMinute` |
| `/oauth/token` requests per client IP | 30 per minute; a refusal is `429` with `Retry-After` and the OAuth body `{"error":"temporarily_unavailable","error_description":"Too many token requests. Try again later."}` | `TokenRequestsPerMinute` |

The email-change limit counts every request that reaches the service, including ones refused for an invalid, unchanged, or taken address. Requests rejected earlier, with `401`, `403`, `409`, `413`, or an antiforgery `400`, do not count.

### Configuring A Local Provider

No external provider is configured by default, and none ships with the repository. Each provider is one `Identity:ExternalProviders:<slug>` section, where the slug is lower-case letters, digits, and inner hyphens, at most 32 characters, and names its `/auth/<slug>` routes. Startup fails when a setting breaks its rule.

| Setting | Rule |
| --- | --- |
| `Authority` | The provider's issuer URL: `https`, or plain `http` only for a loopback host, with no query, fragment, or user info. It must not be Grimoire's own issuer, and it must equal the `issuer` in the provider's discovery document, ignoring trailing slashes, or sign-in fails with event `1415` `issuer_mismatch`. |
| `ClientId` | Required. |
| `ClientAuthenticationMethod` | `client_secret_basic`, `client_secret_post`, or `none`. Unset means `client_secret_basic` with a secret and `none` without one. |
| `ClientSecret` | Required for the two secret methods and refused for `none`. |
| `Scopes` | Space-separated and must include `openid`. Unset means `openid profile email`. |
| `Label` | The name sign-in and settings show; required, at most 64 characters, with no control characters. |

- Register `<Identity:Issuer>/auth/<slug>/callback` at the provider as the redirect URI: `http://localhost:4110/auth/<slug>/callback` for the native loop.
- External sign-in needs the native loop, because Compose `web` passes no provider settings. Set the section as environment variables, such as `Identity__ExternalProviders__<slug>__Authority`, before `dotnet run`.
- Open the app at `http://localhost:5173`, not `http://127.0.0.1:5173`. Cookies are scoped by host, not port, so a start from `127.0.0.1` reaches the callback without its correlation cookie and fails with event `1415`.
- The provider returns the browser to `http://localhost:4110`, which shows only the placeholder. Reopen the same path and query on `http://localhost:5173` to see the outcome. A session started at `127.0.0.1` does not carry over to `localhost`, so sign in again there before linking.
- A new account needs a verified email from the provider. A verified email that an existing user owns sends that user an approval link instead, which appears in `/dev/mailbox`.
- Treat a slug as permanent once anyone has linked through it. A linked identity is stored with its provider's slug and works only through that slug, even if another slug names the same `Authority`. After a rename, its links can no longer sign in or link again, and pending approval links for the old slug stop working. Settings still list each such link under the old slug, so its owner can usually sign in by magic link, unlink it, and link the same account again through the new slug; the relink fails if the account already links another identity through the new slug.

### Configuring Local Clients

`migrate` registers the provider's clients from `Identity:Clients:<clientId>` ([Identity Provider](../architecture.md#identity-provider)); the checked-in `appsettings.json` declares only the public API documentation client. Each client is a section keyed by its client ID, never an array entry, and the ID is 1 to 100 letters, digits, `.`, `_`, `~`, or `-`. `migrate` needs `Identity:Issuer`, and refuses a missing issuer, an unknown setting, or a broken rule with `client_manifest_invalid` before it changes anything.

| Setting | Rule |
| --- | --- |
| `DisplayName` | Required, at most 200 characters. |
| `Type` | `public` or `confidential`. A client stored as confidential cannot be declared public; `migrate` refuses that before writing any client. |
| `SecretVariable` | Confidential clients only, and required for them: the name of the environment variable that holds the secret, which must be set and not blank. The secret itself is never configuration. |
| `RedirectUris` | 1 to 16 absolute paths, each at most 512 characters, resolved against the issuer origin: no query, fragment, dot segment, percent escape, backslash, or whitespace. |
| `Scopes` | One or more of the seven advertised scopes. |
| `AllowRefreshTokens` | Permits the refresh-token grant. Unset means `false`. |
| `AllowIntrospection` | Permits introspection, for confidential clients only. Unset means `false`. |

- Every client gets the authorization-code grant with PKCE, response type `code`, implicit consent, and the authorization, token, and revocation endpoints. Each `migrate` also resets the client's application type and clears any per-client settings, such as token-lifetime overrides, so a stored client's tokens cannot outlast the provider's lifetimes.
- [Identity Credentials](../operations/operations.md#identity-credentials) covers secret rotation and changing the issuer.
- A client that reads discovery sends the browser to the issuer origin, so in the native loop an anonymous browser lands on `/users/log-in?continue=authorize` at `http://localhost:4110`, which has no built shell. Use a Compose stack, or open the authorization URL on `http://localhost:5173` instead: Vite proxies `/openid/`, the provider's redirects are relative, and its cookies belong to `localhost`, so the flow completes there.

## Validation

```bash
pnpm stop --profile validate
pnpm validate
```

This is the single local gate, defined by the validation gate requirement in [`delivery-and-operability`](../../openspec/specs/delivery-and-operability/spec.md). It always runs in the `grimoire-validate` project and never touches `grimoire-app`, so your data and a running app stack are safe. It first runs a prefix that builds everything the later steps read:

- `dotnet tool restore`
- .NET format and `pnpm frontend:check` (contract drift, lint, import boundaries, types, unit and component tests, build, and gzip budgets) at the same time, each with its own log, `.tmp/validate/format.log` and `.tmp/validate/frontend-check.log`, and its own time in the summary. Neither reads the other's output. `frontend:check` runs before the lanes load the machine, because its unit tests wait on short timeouts. If either fails, the prefix fails after both finish, naming the failed step and printing the last 60 lines of its log
- the Release build with the OpenAPI drift check
- `release:prepare`: the Vite build and `dotnet publish`, staged into `.tmp/release` for the browser tests

Then three lanes run at the same time, each in its own process, each stopping at its first failure:

| Lane | Steps |
| --- | --- |
| `dotnet` | unit, architecture, and PostgreSQL integration tests |
| `frontend` | release-mode Playwright and axe at 390 px and 1440 px against the staged release, on four workers (two when `CI` is set). Each run works in `.tmp/e2e` and starts its own disposable database containers, labelled `grimoire.e2e=true` in Compose projects named `grimoire-e2e-*`. Tests that share a known account or a singleton job take a cross-worker lock (`withLock` in `src/frontend/e2e/support/fixtures.ts`) |
| `stack` | `pnpm test:scripts`, the EF Core pending-model check for each context, the image build, then a clean-volume start, `verify`, the restart gates (`stack.mjs restart-gates`), and stop, all in `grimoire-validate` |

Each lane writes its output to `.tmp/validate/<lane>.log`, and the gate prints a line when each lane starts and finishes. The gate fails if any lane fails. It names the failed lane and prints the last 60 lines of its log, and the full log stays in that file. At the end, the gate prints:

- each assembly's test, failure, and skip counts, and how many explicit tests did not run, and the ten slowest xUnit collections, from the reports in `.tmp/validate/test-results/`;
- a summary of every step's outcome and time.

The gate empties `.tmp/validate/` when it starts, and deletes the Playwright JSON report `.tmp/e2e/results.json` before the lanes, so an earlier run's report is never read as this one's.

The restart gates drive the running `grimoire-validate` stack with the documentation client, plain HTTP calls, and the `/dev/mailbox` JSON. They check that:

- rerunning `migrate` changes nothing: the signing key identifier, the credential rows, and the documentation client stay the same;
- a session, the newest refresh token, and the key identifier survive a `web` restart and a full stop and start;
- a `web` restart empties the mail preview, but a sign-in link sent before the restart still works after it;
- the per-IP access-request limit refuses, the per-email sign-in mail cap suppresses further mail, and the per-(IP, email) password failure limit refuses, as stated in [Identity Limits](#identity-limits);
- with every host client sharing one address under Compose, a magic link still signs the owner in after the password limit for that email is used up;
- after a reset, the stack has new credentials, and the old session, refresh token, and access token no longer work.

The last phase resets the `grimoire-validate` volumes. No root script runs the restart gates on their own; `pnpm validate` and the CI `image` job run them, and a direct `node scripts/stack/stack.mjs restart-gates` run also deletes those volumes.

`validate` refuses to run while any `grimoire-validate` container exists, because it wipes that project's volumes. Run `pnpm stop --profile validate` first.

### Run History

Every run that starts its first step appends one JSON line to `grimoire-validate-history.jsonl` in the clone's common Git directory (`git rev-parse --git-common-dir`). Every worktree of the clone appends to that one file, and it lies outside every working tree, so it is never committed. If Git cannot name that directory, the file goes in the worktree's `.tmp/` instead, as the validate-profile lock does. Set `GRIMOIRE_VALIDATE_HISTORY` to use another file. A run is recorded whether it passes, fails, or is stopped with Ctrl-C or SIGTERM (outcome `interrupted`). A refusal before the first step, a run killed outright, and a direct `validate-lane` run leave no record. A record holds the commit, branch, worktree name, the load at start, end, and peak, the outcome, each step's and lane's time, each test assembly's counts and slowest collections with when they started and ended, up to 20 failed tests per assembly with the first line of each message, and Playwright's counts, retries, slowest spec files and tests, and failed tests. Absolute paths in messages are made repository-relative or removed. The file is trimmed to its newest 500 lines once it passes 1,000. Deleting it only resets the baselines. If the history cannot be read, written, or trimmed, the gate prints one note and keeps its own outcome.

A run counts as **normal load** when its 1-minute load average at start is at most 0.35 times the CPU count (4.9 on 14 CPUs). Only passing normal-load runs form a baseline: the median of the 10 most recent that have the value, and none until there are 3. The rule has two known gaps: a run started within a couple of minutes of the previous gate starts above the line and never joins a baseline, and a heavy job that starts after the run begins goes unseen (the median of 10 absorbs the odd such run).

After the summary, the gate prints at most six warning lines, largest first: one for each lane, step, or the total that took at least 1.25 times its baseline and at least 20 seconds longer, and one for the slowest collection that took at least 1.25 times and 30 seconds longer than its baseline. Steps whose baseline is under 10 seconds are not compared. A run that started under heavy load prints one line saying it is not compared. With no baseline yet, the gate prints nothing.

`pnpm validate:history` reads the history and prints the 15 most recent runs; each lane's, prefix step's, and the total's baseline and last 8 normal-load passing times; the latest normal-load run's slowest collections and spec files against their baselines; the latest run's regressions; passing runs whose test totals fell against the previous passing run on the same branch; tests that failed and then passed on the same commit with a clean tree (flaky); and tests that failed in 2 or more of the last 20 runs. Its options:

| Option | Effect |
| --- | --- |
| `--limit <n>` | list `n` recent runs instead of 15 |
| `--json` | print the computed report as JSON |
| `--file <path>` | read another history file |
| `--collection-weights` | print the integration collections of 10 seconds or more, rounded to 5 seconds: the median over the baseline runs, or the latest passing run's times, with a header saying so, when there are fewer than 3 |

The history only reads what the gate already writes: the lane results, the xUnit reports, and Playwright's JSON report, which `src/frontend/playwright.config.ts` writes beside the list and HTML reports.

### Narrower Checks

While iterating, run one part of the gate: `pnpm frontend:check`, `pnpm frontend:e2e`, `pnpm test:scripts`, or `dotnet test --solution src/backend/Grimoire.slnx`. `node scripts/stack/stack.mjs validate-lane dotnet` or `validate-lane frontend` runs one lane as the gate does, after its prefix has run; like the gate, it ignores `GRIMOIRE_E2E_BASE_URL`. Running the `stack` lane on its own wipes the `grimoire-validate` volumes, as `validate` does. The iPhone app's Swift tests are outside the gate: run `pnpm ios:test` on a Mac ([iOS Development](ios.md#tests)).

### Rules Library Tests

`dotnet test --project tests/Grimoire.GameRules.Tests -c Release` runs the rules library's tests on their own: the rules tests, the architecture and purity guards, and the proof properties. The properties walk 32 seeded games of 400 steps each to check determinism, replay, and the boundary rejections, check viewer redaction at scenario and walk checkpoints, and check both directions of the closed code sets. A change to the public surface fails `PublicSurfaceTests` until `PublicSurface.txt` is updated on purpose.

The three performance budgets (new game, decision step, and replay of 1,000 actions) are explicit tests, so the default run and the gate skip them. Run them on an otherwise idle machine:

```bash
dotnet test --project tests/Grimoire.GameRules.Tests -c Release --explicit only --parallel none --max-threads 1 --show-live-output on --output detailed --filter-namespace '*Performance*'
```

Each test prints its percentiles and its headroom against the budget.

The engine behavior tests are indexed by Comprehensive Rules number. Each test under `Engine/` carries `[Rule("704.5g")]`, one attribute per rule it checks, or `[LibraryContract]` when it checks a library contract rather than a game rule; the default run's `RuleIndexTests` fails on an unclassified test or a malformed number. A `[Rule]` test gets the trait `Rule` for the number and each ancestor, and a contract test gets `Rule=none`, so this runs every test under rule 704:

```bash
dotnet test --project tests/Grimoire.GameRules.Tests -c Release --filter-trait "Rule=704"
```

The Oracle-text compiler under `Compilation/` has a goldens file per grammar production or characteristic rule in `tests/Grimoire.GameRules.Tests/Compilation/Goldens`. After an intended change, rewrite the expected values, review the diff of the goldens files, and commit them:

```bash
GRIMOIRE_ORACLE_GOLDENS_WRITE=1 dotnet test --project tests/Grimoire.GameRules.Tests -c Release --filter-class Grimoire.GameRules.Tests.Compilation.Goldens.OracleGoldenTests
```

Three committed support manifests, all in the `rules-support-manifest-v2` format, record each card's support tier. The rules library grants a card only from its manifest row ([Platform Shape](../architecture.md#platform-shape)):

| Manifest | Cards | Read By |
| --- | --- | --- |
| `src/catalog-seed/mtg/rules_support_manifest.jsonl` | Every Commander-legal Oracle card in the committed seed | The server, from the catalog seed directory, and the tests that read the committed file on purpose |
| `tests/Fixtures/playtest/walks/rules_support_manifest.jsonl` | The 48 walk fixture cards, every one `verified` | The integration test host by default, and the seeded walks |
| `tests/Fixtures/playtest/e2e-seed/rules_support_manifest.jsonl` | Every `mtg` and `scryfall` Oracle card that the catalog, deck, and playtest SQL fixtures of the browser suite insert | Only the `playtest` and `playtest-restart` browser servers, which set `Catalog__SeedDirectory` to its directory in `src/frontend/e2e/support/stack.ts` |

Browser playtest readiness depends on the third manifest, not on the committed seed's, so a card the browser fixtures add needs a row there. `BrowserFixtureManifestAgreementTests` loads those fixtures into PostgreSQL and checks that the Catalog serves exactly the manifest's cards and that each assesses `current`. `PlaytestWalkManifestAgreementTests` is an in-memory check with no database: the walk cards, mapped through `PlaytestGameFixtures.Facts`, match the walk fixture manifest's rows, and each assesses `current`.

`SupportManifestTests` regenerates all three from committed files once per run, with no database. It fails with a source-mismatch message when a source digest differs from a header (`ManifestsPinTheirSources`), a version-mismatch message when the parser version or grammar digest differs, and otherwise a summary of the changed rows by kind: tier gained, tier lost, outcome changed, and tree changed. To accept an intended change, run the following, which writes all three, review the printed summaries and the diffs, and commit the manifests. The writer refuses when a card's outcome or tree changed for an unchanged input while the parser version and grammar digest are unchanged, so a change to compile output also bumps `OracleGrammar.ParserVersion` or changes the grammar.

```bash
GRIMOIRE_SUPPORT_MANIFEST_WRITE=1 dotnet test --project tests/Grimoire.GameRules.Tests -c Release --filter-class Grimoire.GameRules.Tests.Compilation.SupportManifestTests --show-live-output on --output detailed
```

The committed seed manifest is also what the app's Engine Coverage pages and card badges show, so a regenerated one changes them after the next start ([Rules Support In Development](#rules-support-in-development)).

Three other pins hold support and play steady:

- **The pinned set.** `tests/Grimoire.GameRules.Tests/Compilation/Gate/supported-at-0bfcef33.txt` holds the 704 Oracle IDs the providers supported at commit `0bfcef33`, before the switch, sorted ordinally. `SupportedSetTests` pins its count and SHA-256. It is a fixed record: never recompute or edit it.
- **Verified cases.** `tests/Grimoire.GameRules.Tests/Compilation/Verified/VerifiedRegistry.cs` registers one case per walk fixture card, by name, and `VerifiedCaseTests` fails if a walk card has none. Each case pins the card's per-face text and tree digests and its records digest, and asserts the card's behavior from its own expectations, never from its tree. The manifest builder runs the same registry: a Covered card whose case passes becomes `verified`, and one whose pins differ stays `covered` with the reason `verified_pin_mismatch` (for a walk card, its Verified case also fails). Cases match by card name in every manifest, which is why the browser fixture's synthetic Grizzly Bears commander is `covered` with that reason. A grammar change that alters a walk card's tree or records therefore updates the case's pins by hand in the same change, after checking that the behavior still holds.
- **Walk pins.** `tests/Fixtures/playtest/walks/walks.json` pins each seeded walk's action count and `finalStateHash`, which the `Playtesting.Game` walk tests in `tests/Grimoire.Server.IntegrationTests` check. The final hash covers the capability bundle version and the engine version, so a change to either, or to any walk card's records or tier, changes every `finalStateHash`. Update the hashes by hand from the failing tests in the same change, and confirm that the action counts and the reasons each walk reaches are unchanged; a changed count is a behavior change to explain.

`AnchorCoverageTests` fails when an anchor of a capability that `scripts/rules-coverage/data/capability-taxonomy.json` marks present has no test declaring it or a rule beneath it, so a change that marks a capability present tags its tests in the same change. It lists the uncovered anchors of absent capabilities. To see that list and the index counts, run `--filter-namespace '*RuleIndex*' --show-live-output on --output detailed`. An explicit check compares the anchors and declared numbers with a rules file the owner downloaded; its procedure and command are in `scripts/rules-coverage/README.md`, "Local Rules Reference".

### Deck Tests

`pnpm validate` runs every deck test. To run only them while iterating:

| Tests | Where | Command |
| --- | --- | --- |
| Backend | `tests/Grimoire.Server.IntegrationTests/Decks/**`: the parser and its corpus, the report calculator, and Commander validation, the PostgreSQL tests of persistence, the banlist reader, editing, import, concurrency, the report service, and catalog replacement, and the HTTP tests of the browser routes | `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-namespace 'Grimoire.Server.IntegrationTests.Decks*'` |
| Catalog support | `tests/Grimoire.Server.IntegrationTests/Catalog/DeckSupport/**`: import resolution and the deck card facts, including withheld legality | `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-namespace '*DeckSupport*'` |
| Vitest | `src/frontend/src/features/decks/**` and `src/frontend/src/api/decks.test.ts` | `pnpm --filter @grimoire/frontend exec vitest run src/features/decks src/api/decks.test.ts` |
| Browser | `src/frontend/e2e/decks-journeys.e2e.ts` and `decks-accessibility.e2e.ts` | `pnpm --filter @grimoire/frontend run release:prepare`, then `pnpm --filter @grimoire/frontend exec playwright test decks-` |

The PostgreSQL tests start their own database containers, so Docker must be running. The browser run starts its own disposable stack, as `pnpm frontend:e2e` does.

Deck fixtures live in `tests/Fixtures/decks/`:

- **`import-corpus/`** holds raw-byte deck lists, grouped by what they exercise (`encoding`, `formats`, `grammar`, `limits`, `quantities`, `scenarios`, `unit-tests`, and `whitespace`). The `.bin` files are invalid UTF-8 on purpose.
- **`import-corpus.expected.json`** is the parser's expected result for every corpus file. `DeckImportCorpusTests` parses each file and fails on any difference. The file changes only with a reviewed parser or corpus change: regenerate it with the command below, review its diff, and commit it with that change.

  ```bash
  GRIMOIRE_DECK_CORPUS_WRITE=1 dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release \
    --filter-class Grimoire.Server.IntegrationTests.Decks.DeckImportCorpusTests
  ```

- **`deck-catalog.supplement.sql`** adds the cards deck tests need on top of the catalog fixture; the browser suite loads it after the catalog fixture. **`banlists.sql`** holds banlist rows the tests load as the migration role.

### Collection Import Tests

`pnpm validate` runs every import and export test. To run only them while iterating:

| Tests | Where | Command |
| --- | --- | --- |
| ManaBox CSV import | `tests/Grimoire.Server.IntegrationTests/Collection/Import/**`: the CSV reader, the ManaBox parser and field mapping, and the preview builder (no database); the transport refusals (no database); the PostgreSQL tests of the ManaBox CSV import provider, its concurrency and fault cases, and the 10,000-row timing; the HTTP tests of its routes; the shared cases previewed against the real catalog fixture; and the shared messages, keys, and text rules (no database) | `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-namespace 'Grimoire.Server.IntegrationTests.Collection.Import'` |
| Grimoire backup | `tests/Grimoire.Server.IntegrationTests/Collection/Backup/**`: the reader, planner, fingerprint, and account marker (no database); the shared contract's schema check; every web case of `src/contracts/collection-backup/v1/cases.json` against PostgreSQL; the apply, export, and round-trip PostgreSQL tests; and the import transport tests | `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-namespace 'Grimoire.Server.IntegrationTests.Collection.Backup'` |
| Export and pipelines | `tests/Grimoire.Server.IntegrationTests/Collection/Portability/**`: the format registry, the ManaBox CSV writer (no database), the ManaBox CSV export against PostgreSQL, the export transports, and the export-in-progress registry and header over the in-memory host, PostgreSQL, and the OpenAPI document | `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-namespace 'Grimoire.Server.IntegrationTests.Collection.Portability'` |
| Catalog support | `tests/Grimoire.Server.IntegrationTests/Catalog/Reading/CatalogImportPrintsPostgreSqlTests.cs`: the set-based import resolution and the print hold | `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-class '*CatalogImportPrintsPostgreSqlTests'` |
| Vitest | The page and the ManaBox CSV import in `src/frontend/src/app/collectionImport.test.ts`, the backup import in `src/frontend/src/app/collectionBackupImport.test.ts`, the export section in `src/frontend/src/app/collectionExport.test.ts`, the page's strings in `src/frontend/src/features/collection/importExportPresentation.test.ts`, and the import and export cases of `src/frontend/src/api/collection.test.ts` and `src/frontend/src/api/collectionProblem.test.ts` | `pnpm --filter @grimoire/frontend exec vitest run src/app/collectionImport.test.ts src/app/collectionBackupImport.test.ts src/app/collectionExport.test.ts src/features/collection/importExportPresentation.test.ts src/api/collection.test.ts src/api/collectionProblem.test.ts` |
| Browser | The import and export journeys in `src/frontend/e2e/collection-import-export.e2e.ts`, the import journey in `collection-journeys.e2e.ts`, and the import rows of `accessibility-matrix.e2e.ts` | `pnpm --filter @grimoire/frontend run release:prepare`, then `pnpm --filter @grimoire/frontend exec playwright test collection-import-export`, or `pnpm --filter @grimoire/frontend exec playwright test collection-journeys -g import`; the matrix rows need `pnpm --filter @grimoire/frontend exec playwright test accessibility-matrix -g 'read-only collection rows'` |

The ManaBox import fixtures in `src/contracts/manabox-csv/v1/` are shared with the iPhone app. The CSV files are built from catalog-fixture prints, not real exports: collection, older, and list exports, foreign-language rows, flagged rows, row errors, field-rule and text-rule rows, a file of mixed line endings and quoting, and the files the import refuses, some of them under `malformed/`. `cases.json` holds every case's expected outcome and `name-keys.json` the expected resolution keys, both recorded from the web's own output. After changing an import rule or adding a case, record them again with these two commands, one after the other because the second reads what the first writes, then review the diff line by line before committing it:

```bash
GRIMOIRE_MANABOX_CONTRACT_WRITE=1 dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release \
  --filter-class Grimoire.Server.IntegrationTests.Collection.Import.CollectionImportFixturePostgreSqlTests
GRIMOIRE_MANABOX_CONTRACT_WRITE=1 dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release \
  --filter-class Grimoire.Server.IntegrationTests.Collection.Import.ManaBoxContractTests
```

To try an import by hand, use the disposable `validate` profile, never `grimoire-app`:

1. `pnpm start --profile validate`, then `pnpm catalog:bootstrap --profile validate --no-build`.
2. Sign in at `http://localhost:4110/users/log-in` with any email, taking the link from `/dev/mailbox` ([Identity In Development](#identity-in-development)).
3. Open `/cards/import-export`, leave Import from on ManaBox CSV (the default), and choose `src/contracts/manabox-csv/v1/collection-export.csv`; its five prints are in the seed bundle. `row-errors.csv` and the files under `malformed/` show the skipped-row and refused-file states.
4. Select Save, then see the imported groups on `/cards`. `pnpm stop --profile validate` when done.

### Analytics Tests

`pnpm validate` runs every analytics test. To run only them while iterating:

| Tests | Where | Command |
| --- | --- | --- |
| Backend | `tests/Grimoire.Server.IntegrationTests/Analytics/**`: the rule tests over the committed vectors, and the PostgreSQL tests of the shape step, grants, state probe, context, and lock (`Persistence`), the capture, its subscriber, and the retry job (`Capture`), the dashboard (`Dashboard`), product access, the session flag, and `grant-analytics` (`Entitlement`), product events (`ProductEvents`), and usage (`Usage`) | `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-namespace 'Grimoire.Server.IntegrationTests.Analytics*'` |
| Vitest | `src/frontend/src/features/analytics/**`, `src/frontend/src/app/analytics.test.ts` (the route guard and denial), `src/frontend/src/features/admin/adminAnalytics.test.ts`, `src/frontend/src/features/collection/productEvents.test.ts`, `src/frontend/src/shared/deviceClass.test.ts`, and the `analytics`, `productEvents`, `productAccess`, and `usage` adapter tests in `src/frontend/src/api/` | `pnpm --filter @grimoire/frontend exec vitest run src/features/analytics src/app/analytics.test.ts src/features/admin/adminAnalytics.test.ts src/features/collection/productEvents.test.ts src/shared/deviceClass.test.ts src/api/analytics.test.ts src/api/productEvents.test.ts src/api/productAccess.test.ts src/api/usage.test.ts` |
| Browser | `src/frontend/e2e/analytics-dashboard.e2e.ts`, `collection-analytics.e2e.ts`, and `admin-analytics.e2e.ts`, plus the analytics rows of `accessibility-matrix.e2e.ts` | `pnpm --filter @grimoire/frontend run release:prepare`, then `pnpm --filter @grimoire/frontend exec playwright test analytics`; the matrix rows need `pnpm --filter @grimoire/frontend exec playwright test accessibility-matrix -g 'analytics|product access|usage'` |

The PostgreSQL tests start their own database containers, so Docker must be running. The browser run starts its own disposable stack, as `pnpm frontend:e2e` does. The performance measurements are separate: [`scripts/perf/README.md`](../../scripts/perf/README.md) has the analytics client.

Analytics fixtures live in `tests/Fixtures/analytics/`:

- **`position-keys.json`**, **`dashboard-vectors.json`**, and **`event-vectors.json`** are the expected values the rule tests read through `AnalyticsVectors.cs`: stable position keys, capture assembly, movement, concentration, decimal division, percent and delta display, the usage merge, and product-event normalization. Each family's case count is pinned, so a shrunk file fails. Imported snapshot positions carry keys made the same way, so change a key vector only with a reviewed rule change.
- **`analytics.data.sql`** is the browser suite's read fixture: four premium users (one with a snapshot history, one with a single snapshot, one with no priced position, and one with an empty collection), their cards, snapshots, and positions, and a few product events inside and outside the usage window. `src/frontend/e2e/support/stack.ts` loads it as the migration role after `migrate`, the catalog fixture, and the collection fixture. Its dates are relative to the UTC day it loads, so a run that crosses midnight UTC can fail the dashboard journeys.

The Vitest dashboard bodies in `src/frontend/src/features/analytics/testing/fixtures.ts` follow that fixture's history user, and `src/frontend/src/features/admin/analyticsFixtures.ts` holds the console's product-access and usage bodies.

### Playtest Tests

`pnpm validate` runs every playtest test. To run only them while iterating:

| Tests | Where | Command |
| --- | --- | --- |
| Backend | `tests/Grimoire.Server.IntegrationTests/Playtesting/**`: the session store (`Sessions`), the rules shape and reader (`Persistence`), the adapter and fingerprints (`Adapter`), the session, AI, and seeded walks (`Game`), readiness (`Readiness`), the ingest commands (`Commands`), the routes (`Http`), coverage (`Coverage`), and the one-shot modes as processes | `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-namespace 'Grimoire.Server.IntegrationTests.Playtesting*'` |
| Catalog support | `tests/Grimoire.Server.IntegrationTests/Catalog/PlaytestSupport/**`: the Commander-legal card stream and the Oracle name lookup | `dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-namespace '*PlaytestSupport*'` |
| Vitest | `src/frontend/src/features/playtest/**` and `src/frontend/src/api/playtest.test.ts` | `pnpm --filter @grimoire/frontend exec vitest run src/features/playtest src/api/playtest.test.ts` |
| Browser | `src/frontend/e2e/playtest-journeys.e2e.ts` and `playtest-accessibility.e2e.ts` | `pnpm --filter @grimoire/frontend run release:prepare`, then `pnpm --filter @grimoire/frontend exec playwright test playtest-` |

The PostgreSQL tests start their own database containers, so Docker must be running. The browser run starts its own disposable servers; its restart-loss journey restarts only its own `playtest-restart` server. Each browser test signs in a fresh user and imports its own decks, because the per-user cap of 3 sessions would let shared decks end one another's games. [`scripts/perf/README.md`](../../scripts/perf/README.md) has the playtest timing and memory client.

Playtest fixtures live in `tests/Fixtures/playtest/`:

- **`walks/`** holds the curated cards, decks, and seeded walks the game tests play and replay to check determinism, and the walk fixture support manifest ([Rules Library Tests](#rules-library-tests)).
- **`playtest-decks.supplement.sql`** adds the catalog rows the browser suite's ready decks need, on top of the catalog fixture.
- **`e2e-ingest/`** holds the synthetic rules text and banlist snapshot the browser suite loads through the real `rules-ingest` and `banlist-ingest` modes.
- **`e2e-seed/`** holds only the browser fixture support manifest, which the two browser playtest servers read as their catalog seed directory ([Rules Library Tests](#rules-library-tests)).

## Contract Regeneration

The app has two checked-in wire contracts in `src/backend/Grimoire.Server/openapi/`: `grimoire.json` for the application routes, from which `src/frontend/src/api/generated/schema.ts` is generated, and `grimoire-public.json` for `/api/health` and `/api/v1`, which `/api/openapi` serves. After changing an endpoint, regenerate all three:

```bash
pnpm contract:regenerate
```

It runs `dotnet build src/backend/Grimoire.Server -p:UpdateOpenApiDocument=true`, a second plain build, and `pnpm --filter @grimoire/frontend run contract:generate`. The first build updates both documents. The public document is embedded before generation runs, so the second build is what makes `/api/openapi` serve the new copy.

`.gitattributes` marks the three generated files `merge=binary`, so a merge in which both sides changed one stops as a conflict without merge markers. Never edit the generated text to resolve it: finish merging the source, run `pnpm contract:regenerate`, and stage the results. [Parallel Changes](parallel-changes.md) covers the rest of the merge flow.
