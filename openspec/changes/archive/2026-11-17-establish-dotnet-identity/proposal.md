## Why

The target .NET/Vue application still authenticates every request with a fixed Development-only bootstrap principal, so no later feature child can implement owner-scoped writes, `/api/v1` bearer access, or administrator behavior on the target. Phoenix and its Boruta provider are frozen, and the local-only scope removes any need to bridge their sessions or tokens, so target identity can now be built directly on isolated target state and proven before the single local cutover.

## What Changes

- Add an Accounts-owned cookie session handler with a server-side session store, the unified email magic-link access flow, reauthentication, logout, confirmed email change, locale settings, and the legacy registration redirect, all on the target origin.
- Adopt the existing `users` and `external_identities` table shape in place: create it on a clean target database, verify it against a checked-in manifest everywhere else, and keep stable user identifiers, emails, confirmation state, administrator flags, product tiers, locales, password hashes, and issuer/subject links. All new identity state lives in a target-owned `grimoire_identity` schema.
- Verify existing bcrypt hashes and rehash them to the ASP.NET Core password-hasher format on success; users with no stored hash can never sign in with a password.
- Add upstream OpenID Connect sign-in and authenticated linking for zero or more configured providers. External identities stay keyed by validated issuer and subject, and email alone never attaches an identity to an existing account.
- Add an OpenIddict first-party OAuth 2.0/OIDC provider at the baseline endpoint paths, with authorization code plus S256 PKCE, refresh-token rotation, revocation, introspection, UserInfo, discovery, and JWKS. Signing, encryption, and Data Protection keys are restart-durable in the target database.
- Re-register the built-in API documentation client from a checked-in local client manifest. No Phoenix client secret, key, or token is imported.
- Add server-side authorization policies: authenticated user, internal administrator, product capability, and per-scope bearer policies that resolve the current persisted user on every request. Add the `/api/v1` bearer error envelope for later feature children.
- **BREAKING** Remove the Development bootstrap principal. Startup refuses its obsolete configuration, and the bootstrap catalog endpoints require a real target browser session until `migrate-catalog-read-api` removes them.
- **BREAKING** The target never reads, copies, introspects, or honors Phoenix cookies, `users_tokens` rows, Boruta tokens, authorization codes, client secrets, or signing keys. Every user signs in again at cutover.
- Add a Development-only in-memory mail preview, a local administrator-promotion command, and rate limits on credential-bearing endpoints.

## Capabilities

### New Capabilities

<!-- None. Every enduring outcome lands in the capabilities that the umbrella handoff assigns to this child. -->

### Modified Capabilities

- `identity-and-access`: Adds target-scoped requirements for adopted identity persistence, session protection, legacy password rehash, external issuer binding, the OpenIddict provider, durable credentials, local client re-registration, server-side policies, cross-runtime artifact rejection, Development mail preview, abuse controls, and administrator provisioning. Scopes the Boruta-specific provider, client, and signing requirements to the Phoenix reference, and updates the session, recent-authentication, and password requirements where the target deliberately differs.
- `public-api`: The bearer actor and scope requirement now covers target-issuer validation, revocation, cross-runtime token rejection, and administrator checks against the current persisted user.
- `modern-dotnet-platform`: Removes the bootstrap identity allowance, adds the adopted identity persistence boundary and Accounts feature ownership, moves the bootstrap catalog probe onto real sessions, and splits the failure contract between Problem Details, the `/api/v1` envelope, and OAuth protocol errors.

## Impact

- Backend: a new `Features/Accounts` feature, the Accounts session, OpenIddict, and upstream OIDC authentication schemes, a writable adopted-identity context and `grimoire_identity` migrations, a Data Protection key table in `grimoire_platform`, and new `migrate` provisioning plus a `promote-admin` command.
- Frontend: sign-in, check-email, magic-link confirmation, reauthentication, settings, and external-approval routes; session-aware shell and catalog routes; antiforgery headers in the API adapter.
- Dependencies: OpenIddict 7.8.0 (server, validation, EF Core stores), with the EF Core pins raised to 10.0.14 or later on the 10.x line (G12); `Microsoft.AspNetCore.Authentication.OpenIdConnect`; an Infrastructure-owned Data Protection `IXmlRepository` (no Data Protection EF package); and a verify-only bcrypt library.
- Local delivery: target database grants for the adopted tables and the identity schema, Vite proxy routes for protocol paths, and browser tests that allow the target's HttpOnly cookies.
- Documentation: `README.md`, `docs/architecture.md`, and `AGENTS.md` change in the slices that make the behavior true, coordinated with `curate-current-state-documentation`.
- Phoenix code, the Phoenix database, and the canonical runtime are untouched. The only canonical access is one owner-approved, read-only identity-shape inspection.
