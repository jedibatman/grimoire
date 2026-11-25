## MODIFIED Requirements

### Requirement: Identity Persistence And Database Guard
The application SHALL store canonical users and linked external identities in the `users` and `external_identities` tables in `public`, described by the checked-in identity shape manifest, version 1, which covers both tables, their columns, types, nullability, defaults, checks, keys, indexes, the external-identity foreign key, and the `citext` extension, and has no `analytics_access` column. On a database where neither table exists, the migration role MUST create both exactly as the manifest describes. Where both exist, it MUST verify them against the manifest by exact set equality, so an extra column, index, constraint, trigger, rule, or row-security policy is a mismatch, and MUST NOT change them. It MUST refuse partial or mismatched state before any later migration step runs. The application MUST store user identifiers, case-insensitively unique emails, confirmation and last-login times, internal-administrator status, product tier, saved locale, password hashes, and issuer/subject links as given, without translating them. It MUST keep every other identity record in the application-owned `grimoire_identity` schema.

The database marker `grimoire_platform.database_marker` SHALL record the server identity, the database name, the identity manifest version, and the stamp time. On a database whose `public` schema has no relation (table, view, materialized view, sequence, or foreign table), `migrate` MUST apply the platform migrations and then create the identity tables and stamp the marker in one transaction, so an interrupted first run never leaves an unmarked relation in `public`.

Every runtime mode that opens the platform connection MUST run a guard before any DDL or DML. The guard MUST identify a database by the server's system identifier and the database name, and MUST fail closed with `identity_unreadable` when it cannot read the system identifier. The guard MUST refuse a database:

- whose marker is missing (`marker_missing`), except during a `migrate` run on a database whose `public` schema has no relation, which creates it;
- whose `public` schema has any relation and no marker (`unmarked_public_schema`);
- whose marker does not match the current server identity and database (`marker_mismatch`), except during a re-stamp run;
- whose marker names an identity manifest version the running code does not support (`marker_version_unsupported`).

The `migrate` mode MUST refuse with `migration_role_superuser`, before any DDL or DML, when its own role is a superuser.

The identity preflight (`migrate --print-database-identity`) MUST be read-only and outside these refusals: it MUST use the hardened read-only connection with the per-statement read-only command policy, run no migrations, refuse nothing, write nothing, and print only the server identity and database name.

The re-stamp run (`migrate --restamp-database-marker <server-identity>:<database>`) is the only way to use a restored backup of the application's database. It MUST name the server identity and database that the preflight printed, and MUST be refused with `restamp_identity_mismatch` when it names another. It MUST be exempt only from the marker-mismatch rule. It MUST require an existing marker (`restamp_marker_missing`), record the new identity and the previous identity, and verify the identity shape. Once the migration lock is held, it MUST be refused with `database_busy` while another session is connected to that database, counting every client backend and every session whose backend type the migration role cannot read. It then completes the remaining migration steps, including web-role grants and their fact check. A refused run MUST leave the database unchanged.

The web process MUST keep the platform readiness contract. While the platform database is unreachable or pending, it MUST start, fail readiness, and return `503` from identity, session, and protocol endpoints. Pending means platform migrations not applied, a missing marker on a database whose `public` schema has no relation, a missing credential, or a held migration lock. Until the guard, shape check, and credential audit pass, the web process MUST NOT write to the platform database, MUST treat every session cookie as anonymous, MUST start no background maintenance, MUST skip the authentication middleware, so no OpenIddict handler runs and every Accounts session handler returns no result, MUST return `503` from protocol, upstream-callback, and `/api/v1` paths, and MUST keep rechecking. Those `503` responses MUST use the public API `errors` envelope on `/api/v1/**`, an OAuth-style error body on the JSON protocol endpoints, and `urn:grimoire:problem:identity-unavailable` Problem Details on every other gated path, and the authorization endpoints MUST NOT redirect. When the checks pass, the gate MUST open without a restart. The web process MUST refuse to start against a reachable database that fails the guard (with `identity_shape_mismatch` for a shape failure and `credential_audit_failed` for a credential failure), and MUST exit with a non-zero status when it finds such a failure after startup.

#### Scenario: Create the identity shape on an empty database
- **WHEN** the migration role runs against a database whose `public` schema has no relation
- **THEN** it creates both tables, their constraints, and the `citext` extension exactly as the manifest describes, stamps the marker with the server identity, database name, and manifest version in the same transaction, and then applies the `grimoire_identity` migrations

#### Scenario: Verify an existing matching shape
- **WHEN** the migration role runs again against a marked database whose identity tables match the manifest
- **THEN** it records no DDL against those tables and continues with the `grimoire_identity` migrations

