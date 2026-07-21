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

User locale preferences are persisted on `users.preferred_locale`. Grimoire
currently supports `en-US` and `en-GB` for display formatting, seeds that
preference from the browser locale on first sign-in, and lets the user override
it in account settings.

Initial scopes:

- `openid`
- `profile`
- `email`
- `catalog:read`
- `catalog:admin`
- `cards:read`
- `cards:write`

## Collection model

The collection layer now sits on top of a local MTG catalog:

- `OracleCard`
  - canonical MTG card concept keyed by the Scryfall `oracle_id`
  - stores concept-level search fields, counts, and a featured print payload chosen from the newest Standard-family member when available
- `Print`
  - canonical MTG printing row keyed by the Scryfall print UUID
  - stores printing-specific identity, set metadata, and the full Scryfall print payload
- `CatalogImport`
  - tracks local Scryfall bulk-data imports and no-op syncs
  - records whether the source was the committed development seed or a full snapshot import
  - records the import selection, Oracle-card counts, print counts, skipped-row counts, and warning summaries for import provenance
- `Card`
  - one persisted row per owned physical copy
  - `catalog_print_id`
  - `game`
  - `name`
  - `set_code`
  - `collector_number`
  - `quantity` stored as `1` per row
  - `finish`
  - `condition`
  - `notes`

Collection browser and API surfaces stay summary-first even though storage is
per-copy. Identical owned copies are grouped by user, game, selected print,
finish, condition, and notes, then exposed as grouped summaries with:

- `copy_count`
- `quantity` as a compatibility alias for `copy_count`
- finish-aware unit pricing
- estimated USD value
- valuation status (`priced`, `missing_finish`, `missing_price`)

For MTG, new collection entries are expected to reference a local catalog print through `catalog_print_id`. The catalog-backed flow derives `name`, `set_code`, and `collector_number` from that print. Manual entries remain available for non-MTG and fallback records.

Condition-aware valuation currently uses Scryfall print prices as a Near Mint
reference. Owned-copy value is derived from the selected print's normalized
finish-specific USD price plus a local condition multiplier. Legacy migrated
rows may retain `finish = unknown`; those rows stay unvalued until the owner
selects a finish.

## Premium analytics

Premium analytics are currently operator-gated rather than self-serve:

- `users.product_tier` is the persisted source of truth for the current free-versus-premium split, and the `:analytics` capability is derived from that tier
- signed-in admins manage that access from `/admin` under Product Access as the primary operator workflow
- `mix users.grant_analytics user@example.com` remains available as a compatibility and recovery command when the browser admin flow is unavailable
- `/analytics` lives in the authenticated browser pipeline and the existing `live_session :require_authenticated_user` because it is a signed-in LiveView surface, not a versioned API endpoint
- free signed-in users stay on `/cards`, do not see the analytics navigation entry, and are redirected back to `/cards` if they guess the URL
- the page reads persisted daily snapshot rows, backfills today's snapshot on first entitled page load when missing, and renders bounded history, movers/losers, and concentration without a client-side chart dependency
- billing-backed plan catalog, self-serve checkout, and subscription synchronization remain future work; today's operator-managed tier model is intentionally explicit about that boundary

## Deck lab

Decks now include a signed-in playtest deck lab on `/decks/:id`:

