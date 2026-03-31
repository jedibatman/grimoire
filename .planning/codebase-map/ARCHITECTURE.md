# Architecture Map

## Top-Level Shape

Grimoire is one Phoenix application with three public responsibilities:

- browser UI
- versioned REST API
- first-party OAuth2/OIDC provider

The app is intentionally server-rendered and LiveView-first.

## Main Boundaries

### Accounts

Core files:

- `src/lib/grimoire/accounts.ex`
- `src/lib/grimoire/accounts/user.ex`
- `src/lib/grimoire/accounts/external_identity.ex`
- `src/lib/grimoire/accounts/user_token.ex`
- `src/lib/grimoire/accounts/user_notifier.ex`

Responsibilities:

- canonical `User` record
- magic-link access flow
- external identity linking through OIDC claims
- session token issuance/revocation
- email confirmation and linking flows
- locale preference persistence

Key architectural constraint:

- external identities are never auto-merged by email alone

### Catalog

Core files:

- `src/lib/grimoire/catalog.ex`
- `src/lib/grimoire/catalog/oracle_card.ex`
- `src/lib/grimoire/catalog/print.ex`
- `src/lib/grimoire/catalog/catalog_set.ex`
- `src/lib/grimoire/catalog/import.ex`
- `src/lib/grimoire/catalog/card_presentation.ex`

Responsibilities:

- local MTG catalog readiness
- seed bootstrap and snapshot sync
- concept-first search/browse over Oracle cards
- print retrieval and grouping
- print-family variation handling
- featured/display print selection
- normalized market prices and finish availability

Key data model split:

- `catalog_oracle_cards`
  - concept-level card identity
- `catalog_prints`
  - print-level identity and metadata
- `catalog_sets`
  - set metadata and family relationships
- `catalog_imports`
  - import lifecycle and provenance

### Collection

Core files:

- `src/lib/grimoire/collection.ex`
- `src/lib/grimoire/collection/card.ex`
- `src/lib/grimoire/collection/card_summary.ex`
- `src/lib/grimoire/collection/valuation.ex`

Responsibilities:

- one row per owned physical copy
- grouped summary views over identical copies
- create/update/delete via grouped semantics
- finish-aware and condition-aware valuation
- attach catalog print data to collection summaries

Important storage rule:

- persistence is per-copy
- browser/API surfaces are grouped summaries

## Router and Request Boundaries

Primary router: `src/lib/grimoire_web/router.ex`

Pipelines:

- `:browser`
  - session, CSRF, current scope, locale assignment
- `:api`
  - JSON accepts and OpenAPI spec
- `:api_access_token`
  - bearer-token actor resolution and locale assignment
- `:boruta_browser`
  - Boruta browser user assignment

Live session boundaries:

- `:require_authenticated_user`
  - authenticated browser surfaces, including MTG catalog and collection
- `:current_user`
  - session-aware public auth screens

Important route split:

- browser and LiveView catalog routes live under authenticated browser sessions
- catalog/admin import API stays in versioned bearer-token pipelines
- first-party OIDC provider routes are split between browser and API scopes

## Auth and Session Flow

Primary auth helper: `src/lib/grimoire_web/user_auth.ex`

What it centralizes:

- user login/logout
- remember-me behavior
- session renewal
- current-scope assignment
- locale preservation in session
- LiveView `on_mount` auth and scope setup

Important session characteristics:

- locale is preserved across renewals/logouts
- login seeds locale from saved preference or request headers
- session reuse is intentionally different for the same user vs a new user

## Browser UI Structure

Main LiveView areas:

- `src/lib/grimoire_web/live/catalog_live`
  - MTG browse, concept detail, print detail
- `src/lib/grimoire_web/live/card_live`
  - collection list, show, and form flows
- `src/lib/grimoire_web/live/user_live`
  - login, confirmation, registration, account settings

Component layers:

- `src/lib/grimoire_web/components/core_components.ex`
  - shared forms, table, flash, modal primitives
- `src/lib/grimoire_web/components/catalog_components.ex`
  - MTG-specific presentational pieces
- `src/lib/grimoire_web/components/layouts*`
  - app/root layout wrappers

## API Structure

Main controllers:

- `src/lib/grimoire_web/controllers/catalog_controller.ex`
- `src/lib/grimoire_web/controllers/card_controller.ex`
- `src/lib/grimoire_web/controllers/admin/catalog_import_controller.ex`
- OIDC/OAuth controllers under `controllers/openid` and `controllers/oauth`

JSON layers:

- `src/lib/grimoire_web/controllers/catalog_json.ex`
- `src/lib/grimoire_web/controllers/card_json.ex`
- `src/lib/grimoire_web/controllers/changeset_json.ex`

OpenAPI:

- `src/lib/grimoire_web/api_spec.ex`

Important API contract pattern:

- raw machine-readable fields stay raw
- user-facing locale-aware display fields are additive

## Data Flow

### MTG Catalog

1. Seed/bootstrap or sync task runs
2. Scryfall-derived data is normalized into local tables
3. Search/detail surfaces read from Postgres only
4. `CardPresentation` shapes raw/normalized print data into browser/API-friendly fields

### Collection

1. User selects or edits grouped summary
2. `Collection` context expands or replaces per-copy rows
3. grouped query recomputes current summaries
4. valuation is attached after the grouped fetch

### Locale

1. request/session/user preference is resolved by `AssignCurrentLocale`
2. locale is assigned to conn/socket
3. browser/API render paths use `Grimoire.Localization`
4. account mail delivery sets locale context before rendering mail text

## Cross-Cutting Integration Seams

Useful seams for future extraction or refactor:

- provider-neutral catalog ingestion boundary around `Grimoire.Catalog`
- valuation provider boundary around `Grimoire.Collection.Valuation`
- localization boundary around `Grimoire.Localization`
- auth/session boundary centralized in `GrimoireWeb.UserAuth`

These seams exist conceptually, but most implementation still lives in one app
and one database.
