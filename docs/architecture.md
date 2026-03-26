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

## Data Model

- `users` stores the canonical account record.
- `external_identities` stores issuer/subject links and the claims needed for auditing and account recovery.
- `cards` stores collection entries owned by a user.
- OIDC provider tables store client registration, scopes, and tokens in Postgres.

## Authorization Model

Authorization is intentionally small in the foundation phase:

- card ownership is per-user
- API access is checked by bearer token scope
- browser access is checked by session auth and route/live-session boundaries

There are no roles, organizations, or delegated admin concepts yet.

## API Strategy

- REST endpoints are versioned under `/api/v1`.
- The OpenAPI contract is generated from the Phoenix app and checked in CI.
- Public docs should explain the request/response shape and the auth scheme together.

Current envelope conventions:

- successful resource responses use `data`
- validation and authorization failures use `errors`
- OAuth2/OIDC token responses follow their protocol-defined payloads

## Development Topology

- `docker-compose.yml` provides the default local workflow.
- The app container runs Phoenix against a Postgres service.
- An optional `oidc` profile starts a local external OIDC provider for interoperability testing.
- Phoenix source, config, tests, assets, and `priv` contents live under `src/` to keep the repository root focused on repo-level tooling and documentation.

## Seeded Defaults

The seed script establishes the first OAuth foundation:

- initial scopes: `openid`, `profile`, `email`, `cards:read`, `cards:write`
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
- Background jobs
- Sync/import pipelines
- Pricing and market intelligence
- Mobile-native clients