- the page stays in the authenticated browser pipeline and the existing `live_session :require_authenticated_user` because it is a signed-in LiveView surface, not a versioned API endpoint
- the primary deck workspace is visual first: command-zone cards have a dedicated slot, mainboard stacks wrap vertically by the selected grouping mode, and card actions stay attached to cards rather than long side panels
- the Commander playtester is browser-only and ephemeral; it starts from the deck page, selects exactly three other owned Commander decks as local AI opponents, and does not persist sessions, expose replays, or add a public API
- playtester startup is readiness-gated across all four selected decks using Commander construction, catalog readiness, banlist provenance, and explicit rules capability coverage
- old curated or partial-catalog environments show catalog-insufficient and unsupported-card states instead of claiming full Commander simulation; a full `default_cards` seed or snapshot can satisfy the catalog-readiness portion
- playtester sessions use the rules-engine action path for the human seat and deterministic same-rules AI policies for opponent seats; hidden opponent zones render as counts until cards become public
- deck mutations, page remounts, and selected-deck fingerprint changes clear or stale-mark active browser sessions before further actions can apply
- the deck detail page also supports preview-first deck import and bulk edit from pasted text or a single `.txt`, `.dec`, `.deck`, or `.list` upload
- the first import slice accepts the broad line-oriented text shape used by common MTG deck sites: quantity plus card name, optional set/collector hints, and `Deck`, `Sideboard`, `Maybeboard`, and `Commander` headers
- import apply modes are explicit: add to existing quantities, replace only imported sections, or replace the entire persisted deck list; stale previews are rejected before any rows are deleted
- CSV, MTGO `.dek`, extensionless files, non-UTF-8 files, and oversized uploads are rejected rather than partially interpreted
- the current surface adds no new telemetry contract; inspection stays in the LiveView UI and focused tests

For local browser checks, start the app, sign in, open any Commander deck at
`/decks/:id`, use the import controls only to preview until saving, select
three Commander opponent decks in the Playtester panel, and start the session
only after the readiness badge is ready. The deck canvas should remain the
primary viewport surface; the playtester panel should stay below it and fit at
desktop and mobile widths without horizontal scrolling.

## MTG catalog and Scryfall sync

Grimoire uses Scryfall's bulk data as the canonical MTG metadata source.

That is the intentional choice for the current pre-market-fit phase. The
longer-term source strategy is documented in
[`docs/catalog-source-roadmap.md`](docs/catalog-source-roadmap.md): keep
Scryfall active now, introduce provider boundaries before lock-in, and only
start a metadata-source migration when commercialization becomes real. If that
happens, MTGJSON is the current leading replacement target for metadata, while
Gatherer remains a permission-gated future option rather than an active plan.

- End-user MTG search and detail views read from the local Postgres catalog, not from live per-request Scryfall search traffic.
- The first implementation imports Scryfall's `default_cards` dataset only.
- Local development starts from committed MTG seeds under `src/priv/catalog/mtg`, including both card-print data and the full Scryfall `/sets` payload.
- The committed card seed now includes every valid print row from Scryfall's `default_cards` dataset so Commander-only, supplemental, and older cards are locally available for deck building.
- The refreshed June 1, 2026 seed manifest records `37,474` Oracle cards, `114,166` prints, `61,400` Standard-family prints, `1,041` sets, and `84` mana symbols.
- Standard release families are still resolved from `core` and `expansion` sets plus `parent_set_code` links, but they are metadata for ranking, counters, grouping, and featured-print preference rather than an inclusion gate.
- Catalog imports record `selection: full_default_cards` when they satisfy the full local Commander catalog-readiness contract. Older curated imports remain browseable but do not satisfy Commander readiness.
- Snapshot refreshes use the same full `default_cards` selection, but keep the downloaded file outside git in a host cache shared by native and Docker workflows.
- The full `/sets` payload is cached alongside `default_cards`, and the committed `sets_seed.json` keeps bootstrap offline.
- The full Scryfall print payload is stored as JSONB so the app keeps print-level detail without over-normalizing the first slice.
- `catalog_prints` also stores normalized finish availability and market-price fields (`price_usd`, `price_usd_foil`, `price_usd_etched`, `price_eur`, `price_eur_foil`, `price_tix`) so collection validation and valuation do not need to parse raw payload JSON at read time.
- Bulk metadata and downloads use `Req` with an explicit `User-Agent` and `Accept` header.

Planning size reference from Scryfall's bulk metadata on June 1, 2026:

- `default_cards`: `539,053,847` bytes
- `oracle_cards`: `173,123,891` bytes
- `all_cards`: `2,510,039,178` bytes
- `rulings`: `24,961,398` bytes

The local MTG browser/API flow uses only `default_cards` in this phase. That gives print-level identity and detail without paying the `all_cards` storage and import cost.

