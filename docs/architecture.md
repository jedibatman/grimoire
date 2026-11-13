# Architecture Overview

Grimoire is being rewritten from Phoenix to a .NET 11 backend with a Vue 3 frontend. Until one final local cutover, two independent apps live side by side, each on its own origin with its own database:

- **Phoenix reference** at `http://localhost:4000`: the working product. One Phoenix app, one Postgres database, one canonical internal user model, and OIDC-based identity flows for both external providers and Grimoire's own provider surface. It is frozen reference behavior.
- **Target bootstrap** at `http://localhost:4100`: one ASP.NET Core process serving a Vue shell, health endpoints, and a single read-only catalog slice. It owns no product route yet.

Sections in this document describe the Phoenix reference unless their title or text names the target. [Target Platform Shape](#target-platform-shape) covers the new stack. Active scope lives in [`openspec/changes/`](../openspec/changes/).

## Goals

These were set for the Phoenix foundation. The rewrite keeps the last three and replaces the first: the target UI is a Vue app served same-origin by ASP.NET Core.

- Keep the browser experience server-rendered and LiveView-first.
- Keep identity logic future-leaning without making the app depend on a separate auth service.
- Keep the collection domain generic enough for other trading card games while optimizing for Magic: The Gathering first.
- Keep the API versioned and documented from the start.

## System Boundaries

```mermaid
flowchart LR
  Browser["Browser"]
  ApiClient["API Client"]
  ExternalIdP["External OIDC Provider"]
  App["Phoenix reference<br/>localhost:4000"]
  Db[("Phoenix Postgres<br/>grimoire_postgres-data")]
  Target["Target ASP.NET Core + Vue<br/>localhost:4100"]
  TargetDb[("Target Postgres<br/>grimoire-target-pgdata")]

  Browser --> App
  Browser --> Target
  ApiClient --> App
  App --> Db
  App <-->|OIDC client flow| ExternalIdP
  Target --> TargetDb
  Target -.->|optional, explicit, read-only catalog| Db
```

- The Phoenix app hosts the web UI, the REST API (`/api/v1`), and the first-party OIDC provider.
- The Phoenix database stores users, collection records, and identity links.
- External identity providers are treated as inputs to the app, not as the source of truth for authorization.
- The target app never calls Phoenix. It does not proxy Phoenix routes, accept Phoenix cookies or Boruta tokens, or serve `/api/v1`.
- The target writes only to its own database. Its one link to Phoenix data is an optional, separately configured read-only connection for the catalog slice.

## Phoenix Reference Runtime

There is no separate frontend service and no separate identity server. The same Phoenix application is responsible for:

- LiveView browser UX
- JSON REST endpoints
- magic-link sign-in
- external OIDC relying-party callbacks
- first-party OAuth2/OIDC provider endpoints

That shape is deliberate. It keeps authN and authZ congruent while the product is still small enough to benefit from one deployable unit.

## Target Platform Shape

The target is a single ASP.NET Core host, `src/backend/Grimoire.Server`. One image runs it in three modes, chosen by the first argument: `web` (the default), `migrate`, and `inspect-legacy`. Everything here is bootstrap scope from the `bootstrap-dotnet-platform` change.

### Feature Modules

- The backend is a feature-first modular monolith in one project. Each feature implements `IFeatureModule` (`AddServices`, `MapEndpoints`) once, keeps its code under its own `Internal` namespace, and is discovered by the composition root in a fixed order. Catalog is the only feature so far: its reader, readiness rule, legacy EF context, and inspection runner live in `Features/Catalog/Internal/Persistence`, and other code sees only `Features/Catalog/Contracts`.
- `Infrastructure/Persistence` and `Infrastructure/Diagnostics` hold adapters, not product rules: the platform context and migrations, the legacy connection provider, and the generic required-shape probe. Architecture tests in `tests/Grimoire.Server.Tests` enforce the feature and infrastructure boundaries, and probe types prove each dependency rule fails on a real violation.
- There is no mediator, generic repository, or object mapper. A separate library appears only when a pure domain such as the rules kernel earns one.
- The Vue app in `src/frontend` mirrors this with `api`, `app`, `features`, and `shared` folders and lint-enforced import boundaries. Router query parameters own search and page state, TanStack Query owns server state, and nothing stores identity material in browser storage.

### Persistence

Two EF Core contexts make data ownership explicit:

- `PlatformDbContext` uses `ConnectionStrings:Platform` and owns only the `grimoire_platform` schema in the target database: its migration history (`__ef_migrations_history`) and one table, `legacy_catalog_verifications`, which holds a single row recording the last successful inspection.
- `LegacyCatalogDbContext` uses the optional `ConnectionStrings:LegacyCatalog`. It maps only the columns the bootstrap reads from `catalog_imports`, `catalog_oracle_cards`, and `catalog_prints`, excludes them from migrations, runs without tracking, and throws on every save. A command interceptor refuses any statement that is not a single `SELECT` or `SHOW` before it reaches the server, which covers migrations, bulk updates and deletes, and raw SQL. The connection refuses caller-supplied PostgreSQL `Options`, forces `default_transaction_read_only=on`, and the probe confirms the session is read-only before reading anything.

The expected legacy shape is a checked-in manifest (`LegacyCatalogShape.v1.json`) with a SHA-256 fingerprint over those tables' columns, types, nullability, keys, indexes, and foreign keys. It ignores the Ecto migration ledger and every other table.

### Database Roles

| Role | Connection | Can Do |
| --- | --- | --- |
| `grimoire_migrator` | `ConnectionStrings:PlatformMigrations`, supplied only to `migrate` mode (the `migrate` launch profile and Compose `target-migrate`); `migrate` fails with `target_migration_connection_missing` without it | Owns the `grimoire_target` database and the `grimoire_platform` schema, and applies migrations. |
| `grimoire_web` | `ConnectionStrings:Platform` | Reads and writes platform tables and sequences; reads but cannot write the migration history. `inspect-legacy` also uses it to record verification. |
| Legacy reader | `ConnectionStrings:LegacyCatalog` | Whatever login the developer supplies. The target needs only `SELECT` on the three catalog tables. It opens read-only sessions and its legacy context refuses writes, but a read-only session is a default, not a permission: for a database-enforced guarantee, connect with a `SELECT`-only role. |

In Compose, `scripts/target/postgres-init/10-target-roles.sh` creates the two target roles, the database, and the schema once, on an empty volume, and revokes `PUBLIC` access. It grants no table privileges.

The grant step runs in `migrate` mode when `Target:Platform:WebRole` is set. After applying migrations, in one transaction, it revokes everything the web role holds in the schema, grants schema usage plus DML on every platform table and sequence, and takes write access to the migration history back. It then checks that the role is not a superuser, does not bypass row-level security, is not a member of the migrator role, cannot write the history, cannot create objects in the schema, and owns nothing in it; any violation rolls the whole grant back. Reruns converge on the same privileges. With the setting unset, `migrate` grants nothing and logs that it skipped.

### Health and Catalog State

- `/health/live` reports process liveness only.
- `/health/ready` returns `200` when the target database is reachable and has no pending migrations, and `503` otherwise with a `reasonCode` of `target_database_unreachable`, `target_migrations_out_of_date`, or `target_readiness_probe_failed`. The body also carries `platform`, `catalog.state`, and `traceId`.
- Catalog state is reported but never makes readiness fail, so a clean target is ready with catalog `absent`. Readiness waits at most 2 seconds for the catalog check and reports `incompatible` if it has not answered, so a slow or unreachable legacy host cannot hold up the health check.

Catalog state is probed on each request:

| State | When |
| --- | --- |
| `absent` | No legacy connection is configured, or none of the three tables exist. |
| `incompatible` | Some tables are missing, the shape differs from the manifest, the connection fails, or there is no stored verification matching the manifest version, fingerprint, and connection identity (a SHA-256 of host, port, database, and username). |
| `not_ready` | The shape matches but there is no completed `mtg`/`scryfall`/`default_cards` import with a positive set count. |
| `available` | Shape, import readiness, and a matching verification all hold. |

`inspect-legacy` is the only way to record a verification, and it is never automatic. When the shape is compatible (`available` or `not_ready`), it writes the verification row to the target database and exits `0`. Otherwise it deletes any verification for that connection identity, logs a refusal naming the mismatched object class, and exits `2`. It never writes to the legacy database.

### Structured Diagnostics

- Logs are single-line JSON on the console with UTC timestamps and fixed event IDs: `1000`/`1001` for completed and failed requests, `11xx` for lifecycle, `12xx` for migration, grants, and readiness-probe failures, `13xx` for inspection, and `1900` for a process failure written to standard error with a fixed reason code.
- Request events carry `traceId`, the route template, an outcome (`success`, `client_error`, `server_error`, `cancelled`), `elapsedMs`, and `catalogState`.
- EF Core, Npgsql, static-file, and exception-middleware logging is silenced. Logs never include request bodies, cookies, tokens, connection strings, or catalog rows; the legacy connection appears only as its identity hash.
- Every target failure is RFC 9457 Problem Details with a `traceId` that matches the log, a fixed `type`, and a fixed `instance` URN. Unhandled exceptions become a redacted `500`, and the writer falls back to `application/problem+json` even for an `Accept: text/html` request.

### OpenAPI and the Drift Gate

- ASP.NET Core generates one deterministic OpenAPI 3.1 document for the target's API and health operations. Every build writes it to `obj/openapi` and fails when it differs byte-for-byte from the checked-in `src/backend/Grimoire.Server/openapi/grimoire-target.json`.
- The frontend generates `src/frontend/src/api/generated/schema.ts` from that file with `openapi-typescript`, and `contract:check` fails on drift. Components reach the API only through an app-owned `openapi-fetch` adapter.
- Regenerate both with `dotnet build src/backend/Grimoire.Server -p:UpdateOpenApiDocument=true` and `pnpm --filter @grimoire/frontend run contract:generate`.
- The document is separate from the Phoenix OpenAPI contract and claims no `/api/v1` ownership.

### Bootstrap-Only Routes

| Route | Purpose |
| --- | --- |
| `GET /app-api/bootstrap/catalog/cards` | Lists up to 20 cards by name and stable ID, with optional `q` and positive `page`; returns `data` plus `meta`. |
| `GET /app-api/bootstrap/catalog/cards/{id}` | Returns one card concept and its featured print. |

- Both require the Development-only bootstrap principal: a fixed local user enabled by `Target:BootstrapPrincipal:Enabled`. It reads no request material and issues no cookies or tokens. Startup fails if it is enabled outside Development, and without it the routes return `401`.
- Both return `503` Problem Details (`urn:grimoire:problem:catalog-unavailable`) with a `catalogState` member until the catalog is `available`. Invalid or repeated `q`/`page` values return a `400` validation problem.
- The OpenAPI document tags them `Bootstrap` and marks them `x-grimoire-bootstrap: true`. The `establish-dotnet-identity` change removes the principal, and `migrate-catalog-read-api` removes these routes.

### SPA Hosting and Caching

- The Vite build uses base `/app-assets/`. `src/frontend/scripts/release.mjs` puts `index.html` at the web root and every other file under `/app-assets/`, with content-hashed bundles under `/app-assets/assets/`.
- Requests are matched in this order: static files, health endpoints, feature endpoints, `404` fallbacks for unknown `/app-api/**` and `/health/**`, then the SPA fallback. A direct refresh of a client route gets the shell, while a missing API route gets Problem Details.
- Vite's content-hashed files directly under `/app-assets/assets/` are served `public, max-age=31536000, immutable`. The shell and every other file are served `no-cache`.
- A missing file under `/app-assets/` returns a `404` problem, never the HTML shell.

## Identity Model

- `User` is the canonical principal inside Grimoire.
- External identities are linked to a `User` through OIDC claims.
- Browser sign-in is passwordless first, through a unified email magic-link entry page.
- The same anonymous entry page can also start sign-in with configured third-party OIDC providers.
- When an external provider returns a verified email that already belongs to a Grimoire account, Grimoire sends a confirmation email to approve the link and finish sign-in.
- API access is bearer-token based and scoped by Grimoire-owned permissions, not upstream provider roles.
- Unknown external identities may create a new internal user only when the provider returns a verified email address.
- Existing internal users are never auto-linked by email alone.

## OIDC Shape

Grimoire acts in two identity roles:

1. Relying party

- Uses Assent to redirect to external OIDC providers.
- Stores `issuer` + `subject` pairs in `external_identities`.
- Supports anonymous third-party sign-in on the unified browser access page.
- Uses confirmation-by-email or authenticated settings flows when a provider must be attached to an existing internal account.

2. Provider

- Uses Boruta inside the same app.
- Supports authorization code + PKCE as the initial grant.
- Publishes discovery, JWKS, token, revocation, introspection, authorize, and userinfo endpoints.
- Issues bearer access tokens that the `/api/v1` surface trusts directly.
- Uses Grimoire's native browser session as the authentication ceremony for `/openid/authorize` and `/oauth/authorize`.

### Signing Credential Lifecycle

- Each OAuth client has one persisted signing pair. Repository-owned creation generates RSA-3,072/e=65,537 material transactionally; persisted RSA material must be at least 2,048 bits, and JWKS publishes only the public component.
- Seeds preserve a compliant pair and its effective key identity. They fail closed on present weak, missing, malformed, mismatched, nonfunctional, algorithm-incompatible, or ambiguous state instead of silently replacing it.
- A startup gate runs after `Grimoire.Repo` and before Oban, PubSub, or the endpoint. Noncompliant persisted state therefore prevents all ordinary provider use. An empty store is allowed so the initial seed can provision the stable documentation client.
- `mix grimoire.oidc.audit_signing_credentials` (optionally `--format json`) is the secret-free diagnostic path. It uses a read-only transaction and one temporary repository connection without starting Grimoire, Phoenix, Oban, Boruta, or the Boruta cache.
- `mix grimoire.oidc.rotate_signing_credentials` is an explicit, offline remediation command for the known weak documentation-client key. It requires acknowledgements for stopped writers, fresh isolated restore proof, approved inventory, immediate old-ID-token invalidation, and forward-only recovery. Those flags assert separately recorded operator evidence; they do not establish that evidence.
- Rotation requires no other canonical-database session and no live Boruta cache. It rechecks the exact client, scope, and token inventory under an advisory lock plus write-conflicting table and client-row locks, updates only key-associated fields plus the row timestamp in one transaction, reruns the audit before commit, and exits before the next clean Boruta start.
- The provider has no retained-key ring. Commit removes the old public key from JWKS immediately, so old ID tokens stop verifying without an overlap period. Non-key client registration and identity state remain unchanged.

The recovery boundary is database-level and forward-only. Immediately before rotation, the owner creates a mode-`0600` PostgreSQL custom-format backup outside Git and proves it by bootstrapping a fresh isolated PostgreSQL 16 cluster, restoring with `pg_restore --exit-on-error --single-transaction`, and comparing roles and permissions, schema/migrations, sequences, aggregate counts, client configuration, and secret-bearing record families without exposing their contents. A successor backup must pass the same isolated proof before separate owner approval allows best-effort deletion of the pre-rotation copy.

Deleting that copy logically retires a readily recoverable weak credential; it does not claim forensic erasure from PostgreSQL pages or WAL, Docker storage, filesystem snapshots, or unknown backups. Code rollback keeps the strong database key. A weak-key-bearing backup may be restored only to isolation, rotated forward, and verified before provider use; weak signing state must never be restored to a serving database.

This lifecycle is intentionally local-only. It does not provide hosted key management, multi-instance coordination, graceful overlap, external-consumer migration, or a production rotation protocol. A hosted or externally consumed issuer needs a separate key-ring and operations design.

## Data Model

- `users` stores the canonical account record.
- `users.is_admin` provides the minimal internal admin capability for privileged catalog operations.
- `users.product_tier` stores the persisted free-versus-premium tier that drives today's derived product capabilities.
- `users.analytics_access` is now a hydrated compatibility field for staged callers; the persisted source of truth is `users.product_tier` plus capability derivation.
- `users.preferred_locale` stores the persisted display locale used for browser,
  API display-field, and account-email formatting (`en-US` or `en-GB`).
- `external_identities` stores issuer/subject links and the claims needed for auditing and account recovery.
- `catalog_imports` stores Scryfall bulk import state for the local MTG catalog.
- `catalog_pricing_refreshes` stores pricing-only refresh audit rows linked to Oban jobs, including freshness timestamps, print-match counts, and failure summaries.
- `catalog_sets` stores Scryfall set metadata, parent relationships, and icon URIs for local Standard-family resolution.
- `catalog_oracle_cards` stores canonical MTG Oracle-card concepts keyed by the Scryfall `oracle_id`.
- `catalog_prints` stores canonical MTG printings keyed by the Scryfall print UUID together with normalized finish availability and market-price fields derived from the Scryfall payload.
- `cards` stores one owned physical copy per row, including finish and condition, and may reference `catalog_prints` through `catalog_print_id`.
- `collection_value_snapshots` stores one persisted per-user daily collection value header row.
- `collection_value_snapshot_positions` stores the bounded per-position history used for movers, losers, and concentration queries.
- `decks` stores user-owned deck metadata, format selection, and notes for signed-in deck building and playtesting.
- `deck_entries` stores scoped Oracle-card composition rows by section (`mainboard`, `sideboard`, `maybeboard`) and quantity.
- OIDC provider tables store client registration, scopes, and tokens in Postgres.

## Catalog Shape

The MTG catalog is intentionally local-first.

- Scryfall `default_cards` is the only imported dataset in this phase.
- Scryfall `/sets` is imported in full and used to resolve parent-aware Standard release families plus future set icon usage.
- The committed development seed includes every valid print row from Scryfall's `default_cards` dataset so Commander-only, supplemental, and older cards are locally available.
- The refreshed June 1, 2026 seed manifest records `37,474` Oracle cards, `114,166` prints, `61,400` Standard-family prints, `1,041` sets, and `84` mana symbols.
- Standard release families are rooted in `core` and `expansion` sets, then extended through `parent_set_code` links so bonus-sheet and child products like `EOS` can stay attached to their parent Standard release for metadata and featured-print preference.
- Catalog imports record `selection: full_default_cards` when they satisfy the full local Commander catalog-readiness contract. Older curated imports remain browseable but do not satisfy Commander readiness.
- Full snapshot imports keep using the same full `default_cards` selection, but the downloaded bulk file stays outside git in a shared host cache.
- The downloaded `/sets` payload is also cached outside git for full refreshes, while a committed `sets_seed.json` keeps local bootstrap offline.
- A committed `symbology_seed.json` keeps MTG mana-symbol rendering local and reproducible during normal browsing.
- The app stores a normalized Oracle-card search surface for local query performance and the full Scryfall print payload for rich detail rendering.
- Print rows also store normalized price and finish-availability columns so catalog validation, browser pricing surfaces, and collection valuation can read stable fields instead of reparsing raw payload JSON.
- Broader catalog freshness is intentionally separate from pricing freshness:
  - a weekly Oban `:catalog_refresh` snapshot cadence enqueues broader MTG catalog refresh work instead of piggybacking on the daily pricing path
  - a separate daily Oban `:catalog_signal` worker evaluates only bounded Scryfall-first evidence (`default_cards` metadata and released `/sets` deltas) and either queues, reuses, skips, or fails closed against that same snapshot path
  - catalog refresh attempts persist `started`, `completed`, `failed`, or `skipped` audit rows in `catalog_imports`, each linked back to the originating Oban job when present
  - smart-signal evaluations persist bounded evidence rows in `catalog_refresh_signal_evaluations`, including queue/reuse/skip/failed decisions and any linked snapshot job id
  - signed-in admins can use `/admin` to queue snapshot refresh, validated local snapshot import, or committed-seed refresh against that same persisted seam
  - `/admin` renders recent smart-signal evaluations with decision badges, reason summaries, timestamps, local degraded copy, and `/admin/jobs/:id` drill-down links when snapshot work was queued or reused
  - `/admin/jobs/:id` links each catalog-refresh job to import counts, source timestamps, warning summaries, and failure details so operators do not have to correlate Oban rows and `catalog_imports` manually
- Pricing freshness is intentionally separate from broader catalog-import freshness:
  - a daily Oban `:pricing_refresh` worker reuses the `default_cards` dataset but updates only normalized price fields, finish availability, and the pricing slice of each stored print payload
  - pricing refresh attempts persist `started`, `completed`, `failed`, or `skipped` audit rows in `catalog_pricing_refreshes`, each linked back to the originating Oban job when present
  - duplicate incomplete manual queue attempts collapse onto the existing persisted pricing job instead of stacking redundant work
  - pricing-only refresh requires a completed catalog import first, so the admin queue control stays disabled until local prints exist
  - freshness claims for user value surfaces come from the latest successful or skipped pricing-refresh audit row, with a 24-hour stale window rather than raw `catalog_prints.updated_at` inference
- Oracle cards use a featured print chosen from the newest Standard-family member when available, but the visible gameplay print list is grouped by local variation families rather than Standard-family buckets.
- Browser and API MTG lookup routes read from Postgres, not from live Scryfall search/name endpoints.
- Catalog search is local-first, concept-first, and browse-first: empty queries immediately load Oracle-card results, progressive query updates narrow them, and infinite scroll continues pagination without numbered controls.
- Catalog filters combine Oracle-card and print-scoped dimensions:
  - sets and rarity filter by matching imported printings
  - color identity and top-level card type filter at the Oracle-card concept layer
- When multiple print-scoped filters are active, one local print must satisfy them together. The search result surface then exposes a matching display print so the browser and API do not show a different print than the one that caused the card to match.
- Oracle-card detail stays concept-first and card-centric: it surfaces mana cost, type line, Oracle text, keyword mechanics, color identity, release state, legality, and grouped print choices rather than internal UUID-heavy metadata.
- Print detail adds normalized market-price presentation when imported Scryfall price data is available.
- Browser MTG pages are now intentionally split between concept and print views:
  - `/catalog/mtg/cards` for Oracle-card browse/search
  - `/catalog/mtg/cards/:id` for concept-first Oracle detail
  - `/catalog/mtg/prints/:id` for print-specific confirmation and collection actions
- The default trust-preserving add path is `catalog search -> concept detail -> print detail -> collection form`.
- Concept detail may expose `Add this print` only when the currently featured print is already the exact print being confirmed.
- Print detail and `CardLive.Form` both surface print-identifying metadata and current market-price context before save so print certainty stays explicit.
- When a user re-selects a different print during add or edit, `CardLive.Form` restarts from that print-derived identity instead of mutating existing unsaved collection fields in place.
- `Add this print` always routes into `CardLive.Form` with `catalog_print_id`; collection add/edit flows stay form-first instead of quick-saving from catalog pages.
- Symbol rendering is local-first as well: committed symbology seed data powers mana costs, color identity, and inline Oracle-text symbols without live Scryfall requests during normal browsing.
- Unreleased preview cards remain discoverable, but browse ordering prefers released cards and the detail page only renders the 13-format legality table once a released gameplay print exists.
- Multi-face Oracle cards expose face-aware metadata and imagery in both the detail view and the enlarged-image modal.
- Local development still seeds the auth/OIDC foundation automatically, but Docker-first MTG catalog import is now split into explicit one-shot steps instead of part of web startup:
  `catalog-bootstrap` for the committed development seed and `catalog-sync` for the full snapshot path.
- Full snapshot refresh remains explicit through `mix catalog.sync mtg`, the admin API, or the browser operator console at `/admin`, and the browser drill-down at `/admin/jobs/:id` is the operator-facing truth surface for linked import audit detail.
- Downloaded bulk files are cached locally outside git so repeated development resets do not require repeated network downloads.
- Imports skip malformed rows and record skipped counts and warning summaries instead of aborting the entire run.

## Collection Shape

The collection model is now per-copy in storage and grouped-summary in
presentation.

- Each persisted `cards` row represents one owned physical copy.
- `finish` is tracked per copy as `unknown`, `nonfoil`, `foil`, or `etched`.
- Legacy quantity-based rows are migrated into multiple single-copy rows with
  `finish = unknown` so older data is preserved without pretending it is fully
  priced.
- Browser and API collection surfaces group identical owned copies by user,
  game, selected print/manual identity, finish, condition, and notes.
- Grouped collection summaries expose `copy_count` and keep `quantity` as a
  compatibility alias for that grouped count.
- Collection valuation is finish- and condition-aware:
  - Scryfall print prices are treated as a Near Mint base
  - finish-specific base USD prices come from normalized `catalog_prints`
    columns with explicit fallback order
  - condition multipliers are applied locally in app config
  - entries with `finish = unknown` or missing finish-specific prices stay
    unvalued instead of guessed
- Value-bearing browser surfaces keep pricing freshness honest:
  - `/cards` collection value and `/analytics` latest value surfaces read the
    latest successful or skipped pricing-refresh audit row instead of inferring
    freshness from raw print timestamps
  - those surfaces classify pricing as `fresh`, `stale`, or `missing` using the
    shared 24-hour freshness window
  - if no successful pricing refresh has completed yet, the UI says exactly
    that instead of implying fresh value data
- Display formatting is locale-aware while raw values remain stable:
  - locale resolves from saved user preference first, then
    `Accept-Language`, then `en-US`
  - browser and API display fields localize dates plus market-price
    presentation
  - market-price display shows one locale-selected source currency with
    fallback (`USD` for `en-US`, `EUR` for `en-GB`)
  - `TIX` stays available in raw catalog payloads but is hidden from
    user-facing display surfaces

This keeps Grimoire aligned with Scryfall's usage guidance: explicit identification headers, low request volume, and a strong preference for bulk data over redundant search traffic.

Premium analytics build on top of those grouped collection summaries rather than recomputing ad hoc browser-only state:

- `/analytics` is a signed-in LiveView route inside the browser pipeline and the existing `live_session :require_authenticated_user`, not part of `/api/v1`
- the derived `:analytics` capability from `users.product_tier` is the explicit entitlement gate; free users stay on `/cards`, lose the navigation entry, and are redirected back if they guess the URL
- signed-in admins manage today's free-versus-premium split from `/admin` -> Product Access; the CLI grant task remains a compatibility and recovery surface
- the analytics page checks for a current-day snapshot on mount, backfills it on demand when missing, then reads bounded snapshot history plus top-N movers/losers/concentration rows from Postgres
- analytics freshness copy is additive rather than promotional: it reports the last successful pricing refresh when current, warns when pricing may be stale, and says when no successful pricing refresh has completed yet
- missing or unpriced positions stay visible as empty-state analytics instead of fabricated deltas

## Operator Console Shape

The first in-app operator surface is now an assembled admin-only LiveView console at `/admin`.

- the console is intentionally domain-grouped into Pricing, Card Data, Product Access, and Usage
- pricing and card-data views both roll up into one bounded cross-domain refresh-health summary so operators can see latest success, open failures, and live queue state without inferring truth from separate tables
- Card Data also renders a bounded Smart signals subsection sourced from persisted `catalog_refresh_signal_evaluations`; it never evaluates signals on page load, it degrades locally on loader failure or timeout, and queued/reused rows link back to `/admin/jobs/:id`
- recent persisted refresh jobs expose safe retry/cancel controls only for eligible states, and `/admin/jobs/:id` is the drill-down truth surface for linked audit rows, counts, warnings, and failure detail
- Product Access updates `users.product_tier` and `users.is_admin` from the browser while the older mix tasks remain recovery-only compatibility seams
- Usage reuses persisted product events and analytics snapshot rows for bounded summaries plus recent activity, and it degrades honestly when one telemetry seam fails closed instead of inventing a second admin-only event stream
- explicit post-M002 follow-up remains: billing-backed plan sync and self-serve checkout, a public pricing-refresh API or mix task, and broader smart-signal families are still deferred future work

## Deck Building and Playtest Shape

Decks now have a browser-only deck lab layered onto the existing signed-in deck detail LiveView so collection management can support deck building and early Commander playtesting decisions.

- `/decks/:id` stays inside the authenticated browser pipeline and the existing `live_session :require_authenticated_user`; there is no matching `/api/v1` deck-lab endpoint
- `/decks/:id` also owns deck import and bulk edit for now; there is no matching `/api/v1` deck-import endpoint
- deck imports are preview-first and resolve against local `catalog_oracle_cards` only, so unresolved, ambiguous, catalog-missing, and unsupported file states block apply instead of guessing
- accepted import inputs are pasted text or one `.txt`, `.dec`, `.deck`, or `.list` upload using the common line-oriented MTG deck-list shape; CSV and MTGO `.dek` stay deferred structured-import work
- import apply modes are explicit: `merge_add`, `replace_touched_sections`, and `replace_all`; each apply rechecks a deck-content fingerprint in a transaction before deleting or inserting `deck_entries` or `deck_commanders`
- the visual deck canvas is the primary browser workspace; command-zone cards render separately from mainboard stacks, grouping is configurable, lands are ordered late by role grouping, and card actions stay contextual to each card
- the playtester starts only from the browser deck page, selects exactly three other owned Commander decks as local AI opponents, and keeps sessions ephemeral in LiveView assigns; there is no persisted game-session table, replay browser, telemetry stream, or public playtest API in this phase
- the Decks context owns conversion from Ecto deck records into pure playtest inputs through `PlaytestAdapter`; `deck_commanders` populate command zones, `mainboard` entries populate libraries, and `sideboard`/`maybeboard` remain visible but excluded from playtester libraries
- `SessionState` is the browser session boundary around the pure rules-engine game; rendered assigns use viewer-scoped read models, never the raw rules game, so opponent hidden zones render as counts until cards become public
- human browser actions are applied only through the rules-engine legal-action path, with state-hash checks, server-bound target/action IDs, and current selected-deck fingerprint checks before mutation
- AI opponents use deterministic same-rules policies over AI-seat read models; they cannot consume the raw game state or hidden human/opponent zones
- `/decks/:id` renders a readiness panel for the first Commander runtime target; it reports construction, catalog, banlist, and explicit capability blockers before a session can start
- old curated and partial-catalog states remain blocked or catalog-insufficient in the browser instead of implying full Commander simulation support; full `default_cards` seed or snapshot imports can satisfy the catalog-readiness portion
- deck mutations, selected-opponent changes, page remounts, and selected-deck fingerprint drift clear or stale-mark active browser playtests instead of continuing against obsolete snapshots

## Catalog Source Strategy

The current catalog implementation is intentionally Scryfall-first, but that is
not meant to become a permanent product assumption.

- Scryfall remains the active MTG source while Grimoire is still validating
  market fit.
- The next architectural goal is provider neutrality, not an immediate source
  migration.
- The planned provider split is:
  - metadata provider
  - valuation provider
  - imagery provider
- This keeps future paid-product work from assuming one upstream must supply
  every catalog concern.
- If commercialization becomes real, MTGJSON is the current leading candidate
  for metadata migration.
- Gatherer remains a future, permission-gated research track rather than an
  active dependency plan.

The implementation roadmap for that transition is documented in
[`docs/catalog-source-roadmap.md`](catalog-source-roadmap.md).

## Authorization Model

Authorization is intentionally small in the foundation phase:

- catalog reads are scope-checked with `catalog:read`
- privileged catalog imports are scope-checked with `catalog:admin` and require `users.is_admin`
- the browser operator console lives at `/admin` behind an authenticated admin-only LiveView session; signed-in non-admin users are redirected back to the normal app with a flash
- on-demand pricing refresh is an admin-only browser control in `/admin`, broader catalog refresh has matching admin-only browser controls there for snapshot refresh, validated local snapshot import, and seed refresh, bounded smart-signal evidence is inspectable in that same Card Data surface, and eligible persisted refresh jobs can be safely retried or cancelled from `/admin` and `/admin/jobs/:id`
- `/admin` Product Access is the primary operator surface for current free-versus-premium and internal admin changes; mix tasks remain recovery surfaces
- `/admin` Usage reuses persisted product events and analytics snapshot rows for bounded summaries and recent activity instead of inventing a second operator-only telemetry stream
- premium browser analytics require both session auth and the derived `:analytics` product capability
- card ownership is per-user
- API access is checked by bearer token scope
- browser access is checked by session auth and route/live-session boundaries

There are still no organizations or broader role systems. `is_admin` is the only new authorization escape hatch in this phase.

## API Strategy

- REST endpoints are versioned under `/api/v1`.
- The OpenAPI contract is generated from the Phoenix app and checked in CI.
- The target keeps a separate OpenAPI document for its own `/app-api/` and `/health/` operations and claims no `/api/v1` ownership before cutover (see [OpenAPI and the Drift Gate](#openapi-and-the-drift-gate)).
- Public docs should explain the request/response shape and the auth scheme together.
- User-facing API payloads keep raw machine-readable dates and prices, then add
  localized display fields alongside them instead of replacing the underlying
  values.

Current envelope conventions:

- successful resource responses use `data`
- validation and authorization failures use `errors`
- OAuth2/OIDC token responses follow their protocol-defined payloads

## Development Topology

Phoenix reference:

- `docker-compose.yml` provides the Phoenix local workflow.
- The app container runs Phoenix against a Postgres service whose data lives in the `grimoire_postgres-data` volume.
- The default compose project includes a local external OIDC sidecar for interoperability testing.
- The one-shot `app-init` service prepares the Mix environment, sets up and builds assets, and runs `mix ecto.setup` before `web` starts. That migrates and seeds the database, so it must never be used just to expose the database to the target.
- Phoenix source, config, tests, assets, and `priv` contents live under `src/` to keep the repository root focused on repo-level tooling and documentation.

Target bootstrap:

- `compose.target.yml` is a separate Compose project (`grimoire-target`) with three services: `target-db` (PostgreSQL 16 on `127.0.0.1:55433`, volume `grimoire-target-pgdata` labelled `grimoire.target=disposable`), a one-shot `target-migrate`, and `target-web` on `127.0.0.1:4100`. `target-web` starts only after the database is healthy and migration has succeeded, and its own health check is `/health/ready`.
- `Dockerfile.target` builds Vue in a Node stage, publishes .NET in an SDK stage, and copies only the published output and staged `wwwroot` into an ASP.NET Core runtime image that runs as non-root UID 1654. `migrate` and `web` run the same image with different commands.
- Compose runs the target in the Development environment so the bootstrap principal is available. The optional legacy connection comes from `GRIMOIRE_TARGET_LEGACY_CATALOG_CONNECTION`, and `host.docker.internal` resolves to the host so it can reach a Phoenix database port.
- `scripts/target/stack.mjs`, run through the `pnpm target:*` scripts, is the supported way to start, stop, reset, inspect, verify, and validate. It pins the Compose project, file, and an empty env file, and refuses configuration that points the platform or migration connections, or any volume, outside the target. The optional legacy connection is not checked; the target reads it with read-only sessions. Reset deletes only the labelled target volume.
- The native loop runs `target-db` from Compose, the backend with `dotnet run` (`migrate` and `http` launch profiles), and Vite on `127.0.0.1:5173`, which proxies `/app-api` and `/health` to `localhost:4100`. The native backend and Compose `target-web` share port 4100, so only one runs at a time.
- Rollback is local: stop the target project, optionally remove the `grimoire-target-pgdata` volume and `grimoire-target:local` image, and revert its commits. The target volume is disposable, the Phoenix volume is never touched, and a connected legacy database is only read, so nothing in Phoenix data needs reversing.
- Target backend source lives in `src/backend`, Vue source in `src/frontend`, and .NET tests in `tests/`.

[README.md](../README.md#target-stack-bootstrap) has the commands.

## Seeded Defaults

The seed script establishes the first OAuth foundation:

- initial scopes: `openid`, `profile`, `email`, `catalog:read`, `catalog:admin`, `cards:read`, `cards:write`
- a first-party public PKCE client for the built-in docs and future first-party OIDC clients

## Delivery Gates

Phoenix reference:

- Format checks
- Compilation with warnings treated as errors
- Tests
- Docs generation
- Docker image build verification
- OIDC interoperability smoke check

Target bootstrap, run locally by `pnpm target:validate` and in CI by the `target-*` jobs, none of which deploy:

- .NET format, warnings-as-errors Release build, and the OpenAPI drift gate
- Unit, architecture-boundary, and PostgreSQL integration tests, plus the EF Core pending-model check
- Frontend contract drift, lint, import boundaries, strict types, unit and component tests, and build
- JavaScript gzip budgets: 250 KiB for the initial load and 150 KiB for the lazy catalog route
- Release-mode Playwright at 390 px and 1440 px with keyboard and axe checks, against absent, available, and not-ready catalogs
- Stack-script guard tests
- Target image build, then a Compose start and `verify`: non-root user, no SDK or Node, same-origin shell and assets, cache headers, readiness, one image for both roles, idempotent migration, and an unchanged Phoenix volume

## Deferred Work

Target work owned by later OpenSpec changes:

- Identity: real sign-in and the canonical `User` principal, replacing the bootstrap principal
- Catalog parity: the full search, filter, ranking, and print-family behavior, plus the routes that replace the bootstrap endpoints
- Product writes: collection, deck, and admin mutations
- Analytics: snapshots, entitlements, usage, and admin projections
- Background jobs: catalog import, pricing, and signal refresh
- Rules kernel and Commander playtesting
- Cutover: target-owned EF Core migrations against the canonical database, `/api/v1` ownership, the default local port, forced reauthentication, and retiring Phoenix
- Legacy auth-secret purge after the rollback window

Phoenix is frozen; [README.md](../README.md#not-implemented-in-phoenix) lists what it does not implement.
