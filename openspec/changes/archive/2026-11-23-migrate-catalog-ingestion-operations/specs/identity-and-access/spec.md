## MODIFIED Requirements

### Requirement: Target Adopted Identity Persistence
The target application SHALL store canonical users and linked external identities in the existing `users` and `external_identities` table shape, described by a checked-in manifest that covers both tables, their columns, types, nullability, defaults, checks, keys, indexes, the external-identity foreign key, and the `citext` extension. On a target database where neither table exists, the migration role MUST create both exactly as the manifest describes. Where both exist, it MUST verify them against the manifest by exact set equality, so an extra column, index, constraint, trigger, rule, or row-security policy is a mismatch, and MUST NOT change them. It MUST refuse partial or mismatched state before any later migration step runs. The target MUST preserve user identifiers, case-insensitively unique emails, confirmation and last-login times, internal-administrator status, product tier, saved locale, stored password hashes, and issuer/subject links without translating them. It MUST keep every other identity record in the target-owned `grimoire_identity` schema. Before final cutover these writes MUST occur only on the target database.

The create path MUST stamp a target-database marker with origin `created`, the database name, and the server identity. Every runtime mode that opens the platform connection MUST run a guard before any DDL or DML. The identity inspection command, which opens no platform connection, is exempt. The guard MUST identify a database by the server's system identifier and the database name, and MUST fail closed when it cannot read the system identifier. When a configured identity inspection database's identity cannot be read, the guard MUST compare connection host, port, and database name instead and log a fixed warning event. The guard MUST refuse a database:

- whose server identity and name equal those of a configured identity inspection database, whatever host alias reaches it;
- that contains Phoenix markers (`schema_migrations`, `users_tokens`, or any `oauth_` table) without a marker of origin `adopted`, unless this migration run carries the adoption opt-in;
- that already contains an adopted table without a marker, unless this migration run carries the adoption opt-in;
- whose marker is missing or does not match the current server identity and database, except during a migration run that creates or adopts, or a re-stamp run.

The identity preflight (`migrate --print-target-identity`) MUST be read-only and outside these refusals: it MUST use the hardened read-only connection with the per-statement read-only command policy, run no migrations, refuse nothing, write nothing, and print only the server identity and database name.

The adoption opt-in (`migrate --adopt-existing-identity`) MUST name the server identity and database that the preflight printed. It MUST be accepted only when no marker exists, and, once the migration lock is held, MUST be refused while another session is connected to that database, counting every client backend and every session whose backend type the migration role cannot read. It stamps origin `adopted`.

The re-stamp run (`migrate --restamp-target-marker`) is the only way to use a restored database. It MUST be exempt only from the marker-mismatch rule. It MUST require an existing marker, keep that marker's origin, record the previous identity, verify the adopted shape, follow the same preflight and session rules, and then complete the remaining migration steps, including web-role grants and their fact check. A refused run MUST leave the database unchanged.

The web process MUST keep the platform readiness contract. While the platform database is unreachable or pending, it MUST start, fail readiness, and return `503` from identity, session, and protocol endpoints. Pending means target migrations not applied, a missing marker on a database with no adopted table and no Phoenix marker, a missing credential, or a held migration lock. Until the guard, shape check, and credential audit pass, the web process MUST NOT write to the platform database, MUST treat every session cookie as anonymous, MUST start no background maintenance, MUST skip the authentication middleware, so no OpenIddict handler runs and every Accounts session handler returns no result, MUST return `503` from protocol, upstream-callback, and `/api/v1` paths, and MUST keep rechecking. Those `503` responses MUST use the public API `errors` envelope on `/api/v1/**`, an OAuth-style error body on the JSON protocol endpoints, and `urn:grimoire:problem:identity-unavailable` Problem Details on every other gated path, and the authorization endpoints MUST NOT redirect. When the checks pass, the gate MUST open without a restart. The web process MUST refuse to start against a reachable database that fails the guard, the adopted shape, or the credential audit, and MUST exit with a non-zero status when it finds such a failure after startup.