Catalog commands:

```bash
mix catalog.bootstrap mtg
mix catalog.sync mtg
mix catalog.sync mtg --force
mix catalog.sync mtg --from-file /path/to/default-cards.json[.gz]
mix catalog.seed.refresh mtg
mix catalog.seed.refresh mtg --from-file /path/to/default-cards.json[.gz]
```

Use `mix catalog.bootstrap mtg` for the committed full development seed and `mix catalog.sync mtg` for the full snapshot path. `mix catalog.sync mtg` now queues a persisted catalog-refresh job instead of running the import inline. Broader MTG catalog work keeps its own weekly `@weekly` snapshot cadence, while a separate daily `@daily` smart-signal worker conservatively evaluates persisted Scryfall-first evidence, including `default_cards` metadata and released `/sets` deltas, and either queues, reuses, skips, or fails closed against that same snapshot path. Signed-in admins can use the browser operator console at `/admin` to queue three card-data power tools against that seam: snapshot refresh, local snapshot import from validated server-local file paths, and committed-seed refresh. `/admin` also renders the newest persisted smart-signal evaluations without evaluating signals on page load. Bootstrap reimports the committed seed automatically when the checked-in card or set seed metadata changes. Downloaded full snapshot files are cached outside git under `~/.cache/grimoire/catalog` by default. Override that with `GRIMOIRE_CATALOG_CACHE_DIR` if needed.

MTG pricing refresh is now a separate persisted path. Oban schedules the `:pricing_refresh` worker on a daily `@daily` cadence, and signed-in admins can queue the same pricing-only job from `/admin` when they need an on-demand refresh. That worker updates normalized price and finish-availability columns plus the pricing slice of the stored Scryfall payload; it does not rerun the broader catalog import path. Catalog refresh drill-down now lives at `/admin/jobs/:id`, where operators can inspect linked import counts, source timestamps, warning summaries, and failure details without correlating Oban rows and `catalog_imports` by hand. When a smart-signal evaluation queued or reused snapshot work, the Card Data subsection links that decision back to the same `/admin/jobs/:id` drill-down.

Operator caveats are explicit by design: pricing-only work requires a completed catalog import first, so the `/admin` pricing button stays disabled until local prints exist. Duplicate incomplete pricing jobs reuse the existing persisted job instead of stacking new work. If the upstream `default_cards` dataset has not changed, the refresh records a `skipped` audit row instead of pretending new prices arrived.

User-facing value surfaces only claim what the app can prove. Collection value on `/cards` and premium analytics on `/analytics` read the latest successful or skipped pricing audit row and classify pricing as fresh within 24 hours, stale after that window, or missing when no successful pricing refresh has completed yet.

Native `mix setup` still bootstraps the committed MTG development seed by default. The Docker-first workflow keeps MTG catalog bootstrap explicit so the web app can start without waiting for a large import.

Roadmap guardrails:

- Scryfall remains acceptable until market fit and monetization are proven.
- New catalog work should prefer normalized domain fields over deeper coupling
  to raw Scryfall payload shape.
- Future commercialization work should split metadata, valuation, and imagery
  into provider-specific boundaries instead of assuming one upstream supplies
  everything.

## REST API

The public API is versioned under `/api/v1`.

Current endpoints:

- `GET /api/health`
- `GET /api/openapi`
- `GET /api/v1/catalog/mtg/cards`
- `GET /api/v1/catalog/mtg/cards/:id`
- `GET /api/v1/catalog/mtg/cards/:id/prints`
- `GET /api/v1/catalog/mtg/prints/:id`
- `POST /api/v1/admin/catalog/mtg/import`
- `GET /api/v1/cards`
- `POST /api/v1/cards`
- `GET /api/v1/cards/:id`
- `PATCH /api/v1/cards/:id`
- `DELETE /api/v1/cards/:id`

`GET /api/v1/catalog/mtg/cards` supports:

- optional `q`
- browse mode when `q` is empty or `*`
- `sets[]`
- `rarities[]`
- `colors[]`
- `types[]`
- pagination metadata through `page`, `has_more`, and `next_page`