#### Scenario: Refuse a drifted or partial shape
- **WHEN** either identity table is missing while the other exists, or any manifest element differs
- **THEN** migration stops before later steps with a redacted diagnostic naming the object class, and the web process refuses to start against that database

#### Scenario: Refuse an unmarked database with relations
- **WHEN** the migration role or web process runs against a database without a marker whose `public` schema has any relation, such as a database built by another application
- **THEN** it refuses with `unmarked_public_schema` before any write, and before-and-after dumps of that database are byte-identical

#### Scenario: Refuse a superuser migration role
- **WHEN** `migrate` runs with a connection whose role is a superuser, even against an empty database
- **THEN** it refuses with `migration_role_superuser` and creates nothing

#### Scenario: Retry an interrupted first run
- **WHEN** the first `migrate` run on an empty database stops after the platform migrations and before the identity step commits
- **THEN** the `public` schema still has no relation and no marker exists, and the next `migrate` run creates the identity shape and stamps the marker

#### Scenario: Run a writing one-shot mode against an unmarked database
- **WHEN** the administrator promotion, `grant-analytics`, `catalog-bootstrap`, `catalog-sync`, `jobs`, `rules-ingest`, or `banlist-ingest` mode runs against a database whose marker is missing or does not match
- **THEN** it refuses before writing

#### Scenario: Start the web process before the database is ready
- **WHEN** the web process starts while the platform database is unreachable or pending, including while the migration role still holds its lock or has not yet provisioned credentials
- **THEN** liveness succeeds, readiness fails, and identity, session, and protocol endpoints return `503` until the guard, shape check, and credential audit pass

#### Scenario: Start the web process against a failing database
- **WHEN** the web process starts against a reachable database that fails the guard, the identity shape, or the credential audit
- **THEN** startup fails with a redacted diagnostic

#### Scenario: Serve a session cookie before the gate opens
- **WHEN** a request with a session cookie reaches the web process while the platform database is reachable but its migrations are pending
- **THEN** the request is anonymous, no session row or Data Protection key is written, and the response is not a `500`

#### Scenario: Open the gate after migration
- **WHEN** the web process started against a pending database, served readiness and session-status requests, and the migration role then completes
- **THEN** without a restart the gate opens, and discovery, JWKS, and a token flow succeed

#### Scenario: Print the identity of an unmarked or restored database
- **WHEN** the owner runs the identity preflight against any reachable database, including an unmarked one or a restored backup
- **THEN** it prints only the server identity and database name, and before-and-after dumps of that database are byte-identical

#### Scenario: Re-stamp a restored database
- **WHEN** a backup of the application's database is restored under a new name or on another server
- **THEN** the web process refuses it with `marker_mismatch` until the re-stamp command, naming the identity the preflight printed and run with no other session connected, records the new identity and the previous identity

#### Scenario: Re-stamp without a valid basis
- **WHEN** the re-stamp command runs against a database with no marker, names an identity other than the one the preflight prints, or runs while another session is connected
- **THEN** it refuses with `restamp_marker_missing`, `restamp_identity_mismatch`, or `database_busy` and writes nothing

#### Scenario: Keep a user's identifier across a database copy
- **WHEN** a user with an identifier, email, administrator flag, tier, locale, password hash, and external identity has been copied, identifier included, into a freshly created database
- **THEN** the application signs that user in under the same identifier, and the copied rows that reference that identifier remain the user's

### Requirement: Password Compatibility Boundary
The system SHALL authenticate an existing user who has a stored password when valid email-and-password credentials are submitted to the password session endpoint. Invalid credentials MUST produce one generic outcome that does not disclose whether the email or password was wrong. A user whose stored password hash is absent MUST NOT authenticate with any password. A valid password replacement MUST contain 12 through 72 characters and no more than 72 bytes, MUST require authentication within the preceding 20 minutes, MUST revoke every existing session for the user, and MUST establish a new session. The application MUST verify stored bcrypt hashes with `$2a$`, `$2b$`, or `$2y$` prefixes, the format of hashes copied in from the earlier database. After a successful verification it MUST replace any bcrypt or outdated hash with the ASP.NET Core password-hasher format in the same transaction. It MUST treat an absent, malformed, or unknown-format hash, or an unknown email, as a generic failure after exactly one dummy ASP.NET Core password-hasher verification at the framework iteration count. A password replacement MUST also revoke the user's provider authorizations and OAuth tokens.

#### Scenario: Use an existing password credential
- **WHEN** a user with a stored password submits the matching normalized email and password to the password endpoint
- **THEN** the system establishes the same canonical browser principal used by magic-link sign-in

