# Architecture Overview

Grimoire is designed around a narrow core: one Phoenix app, one Postgres database, one canonical internal user model, and OIDC-based identity flows that can support both external identity providers and Grimoire's own provider surface.

## Goals

- Keep the browser experience server-rendered and LiveView-first.
- Keep identity logic future-leaning without making the app depend on a separate auth service.
- Keep the collection domain generic enough for other trading card games while optimizing for Magic: The Gathering first.
- Keep the API versioned and documented from the start.

## System Boundaries

```mermaid
flowchart LR
  Browser["Browser / LiveView"]
  ApiClient["API Client"]
  ExternalIdP["External OIDC Provider"]
  App["Grimoire Phoenix App"]
  Db[("Postgres")]

  Browser --> App
  ApiClient --> App
  App --> Db
  App <-->|OIDC client flow| ExternalIdP
```

- The Phoenix app hosts the web UI, the REST API, and the first-party OIDC provider.
- The database stores users, collection records, and identity links.
- External identity providers are treated as inputs to the app, not as the source of truth for authorization.

## Runtime Topology

There is no separate frontend service and no separate identity server. The same Phoenix application is responsible for:

- LiveView browser UX
- JSON REST endpoints
- magic-link sign-in
- external OIDC relying-party callbacks
- first-party OAuth2/OIDC provider endpoints

That shape is deliberate. It keeps authN and authZ congruent while the product is still small enough to benefit from one deployable unit.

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

### Signing credential lifecycle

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

## Deck Building And Playtest Shape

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
- Public docs should explain the request/response shape and the auth scheme together.
- User-facing API payloads keep raw machine-readable dates and prices, then add
  localized display fields alongside them instead of replacing the underlying
  values.

Current envelope conventions:

- successful resource responses use `data`
- validation and authorization failures use `errors`
- OAuth2/OIDC token responses follow their protocol-defined payloads

## Development Topology

- `docker-compose.yml` provides the default local workflow.
- The app container runs Phoenix against a Postgres service.
- The default compose project includes a local external OIDC sidecar for interoperability testing.
- The one-shot `app-init` service prepares the Mix environment, sets up and builds assets, and runs `mix ecto.setup` before `web` starts.
- Phoenix source, config, tests, assets, and `priv` contents live under `src/` to keep the repository root focused on repo-level tooling and documentation.

## Seeded Defaults

The seed script establishes the first OAuth foundation:

- initial scopes: `openid`, `profile`, `email`, `catalog:read`, `catalog:admin`, `cards:read`, `cards:write`
- a first-party public PKCE client for the built-in docs and future first-party OIDC clients

## Delivery Gates

- Format checks
- Compilation with warnings treated as errors
- Tests
- Docs generation
- Docker image build verification
- OIDC interoperability smoke check

## Deferred Work

- Multi-tenant organization support
- Provider-neutral catalog ingestion and valuation/image boundaries
- Pricing and market intelligence beyond the current daily pricing-refresh substrate, freshness signals, and first operator console
- Billing-backed plan catalog, self-serve plan changes, checkout, and subscription-provider synchronization/webhooks
- Mobile-native clients