Set and rarity filters now use same-print semantics: a card is returned only when one imported local print satisfies the active print-scoped filters together. Search responses also expose a `display_print` so filtered results can present the matching print instead of an unrelated featured print.

Collection responses are grouped-summary based:

- persisted MTG copies are stored individually
- `/api/v1/cards` and `/api/v1/cards/:id` return grouped summaries over identical copies
- `quantity` remains present as a compatibility alias for `copy_count`
- collection payloads include finish, condition-aware pricing, and valuation status
- additive localized display fields are included alongside raw machine-readable
  date and price fields

Current OIDC/OAuth surface:

- `GET /.well-known/openid-configuration`
- `GET /openid/authorize`
- `GET|POST /openid/userinfo`
- `GET /openid/jwks`
- `POST /oauth/token`
- `POST /oauth/revoke`
- `POST /oauth/introspect`

### Local OIDC signing-key lifecycle

Grimoire persists one OAuth/OIDC signing pair per client in Postgres. Repository-owned provisioning creates RSA-3,072 keys with exponent 65,537, publishes only the public component through JWKS, and keeps a compliant key stable across seed reruns and clean restarts. Existing RSA keys must be at least 2,048 bits. Ordinary setup preserves a compliant pair and refuses to repair a present weak, malformed, mismatched, or ambiguous pair silently.

Application startup audits persisted signing state immediately after the repository starts and before Oban, PubSub, or the HTTP endpoint. A noncompliant pair therefore stops normal provider use with fixed remediation guidance. Keep the application stopped and run the standalone, secret-free audit instead:

```bash
mix grimoire.oidc.audit_signing_credentials
mix grimoire.oidc.audit_signing_credentials --format json
```

The audit starts application configuration, JOSE, and one temporary repository connection; it does not start Grimoire, Phoenix, Oban, Boruta, or the Boruta cache. An empty provider store passes so the first seed can create the strong documentation client.

The rotation command is a one-time local remediation path for the known weak documentation-client key, not a routine online rollover mechanism. Before running it:

1. Stop Phoenix, `app-init`, schedulers, and every other database user.
2. Require a fresh audit matching the approved single-client, seven-scope, zero-`oauth_tokens` inventory. Any drift requires a new compatibility decision.
3. Create a PostgreSQL custom-format backup outside Git with mode `0600`.
4. Bootstrap a fresh, isolated PostgreSQL 16 cluster (not another database in the source cluster), restore with `pg_restore --exit-on-error --single-transaction`, and verify roles and permissions, schema and migrations, sequences, aggregate counts, client configuration, and secret-bearing record-family fidelity without printing their values.
5. Record the Repository Owner's execution-time acknowledgement that old ID tokens will stop verifying immediately and that serving-state recovery is forward-only.

Only after that evidence exists, run:

```bash
mix grimoire.oidc.rotate_signing_credentials \
  --ack-stopped-writers \
  --ack-fresh-isolated-restore \
  --ack-approved-inventory \
  --ack-old-id-token-invalidation \
  --ack-forward-only-recovery
```

The flags assert that the external gates were completed; they do not create or verify the backup themselves. Rotation opens one temporary connection, refuses other database sessions or an active application/provider cache, rechecks inventory under locks, and changes only the key-associated fields plus the row timestamp in one transaction. After commit, start the exact code normally so Boruta begins with an empty cache and loads the replacement key.

There is no retained-key ring or overlap: the old public key disappears from JWKS at commit, so old ID tokens become unverifiable immediately. Rotation does not intentionally change client registration, opaque OAuth credentials, browser sessions, users, or external identities. Create and restore-test a mode-`0600` successor backup before separately approving best-effort deletion of the pre-rotation copy. That deletion is logical retirement, not forensic erasure from database pages, WAL, Docker storage, filesystem snapshots, or unknown backups. If the weak-key backup is ever needed, restore it only in isolation, rotate it forward again, and verify the strong state before provider use; do not restore the weak key to a serving database.

