# Target Development

This guide covers only the .NET 11 and Vue 3 target: the noncanonical rewrite that runs on `http://localhost:4100` with its own database. It does not cover the Phoenix reference app; see [Phoenix Development](phoenix-development.md) for that. Health states, diagnostics, and reset steps are in [Target Operations](../operations/target-operations.md).

The target's web process is one ASP.NET Core process that serves the Vue build, its browser API under `/app-api/`, `/health/*`, the public `/api/v1` catalog reads, `/api/health`, the public OpenAPI document at `/api/openapi`, and the API documentation page at `/api/docs`. The catalog lives in the target's own database. A clean start creates empty catalog tables: readiness passes, catalog state is `not_ready`, and once you sign in ([Target Identity In Development](#target-identity-in-development)) the catalog page says how to import the catalog. [Catalog Data In Development](#catalog-data-in-development) covers loading it. A separate `target-worker` process runs the queued and scheduled jobs.

## Prerequisites

- Docker with Compose.
- Node 24.11 or later and pnpm 10.17.1 (`corepack enable pnpm`). Run `pnpm install` once at the repository root.
- For the native loop and `pnpm target:validate` only: the .NET SDK pinned in `global.json` (11.0.100, latest patch), then `dotnet tool restore`.

The Compose loop needs only the first two; the SDK and Node build tools run inside the image build.

## Compose Loop

`compose.target.yml` defines four services: `target-db` (PostgreSQL 16, published on `127.0.0.1:55433`), a one-shot `target-migrate`, `target-web` (published on `127.0.0.1:4100`), and `target-worker`. The three app services run the same image, built from `Dockerfile.target`, with the commands `migrate`, `web`, and `worker`. Drive the stack through `scripts/target/stack.mjs`, using the `pnpm target:*` scripts, rather than raw Compose.

- `target-worker` runs the `worker` mode: the job runner for queued and scheduled jobs. It uses the web role's database login, serves no HTTP, and its health check only checks that the process is alive. Web never runs jobs, and its readiness does not depend on the worker. Its stop grace period is 30 seconds.
- The worker keeps downloaded catalog files in the `grimoire-target-catalog-cache` volume, mounted at `Catalog:CacheDirectory`. Only the worker mounts it.
- Web and worker both mount the repository's `.tmp/catalog-imports` directory read-only at `/imports`, their `Catalog:ImportDirectory`, for server-local import files. `pnpm target:start` creates the directory if it is missing, and no target command deletes or changes anything in it. `.tmp` is excluded from the image build context.

| Command | What It Does |
| --- | --- |
| `pnpm target:start` | Builds `grimoire-target:local`, creates `.tmp/catalog-imports` if missing, starts `target-db`, runs `target-migrate`, then waits for `target-web` to be ready and `target-worker` to be healthy. Add `--no-build` to reuse the existing image. |
| `pnpm target:stop` | Stops and removes the target containers, the worker included. Keeps both target volumes. |
| `pnpm target:status` | Shows the target containers, the worker's state, and the current `/health/ready` response. |
| `pnpm target:reset` | Deletes both disposable target volumes, `grimoire-target-pgdata` and `grimoire-target-catalog-cache`, then starts clean. Leaves `.tmp/catalog-imports` alone. Accepts `--no-build`. |
| `pnpm target:verify` | Checks a running stack: non-root image, no SDK or Node in it, the committed seed manifest in the image, same-origin shell and assets, cache, framing, and image-host headers, an anonymous `401` on every browser and public catalog route, `/api/health`, `/api/openapi`, the `/api/docs` page, callback, and guard, `404`s for unknown `/api` and `/app-api` paths, readiness with catalog `not_ready`, a running and healthy `target-worker` whose scheduler has a current check-in in `qrtz_scheduler_state`, read-only `/imports` mounts on web and worker with the cache volume on the worker only, no `inspect-legacy` command, one image digest for `migrate`, `web`, and `worker`, idempotent migration, and an untouched Phoenix volume. |
| `pnpm target:validate` | The full target gate. See [Validation](#validation). |
| `pnpm target:catalog-bootstrap` | Imports the committed seed bundle into the target catalog in a one-shot `target-web` container, after starting `target-db` and `target-migrate`. Builds the image first unless `--no-build` is given; `--force` reimports. See [Catalog Bootstrap](../operations/target-operations.md#catalog-bootstrap). |
| `pnpm target:catalog-sync` | Queues one snapshot catalog refresh, from Scryfall or from files under `/imports`, in a one-shot `target-web` container; the worker runs it. See [Catalog Sync](../operations/target-operations.md#catalog-sync). |
| `pnpm target:jobs` | Lists, retries, or cancels jobs, or runs a registered schedule now, in a one-shot `target-web` container. See [Job Commands](../operations/target-operations.md#job-commands). |

### Stack Guards

The guards exist so a target command can only ever touch the target:

- Every Compose call pins the project (`grimoire-target`), the file, and an empty env file (`scripts/target/compose.env`). `COMPOSE_*` variables are stripped, and the repository `.env` is never read. Configure the target with `GRIMOIRE_TARGET_*` shell variables instead.
- Every start checks the resolved Compose config: exactly the volumes `grimoire-target-pgdata` and `grimoire-target-catalog-cache`, each service mounting only what it is allowed (the database volume and init scripts on `target-db`, the cache volume on `target-worker`, and the read-only import directory on web and worker), platform and migration connections that point at `target-db` with the expected users, no migration credential on `target-web` or `target-worker`, and no legacy catalog connection on any service. Password variables may not contain `;`, `=`, quotes, braces, or whitespace, so they cannot rewrite a connection string.
- `reset`, `validate`, and `restart-gates` also refuse when any `COMPOSE_*` variable is set, when `DOCKER_HOST` is set, or when the Docker context (or `DOCKER_CONTEXT`) is not `default` or `desktop-linux`. Before deleting, they confirm that each volume carries the target project labels and `grimoire.target=disposable`, that no other container uses it, and that it did not change while the stack stopped.
- Nothing deletes or mounts the Phoenix volume `grimoire_postgres-data` (the name Compose gives it in a checkout directory named `grimoire`). `start` records its metadata, and `verify` confirms it did not change.

### Overrides

`GRIMOIRE_TARGET_DB_PORT` and `GRIMOIRE_TARGET_IMAGE` override the database port and the image tag. The three password variables, `GRIMOIRE_TARGET_DB_ADMIN_PASSWORD`, `GRIMOIRE_TARGET_MIGRATOR_PASSWORD`, and `GRIMOIRE_TARGET_WEB_PASSWORD`, override the local-only defaults defined in `compose.target.yml`. Every port binds to `127.0.0.1`.

The database init script, `scripts/target/postgres-init/10-target-roles.sh`, creates the roles only when the volume is empty, so a password change needs `pnpm target:reset`. The native launch profiles hard-code the default port and passwords, so keep the defaults when you use the native loop.

## Native Loop

The native loop is faster for backend and frontend changes. It still uses Compose for the database. Run these from the repository root. The raw Compose call skips the stack script's guards, so keep it to `target-db`:

```bash
pnpm target:stop   # if the Compose stack is up; target-web holds port 4100
docker compose --project-name grimoire-target --file compose.target.yml \
  --env-file scripts/target/compose.env up --detach --wait target-db

dotnet run --project src/backend/Grimoire.Server --launch-profile migrate
dotnet run --project src/backend/Grimoire.Server --launch-profile http
pnpm frontend:dev
```

- The `migrate` and `http` launch profiles in `src/backend/Grimoire.Server/Properties/launchSettings.json` connect to `127.0.0.1:55433` with the same default credentials as Compose. `migrate` also grants the web role its table privileges.
- The `http` profile serves the API and health endpoints on `http://localhost:4100` in the Development environment, which turns on the `/dev/mailbox` mail preview ([Target Identity In Development](#target-identity-in-development)). That is the same port as Compose `target-web`, so only one can run at a time.
- `pnpm frontend:dev` runs Vite on `http://127.0.0.1:5173` and proxies `/app-api`, `/health`, `/dev/mailbox`, and the `/api/`, `/auth/`, `/openid/`, `/oauth/`, and `/.well-known/` prefixes to `localhost:4100`. Use the Vite URL during native development; for external sign-in, open it as `http://localhost:5173` instead ([Configuring A Local Provider](#configuring-a-local-provider)). The source `src/backend/Grimoire.Server/wwwroot` holds only a placeholder, so the native backend has no built shell to serve.
- Both loops share the target volume, so platform and catalog data carry over. The native loop runs no worker, so queued jobs wait until a worker runs.
- Every build checks both OpenAPI documents. After changing an endpoint, run the commands under [Contract Regeneration](#contract-regeneration), or `dotnet run` fails with a drift error.

## Catalog Data In Development

A clean target has empty catalog tables and reports catalog state `not_ready`. To load the catalog:

- **Seed bootstrap.** `pnpm target:catalog-bootstrap` imports the committed seed bundle inline, with no worker needed, and the state becomes `available`. In the native loop, run `dotnet run --project src/backend/Grimoire.Server --launch-profile http -- catalog-bootstrap`, which reads `src/priv/catalog/mtg` directly. [Catalog Bootstrap](../operations/target-operations.md#catalog-bootstrap) has the no-op rules, `--force`, and exit codes.
- **Snapshot from Scryfall.** `pnpm target:catalog-sync` queues a refresh of the full `default_cards` dataset, which the running worker downloads into its cache volume and imports. It needs network access to Scryfall.
- **Snapshot from a local file.** Put a card file, and optionally a sets file, under `.tmp/catalog-imports` on the host, then name them by their container paths: `pnpm target:catalog-sync --from-file /imports/cards.json.gz --sets-from-file /imports/sets.json`. A card file is a JSON array unless its name ends in `.jsonl` or `.jsonl.gz`, which is read as JSON Lines, the format Scryfall now publishes. Without `--sets-from-file`, the import pairs the cards with the committed set seed. The native loop sets no `Catalog:ImportDirectory`, so it refuses every server-local path.
- **From the browser.** After `promote-admin` ([Target Identity Administration](../operations/target-operations.md#target-identity-administration)), sign in and open `/admin`. The console queues the same snapshot, seed, local-file, and pricing jobs, and its job pages offer retry and cancel.

`pnpm target:jobs list` shows what the worker has queued, run, or failed, and [Job And Import Recovery](../operations/target-operations.md#job-and-import-recovery) covers what to do when a job fails or stalls.

### Regenerating The Seed Bundle

`catalog-seed-refresh` is a host-only command that rebuilds a seed bundle from Scryfall. It needs no database. It writes the gzipped cards, `sets_seed.json`, `symbology_seed.json`, and, last, the manifest into `--output`:

```bash
dotnet run --project src/backend/Grimoire.Server --no-launch-profile -- \
  catalog-seed-refresh --output .tmp/catalog-seed [--from-file <cards.json>] [--update-symbology-copy]
```

- `--from-file` reads the cards from a local file instead of downloading `default_cards`; `/sets` and `/symbology` are still fetched. `Catalog:Scryfall:ApiBaseUrl` selects the API host.
- `--update-symbology-copy` also rewrites the server's embedded `symbology.v1.json` from the new bundle.
- It exits `0` once written, `1` on failure (event `1555`), and `2` for invalid arguments.
- Write to a scratch directory. The committed bundle under `src/priv/catalog/mtg` stays unchanged until cutover.
- This differs from the console's seed refresh, which reimports the committed bundle through the worker and writes no file.

### Parity And Evidence

Three harnesses compare the target with Phoenix and exercise the running stack. Each README has its prerequisites, commands, and pass conditions:

- `scripts/target/catalog-parity/README.md`: import equivalence on the committed seed, the differential read comparison with Phoenix, read performance and plans, and index admission. Phoenix reads its own seeded import; the target reads the same seed imported into its own database.
- `scripts/target/operations-evidence/README.md`: worker fault injection, the limited live Scryfall import and signal check, and the recovery rehearsal, against a started stack.
- `scripts/target/collection-parity/README.md`: the collection differential and performance budgets. `reference.sh` runs the corpus through Phoenix's endpoint on a disposable labelled container; `run-target.mjs` runs it against a fresh target seeded with the same catalog; `compare-results.mjs` exits 1 on any difference that no Decision 11 or Decision 7 row sanctions; `perf.mjs` times the seven workloads on containers limited to 2 CPUs and 2 GiB. Run both sides on the same UTC day.

`pnpm test:target-scripts` runs the harnesses' own tests along with the stack-script tests.

## Target Identity In Development

The catalog and settings pages need a signed-in session. The target delivers no real mail; in Development, account mail goes to an in-memory preview at `/dev/mailbox`. To sign in:

1. Open `/users/log-in`: `http://localhost:4100/users/log-in` in the Compose loop, or `http://127.0.0.1:5173/users/log-in` in the native loop. Enter any email; a new one creates an account.
2. Open `/dev/mailbox` on the same origin (Vite proxies it). Messages are plain text, newest first, so copy the newest link into the address bar. For scripts, the endpoint answers `Accept: application/json` with the list oldest first.
3. On the confirm page, choose whether this browser stays signed in.

- Mailed links use the `Identity:Issuer` origin, `http://localhost:4100` in `appsettings.json` and Compose. In the native loop that origin is the backend, which has no built shell, so open the link's path on the Vite origin instead.
- The mailbox lives in process memory: a restart empties it, and it keeps the newest 500 messages.
- If no new mail arrives, the per-email mail cap ([Target Identity Limits](#target-identity-limits)) may have suppressed it: the page still says to check your email. Reuse a link already in the mailbox, wait, or restart the backend.
- `Identity:MailPreview:Enabled` is on in `appsettings.Development.json`, and Compose sets `Identity__MailPreview__Enabled` and `Identity__Issuer` on `target-web`. [Local Security Boundary](../operations/target-operations.md#local-security-boundary) covers who can reach the preview and where it is refused.
- A leftover `Target:BootstrapPrincipal` setting, such as a `Target__BootstrapPrincipal__Enabled` shell variable, fails startup with `target_configuration_invalid`. Remove it; there is no replacement switch.

To test settings and email change:

1. Sign in, then choose **Settings** in the header to open `/users/settings`. Settings need a sign-in from the last 10 minutes; after that the app sends you to `/users/log-in` to confirm it is you, which mails a fresh link.
2. Enter a new address under the email section. The confirmation goes to the new address, so open `/dev/mailbox`, copy the newest link (`/users/settings/confirm-email/<token>`), and open it in the same browser, still signed in as the same user and within the 10 minutes.
3. Confirm on the page it opens. Your sessions stay signed in, and the next magic link must go to the new address.

- If the confirm page sends you to sign in first, it drops the token without using it; after signing in, open the same link again. The link stays valid for 7 days.
- The SPA has no password form. To exercise password sign-in or replacement, call `POST /app-api/account/password-sessions` or `POST /app-api/account/password` directly, keeping a cookie jar. `GET /app-api/account/antiforgery` sets the `grimoire_antiforgery` cookie and returns the token to send as `X-XSRF-TOKEN`; the token is bound to the current user, so fetch a new one after signing in. Replacement also needs the `grimoire_session` cookie, `X-Grimoire-Expected-User` set to the `userId` from `GET /app-api/account/session`, and a sign-in from the last 20 minutes. The generated OpenAPI document has the request shapes.
- To make an administrator, see [Target Identity Administration](../operations/target-operations.md#target-identity-administration).
- The header's theme control is the only thing the app keeps in browser storage: the Local Storage key `grimoire:theme`, holding `light` or `dark`. Choosing the system theme removes it, so clear that key to reset the theme.

### API Documentation In Development

`/api/docs` is the interactive page for the public `/api/v1` operations, rendered from `/api/openapi` ([Target API Documentation](../architecture.md#target-api-documentation)). To call an operation from it:

1. Sign in on the target first, in the same browser: a mailed sign-in link opens in another tab and cannot finish the page's authorization popup. The page says the same and links to `/users/log-in`.
2. Open `http://localhost:4100/api/docs`, choose **Authorize**, select `catalog:read`, and sign in if asked; the manifest client needs no consent step. The page uses the registered documentation client with PKCE and no secret, and keeps the token only in memory, so a reload asks you to authorize again.
3. Use **Try it out** on an operation. Until the catalog is imported, catalog reads answer `503`.

On the Vite server the page loads and reads through the `/api/` proxy, but authorizing needs the issuer origin, because the callback, `{Identity:Issuer}/api/docs/oauth2-redirect`, resolves against `http://localhost:4100`. Use the Compose loop to authorize: it serves both the sign-in page and `/api/docs` on that origin.

### Target Identity Limits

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

- Register `<Identity:Issuer>/auth/<slug>/callback` at the provider as the redirect URI: `http://localhost:4100/auth/<slug>/callback` with the default issuer.
- External sign-in needs the native loop, because Compose `target-web` passes no provider settings. Set the section as environment variables, such as `Identity__ExternalProviders__<slug>__Authority`, before `dotnet run`.
- Open the app at `http://localhost:5173`, not `http://127.0.0.1:5173`. Cookies are scoped by host, not port, so a start from `127.0.0.1` reaches the callback without its correlation cookie and fails with event `1415`.
- The provider returns the browser to `http://localhost:4100`, which shows only the placeholder. Reopen the same path and query on `http://localhost:5173` to see the outcome. A session started at `127.0.0.1` does not carry over to `localhost`, so sign in again there before linking.
- A new account needs a verified email from the provider. A verified email that an existing user owns sends that user an approval link instead, which appears in `/dev/mailbox`.

### Configuring Local Clients

`migrate` registers the provider's clients from `Identity:Clients:<clientId>` ([Target Identity Provider](../architecture.md#target-identity-provider)); the checked-in `appsettings.json` declares only the public API documentation client. Each client is a section keyed by its client ID, never an array entry, and the ID is 1 to 100 letters, digits, `.`, `_`, `~`, or `-`. `migrate` needs `Identity:Issuer`, and refuses a missing issuer, an unknown setting, or a broken rule with `target_client_manifest_invalid` before it changes anything.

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
- [Target Identity Credentials](../operations/target-operations.md#target-identity-credentials) covers secret rotation and changing the issuer.
- A client that reads discovery sends the browser to the issuer origin, so in the native loop an anonymous browser lands on `/users/log-in?continue=authorize` at `http://localhost:4100`, which has no built shell. Use the Compose loop, or open the authorization URL on `http://localhost:5173` instead: Vite proxies `/openid/`, the provider's redirects are relative, and its cookies belong to `localhost`, so the flow completes there.

## Validation

```bash
pnpm target:stop
pnpm target:validate
```

This is the single target gate ([Compact Target Validation Gate](../../openspec/specs/delivery-and-operability/spec.md#requirement-compact-target-validation-gate)). It first runs a serial prefix that builds everything the later steps read:

- `dotnet tool restore`, .NET format, and the Release build with the OpenAPI drift check
- `pnpm frontend:check` (contract drift, lint, import boundaries, types, unit and component tests, build, and gzip budgets), before the lanes load the machine, because the unit tests wait on short timeouts
- `release:prepare`: the Vite build and `dotnet publish`, staged into `.tmp/target-release` for the browser tests

Then three lanes run at the same time, each in its own process, each stopping at its first failure:

| Lane | Steps |
| --- | --- |
| `dotnet` | unit, architecture, and PostgreSQL integration tests, then the EF Core pending-model check for each context |
| `frontend` | release-mode Playwright and axe at 390 px and 1440 px against the staged release, on its own disposable database container, on four workers (two when `CI` is set). Tests that share a known account or a singleton job take a cross-worker lock (`withLock` in `src/frontend/e2e/support/fixtures.ts`) |
| `stack` | the stack-script, catalog-parity, operations-evidence, and collection-parity harness tests (`pnpm test:target-scripts`), the image build, then a clean-volume start, `verify`, the Compose restart gates (`stack.mjs restart-gates`), and stop |

Each lane writes its output to `.tmp/validate/<lane>.log`, and the gate prints a line when each lane starts and finishes. The gate fails if any lane fails. It names the failed lane and prints the last 60 lines of its log, and the full log stays in that file. At the end, the gate prints:

- each assembly's test, failure, and skip counts, and the ten slowest xUnit collections, from the reports in `.tmp/validate/test-results/`;
- a summary of every step's outcome and time.

The gate empties `.tmp/validate/` when it starts.

The restart gates drive the running stack with the documentation client, plain HTTP calls, and the `/dev/mailbox` JSON. They check that:

- rerunning `migrate` changes nothing: the signing key identifier, the credential rows, and the documentation client stay the same;
- a session, the newest refresh token, and the key identifier survive a `target-web` restart and a full stop and start;
- a `target-web` restart empties the mail preview, but a sign-in link sent before the restart still works after it;
- the per-IP access-request limit refuses, the per-email sign-in mail cap suppresses further mail, and the per-(IP, email) password failure limit refuses, as stated in [Target Identity Limits](#target-identity-limits);
- with every host client sharing one address under Compose, a magic link still signs the owner in after the password limit for that email is used up;
- after a reset, the target has new credentials, and the old session, refresh token, and access token no longer work.

The last phase resets the target volume. No root script runs the restart gates on their own; `pnpm target:validate` and the CI `target-image` job run them, and a direct `node scripts/target/stack.mjs restart-gates` run also deletes the volume.

`validate` refuses to run while any target container exists, because it wipes the target volumes.

### Narrower Checks

While iterating, run one part of the gate: `pnpm frontend:check`, `pnpm frontend:e2e`, `pnpm test:target-scripts`, or `dotnet test --solution src/backend/Grimoire.slnx`. `node scripts/target/stack.mjs validate-lane dotnet` or `validate-lane frontend` runs one lane as the gate does, after its prefix has run; like the gate, it ignores `GRIMOIRE_E2E_BASE_URL`. Running the `stack` lane on its own wipes the target volumes, as `validate` does.

## Contract Regeneration

The target has two checked-in wire contracts in `src/backend/Grimoire.Server/openapi/`: `grimoire-target.json` for the application routes, from which `src/frontend/src/api/generated/schema.ts` is generated, and `grimoire-public.json` for `/api/health` and `/api/v1`, which `/api/openapi` serves. After changing a target endpoint, regenerate them:

```bash
dotnet build src/backend/Grimoire.Server -p:UpdateOpenApiDocument=true
dotnet build src/backend/Grimoire.Server
pnpm --filter @grimoire/frontend run contract:generate
```

The first build updates both documents. The public document is embedded before generation runs, so the second build is what makes `/api/openapi` serve the new copy.
