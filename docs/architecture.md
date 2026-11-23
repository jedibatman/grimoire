# Architecture Overview

This document describes the implemented architecture and current local topology of both stacks. Behavior rules live in the main specs under [`openspec/specs/`](../openspec/specs/); each section here summarizes and links them.

## Status And Scope

Grimoire is being rewritten from Phoenix to a .NET 11 backend with a Vue 3 frontend. Until one final local cutover, two independent apps run side by side, each on its own origin with its own database:

- **Phoenix reference** on `http://localhost:4000` is the canonical local runtime and data writer. It is frozen as reference behavior.
- **Target** on `http://localhost:4100` is the noncanonical rewrite: one ASP.NET Core web process serving a Vue app, health endpoints, sign-in and account settings, an OAuth2/OIDC provider, catalog search and detail for the browser and over `/api/v1`, the administrator catalog import and operator console, and an API documentation page, plus a worker process, from the same image, that runs catalog imports and scheduled jobs. Phoenix keeps canonical ownership of every product route until cutover.

The [README status table](../README.md#status) is the one summary of each stack's scope. Grimoire is local-only: there is no hosted environment, deployment pipeline, or external user, and CI validates without deploying anything.

Principles that hold for both stacks:

- `User` is the canonical principal, and authorization stays inside the app.
- The collection domain stays generic enough for other trading-card games while Magic: The Gathering comes first.
- Public APIs are versioned and described by a generated OpenAPI document.
- Code, Docker, CI, and docs change together.

Sections under `## Shared` cover both stacks. Sections under `## Phoenix Reference` cover only Phoenix, and sections under `## Target` cover only the target.

## Shared

### System Boundaries

```mermaid
flowchart LR
  Browser["Browser"]
  ApiClient["API Client"]
  ExternalIdP["External OIDC Provider"]
  App["Phoenix reference<br/>localhost:4000"]
  Db[("Phoenix Postgres<br/>postgres-data volume")]
  Target["Target ASP.NET Core + Vue<br/>localhost:4100"]
  TargetDb[("Target Postgres<br/>grimoire-target-pgdata")]

  Browser --> App
  Browser --> Target
  ApiClient --> App
  ApiClient --> Target
  App --> Db
  App <-->|OIDC client flow| ExternalIdP
  Target --> TargetDb
  Target -.->|optional, explicit, read-only identity inspection| Db
```

- Phoenix hosts the browser UI, the REST API (`/api/v1`), and the first-party OIDC provider. Its database stores users, collection records, catalog data, decks, and identity links.
- External identity providers are inputs to Phoenix, not the source of truth for authorization.
- The target never calls Phoenix. It does not proxy Phoenix routes or accept Phoenix cookies or Boruta tokens. Its `/api/v1` catalog reads accept only the access tokens it issues itself.
- The target writes only to its own database, which also holds the catalog it imports and reads. Its worker fetches catalog data from Scryfall, as Phoenix does. Its one link to Phoenix data is the optional read-only `ConnectionStrings:LegacyIdentityInspection` connection of the one-shot `inspect-legacy-identity` mode, which reads identity tables only.

### Repository Layout

- Phoenix: application code in `src/lib`, configuration in `src/config`, tests in `src/test`, assets in `src/assets`, and seeds, migrations, catalog seeds, and static output in `src/priv`. The Phoenix Playwright suite is in `e2e/`.
- Target: the ASP.NET Core server in `src/backend`, its .NET tests in `tests/`, the Vue app and its Playwright suite in `src/frontend`, and the stack script, database init, catalog parity harness (`scripts/target/catalog-parity`), and operations evidence harness (`scripts/target/operations-evidence`) in `scripts/target`.
- Repository tooling: the OpenSpec governance and documentation checkers in `scripts/`, OpenSpec specs and changes in `openspec/`, and current documentation in `docs/`.

### Delivery Gates

GitHub Actions runs `.github/workflows/ci.yml` on pushes to `main` and on pull requests. No job deploys anything.

| Job | Stack | Checks |
| --- | --- | --- |
| `static-checks` | Phoenix | Formatting, compilation with warnings as errors, Credo, and `mix docs` |
| `test` | Phoenix | The test suite against a PostgreSQL service |
| `docker-integration` | Phoenix | Builds the web image, starts the Compose stack, runs the Playwright suite, and checks the Keycloak discovery document |
| `target-backend` | Target | .NET format, Release build with the OpenAPI drift gate, unit, architecture, and PostgreSQL integration tests, and the EF Core pending-model check |
| `target-frontend` | Target | `pnpm frontend:check` (contract drift, lint, import boundaries, strict types, unit and component tests, build, and gzip budgets of 250 KiB for the initial load, 150 KiB for the lazy catalog routes, and 60 KiB each for the lazy account and admin routes) and the stack-script, catalog-parity, and operations-evidence harness tests |
| `target-browser` | Target | Release-mode Playwright at 390 px and 1440 px with keyboard and axe checks, against absent, incompatible, not-ready, and available catalogs, each set up in its own target database |
| `target-image` | Target | Builds `Dockerfile.target`, starts the Compose stack, and runs `verify` and the restart gates |
| `openspec-governance` | Shared | OpenSpec governance tests and checks, and the documentation checker's tests and checks |

The local gates are `mix precommit` for Phoenix and `pnpm target:validate` for the target; the development guides describe both.

## Phoenix Reference

### Phoenix Runtime

One Phoenix application, with no separate frontend service or identity server, is responsible for:

- the LiveView browser UI
- the JSON REST API
- magic-link sign-in and external OIDC relying-party callbacks
- the first-party OAuth2/OIDC provider endpoints
- background jobs, which Oban runs inside the same application

Phoenix uses one PostgreSQL database and no umbrella split. `/users/log-in` is the browser access page; `/users/register` only redirects there. Keeping one deployable unit keeps authentication and authorization congruent.

### Phoenix Data Model

- `users` holds the canonical account, the `is_admin` flag, the persisted `product_tier` (free or premium) that derives capabilities such as analytics access, and `preferred_locale` (`en-US` or `en-GB`). The older `analytics_access` boolean column is still stored but superseded: the tier backfilled from it, and the `User` schema now maps a virtual `analytics_access` field derived from the tier instead of the column. `users_tokens` holds browser-session and email tokens.
- `external_identities` holds issuer and subject links plus the claims needed for auditing and account recovery.
- `catalog_oracle_cards` holds MTG card concepts keyed by Scryfall `oracle_id`; `catalog_prints` holds printings keyed by Scryfall print ID, with the full print payload and normalized price and finish-availability columns; `catalog_sets` holds set metadata and parent links.
- `catalog_imports` and `catalog_pricing_refreshes` hold catalog-import and pricing-refresh audit rows linked to their Oban jobs; `catalog_refresh_signal_evaluations` holds smart-signal decisions.
- `cards` holds one owned physical copy per row, including finish and condition, optionally linked to `catalog_prints` through `catalog_print_id`.
- `collection_value_snapshots` and `collection_value_snapshot_positions` hold per-user daily collection value and the bounded per-position history behind analytics.
- `decks`, `deck_entries`, and `deck_commanders` hold owned decks, their section-scoped entries, and command-zone cards.
- `mtg_rulesets`, `mtg_rule_entries`, `mtg_banlist_snapshots`, and `mtg_banlist_entries` hold rules and banlist provenance, digests, and structure, never verbatim rule text ([decision record 0002](decisions/0002-rules-provenance-without-verbatim-text.md)).
- `product_events` holds product-usage events.
- Oban's job table and Boruta's provider tables (clients, scopes, tokens) live in the same database.

### Phoenix Capabilities

Every product route below goes through the `:browser` pipeline and the `:require_authenticated_user` plug, inside `live_session :require_authenticated_user`, unless stated otherwise. None has a matching `/api/v1` endpoint beyond those in [Phoenix API Surfaces](#phoenix-api-surfaces). Commands are in [Phoenix Development](development/phoenix-development.md), and operator controls in [Phoenix Operations](operations/phoenix-operations.md).

- **Catalog** (`/catalog/mtg/cards`, `/catalog/mtg/cards/:id`, `/catalog/mtg/prints/:id`). A local PostgreSQL catalog built from Scryfall's full `default_cards` dataset and `/sets`, loaded from a committed seed or a snapshot import. Search is concept-first and browse-first with print-aware filters; detail pages show Oracle concepts and print families; a committed symbology seed renders mana symbols locally. Imports skip malformed rows and record skipped counts and warning summaries on the import row instead of aborting. Scryfall bulk downloads use `Req` with explicit `User-Agent` and `Accept` headers. Scryfall is the current source by decision ([decision record 0001](decisions/0001-scryfall-current-catalog-source.md)). Spec: [`catalog-management`](../openspec/specs/catalog-management/spec.md), especially [Full Default-Cards Dataset Selection](../openspec/specs/catalog-management/spec.md#requirement-full-default-cards-dataset-selection) and [Reproducible Local Catalog Seed](../openspec/specs/catalog-management/spec.md#requirement-reproducible-local-catalog-seed).
- **Collection** (`/cards`, `/cards/new`, `/cards/:id`, `/cards/:id/edit`). One stored row per physical copy, shown as grouped summaries. MTG entries reference a catalog print and are added through the full collection form after confirming the print. Valuation is finish-aware and condition-aware, and value surfaces report pricing as fresh, stale, or missing from the latest pricing audit row. Spec: [`collection-management`](../openspec/specs/collection-management/spec.md), especially [Finish-Aware And Condition-Aware Valuation](../openspec/specs/collection-management/spec.md#requirement-finish-aware-and-condition-aware-valuation).
- **Decks and import** (`/decks`, `/decks/new`, `/decks/:id`, `/decks/:id/edit`). Owner-scoped decks with Commander construction and banlist readiness. The deck page is a visual canvas: command-zone cards have their own slot, and mainboard stacks group by role, card type, mana value, color identity, or section, with lands ordered after the other named role groups. `/decks/:id` also hosts preview-first import and bulk edit from pasted text or one `.txt`, `.dec`, `.deck`, or `.list` upload, resolved against the local catalog only, with three explicit apply modes; there is no import API. Spec: [`deck-management-and-import`](../openspec/specs/deck-management-and-import/spec.md), especially [Bounded Text Decklist Grammar And Explicit Unsupported Formats](../openspec/specs/deck-management-and-import/spec.md#requirement-bounded-text-decklist-grammar-and-explicit-unsupported-formats).
- **Commander playtester** (on `/decks/:id`). A browser-only, ephemeral four-seat table: the owner's deck against three other owned Commander decks played by deterministic same-rules AI. The server is authoritative, rendered state is viewer-scoped so hidden zones show as counts, and a session starts only when every deck passes construction, catalog, banlist, and rules-capability readiness. Deck changes clear or stale-mark active sessions. Specs: [`commander-playtesting`](../openspec/specs/commander-playtesting/spec.md) and [`mtg-rules-capabilities`](../openspec/specs/mtg-rules-capabilities/spec.md), especially [Explicit Partial Conformance And Unsupported Behavior](../openspec/specs/mtg-rules-capabilities/spec.md#requirement-explicit-partial-conformance-and-unsupported-behavior).
- **Analytics** (`/analytics`). Premium-tier users see daily collection value snapshots, bounded history, movers, losers, and concentration; today's snapshot is backfilled on first entitled load. Free users are redirected to `/cards`. Spec: [`analytics-and-operations`](../openspec/specs/analytics-and-operations/spec.md), especially [Tier-Derived Analytics Entitlement](../openspec/specs/analytics-and-operations/spec.md#requirement-tier-derived-analytics-entitlement).
- **Operator console** (`/admin`, `/admin/jobs/:id`). Admin-only: the same pipeline and plug, but inside `live_session :require_admin_user`; non-admins are redirected with a flash. It groups Pricing, Card Data (including smart signals), Product Access, and Usage, with job drill-down, retry, and cancel. Catalog snapshot refresh, smart-signal evaluation, and pricing refresh run as Oban jobs on fixed cadences. Spec: [Internal-Admin Diagnostics And Recovery](../openspec/specs/analytics-and-operations/spec.md#requirement-internal-admin-diagnostics-and-recovery).
- **Account settings** (`/users/settings`). Email change and the display locale. Browser pages, API display fields, and account email resolve the locale from the saved preference, then the session preference, then `Accept-Language`, then `en-US`. At successful sign-in, a blank saved preference is filled with the resolved locale, so the browser's language seeds it. API responses add localized display fields beside raw values. Specs: [Confirmed Email And Locale Settings](../openspec/specs/identity-and-access/spec.md#requirement-confirmed-email-and-locale-settings) and [Locale-Aware Additive Presentation Fields](../openspec/specs/public-api/spec.md#requirement-locale-aware-additive-presentation-fields).

### Phoenix Identity And Access

- `User` is the canonical principal. Browser sign-in is passwordless magic links on one unified page, `/users/log-in`, which can also start sign-in with configured external OIDC providers.
- As a relying party, Phoenix uses Assent and stores external identities as unique issuer and subject pairs in `external_identities`. An unknown external identity creates a user only when the provider returns a verified email. When that email already belongs to an account, Phoenix sends a confirmation email to approve the link; email alone never links an identity. Signed-in users link and unlink providers from settings.
- As a provider, Phoenix runs Boruta in the same app: authorization code with PKCE (discovery advertises `S256` and `plain`; the verified public-client flow uses `S256`), refresh tokens, discovery, JWKS, token, revocation, introspection, authorize, and userinfo endpoints. The browser session is the authentication ceremony for `/openid/authorize` and `/oauth/authorize`, and `/api/v1` trusts the bearer access tokens it issues. Clients are registered manually; a public PKCE client for the API docs is seeded.
- Authorization is internal. API routes check bearer-token scopes (`catalog:read`, `catalog:admin`, `cards:read`, `cards:write`, plus `openid`, `profile`, and `email`); catalog import also requires `users.is_admin`. Browser routes rely on session authentication and `live_session` boundaries. Cards are owned per user, analytics needs the premium-derived `:analytics` capability, and `is_admin` is the only role; there are no organizations.
- Signing keys: each OAuth client has one persisted signing pair, generated as RSA-3,072 and never accepted below 2,048 bits, with only the public key in JWKS. A startup audit runs after the repository and before Oban, PubSub, or the endpoint, so a noncompliant key stops provider use instead of being silently repaired. There is no retained-key ring: a one-time offline rotation removes the old key from JWKS at commit. [OIDC Signing-Key Audit And Rotation](operations/phoenix-operations.md#oidc-signing-key-audit-and-rotation) has the procedure.

Spec: [`identity-and-access`](../openspec/specs/identity-and-access/spec.md).

### Phoenix API Surfaces

- `/api/health` and the generated OpenAPI document at `/api/openapi` (in the `:api` pipeline) and Swagger UI at `/api/docs` (in `:browser`) need no bearer token.
- `/api/v1` covers catalog search and detail (`/api/v1/catalog/mtg/...`) and collection cards (`/api/v1/cards`), in the `:api` and `:api_access_token` pipelines, with `RequireOauthScopes` plugs in each controller. `POST /api/v1/admin/catalog/mtg/import` queues a seed or snapshot import for `catalog:admin` tokens held by admins.
- The OIDC provider endpoints are `/.well-known/openid-configuration`, `/openid/authorize`, `/openid/userinfo`, `/openid/jwks`, `/oauth/authorize`, `/oauth/token`, `/oauth/revoke`, and `/oauth/introspect`.
- Successful resources use a `data` envelope, validation and authorization failures use `errors`, and OAuth2/OIDC responses follow their protocols. Raw dates and prices stay unchanged, with localized display fields added beside them.

The generated `/api/openapi` document is the wire authority; this list is not exhaustive. Spec: [`public-api`](../openspec/specs/public-api/spec.md).

### Phoenix Local Topology

- `docker-compose.yml` starts `db`, a one-shot `app-init`, `web`, and the Keycloak sidecar `oidc` by default. `app-init` prepares the Mix environment, builds assets, and runs `mix ecto.setup` before `web` starts, so it migrates and seeds the database it points at.
- The `catalog` profile adds the one-shot `catalog-bootstrap` and `catalog-sync` services; the `e2e` profile adds `catalog-bootstrap` and the Playwright container.
- PostgreSQL data lives in the Compose volume `postgres-data`. Compose publishes the web, database, and Keycloak ports on every host interface with local default credentials. A native `mix phx.server` binds to `127.0.0.1` by default.
- The Scryfall bulk-download cache is mounted into the containers at `/catalog-cache` and shared with native commands. It is not authoritative and is refilled on demand from Scryfall's current bulk file.

[Phoenix Development](development/phoenix-development.md) has the commands, and [Local Security Boundary](operations/phoenix-operations.md#local-security-boundary) the exposure details.

## Target

### Target Platform Shape

The target is a single ASP.NET Core host, `src/backend/Grimoire.Server`. One image runs it in eight modes, chosen by the first argument: `web` (the default), `migrate`, `worker`, `inspect-legacy-identity`, `promote-admin`, `catalog-bootstrap`, `catalog-sync`, and `jobs`. `worker` runs queued and scheduled jobs as the web role, serves no HTTP, and never affects web readiness ([Target Operations And Jobs](#target-operations-and-jobs)). The last three are one-shot operator commands behind the target-database guard, as the web role: `catalog-bootstrap` imports the committed seed bundle inline, `catalog-sync` queues a snapshot refresh, and `jobs` lists, retries, and cancels jobs or runs a schedule now; neither of the last two runs a job itself. The host-only `catalog-seed-refresh` command regenerates a seed bundle under `dotnet run` and uses no database. The archived [`bootstrap-dotnet-platform`](../openspec/changes/archive/2026-11-13-bootstrap-dotnet-platform/) change records how the platform was built.

- The backend is a feature-first modular monolith in one project ([decision record 0004](decisions/0004-dotnet-feature-first-modular-monolith.md)). Each feature implements `IFeatureModule` (`AddServices`, `MapEndpoints`) once, keeps its code under its own `Internal` namespace, and is discovered by the composition root in a fixed order. There are three features. Accounts owns target identity ([Target Identity](#target-identity)), and other code sees only `Features/Accounts/Contracts`, such as its authorization policy names. Operations owns durable jobs: the job table, the Quartz.NET job store, and the worker, and contains no catalog rules; other code sees only `Features/Operations/Contracts` ([Target Operations And Jobs](#target-operations-and-jobs)). Catalog keeps its EF context, catalog shape step and manifest, state probe, and search SQL in `Internal/Persistence`, its product rules in `Internal/Rules`, the one read service both transports call in `Internal/Reading`, its read endpoints in `Internal/Http` ([Target Catalog Routes](#target-catalog-routes)), its import, pricing, and signal work in `Internal/Ingestion`, `Internal/Pricing`, `Internal/Signals`, and `Internal/Jobs` ([Target Catalog Ingestion](#target-catalog-ingestion)), and its administrator endpoints and commands in `Internal/Admin` ([Target Administrator Routes](#target-administrator-routes)). Other code sees only `Features/Catalog/Contracts`: catalog readiness, the display-locale resolver, and the `catalog-bootstrap`, `catalog-sync`, and `jobs` commands and their arguments. The host-only `catalog-seed-refresh` runs before any service container exists, so the composition root finds it through the shared `IFeatureHostCommand` contract, discovered like `IFeatureModule`, rather than naming the Catalog type.
- `Infrastructure/Persistence` and `Infrastructure/Diagnostics` hold adapters, not product rules: the platform context and migrations, and the read-only connection and identity shape inspection used by `inspect-legacy-identity`. Architecture tests in `tests/Grimoire.Server.Tests` enforce the feature and infrastructure boundaries, including references that exist only inside method bodies, such as the top-level `Program`'s async statements, and probe types prove each dependency rule fails on a real violation.
- There is no mediator, generic repository, or object mapper. A separate library appears only when a pure domain such as the rules kernel earns one.
- The Vue app in `src/frontend` ([decision record 0003](decisions/0003-vue-frontend-for-target.md)) mirrors this with `api`, `app`, `features`, and `shared` folders and lint-enforced import boundaries. Router query parameters own search, filter, and page state, and TanStack Query owns server state. Nothing stores identity material in browser storage: the only persistent entry is the Local Storage theme preference `grimoire:theme`, holding `light` or `dark`, which system mode removes.

Specs: [`modern-dotnet-platform`](../openspec/specs/modern-dotnet-platform/spec.md) and [`vue-frontend-application`](../openspec/specs/vue-frontend-application/spec.md).

### Target Persistence And Database Roles

Four EF Core contexts make data ownership explicit. All of them use the target database:

- `PlatformDbContext` uses `ConnectionStrings:Platform` and owns only the `grimoire_platform` schema in the target database: its migration history (`__ef_migrations_history`), `data_protection_keys`, `target_database_marker`, and `target_shape_versions` (one row per migrate-owned table shape, such as `catalog`, naming its manifest version).
- `AccountsDbContext`, in the Accounts feature, uses the same target-database connection and owns the `grimoire_identity` schema (its own migration history, browser sessions, one-time tokens, credentials, and the OpenIddict stores). It also maps the adopted `public.users` and `public.external_identities` tables, which it excludes from migrations.
- `CatalogDbContext`, in the Catalog feature, uses the same connection and maps the six catalog tables in `public`: `catalog_imports`, `catalog_sets`, `catalog_oracle_cards`, `catalog_prints`, `catalog_pricing_refreshes`, and `catalog_refresh_signal_evaluations`. It excludes them from EF Core migrations; the `migrate` catalog shape step installs `pg_trgm` and `fuzzystrmatch` when missing, creates the tables on a clean database, upgrades a Phoenix-shaped set on an adopted one, or verifies them against the checked-in manifest (`CatalogShape.v3.json`), then stamps the `catalog` row (a restamp keeps the row's origin). A partial or mismatched set, another relation named like an index the step would add, a standalone type named like a catalog table, or a missing extension the migration role lacks database `CREATE` to install makes `migrate` fail before any change.
- `OperationsDbContext`, in the Operations feature, uses the same connection and owns the `grimoire_operations` schema: its own migration history, the `jobs` table, and the Quartz.NET `qrtz_` tables. The catalog's `target_job_id` and `target_snapshot_job_id` audit columns reference `jobs` with `ON DELETE SET NULL`; the Phoenix `oban_job_id` and `snapshot_job_id` columns stay as historical values the target never writes.

| Role | Connection | Can Do |
| --- | --- | --- |
| `grimoire_migrator` | `ConnectionStrings:PlatformMigrations`, supplied only to `migrate` mode (the `migrate` launch profile and Compose `target-migrate`); `migrate` fails with `target_migration_connection_missing` without it | Owns the `grimoire_target` database and the `grimoire_platform` schema, and applies migrations. |
| `grimoire_web` | `ConnectionStrings:Platform` | Holds exactly the privileges the grant step below gives it. `worker` uses it too, and `promote-admin` uses it to grant administrator status. |

In Compose, `scripts/target/postgres-init/10-target-roles.sh` creates the two target roles, the database, and the schema once, on an empty volume, and revokes `PUBLIC` access. It grants no table privileges.

`migrate` requires `Target:Platform:WebRole`. Without it, `migrate` fails before any step with `target_migration_web_role_missing`; a missing migration connection is still reported first, as `target_migration_connection_missing`. The grant step runs after the migrations, the adopted identity shape, credential provisioning, and client reconciliation ([Target Identity Provider](#target-identity-provider)), in one transaction on the migration lock connection. It first revokes everything the web role holds in `grimoire_platform`, `grimoire_identity`, and the `public` schema's adopted `users` and `external_identities` tables, then grants:

- usage on all three schemas;
- DML on every platform table and sequence, except that the platform migration history and the target-database marker stay read-only and `data_protection_keys` gets only `SELECT, INSERT`;
- `SELECT, INSERT, UPDATE` on `users` and `SELECT, INSERT, UPDATE, DELETE` on `external_identities`;
- DML on the browser-session, one-time-token, and OpenIddict authorization and token tables, and `USAGE` on any sequence they use;
- `SELECT` only on credentials, the OpenIddict application and scope tables, and the identity migration history.

The fact check then runs in the same transaction and checks both directions. Every required privilege must be present. The role must not be a superuser, bypass row-level security, or be a member of the migrator role. It must not create or own objects in the three schemas, write either migration history, the marker, credentials, or the client and scope store, update or delete Data Protection keys, or delete users. On those read-only tables, a column-level `INSERT`, `UPDATE`, or `REFERENCES` grant counts as a write, and so does a table-level `TRIGGER` or `REFERENCES` grant. It must not truncate, reference, or add a trigger to the browser-session, one-time-token, or OpenIddict authorization and token tables, because `migrate` writes the last two when it rotates a client secret. It must hold no privilege on any other `public` table. The check reads effective privileges, so a grant that reaches the role through `PUBLIC` or a role it belongs to counts the same as a direct one. Any violation rolls the whole grant back, and reruns converge on the same privileges.

The catalog shape step and the Operations step add their own grants and facts to the same transaction. The web role gets `SELECT, INSERT, UPDATE, DELETE` on the six catalog tables and `TEMPORARY` on the database for import staging; and usage on `grimoire_operations`, DML on its job and Quartz tables, the job id sequence, and `SELECT` on its migration history. It must not truncate, reference, or add a trigger to any of those tables, create objects in `grimoire_operations`, hold `CREATE` on the database, or be a member of any role.

Spec: [Explicit Legacy and Platform Persistence Ownership](../openspec/specs/modern-dotnet-platform/spec.md#requirement-explicit-legacy-and-platform-persistence-ownership).

### Target Health And Catalog State

`/health/live` reports liveness only. `/health/ready` reports the target database and migrations, and also carries the catalog state (`absent`, `incompatible`, `not_ready`, or `available`), which never makes readiness fail. `/api/health` is the public lightweight check: anonymous, always `{"status":"ok","service":"grimoire"}`, and described in the public OpenAPI document. The catalog state comes from the target database alone: `absent` when no `catalog` shape row exists, `incompatible` when the row names another manifest version (or the catalog cannot be read), `not_ready` until a completed import with sets is recorded, which is the state of a clean target until `catalog-bootstrap` or a snapshot import completes, and `available` otherwise. The worker's state never changes web readiness or the reported catalog state.

[Target Operations](operations/target-operations.md#health-endpoints) has the reason codes and the catalog states and their remedies. Spec: [Separate Liveness, Readiness, and Catalog Compatibility](../openspec/specs/delivery-and-operability/spec.md#requirement-separate-liveness-readiness-and-catalog-compatibility).

### Target Diagnostics

The target writes single-line JSON logs with fixed event IDs and redacts secrets and catalog rows. Failure responses outside `/api/v1` are RFC 9457 Problem Details whose `traceId` matches the log, except the OAuth and OpenID Connect protocol errors and the local authorization error page; `/api/v1` failures use the `errors` envelope instead. Every `/api/v1/**` and `/api/health` response carries the same identifier in an `X-Trace-Id` header. [Target Operations](operations/target-operations.md#diagnostics) has the event table and redaction rules. Spec: [Structured Redacted Local Diagnostics](../openspec/specs/delivery-and-operability/spec.md#requirement-structured-redacted-local-diagnostics).

### Target API And OpenAPI Drift Gate

- ASP.NET Core generates two deterministic OpenAPI 3.1 documents, and no endpoint appears in both:
  - the application document, `src/backend/Grimoire.Server/openapi/grimoire-target.json`, covering `/app-api/**`, the `/auth` form posts, `/health/live`, and `/health/ready`;
  - the public document, `src/backend/Grimoire.Server/openapi/grimoire-public.json`, covering `/api/health` and the `/api/v1` operations the target implements, with an OAuth2 authorization-code scheme and the seven public scopes.
- Every build writes both to `obj/openapi` and fails when either differs byte-for-byte from its checked-in copy. Generation runs in the Production environment, so Development-only routes such as `/dev/mailbox` never appear.
- `/api/openapi` serves the checked-in public document, embedded in the assembly at build time; nothing is generated at runtime.
- The frontend generates `src/frontend/src/api/generated/schema.ts` from the application document with `openapi-typescript`, and `contract:check` fails on drift. Components reach the API only through an app-owned `openapi-fetch` adapter.
- Both documents are separate from the Phoenix OpenAPI contract, and the public one describes only what the target implements.

[Contract Regeneration](development/target-development.md#contract-regeneration) has the regeneration commands. Spec: [Target-Owned OpenAPI and Failure Contract](../openspec/specs/modern-dotnet-platform/spec.md#requirement-target-owned-openapi-and-failure-contract).

### Target Catalog Routes

The Catalog feature serves one read service through two transports. Both return the same representations for the same request and locale, and both read the catalog tables in the target database ([Target Persistence And Database Roles](#target-persistence-and-database-roles)).

| Routes | Pipeline And Authentication Boundary | Failures |
| --- | --- | --- |
| `GET /api/v1/catalog/mtg/cards`, `/cards/{id}`, `/cards/{id}/prints`, `/prints/{id}` | A bearer access token through the `ApiScope:catalog:read` policy; the session cookie authenticates nothing here. Literal routes, so they outrank the `/api/v1/{**path}` `404` fallback. In the public document. | The `errors` envelope: `401` and `403` from the bearer policy ([Target Identity Provider](#target-identity-provider)), `400` for a malformed identifier or overlong search text, `404` for an unknown card or print, and `503` while the catalog is unavailable. |
| `GET /app-api/catalog/mtg/cards`, `/cards/{id}`, `/cards/{id}/prints`, `/prints/{id}`, `/filter-options` | A browser session through the `AuthenticatedUser` policy; a bearer token authenticates nothing here. In the application document. | Problem Details: `401` `unauthenticated`, `400` `validation`, `404` `urn:grimoire:problem:catalog-card-not-found` or `urn:grimoire:problem:catalog-print-not-found`, and `503` `urn:grimoire:problem:catalog-unavailable` with `catalogState` and `catalogReason` members. While the identity gate is closed, the policy challenge answers `503` `urn:grimoire:problem:identity-unavailable` instead of `401`. |

- **Order of checks.** Both transports check the session or scope first, then catalog readiness, then the search text or identifier, so an anonymous caller or a token without `catalog:read` never learns the catalog state.
- **Catalog unavailable.** While the state is `absent`, `incompatible`, or `not_ready`, every catalog route answers `503`. On `/api/v1` the body is `{"errors":{"detail":"The MTG catalog is unavailable. Run the target migrate step, then the target catalog bootstrap."}}`. A privilege lost after readiness passed gives the same outcome, never a `500`. [Catalog States](operations/target-operations.md#catalog-states) has the remedies.
- **Input.** Identifiers must be the 36-character hyphenated UUID form, and search text may be at most 200 Unicode code points after trimming. Any `page` other than digits from 1 to 2,147,483,647 selects page 1, and plain repeated filter keys such as `sets=a&sets=b` bind like the bracket form `sets[]=a&sets[]=b`. The generated documents have the full parameter and response contract.
- **Browser app.** The SPA serves `/catalog/mtg/cards`, `/catalog/mtg/cards/:id`, and `/catalog/mtg/prints/:id` in the lazy catalog route group, keeping search, filters, and page in the URL; `/catalog` redirects to the list. Each route sends an anonymous visitor to sign-in.
- **Images.** Card images are optional remote Scryfall links that never gate a read, and the shell's CSP admits only `cards.scryfall.io` and `svgs.scryfall.io` for them.

Specs: [`public-api`](../openspec/specs/public-api/spec.md) and [`catalog-management`](../openspec/specs/catalog-management/spec.md), synced from the archived [`migrate-catalog-read-api`](../openspec/changes/archive/2026-11-18-migrate-catalog-read-api/) change.

### Target Catalog Ingestion

The Catalog feature ports Phoenix's catalog import, pricing refresh, and refresh signals onto the target's own tables, keeping Phoenix's selection, normalization, provenance, skip rules, and audit lifecycle. Design Decision 10 of the active [`migrate-catalog-ingestion-operations`](../openspec/changes/migrate-catalog-ingestion-operations/design.md) change lists the deliberate differences, such as the catalog write lock and confined server-local paths.

- **Sources.** A `seed` import reads the committed bundle through `Catalog:SeedDirectory`: `src/priv/catalog/mtg` on the host, or the image's copy at `/app/catalog-seed/mtg`. A `snapshot` import downloads Scryfall's `default_cards` bulk file and `/sets` into `Catalog:CacheDirectory`, reusing a cached file, or reads a server-local card file and optional sets file. A server-local path must canonicalize to a regular file inside `Catalog:ImportDirectory` (`/imports` under Compose); with that setting unset, every server-local path is refused.
- **Who runs it.** `catalog-bootstrap` runs the seed import inline and writes no job row. Every other import, from `catalog-sync`, either administrator import route, the console's seed refresh, or the weekly schedule, is a `catalog.refresh` job that the worker runs ([Target Operations And Jobs](#target-operations-and-jobs)).
- **One pass, one swap.** The import streams the card file once, outside any transaction, into a session staging table, so memory stays bounded by small per-print records rather than payloads. One finalize transaction then replaces the sets, Oracle cards, and prints and completes the audit and the job. Any stream or finalize failure rolls the swap back and marks the audit `failed`, so readers keep the previous catalog.
- **Catalog write lock.** Imports, `catalog-bootstrap`, and pricing share one PostgreSQL advisory lock, so only one of them writes the catalog at a time. A job waits within its attempt timeout; `catalog-bootstrap` waits up to 15 minutes, then exits `1`.
- **Pricing and signals.** The daily pricing refresh updates the price and finish columns of existing prints in chunks and records a `catalog_pricing_refreshes` audit; while the catalog is `not_ready` it records a `failed` audit. While catalog state is `absent` or `incompatible`, pricing and the signal evaluation refuse with event `1563` and write no row. The daily signal evaluation compares Scryfall's bulk metadata and released sets with the latest completed snapshot, records a `catalog_refresh_signal_evaluations` decision (`queue`, `reuse`, `skip`, or `failed`), and on `queue` enqueues a snapshot refresh in the same transaction.
- **Freshness.** Snapshot freshness (seven days) and pricing freshness (24 hours) are computed from the audit rows when the console loads.

Specs: "Target Catalog Ingestion" and "Target Seed Bootstrap And Symbology Refresh" in the change's [`catalog-management` delta](../openspec/changes/migrate-catalog-ingestion-operations/specs/catalog-management/spec.md), and "Target Pricing And Refresh Signal Execution" in its [`analytics-and-operations` delta](../openspec/changes/migrate-catalog-ingestion-operations/specs/analytics-and-operations/spec.md).

### Target Operations And Jobs

The Operations feature owns durable execution: the `grimoire_operations.jobs` table, which is the job an operator sees, and a Quartz.NET 4.7 store in the same schema. Other features use only its contracts: `IJobEnqueuer`, `IJobHandler<TArgs>`, `IJobReader`, `IJobRecovery`, and `IJobScheduleRunner`. Design Decisions 2, 5, and 6 of the change have the rationale and the full rules.

| Kind | Queue | Partition (`unique_key`) | Enqueued By |
| --- | --- | --- | --- |
| `catalog.refresh` | `catalog_refresh` | The source kind | `catalog-sync`, the administrator import routes, the weekly snapshot, and a `queue` signal decision |
| `catalog.pricing_refresh` | `pricing_refresh` | The server-local file path, or the empty string for remote work | The console and the daily pricing schedule |
| `catalog.signal` | `catalog_signal` | `global` | The daily signal schedule |
| `operations.prune` | `operations` | `global` | The daily prune schedule |

- **Atomic enqueue.** An enqueue runs on the caller's transaction, so the business change, the job row, and its first Quartz trigger commit or roll back together. While a job in the same partition is incomplete (`available`, `scheduled`, `executing`, or `retryable`), an enqueue returns that job, with its arguments unchanged, instead of adding one.
- **Quartz layout.** A clustered PostgreSQL job store with scheduler name `grimoire`, eight threads, and `SchemaProvisioning = Validate`, so the web role never changes the schema. Each queue has one durable runner job in group `queues` that runs one job at a time. Each attempt is a one-shot trigger `job-{id}-{attempt}` in group `jobs`. Each schedule is a UTC cron trigger `schedule-{name}` in group `schedules` that fires a separate enqueue job, so a long import never delays a schedule.
- **Roles.** Web and the one-shot commands hold an unstarted scheduler, used only to store triggers inside their own transactions, so they never run a job. The worker waits for the readiness gate, registers the schedules, and starts the scheduler, retrying a transient database error at start with bounded backoff (event `1619`). Exactly one worker is supported locally.
- **Attempts.** A fire claims the job only at the attempt its trigger expects, so a duplicate or stale fire exits quietly. Each attempt is cancelled after one hour. A failure records an error, bounded to 2,000 characters, and retries after `15 + 2^attempt` seconds plus up to 10% jitter; the fifth failure discards the job. Malformed arguments cancel it.
- **Recovery.** A graceful stop (a 25-second host shutdown inside Compose's 30-second grace) interrupts the running attempt without writing, and Quartz fires it again on the next start. A reconciler in the worker runs at start and every minute: it recreates a lost trigger, rescues an `executing` attempt whose Quartz fired entry is gone or belongs to a scheduler that stopped checking in, after a five-minute grace, and removes a trigger in Quartz's `ERROR` state. Either path records `worker stopped during attempt N`, which uses up an attempt.
- **Retention.** The daily prune deletes `completed`, `cancelled`, and `discarded` jobs whose final timestamp is more than seven days old. The audit rows stay, with their job link set null.
- **Operator recovery.** Retry (of a `retryable` or `discarded` job) and cancel (of an `available` or `scheduled` job) apply only to `catalog.refresh` and `catalog.pricing_refresh`. They lock the job row before touching Quartz, re-check eligibility, and log the actor. The console and the `jobs` command share them ([Job And Import Recovery](operations/target-operations.md#job-and-import-recovery)).

Every schedule runs in UTC with Quartz's `DoNothing` misfire instruction, so a worker that is down at the due time creates no missed occurrence; the next one fires normally.

| Schedule | Cron | Enqueues |
| --- | --- | --- |
| `weekly-snapshot` | `0 0 0 ? * SUN` (Sunday 00:00) | `catalog.refresh`, source `snapshot`, unforced |
| `daily-pricing` | `0 0 0 * * ?` (00:00) | `catalog.pricing_refresh`, unforced |
| `daily-signal` | `0 0 0 * * ?` (00:00) | `catalog.signal` |
| `daily-prune` | `0 30 0 * * ?` (00:30) | `operations.prune` |

Specs: "Target Durable Job Record And Execution" and "Target Job Recovery, Schedules, And Retention" in the change's [`analytics-and-operations` delta](../openspec/changes/migrate-catalog-ingestion-operations/specs/analytics-and-operations/spec.md), and "Operations Feature Owns Durable Execution" in its [`modern-dotnet-platform` delta](../openspec/changes/migrate-catalog-ingestion-operations/specs/modern-dotnet-platform/spec.md).

### Target Administrator Routes

`promote-admin` grants administrator status, which lives on the stored user ([Target Identity Administration](operations/target-operations.md#target-identity-administration)). Every administrator route checks it through the `InternalAdministrator` policy, which reads the user row on each request, so a demoted administrator is refused at once. Both transports call the same operations, so validation, partitions, and the job summary agree. Design Decision 11 of the change has the full contract, and the generated documents have the wire shapes.

| Routes | Pipeline And Authentication Boundary | Failures |
| --- | --- | --- |
| `POST /api/v1/admin/catalog/mtg/import` | A bearer access token through the `ApiScope:catalog:admin` policy, then `InternalAdministrator` on the token's user; the session cookie authenticates nothing here. A literal route, so it outranks the `/api/v1/{**path}` fallback. JSON only, at most 16 KiB, snake_case. In the public document. `202` returns the job summary under `data`, including when an incomplete job already holds the partition. | The `errors` envelope: `401`, then the scope `403` before the administrator `403` ([Target Identity Provider](#target-identity-provider)); `400` for malformed JSON, `413` for a body over 16 KiB, `415` for a non-JSON `Content-Type`, and `422` field errors, with an unsupported source under `source_kind`. |
| `POST /app-api/admin/operations/console`, `GET /app-api/admin/operations/jobs/{id}`, `POST /app-api/admin/catalog/mtg/import`, `POST /app-api/admin/catalog/mtg/pricing-refresh`, `POST /app-api/admin/operations/jobs/{id}/retry`, `POST /app-api/admin/operations/jobs/{id}/cancel` | A browser session through `InternalAdministrator` on the session user; a bearer token authenticates nothing here. One route group behind the identity gate and the request protection of [Target Identity](#target-identity): unsafe methods need `X-Grimoire-Expected-User`, then the antiforgery token. The import body is at most 16 KiB; members are camelCase. In the application document. | Problem Details: `401` `unauthenticated`, `403` `forbidden`, `409` `principal-changed`, `400` `antiforgery`, `400` `validation` (keys `sourceKind`, `fromFile`, `setsFromFile`), `413` `payload-too-large`, `409` `catalog-not-ready` (pricing), `409` `job-ineligible` with the current summary in `job`, and `404` `job-not-found` for a missing id or any job other than `catalog.refresh` or `catalog.pricing_refresh`. While the identity gate is closed they get `503` `identity-unavailable`. |

- **Console.** `POST /app-api/admin/operations/console` first runs the best-effort stale scan, which discards catalog and pricing jobs that have been `executing` for more than two hours, then returns refresh health per domain, the card-data section (snapshot freshness, recent jobs, the snapshot, seed, and local-import controls, and smart-signal evidence), and the pricing section. Each section degrades on its own. Product access and usage are absent until the `migrate-analytics` change adds them.
- **Server-local paths.** `from_file` and `sets_from_file` (`fromFile` and `setsFromFile` in the browser) follow the confinement rule in [Target Catalog Ingestion](#target-catalog-ingestion), and only a `snapshot` may name one.
- **Session flag.** `GET /app-api/account/session` always carries `isAdministrator`. The SPA uses it only to route; the server authorizes every call.
- **Browser app.** The lazy `admin` route group serves `/admin`, the operator console, and `/admin/jobs/:id`, one refresh job with its audit outcome. Both need a session and administrator status, and the header shows an **Admin** link only to administrators. An anonymous visitor goes to sign-in with the return path kept. A signed-in non-administrator, or anyone whose admin call gets a `403`, lands on `/` with "You do not have access to that page." Retry and cancel ask for confirmation first, and a missing or non-catalog job shows an in-place not-found state.

Specs: "Target Administrator Catalog Import" in the change's [`public-api` delta](../openspec/changes/migrate-catalog-ingestion-operations/specs/public-api/spec.md), "Target Operator Console And Recovery" in its [`analytics-and-operations` delta](../openspec/changes/migrate-catalog-ingestion-operations/specs/analytics-and-operations/spec.md), and "Administrator Operations Console Experience" in its [`vue-frontend-application` delta](../openspec/changes/migrate-catalog-ingestion-operations/specs/vue-frontend-application/spec.md).

### Target API Documentation

| Route | Pipeline And Authentication Boundary |
| --- | --- |
| `GET /api/health` | Anonymous. Always `200` `{"status":"ok","service":"grimoire"}`, with `X-Trace-Id`. |
| `GET /api/openapi` | Anonymous. The checked-in public document, sent `no-cache`. |
| `GET /api/docs` | Anonymous. Redirects to `/api/docs/index.html`, the pinned Swagger UI page. |
| `GET /api/docs/<file>` | Anonymous. Serves an exact allowlist of Swagger UI files: `index.html`, `index.js`, `index.css`, `swagger-ui.css`, `swagger-ui-bundle.js`, `swagger-ui-standalone-preset.js`, `oauth2-redirect.js`, `favicon-16x16.png`, and `favicon-32x32.png`. Every other `/api/docs/**` path, including Swagger UI's own unguarded `oauth2-redirect.html`, is a Problem Details `404`. |
| `GET /api/docs/oauth2-redirect` | Anonymous. The documentation client's registered callback, a target-owned page. |
| `GET /api/docs/oauth2-redirect-guard.js` | Anonymous. The callback's guard script. |

`/api/openapi` and the `/api/docs` routes are excluded from both OpenAPI documents (`/api/health` is in the public document), and the `/api/docs` routes also answer `HEAD`. The bootstrap probe `/app-api/bootstrap/catalog/cards` is gone; browser code uses `/app-api/catalog/mtg/**`. Any other `/api` path outside `/api/v1` gets a Problem Details `404`, never the Vue shell.

- **Authorization.** The page reads `/api/openapi` and authorizes through the registered documentation client, `11111111-1111-1111-1111-111111111111`, with the authorization-code grant, S256 PKCE, and no secret. Its callback is `{Identity:Issuer}/api/docs/oauth2-redirect`. It does not persist authorization and turns off deep linking, so no token reaches browser storage or the URL.
- **Callback guard.** The callback page first loads the guard script, which loads Swagger UI's `oauth2-redirect.js` only when a same-origin opener is waiting for a Swagger UI authorization. Opened any other way, the page shows a static instruction to return to the documentation page and posts nothing.
- **Sign in first.** Authorizing needs a target browser session. A mailed sign-in link opens in another tab and cannot finish the page's popup flow, so the page tells the reader to sign in on the target first, links to `/users/log-in`, and only then to choose **Authorize**.
- **Development server.** Vite proxies `/api/` to the backend, so the page loads and reads on the Vite origin. Authorizing needs the issuer origin, because the callback resolves against `Identity:Issuer` ([API Documentation In Development](development/target-development.md#api-documentation-in-development)).
- **Headers.** Every documentation response sends `Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'`, `Referrer-Policy: no-referrer`, `Cache-Control: no-cache`, and `nosniff`. None sends `Cross-Origin-Opener-Policy`, which would cut the popup off from its opener.

Spec: [`public-api`](../openspec/specs/public-api/spec.md), "Target Interactive API Documentation", synced from the archived [`migrate-catalog-read-api`](../openspec/changes/archive/2026-11-18-migrate-catalog-read-api/) change.

### Target SPA Hosting

- The Vite build uses base `/app-assets/`. `src/frontend/scripts/release.mjs` puts `index.html` at the web root and every other file under `/app-assets/`, with content-hashed bundles under `/app-assets/assets/`.
- Requests are matched in this order: static files, health endpoints (including `/api/health`), `/api/openapi` and `/api/docs`, feature endpoints, `404` fallbacks for unknown paths under `/app-api`, `/auth`, `/health`, `/oauth`, `/openid`, `/.well-known`, `/api/v1` (in the `errors` envelope), and every other `/api` path, then the SPA fallback. A direct refresh of a client route gets the shell, while a missing API, documentation, or protocol route gets a `404` body, never the shell.
- Vite's content-hashed files directly under `/app-assets/assets/` are served `public, max-age=31536000, immutable`. Every other static file is served `no-cache`.
- Every shell response sends `Content-Security-Policy: frame-ancestors 'none'; img-src 'self' data: https://cards.scryfall.io https://svgs.scryfall.io` and `Referrer-Policy: no-referrer`. A shell response for one of the three link-token paths (`/users/log-in/<token>`, `/users/settings/confirm-email/<token>`, and `/users/external-identities/confirm/<token>`) is `no-store`, and every other shell response is `no-cache`. `/users/log-in/confirm` is not a token path. Shell and token-path matching ignore case, and a path counts as a token path when either its raw or its percent-decoded form names one.
- A missing file under `/app-assets/` returns a `404` problem, never the HTML shell.

### Target Identity

The Accounts feature owns target identity. A user is a row in the adopted `public.users` table, and browser sessions and one-time tokens live in `grimoire_identity`. Users sign in by emailed magic link, by a configured external OpenID Connect provider, or, through a JSON compatibility endpoint only, by an existing password; [README Target Identity](../README.md#target-identity) lists what is not built. The [`identity-and-access` spec](../openspec/specs/identity-and-access/spec.md) has the rules, the archived [`establish-dotnet-identity`](../openspec/changes/archive/2026-11-17-establish-dotnet-identity/) change has the design details, and the generated OpenAPI document has the wire contract.

| Route | Purpose | Pipeline And Authentication Boundary |
| --- | --- | --- |
| `GET /app-api/account/session` | Session status, including `isAdministrator` | Anonymous; reports the session when the cookie names one. |
| `GET /app-api/account/antiforgery` | An antiforgery token bound to the current user | Anonymous. |
| `POST /app-api/account/access-requests` | Mails a magic link; `202` for a known and an unknown email alike | Anonymous, behind the `identity-access-requests` limit; antiforgery. |
| `POST /app-api/account/magic-links/consume` | Signs in with a link token | Anonymous; antiforgery. |
| `POST /app-api/account/password-sessions` | Signs in with an email and password; every credential failure is `401` `invalid-credentials` | Anonymous, behind the `identity-password-sessions` limit; antiforgery. The per-(client IP, email) failure limit and the per-email delay run inside the endpoint. |
| `DELETE /app-api/account/session` | Signs this browser out | Anonymous; antiforgery. |
| `GET /app-api/account/settings` | Email, resolved locale, and linked identities | `AuthenticatedUser`, plus a sign-in from the last 10 minutes. |
| `PUT /app-api/account/locale` | Saves `en-US` or `en-GB` | `AuthenticatedUser`, a sign-in from the last 10 minutes, the expected user, and antiforgery. |
| `POST /app-api/account/email-changes` | Mails a confirmation link to the proposed address | `AuthenticatedUser`, a sign-in from the last 10 minutes, the expected user, and antiforgery. The per-user request limit runs inside the endpoint. |
| `POST /app-api/account/email-changes/consume` | Confirms an email change | `AuthenticatedUser`, a sign-in from the last 10 minutes, and antiforgery. |
| `POST /app-api/account/password` | Replaces the password | `AuthenticatedUser`, a sign-in from the last 20 minutes, the expected user, and antiforgery. |
| `POST /app-api/account/external-approvals/preview` | Names the provider of a valid approval link; consumes nothing | Anonymous, behind the `identity-external-approval-previews` limit; antiforgery. |
| `POST /app-api/account/external-approvals/consume` | Links the approved identity and signs in as the account the link was mailed to | Anonymous; antiforgery. |
| `DELETE /app-api/account/external-identities/{id}` | Unlinks an external identity; the last sign-in method of an unconfirmed account is refused | `AuthenticatedUser`, a sign-in from the last 10 minutes, the expected user, and antiforgery. |
| `GET /dev/mailbox` | The Development mail preview: HTML, or JSON for `Accept: application/json` | Mapped only while `Identity:MailPreview:Enabled` is on, which startup allows only in Development. Anonymous, outside `/app-api`, so no session, gate, rate limit, or request protection applies; host filtering does. Excluded from the OpenAPI document; sends `no-store`, `frame-ancestors 'none'`, and `nosniff`. |

Every `/app-api/account` route is in one route group behind the identity gate and the request-protection filters, and the rate limiter and authentication run before it. "Anonymous" means anonymous to the authorization policies: the session cookie still authenticates the request, and an endpoint reads the session where it needs one. "The expected user" is the `X-Grimoire-Expected-User` check under **Request protection** below. A missing session gets `401` `unauthenticated`, and a stale one `403` `reauthentication-required`.

Upstream sign-in uses browser routes under `/auth`, outside `/app-api`. Each is anonymous to the authorization policies, and the session cookie authenticates none of them: a start or completion reads the browser session itself where it needs one. A refused start or completion never shows a Problem Details body; it redirects to `/users/log-in` or `/users/settings` with a `reason`. That is an `external-*` code, except for a link start without a recent sign-in, which redirects to sign-in with `sign-in-required` or `reauthentication-required` and returns to `/users/settings` afterward.

| Route | Pipeline And Authentication Boundary |
| --- | --- |
| `POST /auth/{slug}` | Starts sign-in. An endpoint behind the identity gate and the `identity-external-starts` rate limit; a form post with the antiforgery token in `__RequestVerificationToken`, and an optional `returnUrl`. It answers `302` to the provider, or `303` to a fixed page for every refusal, without contacting the provider. |
| `POST /auth/{slug}/link` | Starts linking for the signed-in user. The same pipeline as the sign-in start, plus a session from the last 10 minutes; it always returns to `/users/settings`. |
| `GET /auth/{slug}/callback` | The provider's redirect target, built from `Identity:Issuer`. Answered by the OpenID Connect handler inside authentication, before any endpoint runs; a failed callback logs `1415` and redirects to a fixed failure or unavailable page. While the identity gate is closed it gets the `503` `identity-unavailable` problem. |
| `GET /auth/{slug}/complete` | An endpoint behind the identity gate that takes the five-minute single-use `grimoire_external` cookie once and reconciles the identity, then redirects to the validated return path or a fixed page. |

The OpenID Connect handler answers its callback path for any method. Its sign-out paths are turned off, so `/auth/{slug}/signed-out`, `/auth/{slug}/remote-sign-out`, and any other route under `/auth` get the redacted `404` boundary fallback, and every `/auth` response sends `no-store`, `frame-ancestors 'none'`, `nosniff`, and `no-referrer`.

- **Access and links.** A new email creates an unconfirmed passwordless user, and its first sign-in confirms it. Links use the `Identity:Issuer` origin, never the request `Host`: sign-in links are `/users/log-in/<token>` and expire after 15 minutes, email-change links are `/users/settings/confirm-email/<token>` and expire after 7 days, and external-approval links are `/users/external-identities/confirm/<token>` and expire after 15 minutes. No mail adapter ships: Development has the `/dev/mailbox` preview ([Local Security Boundary](operations/target-operations.md#local-security-boundary)), and elsewhere a message is dropped with event `1406`.
- **Passwords.** The target verifies existing bcrypt (`$2a$`, `$2b$`, `$2y$`, cost 4 to 14) and ASP.NET Core V3 hashes, and rehashes a bcrypt or outdated hash to V3 after a successful sign-in. A bcrypt cost above 14, the V2 hasher format, and any other unrecognized hash count as malformed and never verify. Replacement needs a sign-in from the last 20 minutes; it revokes every session and link of the user, then signs this browser in again.
- **Settings and recency.** The settings read, the locale, email-change, and unlink endpoints, and a link start need a sign-in from the last 10 minutes, measured from the session's original authentication time; otherwise they return `403` `reauthentication-required`, or a link start redirects to reauthenticate, and change nothing. Confirming an email change needs the same signed-in user and keeps the user's sessions.
- **External identities.** Providers are configured under `Identity:ExternalProviders:<slug>`, and none is configured by default ([Configuring A Local Provider](development/target-development.md#configuring-a-local-provider)). The handler uses the authorization code flow with PKCE and discards upstream tokens. The provider's discovery issuer must equal its configured `Authority`, each `state` is accepted once and within 15 minutes of its start, and a callback whose claims exceed 16 KiB is refused. An identity is matched only by its validated issuer and subject, never by email alone, and only through the provider it was first stored under. An unknown identity with a verified email that no user owns creates a confirmed user; one whose verified email a user already owns mails that user an approval link and creates nothing; a missing or unverified email creates nothing. A link start attaches the identity to the signed-in user, and an identity another user owns is never moved.
- **Sessions.** The `grimoire_session` cookie (`HttpOnly`, `SameSite=Lax`) carries a random key, and the database stores only its digest. Each row expires 14 days after it is created. On the first authenticated request after a row is 7 days old, a new row with a new key joins the same lineage and keeps the authentication time; the old row stays valid until it expires or is revoked. Every sign-in, reauthentication included, and every logout deletes the presented session's lineage. The cookie authenticates nothing outside `/app-api/**`, and the bearer scheme authenticates nothing outside `/api/v1/**` (UserInfo validates its token as a protocol endpoint).
- **Request protection.** Unsafe requests to `/app-api` feature endpoints need the antiforgery token in `X-XSRF-TOKEN`, or they get `400` `antiforgery`. Password replacement, the locale update, the email-change request, and unlinking also need `X-Grimoire-Expected-User` naming the session user, or they get `409` `principal-changed` and change nothing; the other unsafe account endpoints are exempt. An unknown `/app-api/**` path gets the redacted `404` for every method. Account request bodies over 16 KiB get `413` `payload-too-large`.
- **Abuse controls.** Access requests, password sign-in, email-change requests, external starts, and approval previews have configurable in-memory limits that refuse with `429` `rate-limited`, with three exceptions: a capped access request still gets `202` and sends nothing, repeated password failures for one email add a delay rather than a refusal, and a refused external start redirects with `303` and `reason=external-rate-limited`. Approval mails have their own silent per-email cap, counted apart from sign-in mails: a capped one is not sent, and the browser still lands on the approval-sent page. The token endpoint's limit answers `429` with an OAuth `temporarily_unavailable` body. [Target Identity Limits](development/target-development.md#target-identity-limits) has the defaults and settings.
- **Policies.** `AuthenticatedUser` guards the browser catalog routes ([Target Catalog Routes](#target-catalog-routes)) and the account endpoints that need a session. `InternalAdministrator` guards the administrator routes ([Target Administrator Routes](#target-administrator-routes)), and `ProductCapability:analytics` is registered for a later feature. Both read administrator status and product tier from the stored user, never from a claim, and resolve the session user on `/app-api/**` and the bearer token's user on `/api/v1/**`. The seven bearer `ApiScope:<scope>` policies are in [Target Identity Provider](#target-identity-provider). Administrator status is granted by `promote-admin` ([Target Identity Administration](operations/target-operations.md#target-identity-administration)), and no command removes it.
- **Browser app.** The SPA serves `/users/log-in` (sign-in and account creation), `/users/check-email`, `/users/settings` (email, locale, and linked identities; it has no password form), and `/users/external-identities/confirm`. Sign-in offers each configured provider, except while reauthenticating, and settings link and unlink providers. Sign-in and linking start through a form post to `/auth`; unlinking is a JSON call. A link at `/users/log-in/<token>`, `/users/settings/confirm-email/<token>`, or `/users/external-identities/confirm/<token>` moves the token out of the address bar into memory and opens a confirm page, which consumes it only on an explicit submit. Routes that need a session send an anonymous visitor to sign-in with a safe return path, and settings routes send a stale session to reauthenticate; a stale email-change confirmation drops its token unconsumed and asks the user to reopen the link after signing in. A signed-in visitor to `/users/log-in` reauthenticates with the account email prefilled read-only; the server does not check that field. While identity is unavailable, the shell shows a "Sign-In Is Unavailable" state with a retry.
- **Forced reauthentication at cutover.** The target authenticates only what it issued from its own records. Its cookie names and Data Protection key ring are its own, it maps no `users_tokens` or `oauth_*` table and its web role holds no privilege on them, it checks links only against `grimoire_identity.one_time_tokens`, and it accepts a bearer token only when its own key signed it and its own token store holds it. The final cutover adopts the canonical database in place, so users and their password hashes carry over, but every Phoenix session or remember-me cookie, Phoenix magic link, and Boruta access or refresh token stops working, and every user signs in again; local clients use their target registrations. A carried-over bcrypt hash still verifies and is rehashed to V3 on the first successful password sign-in. An account whose email is unconfirmed but that has a password signs in only by password, because a magic link is refused for it as in Phoenix, and its ID token and UserInfo carry `email_verified: false`, where Phoenix sent `true`. Spec: [Cross-Runtime Identity Artifact Rejection And Forced Reauthentication](../openspec/specs/identity-and-access/spec.md#requirement-cross-runtime-identity-artifact-rejection-and-forced-reauthentication).
- **Retired setting.** Any `Target:BootstrapPrincipal` key, from any configuration source, in any environment or runtime mode, stops the process with the `target_configuration_invalid` reason.

### Target Identity Provider

Accounts also hosts Grimoire's own OAuth2/OIDC provider, built on OpenIddict with its stores in `grimoire_identity`. OpenIddict validates each protocol request, and Accounts code decides sign-in and what to grant. The issuer is `Identity:Issuer`, plain `http` only for a loopback host; OpenIddict writes it with a trailing slash, so discovery and token `iss` carry `http://localhost:4100/`, unlike Phoenix. Every endpoint URL in discovery derives from the issuer, never from the request host. The [`identity-and-access` spec](../openspec/specs/identity-and-access/spec.md) has the full contract, and design Decision 12 of the archived [`establish-dotnet-identity`](../openspec/changes/archive/2026-11-17-establish-dotnet-identity/design.md) change has the rationale.

Every provider route is anonymous to the authorization policies and excluded from the OpenAPI document, and the session cookie authenticates none of them: the authorization endpoint reads the browser session itself. The identity gate runs first. While it is closed, the token, revocation, introspection, UserInfo, JWKS, and discovery endpoints answer `503` with an OAuth `temporarily_unavailable` body and `no-store`, and every other `/oauth`, `/openid`, or `/.well-known` path gets the `identity-unavailable` problem, so an authorization request never redirects. The rate limiter runs next, then authentication, where OpenIddict validates the request and answers discovery, JWKS, revocation, introspection, and every protocol error itself. Only a request it accepted reaches a pass-through endpoint.

| Route | Pipeline And Authentication Boundary |
| --- | --- |
| `GET /openid/authorize`, `GET /oauth/authorize` | OpenIddict validates the client, redirect URI, response type, PKCE challenge, scopes, and prompt values; any other method, an unknown client, or an unregistered redirect URI gets the local error page. The pass-through endpoint then reads the browser session: a signed-in browser gets a code, and an anonymous one has its request stored and is redirected to `/users/log-in?continue=authorize`. Discovery advertises only `/openid/authorize`. |
| `GET /openid/authorize/continue` | Not an OpenIddict endpoint. It takes and clears the continuation cookie and answers `303` to the stored request on its original path, so OpenIddict validates it again; it never issues a code. A missing, invalid, or expired cookie gets the local error page. |
| `POST /oauth/token` | The authorization-code and refresh-token grants. The `accounts-oauth-token` limit counts the request before OpenIddict validates the client, code, PKCE verifier, or refresh token. The pass-through endpoint reloads the user, refuses a deleted one with `invalid_grant`, and filters `catalog:admin` again. Responses send `no-store` and `Pragma: no-cache`. |
| `POST /oauth/revoke` | Answered inside authentication. Public clients revoke with `none`; confidential clients authenticate with their secret. |
| `POST /oauth/introspect` | Answered inside authentication, only for a confidential client permitted introspection. The documentation client cannot use it. |
| `GET` or `POST /openid/userinfo` | OpenIddict validates the access token, and the pass-through endpoint reads the current user row. A failure gets `401` with an empty body: `WWW-Authenticate: Bearer` with no token, and `Bearer error="invalid_token"` for an invalid token or a deleted user. |
| `GET /openid/jwks` | Answered inside authentication: one RSA entry for the signing key, with no private or symmetric member. |
| `GET /.well-known/openid-configuration` | Answered inside authentication. |

Any other path under `/oauth`, `/openid`, or `/.well-known` gets the redacted `404` problem. Every `/openid/authorize/**` and `/oauth/authorize/**` response sends `no-store`, `frame-ancestors 'none'`, `nosniff`, and `no-referrer`.

- **Discovery.** It advertises the authorization-code and refresh-token grants, the `query` response mode, PKCE `S256` only, `none`, `client_secret_basic`, and `client_secret_post` (introspection omits `none`), RS512 ID tokens, the claims `sub`, `email`, `email_verified`, and `preferred_username`, the prompt values `login` and `none`, and seven scopes: `openid`, `profile`, `email`, `cards:read`, `cards:write`, `catalog:read`, and `catalog:admin`. There is no dynamic client registration.
- **Authorization.** PKCE is required for every client. Consent is implicit for manifest clients, and each flow gets its own authorization. `sub` is the internal user ID and `auth_time` comes from the session. `catalog:admin` is granted only to an internal administrator. An anonymous `prompt=none` gets `login_required` at the client and stores nothing; `prompt=login` or an expired `max_age` signs the browser out and resumes after sign-in, except that an expired `max_age` with `prompt=none` gets `login_required` and keeps the session. A `max_age` that is not a non-negative integer gets `invalid_request` at the client.
- **Resume.** An anonymous request is kept in the `grimoire_authorize_continuation` cookie: protected with Data Protection, `HttpOnly`, `SameSite=Lax` so it survives the return from an upstream provider, sent only to `/openid/authorize/continue`, and valid for 15 minutes. It holds the validated parameters without `prompt` or `max_age`, and each anonymous request overwrites it. A request with a repeated parameter or an encoded query over 2 KiB is not stored and gets the local error page. On `/users/log-in?continue=authorize` the SPA shows **Continue Authorization**, which wins over the reauthentication copy, and a sign-in from it, by magic link or an external provider, returns to `/openid/authorize/continue` through a full-page navigation. Its external starts post to `/auth/{slug}?continue=authorize`, so a refused external sign-in started there, rate-limited or behind a closed gate included, returns to the same mode.
- **Local error page.** Server-rendered HTML with status `400` and fixed copy chosen by the error. It reflects no request value, redirects nowhere, and is not an SPA route.
- **Tokens.** Codes last 60 seconds, access and ID tokens 1 hour, and refresh tokens 14 days. Access tokens are signed, unencrypted `at+jwt` JWTs carrying only `sub`, scopes, the client ID, and protocol claims; codes and refresh tokens are encrypted. Each refresh rotates the refresh token with no reuse leeway, and replaying a redeemed one revokes every token of its authorization. Expiration never slides. Bearer validation, on `/api/v1` and UserInfo alike, accepts only access tokens, reads them only from the `Authorization` header, never from the query string or a form body, and checks each token's stored entry and authorization, so revocation, password replacement, and user deletion take effect at once. Keys come from [Target Identity Credentials](operations/target-operations.md#target-identity-credentials).
- **Scopes and claims.** `offline_access` is granted internally to any client permitted the refresh-token grant, so it gets a refresh token without asking, and never appears in discovery, the access token, or a token or introspection response. `email` and `email_verified` (with the `email` scope) and `preferred_username` (with `profile`) go only to the ID token and UserInfo. `email_verified` is `true` for a confirmed account and `false` otherwise.
- **Clients.** `migrate` reconciles `Identity:Clients:<clientId>` into the client store: it creates missing clients and updates their other fields, and never deletes one. The checked-in manifest declares only the public API documentation client, `11111111-1111-1111-1111-111111111111`, with redirect `http://localhost:4100/api/docs/oauth2-redirect`, which the target serves ([Target API Documentation](#target-api-documentation)). [Configuring Local Clients](development/target-development.md#configuring-local-clients) has the settings, and [Target Identity Credentials](operations/target-operations.md#target-identity-credentials) the secret rotation and issuer rules.
- **Pruning.** The hourly in-process service also prunes provider tokens and authorizations that are no longer valid once they are 14 days old, so a redeemed refresh token stays long enough to detect its reuse.
- **Public API boundary.** `/api/v1/**` accepts only provider access tokens. Seven bearer policies, `ApiScope:<scope>`, one per advertised scope, each require a token granting that scope and the user it names; no scope implies another. The catalog reads use `ApiScope:catalog:read` ([Target Catalog Routes](#target-catalog-routes)). Failures use Phoenix's `errors` envelope: `401` with `WWW-Authenticate: Bearer error="invalid_token"` for a missing, invalid, or orphaned token; `403` with `Bearer error="insufficient_scope"` and `errors.required_scopes`; the administrator `403` with no challenge; and a generic `403` `Forbidden` for anything else, such as a missing product capability. An unknown `/api/v1` path gets `404` `{"errors":{"detail":"Not Found"}}` for any method, with or without a token, and a closed identity gate gets `503` in the same envelope. An unexpected failure on an `/api/v1` path gets `500` `{"errors":{"detail":"Internal Server Error"}}`, never Problem Details.

### Target Local Topology

- `compose.target.yml` is a separate Compose project (`grimoire-target`) with four services: `target-db` (PostgreSQL 16 on `127.0.0.1:55433`, volume `grimoire-target-pgdata`), a one-shot `target-migrate`, `target-web` on `127.0.0.1:4100`, and `target-worker`, which publishes no port. Web and worker start only after the database is healthy and migration has succeeded. Web's health check is `/health/ready`; the worker's checks only that its process is alive, and its stop grace period is 30 seconds.
- The worker alone mounts the `grimoire-target-catalog-cache` volume at `Catalog:CacheDirectory`. Web and worker both mount the repository's `.tmp/catalog-imports` read-only at `/imports`, their `Catalog:ImportDirectory`. Both volumes are labelled `grimoire.target=disposable`, and `.dockerignore` keeps `.tmp` out of the image build context.
- `Dockerfile.target` builds Vue in a Node stage, publishes .NET in an SDK stage, and copies only the published output and staged `wwwroot` into an ASP.NET Core runtime image that runs as non-root UID 1654. `migrate`, `web`, and `worker` run the same image with different commands.
- Compose runs the target in the Development environment for the `/dev/mailbox` mail preview, and sets `Identity__Issuer` to `http://localhost:4100` and `Identity__MailPreview__Enabled` to `true` on `target-web`.
- `scripts/target/stack.mjs`, run through the `pnpm target:*` scripts, is the supported way to start, stop, reset, verify, and validate, and to run `catalog-bootstrap`, `catalog-sync`, and `jobs` as one-shot `target-web` containers. It pins the Compose project, file, and an empty env file, and refuses configuration that points the platform or migration connections, or any volume or bind mount, outside the target ([Stack Guards](development/target-development.md#stack-guards)). Reset deletes only the two labelled target volumes and never touches the host import directory.
- The native loop runs `target-db` from Compose, the backend with `dotnet run` (`migrate` and `http` launch profiles), and Vite on `127.0.0.1:5173`, which proxies `/app-api`, `/health`, `/dev/mailbox`, and the `/api/`, `/auth/`, `/openid/`, `/oauth/`, and `/.well-known/` prefixes to `localhost:4100`. The native backend and Compose `target-web` share port 4100, so only one runs at a time.
- The target volumes are disposable and the Phoenix volume is never touched, so removing the target leaves nothing in Phoenix data to reverse.

[Target Development](development/target-development.md) has the commands, and [Reset And Rollback](operations/target-operations.md#reset-and-rollback) the removal steps. Spec: [Repeatable Target Local Topology](../openspec/specs/delivery-and-operability/spec.md#requirement-repeatable-target-local-topology).
