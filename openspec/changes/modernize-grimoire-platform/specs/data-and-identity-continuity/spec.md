## ADDED Requirements

### Requirement: Existing PostgreSQL data is adopted in place
The target SHALL preserve PostgreSQL 16, existing table and column meanings, UUIDs, catalog identifiers, extension-backed behavior, and audit history through a fingerprint-gated EF baseline and additive expand/contract migrations.

#### Scenario: An existing installation adopts EF migrations
- **WHEN** its normalized schema exactly matches the reviewed manifest
- **THEN** the baseline is recorded without replaying schema creation and later migrations run through a controlled one-shot job rather than web startup

#### Scenario: The schema fingerprint differs
- **WHEN** required tables, types, extensions, indexes, constraints, or semantics differ from the manifest
- **THEN** adoption stops before mutation and reports the mismatch for explicit remediation

### Requirement: Canonical principal and linking invariants survive
Every existing `users.id` SHALL remain the canonical subject; external identities SHALL match exact stored issuer and subject; email SHALL never auto-merge accounts; and ownership, last-sign-in-method, last-admin, tier, and admin checks SHALL remain server-authoritative.

#### Scenario: An external identity email matches another user
- **WHEN** an upstream claim presents an email already owned by a different principal
- **THEN** the system requires the verified linking flow and never changes account ownership from email equality alone

#### Scenario: The final administrator is demoted concurrently
- **WHEN** concurrent requests could remove the last internal administrator
- **THEN** a transactionally safe constraint or lock prevents the invariant from being violated

### Requirement: Domain storage semantics remain compatible
The migration SHALL preserve catalog concept/print identity, per-physical-copy collection storage or an explicitly approved exact transformation, grouped-card public behavior, valuation rules, analytics snapshot uniqueness, deck ownership and uniqueness, stale-safe import, rules/banlist snapshots, and job audit links.

#### Scenario: Collection results are compared cross-runtime
- **WHEN** Phoenix and .NET read the same physical-copy rows
- **THEN** grouping, representative identity, copy count/quantity alias, finish/condition valuation, missing-price behavior, ordering, and owner isolation match the frozen contract

### Requirement: Browser credentials cross by reauthentication, not token copying
Phoenix session cookies, opaque Boruta tokens, authorization codes, refresh tokens, plaintext client secrets, and private signing keys SHALL NOT be imported into ASP.NET security stores.

#### Scenario: Browser session ownership switches
- **WHEN** the .NET browser-auth boundary becomes authoritative
- **THEN** users reauthenticate through an announced flow and outstanding magic-link/email-change tokens are either honored by a bounded legacy bridge or explicitly invalidated and reissued

### Requirement: OAuth and OIDC public compatibility is deliberate
The target authorization server SHALL preserve the issuer, canonical `sub`, client IDs, exact redirect URIs, scopes, and documented endpoint compatibility until an explicitly versioned change says otherwise, while rotating secrets and adopting compliant signing material.

#### Scenario: Signing keys rotate at provider cutover
- **WHEN** new compliant signing credentials become active
- **THEN** old public keys remain published for the maximum old validation lifetime, private keys are not copied, affected clients reauthenticate, and the current 1,024-bit RSA key risk is remediated before any release relies on that provider

#### Scenario: A public client uses PKCE
- **WHEN** a new authorization flow begins
- **THEN** S256 is required and legacy plain-PKCE support is handled only through an explicit compatibility/deprecation decision

### Requirement: API v1 remains a measured compatibility boundary
The migration SHALL preserve `/api/v1` methods, status codes, headers, scopes, snake-case envelopes, UUIDs, nullability, decimal strings, localization, pagination, ordering, and ownership behavior unless a separately versioned change is approved.

#### Scenario: Router and existing OpenAPI disagree
- **WHEN** characterization confirms the undocumented collection PUT route or another drift
- **THEN** the program records an explicit preserve, deprecate, or remove decision before freezing parity tests

### Requirement: Cutover has reconciled and recoverable data
Production cutover SHALL require a restorable backup, point-in-time recovery evidence, row counts and canonical digests, integrity/ownership audits, a single active scheduler, drained legacy jobs, and a rehearsed application-routing rollback.

#### Scenario: A canary fails after additive writes
- **WHEN** all .NET writes remain Phoenix-readable and no identity point-of-no-return has passed
- **THEN** traffic routes back to the complete Phoenix feature without attempting a destructive database down-migration