This procedure is limited to Grimoire's local-only hobby footprint. It provides no hosted secret management, external-consumer compatibility window, multi-instance coordination, graceful rollover, or production deployment protocol. A hosted or externally consumed provider requires a separate key-ring and operations design.

Interactive API docs are served at `/api/docs`.

The MTG catalog search is now browse-first and concept-first:

- empty query or `*` enters browse mode immediately
- typing updates results progressively
- results are Oracle-card concepts, not duplicate print rows
- filters can narrow by sets, rarity, color identity, and card type
- infinite scroll loads additional pages without numbered pagination
- mana costs render from a committed local Scryfall symbology seed instead of text pills
- color identity and Oracle text both render with local Scryfall symbol metadata instead of letter chips or raw `{...}` tokens
- unreleased preview cards remain discoverable, but released cards win tie-breaks in browse ordering
- Oracle-card detail remains concept-first, but print selection now flows into a dedicated print page at `/catalog/mtg/prints/:id`
- print rows are navigation targets, not action menus, so the browser can show print-specific imagery and metadata before a collection add/edit action
- the safe add path is `catalog search -> concept detail -> print detail -> collection form`
- concept detail may also surface `Add this print` when the currently featured print is already the trusted print being confirmed
- print detail and the collection form both repeat print-identifying metadata plus current market price so the owner can confirm the exact print before saving
- changing the selected print during add or edit intentionally restarts the collection form against that new print instead of carrying unsaved fields across silently
- `Add this print` always opens the full collection form with `catalog_print_id`; it never quick-saves directly from catalog pages

The Oracle-card detail page stays card-centric instead of surfacing internal identifiers:

- concept metadata focuses on mana cost, type line, Oracle text, keyword mechanics, and color identity
- a featured print is shown as a visual preview, not the identity of the card itself
- multi-face cards let the viewer switch faces without leaving the detail page or image modal
- local gameplay prints are grouped into print families, with base prints shown before nested local variants
- art and memorabilia-style special prints stay collapsed by default
- released cards show a 13-format legality table, while preview-only cards show release-state messaging instead of a misleading legality matrix
- print detail also shows normalized market prices by available finish and currency when Scryfall price data is present
- user-facing market-price displays intentionally omit `TIX` and show only the
  locale-selected source currency with fallback when that currency is absent

Authenticated MTG browser routes now live under the signed-in LiveView session:

- `/catalog/mtg/cards`
- `/catalog/mtg/cards/:id`
- `/catalog/mtg/prints/:id`

The premium analytics dashboard at `/analytics` follows the same browser/auth boundary: it stays inside the authenticated browser pipeline plus the existing `live_session :require_authenticated_user` because it is a signed-in LiveView feature, not part of the versioned API surface.

The assembled operator console now lives at `/admin` under a dedicated admin-only LiveView session. It is intentionally domain-grouped (Pricing, Card Data, Product Access, Usage). Pricing is live with daily freshness state, recent persisted pricing jobs, cross-domain refresh health, and safe retry/cancel controls for eligible jobs once catalog data exists. Card Data shows weekly snapshot freshness, recent catalog-refresh history, browser power tools for snapshot refresh, local snapshot import, and seed refresh, plus a bounded Smart signals subsection with decision badges, reason summaries, timestamps, honest degraded copy, and linked `/admin/jobs/:id` evidence when snapshot work was queued or reused. Product Access is live with user lookup, current tier/capability display, and browser-managed free-versus-premium plus internal admin updates. Usage is live with bounded summaries and recent activity merged from persisted product events and analytics snapshots, plus honest degraded-state messaging when one telemetry seam fails closed.

Localization is currently formatting-focused rather than translation-focused:

- browser, API display fields, and account email rendering resolve locale in
  this order: saved user preference, `Accept-Language`, then `en-US`
- dates render in locale-aware English formats
- market prices use one locale-selected source currency without exchange-rate
  conversion (`USD` for `en-US`, `EUR` for `en-GB`, each with fallback)
- raw API fields stay unchanged; localized display fields are additive

## Running locally