#### Scenario: Submit invalid password credentials
- **WHEN** a submitted email is unknown or its password is wrong
- **THEN** the system returns the same invalid-credentials outcome and does not reveal which value failed

#### Scenario: Submit a password for a passwordless account
- **WHEN** a password is submitted for a user whose stored hash is absent
- **THEN** the system returns the same invalid-credentials outcome without establishing a session

#### Scenario: Rehash a bcrypt credential
- **WHEN** a user signs in with the correct password for a stored bcrypt hash
- **THEN** the application establishes the session and stores an ASP.NET Core password-hasher value that verifies the same password on the next sign-in

#### Scenario: Fail a stored credential
- **WHEN** a sign-in submits a wrong password, or the stored value is malformed or of an unknown format
- **THEN** the application returns the generic invalid-credentials outcome and leaves the stored hash unchanged

#### Scenario: Replace a password through the password endpoint
- **WHEN** a user authenticated within the preceding 20 minutes submits a valid new password with a matching confirmation when confirmation is supplied
- **THEN** the system stores the replacement securely, revokes all prior sessions of the user, revokes that user's provider authorizations and OAuth tokens, and signs the user in with the new credential

#### Scenario: Render current browser account controls
- **WHEN** a user opens the unified login or account-settings interface
- **THEN** the system presents no password login, enrollment, or change form

### Requirement: Local Client Registration
The application SHALL register first-party clients only from a checked-in local client manifest reconciled by the migration role. Reconciliation creates missing clients and updates their non-secret attributes, and it MUST NOT delete an undeclared client. The manifest SHALL declare the API documentation client as a public client with these properties:

- identifier `11111111-1111-1111-1111-111111111111`;
- no secret;
- authorization-code and refresh-token use with required S256 PKCE and response type `code`;
- authorization, token, and revocation endpoint permissions, without introspection permission;
- the sole redirect URI `/api/docs/oauth2-redirect` resolved against the issuer origin;
- all seven scopes;
- implicit first-party consent.

A confidential client MUST take its secret from a named environment variable, and the provider MUST store only a hash of it. When that variable changes, reconciliation MUST replace the stored hash and revoke the client's authorizations and tokens; an unset variable MUST fail reconciliation. Every client comes from the manifest: no client row, client secret, signing key, or token is ever copied into the database.

#### Scenario: Register the documentation client
- **WHEN** the migration role reconciles the manifest on a clean database
- **THEN** the provider contains exactly the declared documentation client with its stable identifier, redirect URI, PKCE requirement, scopes, and no secret

#### Scenario: Authenticate a confidential client
- **WHEN** a test manifest declares a confidential client whose secret is supplied through its environment variable
- **THEN** the token endpoint accepts that secret through `client_secret_basic` and `client_secret_post`, rejects a wrong secret, and the store contains no plaintext secret

#### Scenario: Rotate a confidential client secret
- **WHEN** the owner changes a confidential client's secret variable and reruns the migration role
- **THEN** the new secret authenticates, the old secret fails, and the client's prior tokens are rejected

#### Scenario: Use an unknown client or redirect
- **WHEN** an authorization request names an unregistered client or an unregistered redirect URI
- **THEN** the application shows a local error and does not redirect to the requested destination

### Requirement: Foreign Identity Artifact Rejection
The application SHALL authenticate only artifacts it issued from its own records. It MUST NOT read, map, copy, introspect, or honor any session or remember-me cookie, one-time-token row, bearer token, refresh token, authorization code, client secret, or signing key that it did not issue. None of these was ever copied into the database, so every imported user signs in again and every client uses its registration from the client manifest. The web role MUST hold no privilege on any `public` table the application does not own.

#### Scenario: Present foreign browser artifacts
- **WHEN** a browser sends a session or remember-me cookie the application did not issue, or opens a magic link whose digest exists in no application record
- **THEN** the application treats the browser as anonymous and refuses the link

#### Scenario: Present a foreign bearer or ID token
- **WHEN** a caller presents an opaque bearer token the application did not issue, or an ID token signed by a key the application did not provision that carries the application's issuer and its active key identifier
- **THEN** the application rejects it as an invalid token

#### Scenario: Inspect application data access
- **WHEN** the integration suite captures every SQL statement issued during the identity flows
- **THEN** every statement references only tables the application owns, and the application model maps no other table

#### Scenario: Inspect web-role privileges
- **WHEN** the migration role finishes granting the web role
- **THEN** its fact check proves the web role holds no privilege on any `public` table the application does not own, or the grants roll back
