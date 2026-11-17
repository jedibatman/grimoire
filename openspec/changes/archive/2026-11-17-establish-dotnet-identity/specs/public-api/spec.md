## MODIFIED Requirements

### Requirement: Bearer Actor and Scope Enforcement
The system MUST require a valid bearer access token for every `/api/v1/**` operation. The token subject MUST resolve to an existing internal user, and authorization MUST use the scopes granted to that token. Catalog reads SHALL require `catalog:read`; card reads SHALL require `cards:read`; card creates, updates, and deletes SHALL require `cards:write`; and catalog import SHALL require `catalog:admin` plus an internal administrator user.

On the target application, a valid bearer token MUST have been issued by the target's own configured issuer and signed by a target-provisioned key, and it MUST still have an active target token entry. A revoked, expired, or redeemed token, a token whose user no longer exists, and a token from any other runtime or issuer MUST be treated as invalid. The internal-administrator check MUST read the current persisted user rather than token claims. Target `/api/v1/**` operations MUST be protected only through the shared target bearer policies, which reproduce the envelopes below. Browser-session cookies MUST NOT satisfy them.

#### Scenario: Reject a missing or invalid bearer actor
- **WHEN** a caller invokes any `/api/v1/**` operation without a valid bearer token or with a token whose subject does not resolve to an internal user
- **THEN** the system returns `401`, sets `WWW-Authenticate` to `Bearer error="invalid_token"`, and returns a string `errors.detail` JSON value without executing the operation

#### Scenario: Reject a token without the required scope
- **WHEN** an authenticated caller invokes an operation without every scope required by that operation
- **THEN** the system returns `403`, sets `WWW-Authenticate` to `Bearer error="insufficient_scope"`, and returns string `errors.detail` plus string-array `errors.required_scopes` containing the missing operation scopes

#### Scenario: Reject a non-administrator catalog importer
- **WHEN** a caller has `catalog:admin` but the resolved internal user is not an administrator
- **THEN** `POST /api/v1/admin/catalog/mtg/import` returns `403` with an `errors.detail` JSON value and does not enqueue an import

#### Scenario: Authorize each resource class independently
- **WHEN** an authenticated caller has only one of `catalog:read`, `cards:read`, `cards:write`, or `catalog:admin`
- **THEN** the system authorizes only the operations assigned to that scope and does not infer one scope from another

#### Scenario: Present a revoked, expired, or foreign token to the target
- **WHEN** a caller presents to a target bearer policy a revoked, expired, or redeemed token, a token for a deleted user, a Phoenix-issued token, or a token signed by a key the target did not provision
- **THEN** the target returns the same `401` `invalid_token` envelope without executing the operation

#### Scenario: Present a browser session to a target bearer operation
- **WHEN** a browser with a valid target session cookie and no bearer token calls a target bearer-protected operation
- **THEN** the target returns the `401` `invalid_token` envelope

#### Scenario: Demote an administrator after token issuance
- **WHEN** a target token carrying `catalog:admin` is used after its user has lost internal-administrator status
- **THEN** a target administrator-protected operation returns `403` with `errors.detail`