### Docker-first workflow

1. Copy `.env.example` to `.env` if you want local overrides.
2. Start the app and database:

```bash
docker compose up --build
```

3. Visit [http://localhost:4000](http://localhost:4000).
4. Open the API docs at [http://localhost:4000/api/docs](http://localhost:4000/api/docs).

The default Docker workflow now runs local app initialization first, then starts Phoenix without auto-importing the MTG catalog. When you want the committed development seed, run:

```bash
docker compose --profile catalog run --rm catalog-bootstrap
```

For the full local snapshot from Docker, run:

```bash
docker compose --profile catalog run --rm catalog-sync
```

The default compose stack now starts:

- `app-init`, a one-shot local setup service that runs `./scripts/prepare_mix_env.sh && mix assets.setup && mix assets.build && mix ecto.setup`
- `web`, which only runs Phoenix
- `db`
- `oidc`

`app-init` still handles database creation, migrations, OAuth/OIDC foundation seeding, asset setup, and asset builds. The MTG catalog bootstrap is now explicit so the web app can come up immediately without being blocked by a large import. `GRIMOIRE_DATABASE_URL` inside the container still points at the `db` service rather than a host-level `DATABASE_URL` that points at `localhost`. The full snapshot cache is mounted from `~/.cache/grimoire/catalog` on the host into `/catalog-cache` inside the container so Docker and native commands can share the same Scryfall bulk download.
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

`mix setup` now bootstraps the committed MTG catalog seed after database setup. Run `mix catalog.sync mtg` separately if you want the full local snapshot.

## Database bootstrap

Database setup is part of the standard aliases:

```bash
mix ecto.setup
mix run src/priv/repo/seeds.exs
```

The seed script creates:

- the initial OAuth scopes
- the first-party Grimoire public PKCE client used by Swagger UI and future first-party OIDC clients

It does not create admin users. Bootstrap the first internal admin, or recover admin access when the browser operator flow is unavailable, with:

```bash
mix users.promote_admin user@example.com
```

Once an admin can sign in, `/admin` -> Product Access is the primary workflow for ongoing free-versus-premium and internal admin changes. Admin users can then open `/admin` to inspect cross-domain refresh health, review daily pricing freshness, queue pricing-only refresh once a catalog import exists, run broader card-data power tools for snapshot refresh, validated local snapshot import, or seed refresh, inspect bounded smart-signal evaluations that queue, reuse, skip, or fail closed against the existing snapshot path, safely retry or cancel eligible persisted refresh jobs, review bounded usage summaries and recent activity from product events plus analytics snapshots, and manage product access from the browser. The browser drill-down at `/admin/jobs/:id` links each catalog refresh job back to its import audit counts, source timestamps, warnings, and failures, and queued or reused smart-signal rows in `/admin` link back to that same drill-down. The CLI and admin API remain compatibility surfaces for the same broader-catalog seam: `mix catalog.sync mtg` enqueues a persisted snapshot-refresh job, and OAuth clients with the `catalog:admin` scope can call `POST /api/v1/admin/catalog/mtg/import` to enqueue seed or snapshot refresh work through the versioned API. Pricing refresh does not yet have a parallel public API or mix task; the manual operator control lives in the admin UI. Billing-backed plan catalog, self-serve checkout, subscription synchronization, and broader smart-signal families remain explicit future work rather than hidden gaps in the current console.

Premium analytics currently map to the premium product tier. Manage that from `/admin` -> Product Access during normal operations. Use the CLI command only as a compatibility and recovery surface when the browser workflow is unavailable:

```bash
mix users.grant_analytics user@example.com
```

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
- Playwright integration coverage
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

- pricing and market intelligence beyond the current daily pricing-refresh substrate and freshness surfaces
- billing-backed plan catalog, self-serve checkout, and subscription-provider synchronization that would replace today's operator-managed free/premium updates
- full deckbuilding rules-engine coverage beyond the current browser-only Commander playtester foundation
- marketplace integrations
- organizations and team-level authorization
- dynamic client registration
- non-auth-code OAuth grants
