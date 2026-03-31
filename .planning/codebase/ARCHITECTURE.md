# Architecture

## Product Topology

Grimoire is a single Phoenix application with three public responsibilities:

- browser UI
- versioned REST API
- first-party OAuth2/OIDC provider

It is intentionally LiveView-first, Postgres-first, and Docker-first.

## Core Domain Boundaries

### Accounts

Responsibilities:

- canonical `User` identity
- magic-link and session flows
- external OIDC identity linking
- locale preference persistence
- account mail delivery

Constraint:

- external identities are never auto-merged by email alone

### Catalog

Responsibilities:

- MTG bootstrap and sync orchestration
- concept-first card browsing
- print retrieval and print-family grouping
- normalized market-price and finish-availability data
- presentation shaping for browser and API

Important split:

- `catalog_oracle_cards` = concept identity
- `catalog_prints` = print identity
- `catalog_sets` = set metadata
- `catalog_imports` = import provenance and lifecycle

### Collection

Responsibilities:

- one row per owned physical copy
- grouped summaries for browser and API use
- finish-aware and condition-aware valuation
- linking owned cards to catalog prints when available

Storage rule:

- persistence is per-copy
- user-facing collection surfaces are grouped summaries

## Request and Session Boundaries

Router responsibilities are split across:

- browser pipeline with session, CSRF, current scope, and locale resolution
- API pipeline with versioned JSON and OpenAPI
- bearer-token API access pipeline
- Boruta browser pipeline for first-party OIDC flows

Authenticated LiveViews stay under `live_session :require_authenticated_user`.

## UI and Data Flow

Main LiveView areas:

- catalog browse and MTG detail
- collection list/show/form flows
- user auth and settings

Primary data path:

1. provider data is imported into local Postgres tables
2. runtime browser/API surfaces read from local tables only
3. presentation helpers normalize print, value, and locale-aware display data

## Future-Seam Summary

The most important seams for the roadmap are:

- provider-neutral catalog ingestion around `Grimoire.Catalog`
- valuation provider separation around `Grimoire.Collection.Valuation`
- locale-aware formatting around `Grimoire.Localization`
- centralized auth/session behavior in `GrimoireWeb.UserAuth`