#### Scenario: Create the adopted shape on a clean target database
- **WHEN** the migration role runs against a target database with no `users` or `external_identities` table
- **THEN** it creates both tables, their constraints, and the `citext` extension exactly as the manifest describes, then applies the `grimoire_identity` migrations

#### Scenario: Verify an existing matching shape
- **WHEN** the migration role runs against a database whose adopted tables match the manifest
- **THEN** it records no DDL against those tables and continues with the target-owned identity migrations

#### Scenario: Refuse a drifted or partial shape
- **WHEN** either adopted table is missing while the other exists, or any manifest element differs
- **THEN** migration stops before later steps with a redacted diagnostic naming the object class, and the web process refuses to start against that database

#### Scenario: Refuse an unmarked Phoenix-shaped database
- **WHEN** the migration role or web process runs without the adoption opt-in against a database containing Phoenix migration, session-token, or OAuth tables
- **THEN** it refuses before any write, and before-and-after dumps of that database are byte-identical

#### Scenario: Adopt existing tables only by explicit opt-in
- **WHEN** both adopted tables already exist, Phoenix markers may also exist, and no marker exists
- **THEN** the migration role refuses unless the run carries the adoption opt-in naming the preflight's server identity and database, in which case it verifies the shape and stamps origin `adopted`

#### Scenario: Name a clone or a busy database in the opt-in
- **WHEN** the adoption opt-in names a database with the right name on another server, or another client session is connected to the named database
- **THEN** the migration role refuses and writes nothing

#### Scenario: Refuse a platform connection that reaches a legacy database
- **WHEN** the platform connection reaches the same server and database as the identity inspection connection, under any host alias
- **THEN** every mode that opens the platform connection refuses

#### Scenario: Run a writing one-shot mode against an unmarked database
- **WHEN** the administrator promotion, `catalog-bootstrap`, `catalog-sync`, or `jobs` mode runs against a database whose marker is missing or does not match
- **THEN** it refuses before writing

#### Scenario: Start the web process before the database is ready
- **WHEN** the web process starts while the platform database is unreachable or pending, including while the migration role still holds its lock or has not yet provisioned credentials
- **THEN** liveness succeeds, readiness fails, and identity, session, and protocol endpoints return `503` until the guard, shape check, and credential audit pass

#### Scenario: Start the web process against a failing database
- **WHEN** the web process starts against a reachable database that fails the guard, the adopted shape, or the credential audit
- **THEN** startup fails with a redacted diagnostic

#### Scenario: Serve a session cookie before the gate opens
- **WHEN** a request with a session cookie reaches the web process while the platform database is reachable but its migrations are pending
- **THEN** the request is anonymous, no session row or Data Protection key is written, and the response is not a `500`

#### Scenario: Open the gate after migration
- **WHEN** the web process started against a pending database, served readiness and session-status requests, and the migration role then completes
- **THEN** without a restart the gate opens, and discovery, JWKS, and a token flow succeed

#### Scenario: Print the identity of an unmarked or restored database
- **WHEN** the owner runs the identity preflight against a Phoenix-shaped database or a restored target database
- **THEN** it prints only the server identity and database name, and before-and-after dumps of that database are byte-identical

#### Scenario: Re-stamp a restored database
- **WHEN** a target database dump is restored under a new name or on another server
- **THEN** the web process refuses it until the re-stamp command, run under the preflight and session rules, records the new identity with the original origin and the previous identity

#### Scenario: Re-stamp without a valid basis
- **WHEN** the re-stamp command runs against a database with no marker, or with a `created` marker beside Phoenix markers
- **THEN** it refuses and writes nothing

#### Scenario: Preserve a stable user across adoption
- **WHEN** a fixture database built from the manifest contains a user with an existing identifier, email, administrator flag, tier, locale, password hash, and external identity
- **THEN** the target signs that user in under the same identifier and the existing product-table references to that identifier remain valid
