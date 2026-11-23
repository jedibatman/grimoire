# identity-and-access Specification

## Purpose
TBD - created by archiving change baseline-grimoire-current-capabilities. Update Purpose after archive.
## Requirements
### Requirement: Canonical Internal Principal
The system SHALL use one internal user record as the canonical principal for browser sessions, bearer-token subjects, ownership, roles, product access, and linked external identities. A user email MUST be present, MUST be no longer than 160 characters, and MUST be unique without regard to letter case. External-provider claims MUST resolve to an internal user before they can authorize access and MUST NOT replace that internal principal.

#### Scenario: Resolve a normalized browser-access email
- **WHEN** the unified browser access flow receives a valid email with surrounding whitespace or different letter case
- **THEN** the system resolves or creates the same case-insensitively unique internal principal rather than a duplicate account

#### Scenario: Resolve an authenticated actor
- **WHEN** a browser session or bearer token identifies an existing internal user
- **THEN** authorization and owned-resource scope derive from that user's canonical identifier and current persisted access attributes

#### Scenario: Reject an unknown token subject
- **WHEN** a bearer token subject does not resolve to an existing internal user
- **THEN** the system treats the request as unauthenticated and does not create a principal from token claims

### Requirement: Unified Browser Access Entry
The system SHALL provide one browser access entry for first-time and returning email users and for anonymous sign-in through configured third-party OpenID Connect providers. The legacy registration route MUST redirect to this unified entry. The shipped current configuration SHALL NOT add Grimoire's own first-party provider to the external-provider list.

#### Scenario: Request access for a new email
- **WHEN** an anonymous visitor submits a valid email that has no internal user
- **THEN** the system creates an unconfirmed passwordless principal, sends a magic-link instruction, and presents the same check-email outcome used for an existing email

#### Scenario: Request access for an existing email
- **WHEN** an anonymous visitor submits a differently cased or padded form of an existing email
- **THEN** the system reuses that principal, sends a new magic-link instruction, and does not reveal that the account already existed

#### Scenario: Open the legacy registration route
- **WHEN** an anonymous or authenticated visitor opens the legacy registration page
- **THEN** the system redirects to the unified browser access entry rather than presenting a separate registration form

#### Scenario: Reauthenticate an existing session
- **WHEN** a signed-in user opens the unified access entry for reauthentication
- **THEN** the system pre-fills the current account email in a read-only browser field and hides external-provider choices, without treating that presentation-only field as a server-side equality check on a crafted submission

### Requirement: One-Time Email Magic Links
The system SHALL deliver a raw magic-link credential while persisting only its one-way digest, user association, delivery address, and login context. A magic link MUST expire after 15 minutes, MUST remain bound to the user's current email, and MUST be single-use.

#### Scenario: Confirm a new passwordless account
- **WHEN** an unconfirmed passwordless user submits a valid current magic link
- **THEN** the system confirms the email, consumes the link, invalidates every existing token for that user, and establishes a new browser session

#### Scenario: Sign in a confirmed account
- **WHEN** a confirmed user submits a valid current magic link
- **THEN** the system consumes that link, leaves the confirmation timestamp unchanged, and establishes a browser session

#### Scenario: Reject an unusable magic link
- **WHEN** a magic link is malformed, expired, already consumed, or no longer matches the user's current email
- **THEN** the system rejects sign-in without establishing a session

#### Scenario: Refuse an unsafe mixed account state
- **WHEN** an unconfirmed user with a stored password attempts magic-link confirmation
- **THEN** the system refuses that login rather than silently combining password registration and magic-link confirmation

#### Scenario: Restart the local development mail process
- **WHEN** the current local development application process restarts after sending a magic-link email
- **THEN** its in-memory mailbox preview loses the message while the persisted token digest remains, and the mailbox MUST NOT be treated as durable delivery or recovery storage

### Requirement: Durable Browser Session Lifecycle
The system SHALL back each authenticated browser session with an opaque persisted user token whose maximum validity is 14 days. It SHALL offer browser-session-only login and an optional 14-day remembered-device cookie, SHALL integrity-protect both the browser-session and remembered-device cookies with a `SameSite=Lax` policy, SHALL issue a replacement token for an active session whose token is at least seven days old, and SHALL preserve the authentication timestamp needed for recent-authentication checks. Where a runtime associates live browser connections with a session, logout and token revocation MUST disconnect them. The target application has no live browser connections.

#### Scenario: Set browser authentication cookies
- **WHEN** the system sets its browser-session cookie or optional remembered-device cookie
- **THEN** the cookie is integrity-protected and uses a same-site Lax policy

#### Scenario: Authenticate from a valid browser session
- **WHEN** a request presents a valid unexpired session token or remembered-device cookie
- **THEN** the system resolves the canonical user, restores the authenticated scope, and associates any live browser connections with that session

#### Scenario: Refresh an aging session
- **WHEN** an otherwise valid active session token is at least seven days old
- **THEN** the system issues a new session token and refreshes the remembered-device cookie when that option is active while the prior token remains valid until its original 14-day expiry or an explicit revocation

#### Scenario: Switch authenticated principals
- **WHEN** a browser signs in as a different internal user from the one already in its session
- **THEN** the system renews and clears the prior browser session before establishing the new principal

#### Scenario: Log out the current browser session
- **WHEN** a signed-in or anonymous browser invokes logout
- **THEN** the system deletes the current session token when present, clears the session and remembered-device cookie, disconnects any live connections of that session, preserves the selected locale (on the target, the saved user preference, because it keeps no session locale), and redirects to login without revoking other-device sessions

#### Scenario: Inspect or revoke other sessions
- **WHEN** a user looks for an account surface that enumerates or revokes other-device sessions
- **THEN** the system exposes no such browser capability in the current baseline

### Requirement: Recent Authentication Boundary
The system SHALL record a fresh authentication time after successful sign-in. Entry to account settings MUST require an authenticated session whose authentication time is no more than ten minutes old; an older or absent authentication MUST redirect the user to reauthenticate. Because the target application has no server-side settings mount, it MUST enforce the same ten-minute check on its settings read endpoint and on every settings mutation, including email change, email-change confirmation, locale, and identity link and unlink. When the check fails it MUST return a reauthentication-required problem that the browser application follows to the reauthentication entry, except that a stale identity link start, which is a top-level navigation, MUST instead redirect with `303` to the reauthentication entry carrying that reason.

#### Scenario: Enter settings after fresh authentication
- **WHEN** an authenticated user opens account settings within ten minutes of authentication
- **THEN** the system permits the settings view

#### Scenario: Enter settings with a stale session
- **WHEN** an authenticated user opens account settings more than ten minutes after authentication
- **THEN** the system denies the settings view and redirects to the unified reauthentication entry

#### Scenario: Invoke a linked-identity action directly on the Phoenix reference
- **WHEN** an authenticated user invokes a Phoenix link or unlink route without first remounting the settings view
- **THEN** the route enforces authenticated ownership but does not independently repeat the ten-minute settings-mount check

#### Scenario: Call a target settings mutation with a stale session
- **WHEN** a target user whose authentication is more than ten minutes old calls a settings read, email-change, locale, or unlink endpoint, or starts an identity link
- **THEN** the target changes nothing and returns the reauthentication-required problem, or for the link start redirects with `303` to the reauthentication entry

### Requirement: Password Compatibility Boundary
The system SHALL continue to authenticate an existing user who has a stored password when valid email-and-password credentials are submitted to the compatibility session endpoint. Invalid credentials MUST produce one generic outcome that does not disclose whether the email or password was wrong. A user whose stored password hash is absent MUST NOT authenticate with any password. A valid password replacement MUST contain 12 through 72 characters and no more than 72 bytes, MUST require authentication within the preceding 20 minutes, MUST revoke every existing token for the user, and MUST establish a new session after disconnecting the revoked sessions. The target application MUST verify existing bcrypt hashes with `$2a$`, `$2b$`, or `$2y$` prefixes. After a successful verification it MUST replace any bcrypt or outdated hash with the ASP.NET Core password-hasher format in the same transaction. It MUST treat an absent, malformed, or unknown-format hash, or an unknown email, as a generic failure after exactly one dummy ASP.NET Core password-hasher verification at the framework iteration count. A target password replacement MUST also revoke the user's provider authorizations and OAuth tokens.

#### Scenario: Use an existing password credential
- **WHEN** a user with a stored password submits the matching normalized email and password to the compatibility endpoint
- **THEN** the system establishes the same canonical browser principal used by magic-link sign-in

#### Scenario: Submit invalid password credentials
- **WHEN** a submitted email is unknown or its password is wrong
- **THEN** the system returns the same invalid-credentials outcome and does not reveal which value failed

#### Scenario: Submit a password for a passwordless account
- **WHEN** a password is submitted for a user whose stored hash is absent
- **THEN** the system returns the same invalid-credentials outcome without establishing a session

#### Scenario: Rehash a legacy bcrypt credential on the target
- **WHEN** a target user signs in with the correct password for a stored bcrypt hash
- **THEN** the target establishes the session and stores an ASP.NET Core password-hasher value that verifies the same password on the next sign-in

#### Scenario: Fail a legacy credential on the target
- **WHEN** a target sign-in submits a wrong password, or the stored value is malformed or of an unknown format
- **THEN** the target returns the generic invalid-credentials outcome and leaves the stored hash unchanged

#### Scenario: Replace a password through the compatibility endpoint
- **WHEN** a user authenticated within the preceding 20 minutes submits a valid new password with a matching confirmation when confirmation is supplied
- **THEN** the system stores the replacement securely, revokes and disconnects all prior user tokens, and signs the user in with the new credential, and the target also revokes that user's provider authorizations and OAuth tokens

#### Scenario: Render current browser account controls
- **WHEN** a user opens the unified login or account-settings interface
- **THEN** the system presents no password login, enrollment, or change form

### Requirement: Confirmed Email And Locale Settings
The authenticated settings experience SHALL let a recently authenticated user request a confirmed-email change and select either `en-US` or `en-GB` as the persisted locale. An email change MUST remain pending until the user follows a single-use link delivered to the proposed address; that link MUST expire after seven days and MUST remain bound to the account's prior email context. The target application keeps no session locale, so its locale resolution and login seeding skip that tier.

#### Scenario: Request an email change
- **WHEN** a recently authenticated user submits a valid different email
- **THEN** the system sends a confirmation link to the proposed address and leaves the current account email unchanged

#### Scenario: Confirm an email change
- **WHEN** a user authenticated within the preceding ten minutes opens a valid unexpired link whose prior-email context still matches the account
- **THEN** the system changes the email once and invalidates the other pending links for that prior-email context without revoking the user's existing browser-session tokens

#### Scenario: Reject an email-change link
- **WHEN** the link is malformed, expired, already consumed, or its prior-email context no longer matches
- **THEN** the system leaves the account email unchanged and reports that the link is invalid or expired

#### Scenario: Resolve and persist locale
- **WHEN** the system needs an account display locale
- **THEN** it selects the saved user preference, then the session preference where the runtime keeps one, then the request language, and finally `en-US`, and it seeds a blank user preference at successful login

#### Scenario: Save an unsupported locale
- **WHEN** a user submits a locale other than `en-US` or `en-GB`
- **THEN** the system rejects the preference without changing the saved locale

#### Scenario: Resolve the target locale without a session preference
- **WHEN** the target application needs an account display locale or seeds a blank user preference at successful login
- **THEN** it uses the saved user preference, then the request language, then `en-US`, so a sign-in never inherits the locale of an earlier user of the same browser

#### Scenario: Expect theme preference to roam with the account
- **WHEN** a user changes the current light, dark, or system theme choice
- **THEN** that browser-local choice is outside the canonical account and does not become an identity-synchronized preference

#### Scenario: Apply the browser-local theme choice
- **WHEN** a user selects light, dark, or system theme mode
- **THEN** an explicit light or dark choice persists in that browser, while system mode follows operating-system color-scheme changes

#### Scenario: Request self-service account deletion
- **WHEN** a user looks for an account-deletion control or route
- **THEN** the current settings capability exposes no self-service account deletion

### Requirement: Configured External OIDC Ceremony
The system SHALL support zero or more runtime-configured third-party OpenID Connect providers distinct from the first-party issuer. Authorization initiation MUST create transient state and nonce values and MUST bind the callback to a provider-specific browser-session payload that is consumed once. A callback without the stored payload, a verified provider response, or a nonempty subject MUST fail closed.

#### Scenario: Begin external sign-in
- **WHEN** an anonymous user selects a configured external provider
- **THEN** the system redirects to that provider with the configured client, scopes, callback, state, and nonce and stores the transient callback context in the browser session

#### Scenario: Begin authenticated identity linking
- **WHEN** an authenticated user selects an unlinked configured provider from account settings
- **THEN** the system starts the same external ceremony with a link intent bound to that internal user and a settings return path

#### Scenario: Receive an invalid callback
- **WHEN** the callback lacks its stored session context, fails provider validation, or lacks a nonempty subject
- **THEN** the system establishes no user session or identity link and returns to a safe local sign-in path with an error

#### Scenario: Complete direct sign-in or authenticated linking
- **WHEN** a provider callback passes its stored state and nonce validation and proceeds through direct sign-in or authenticated identity linking
- **THEN** the system consumes the callback context and retains the provider identifier, issuer, subject, returned email-verification metadata, complete returned claims map, and last-used time while not using upstream provider tokens as browser credentials

### Requirement: External Identity Reconciliation Without Email Auto-Merge
The system SHALL identify an external identity by the provider issuer and subject pair and MUST keep that pair globally unique. Each internal user MUST have no more than one linked identity for a configured provider. A recognized issuer-and-subject pair SHALL sign in its existing internal owner and refresh the retained provider claims; email alone MUST NOT silently attach an identity to an existing account.

#### Scenario: Sign in an existing linked identity
- **WHEN** a valid callback has an issuer and subject already linked to an internal user
- **THEN** the system refreshes that link's observed claims and last-used time and signs in the same canonical user

#### Scenario: Provision a new external identity
- **WHEN** a previously unknown issuer and subject supplies a present verified email that belongs to no internal user
- **THEN** the system creates a confirmed internal user, links the external identity, and signs in that user

#### Scenario: Reject missing or unverified email during anonymous provisioning
- **WHEN** anonymous sign-in for a previously unknown external identity supplies no email or an email the provider has not verified
- **THEN** the system creates neither a user nor a link and does not sign the visitor in

#### Scenario: Link an unknown identity from an authenticated account
- **WHEN** an authenticated user completes a link-intent callback for a previously unknown issuer and subject whose email is missing or unverified
- **THEN** the system links that identity to the authenticated internal user without using the external email as proof of account ownership

#### Scenario: Require approval for an existing email
- **WHEN** a previously unknown issuer and subject supplies a verified email already owned by an internal user
- **THEN** the system creates no link or session and sends that account a single-use 15-minute approval link bound to the account's current email whose approval state retains the provider identifier, issuer, subject, email, and verification status without retaining the complete returned claims map

#### Scenario: Approve an external identity attachment
- **WHEN** the email owner submits a valid approval link and the issuer-and-subject pair is still available
- **THEN** the system confirms the internal user if necessary, links the identity, consumes the approval link, and signs in the canonical user

#### Scenario: Reject an identity owned elsewhere
- **WHEN** an authenticated link or email approval names an issuer-and-subject pair already linked to another user
- **THEN** the system rejects the attachment without moving or duplicating the identity

#### Scenario: Unlink an owned identity safely
- **WHEN** an authenticated owner unlinks an identity and the account has a confirmed email or another external identity
- **THEN** the system removes that owned link, while an unconfirmed account with no other sign-in method MUST retain its last identity

### Requirement: Internal Roles And Product Tiers
The system SHALL persist authentication state, internal-administrator status, and product tier as separate attributes of the canonical user. The persisted product tiers MUST be `free` and `premium`. Internal administrator access MUST be checked independently of both product tier and OAuth scopes, and an access update MUST NOT remove the final internal administrator.

#### Scenario: Create a normal user
- **WHEN** the system creates a user through email or external identity access
- **THEN** the principal defaults to the free tier without internal-administrator status

#### Scenario: Open an authenticated browser feature anonymously
- **WHEN** a visitor without a valid browser session opens a protected feature
- **THEN** the system redirects to login and preserves an eligible GET return path

#### Scenario: Open an administrator feature as a non-administrator
- **WHEN** a signed-in user without internal-administrator status opens an administrator browser route
- **THEN** the system denies the route and returns the user to the signed-in application

#### Scenario: Use an administrator scope without the role
- **WHEN** a bearer token includes `catalog:admin` but its canonical user is not an internal administrator
- **THEN** the system denies the administrator operation because the scope does not replace the internal role

#### Scenario: Remove the final administrator
- **WHEN** an administrator access update would leave no internal administrator
- **THEN** the system rejects that update

### Requirement: First-Party OAuth And OIDC Surface
The Phoenix reference application SHALL expose a first-party OAuth 2.0 and OpenID Connect provider at its configured issuer with these current endpoints: `/openid/authorize`, `/oauth/authorize`, `/oauth/token`, `/oauth/revoke`, `/oauth/introspect`, GET and POST `/openid/userinfo`, `/openid/jwks`, and `/.well-known/openid-configuration`. The discovery document MUST identify `/openid/authorize` as the authorization endpoint and MUST advertise authorization-code and refresh-token grants, query response mode, public subjects, RS512 ID-token signing, `none`, `client_secret_basic`, and `client_secret_post` token authentication methods, `S256` and `plain` code-challenge methods, and the claims `sub`, `email`, `email_verified`, and `preferred_username`. The target application's provider is governed by `Target First-Party OpenIddict Provider`.

#### Scenario: Read provider discovery
- **WHEN** a client requests `/.well-known/openid-configuration`
- **THEN** the system returns issuer-derived authorization, token, userinfo, JWKS, revocation, and introspection URLs plus the advertised grants, methods, claims, and supported scopes

#### Scenario: Read the current scope inventory
- **WHEN** a client reads provider metadata
- **THEN** the supported scopes are exactly `openid`, `profile`, `email`, `cards:read`, `cards:write`, `catalog:read`, and `catalog:admin`

#### Scenario: Read the public key set
- **WHEN** a client requests `/openid/jwks`
- **THEN** the system returns a nonempty key set whose signing entries expose RSA key type, key identifier, modulus, and exponent without exposing private key material

#### Scenario: Attempt dynamic client registration
- **WHEN** a caller looks for a public dynamic client-registration operation
- **THEN** the current provider exposes no such operation and client registration remains outside this browser/API capability

### Requirement: Seeded Documentation Client Compatibility
The Phoenix reference application SHALL maintain the built-in API documentation client as a public client with identifier `11111111-1111-1111-1111-111111111111`, no token-endpoint authentication method, PKCE enabled, and the sole seeded redirect URI `{issuer}/api/docs/oauth2-redirect`. Although the current client record contains an autogenerated secret, the public client MUST NOT rely on that value as a caller credential. The registration SHALL declare authorization-code, refresh-token, revocation, and introspection operations and all seven current scopes. Because introspection requires client authentication and this client declares no authentication method, the declared introspection operation MUST NOT be treated as usable compatibility for the current client population. No other local, tracked, hosted, or personal-automation client is part of the verified current compatibility population. The target application re-registers its clients under `Target Local Client Re-Registration` and does not import this record.

#### Scenario: Initialize an empty provider store
- **WHEN** the current seed process initializes OAuth scopes and clients
- **THEN** it creates or updates the seven scopes and the stable public documentation client without creating a user or administrator

#### Scenario: Open the built-in API documentation
- **WHEN** the documentation UI starts an OAuth authorization flow
- **THEN** it uses the stable public client identifier, authorization-code flow, PKCE, and the issuer-relative documentation callback

#### Scenario: Assess another client for compatibility
- **WHEN** a manually registered, migration-internal, hosted, or personal-automation client is proposed as current compatibility scope
- **THEN** it is outside the verified current compatibility population, which contains only the built-in documentation client

#### Scenario: Attempt introspection with the seeded public client
- **WHEN** the built-in documentation client attempts to call the introspection endpoint
- **THEN** it cannot authenticate as the endpoint requires, so the client's declared introspection operation does not establish a usable current introspection flow

### Requirement: Verified Authorization-Code And Token Lifecycle
For the verified public-client flow, the system SHALL accept a signed-in user's valid authorization-code request with S256 PKCE and SHALL redirect to the registered client with a nonempty code and the caller's unchanged state. Exchanging that code with the same client, redirect URI, and verifier SHALL return a bearer access token, a refresh token, and an ID token, and the token response MUST include `Cache-Control: no-store` and `Pragma: no-cache`. A successful refresh MUST rotate the refresh token, and successful revocation of a refresh token MUST make a later refresh with that token fail.

#### Scenario: Complete a signed-in S256 flow
- **WHEN** a signed-in user submits a valid OpenID Connect authorization request for the public client with S256 PKCE
- **THEN** the client receives a nonempty authorization code and unchanged state and can exchange the code for access, refresh, and ID tokens

#### Scenario: Resume authorization after local sign-in
- **WHEN** an anonymous valid authorization request requires interactive login
- **THEN** the system stores a sanitized local authorization continuation for at most 15 minutes and resumes it after successful magic-link or configured external-provider sign-in

#### Scenario: Request noninteractive authorization anonymously
- **WHEN** an anonymous client sends a valid request with `prompt=none`
- **THEN** the system redirects to the registered client with `login_required` and the original state without storing a login continuation

#### Scenario: Force fresh authentication
- **WHEN** a signed-in client request uses `prompt=login` or an expired `max_age`
- **THEN** the system logs out the current browser session, stores the remaining authorization continuation without the forcing parameter, and redirects to reauthentication

#### Scenario: Reject an unknown client before external redirect
- **WHEN** an authorization request uses an unknown client
- **THEN** the system returns to a safe local page with an invalid-client message rather than redirecting to the untrusted destination

#### Scenario: Rotate and revoke refresh credentials
- **WHEN** a public client refreshes with a valid refresh token and later revokes a current refresh token
- **THEN** refresh returns a different refresh token and the revoked token cannot produce another access token

#### Scenario: Read userinfo subject
- **WHEN** a caller presents an authorized bearer token to GET or POST `/openid/userinfo`
- **THEN** the system returns the canonical user subject

#### Scenario: Request userinfo without an authorized token
- **WHEN** a caller sends GET or POST `/openid/userinfo` without an authorized token
- **THEN** the system returns `401` with an empty response body

### Requirement: OAuth Token And Browser Session Separation
The system SHALL keep first-party OAuth authorization codes, access tokens, refresh tokens, client registrations, scopes, and signing keys in record families distinct from browser-session tokens while retaining both families inside the same persistent-store recovery boundary. A bearer access token MUST resolve its subject to the current canonical user before accessing `/api/v1/**`; possessing an OAuth scope MUST NOT establish a browser session or bypass current user role and ownership checks.

#### Scenario: Recover persisted identity state
- **WHEN** an operator backs up or restores the current persistent identity state
- **THEN** browser-session and OAuth provider record families share one recovery boundary even though their authentication semantics remain separate

#### Scenario: Present a valid API bearer token
- **WHEN** an active access token names an existing user and the operation's required scopes
- **THEN** the system builds an API actor for that canonical user without treating the bearer token as a browser login

#### Scenario: Present a token for a deleted user
- **WHEN** a structurally valid provider token names a user that no longer exists
- **THEN** the system rejects the API actor instead of authorizing from token claims alone

### Requirement: Strong Restart-Durable First-Party Signing Credentials
The Phoenix reference application SHALL audit every persisted first-party OAuth client's signing pair before ordinary provider use. Each present pair MUST be parseable RSA material whose persisted public component contains no private or symmetric parameter, whose public and private components correspond, whose private component passes an RS512 signing self-test, whose configured signing algorithm is compatible, whose modulus is at least 2,048 bits, and whose effective key identifier resolves to exactly one current public JWKS entry. Every repository-generated signing credential MUST be RSA-3,072 with exponent 65,537. Repository-controlled provisioning MUST commit only an explicit compliant pair; ordinary setup MUST preserve compliant signing state and MUST fail closed rather than silently rotating noncompliant state. Explicit local remediation MUST atomically replace the known noncompliant documentation-client pair without changing non-key client or identity state, MUST retire the weak key without overlap, and MUST preserve the replacement across setup and restart. Audit, failure, and verification evidence MUST NOT disclose credential, token, personally identifying, database-connection, dump-location, or private-key-derived values. The target application's credentials are governed by `Target Durable Signing And Data Protection Credentials`.

#### Scenario: Provision a new documentation client
- **WHEN** an empty provider store is initialized through the repository-owned seed path
- **THEN** the stable public documentation client is inserted transactionally with an explicit RSA-3,072 signing pair and no RSA-1,024 credential is committed or published

#### Scenario: Reconcile a compliant documentation client
- **WHEN** ordinary setup encounters the stable documentation client with a valid matching RSA key of at least 2,048 bits and an unambiguous effective key identifier
- **THEN** it may reconcile non-key registration attributes but preserves the signing pair and effective public key identity

#### Scenario: Encounter noncompliant persisted signing state
- **WHEN** startup or ordinary setup encounters a missing, malformed, non-RSA, public-field-private, mismatched, nonfunctional, undersized, algorithm-incompatible, duplicate, or unresolvable signing credential
- **THEN** ordinary provider use fails closed with secret-free remediation diagnostics and no signing state is changed

#### Scenario: Audit persisted signing credentials
- **WHEN** the no-start audit examines the local provider store
- **THEN** it reports only fixed result codes, aggregate inventory, strength buckets, and conformance booleans while withholding PEM, JWK parameters, secrets, tokens, subjects, derived key fingerprints, connection strings, dumps, and machine-local paths

#### Scenario: Block rotation when local compatibility scope drifted
- **WHEN** the explicit remediation preflight finds an unexpected client, any OAuth token or authorization-code row, an unexpected scope inventory, another configured first-party consumer, another canonical-database session, an active Boruta cache, missing owner acknowledgement, or missing fresh isolated-cluster restore evidence
- **THEN** it refuses to mutate signing state and requires a revised compatibility and recovery decision

#### Scenario: Rotate the known weak signing credential
- **WHEN** the stopped local application has fresh audit and restore evidence matching the approved single-client and zero-token inventory and explicit remediation rotates the stable client
- **THEN** one transaction replaces only its key-associated fields with a validated RSA-3,072 pair, preserves all non-key client and identity state, publishes the new key, and removes the retired weak key from JWKS

#### Scenario: Fail during signing-key rotation
- **WHEN** generation, validation, persistence, or post-write audit fails before the rotation transaction commits
- **THEN** the transaction rolls back without a partial credential change and ordinary provider use remains blocked

#### Scenario: Verify an issued ID token through public JWKS
- **WHEN** the stable public client completes its S256 authorization-code flow after remediation
- **THEN** the RS512 ID token's key identifier selects exactly one RSA public key of at least 2,048 bits, signature and issuer/audience/expiry/nonce/access-token-hash verification succeed, and JWKS exposes no private or symmetric key member

#### Scenario: Reject invalid or retired token signatures
- **WHEN** verification receives a modified, malformed, algorithm-substituted, unknown-key, wrong-key, or retired-weak-key ID token
- **THEN** algorithm-pinned RS512 verification fails without accepting the token or republishing the retired key

#### Scenario: Preserve the strong key through setup and restart
- **WHEN** normal seeds rerun or the local application completes repeated clean restarts after successful remediation
- **THEN** each clean Boruta start begins with an empty cache, loads the same compliant signing pair, and preserves its effective public key identity until another explicit rotation

#### Scenario: Recover after committed rotation
- **WHEN** application code must be rolled back or a pre-rotation database backup is needed after the strong key committed
- **THEN** Phoenix code continues with the strong key, while any weak-key-bearing backup is restored only in isolation and rotated forward before provider use without claiming forensic erasure of historical storage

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

### Requirement: Target Browser Session Protection
The target application SHALL implement browser sessions with an Accounts-owned authentication handler and session issuer that write a cookie backed by a server-side session record. The cookie MUST be HttpOnly, `SameSite=Lax`, and `Secure` on HTTPS requests. Its name MUST differ from every Phoenix cookie name. It MUST carry only a Data Protection–protected opaque session key, and the store MUST persist only that key's SHA-256 digest. Each session record MUST expire 14 days after its own creation. Every successful authentication, including reauthentication as the same user, MUST create a new session record and key and delete the presented record; the authentication time MUST NOT be updated in place. Sign-in MUST default to browser-session-only, and an optional remembered device MUST persist for 14 days. A session record at least seven days old MUST be replaced by a new record that keeps the original authentication time. Every unsafe-method endpoint that a feature maps under `/app-api/**`, excluding the boundary fallback, and every external sign-in or link start MUST validate an antiforgery token bound to the current user. Every unsafe request to such a feature-mapped endpoint MUST also name the internal user it expects, checked before antiforgery validation. A request whose expected user is missing or differs from the session user MUST fail with a distinct principal-changed problem that contains no user identifier, and MUST change nothing. Only access requests, password sign-in, link consumption (magic-link, external-approval, and email-change confirmation), the approval preview, and logout are exempt, each by explicit declaration. An unauthenticated request to a feature-mapped `/app-api/**` endpoint that requires a session MUST receive `401` Problem Details rather than a redirect. A request to an unknown `/app-api/**` path MUST receive the redacted `404` problem for every method and every authentication state. A return path MUST start with a single `/` not followed by `/` or `\`, MUST contain no `\`, no `.` or `..` segment and no control character in raw or percent-encoded form, MUST be at most 512 characters, and MUST NOT name a link-token route, matched by splitting on `/` first, percent-decoding each segment, and comparing case-insensitively while ignoring a trailing slash. Under `/openid/` or `/oauth/`, the only accepted return path is exactly `/openid/authorize/continue` with no query or fragment. Any other value MUST fall back to a local default path. A link token MUST be removed from the address bar before the session guard evaluates the navigation or any return path is computed, and MUST NOT remain in router state, browser history entries, or a return path. The shell and every account API response MUST forbid framing with `frame-ancestors 'none'`. Every account API response and every shell response for a link-token path MUST send `Cache-Control: no-store`, while other shell responses keep their revalidation caching.

#### Scenario: Inspect the session cookie
- **WHEN** a user signs in on the target
- **THEN** the response sets only an HttpOnly `SameSite=Lax` session cookie whose value is not the persisted key and whose name differs from `_grimoire_key` and `_grimoire_web_user_remember_me`

#### Scenario: Present a tampered, unknown, expired, or revoked session
- **WHEN** a request carries a modified cookie, a cookie whose session record is absent or revoked, or a session older than 14 days
- **THEN** the target treats the request as anonymous

#### Scenario: Reissue an aging session
- **WHEN** an authenticated request presents a session at least seven days old
- **THEN** the target issues a new session record with its own 14-day expiry and a cookie carrying the original authentication time, and the prior record remains valid only until its own expiry or revocation

#### Scenario: Open a link token in the browser application
- **WHEN** a browser opens a magic-link, email-change, or external-approval link, including on a cold load
- **THEN** the token is removed from the address bar before the session guard evaluates the navigation or any return path is computed, appears in no router state, history entry, or return path, and the shell response for that path sends `Cache-Control: no-store`

#### Scenario: Open an email-change link with a stale or absent session
- **WHEN** a browser opens an email-change link without an authenticated session from the preceding ten minutes
- **THEN** the browser application discards the token without consuming it and sends the user to reauthenticate with the settings page as the return path and a message to reopen the link

#### Scenario: Reauthenticate as the same user
- **WHEN** a signed-in user completes reauthentication
- **THEN** the target creates a new session record and cookie value with a new authentication time and deletes the record the browser presented

#### Scenario: Load an account response
- **WHEN** the browser loads the shell at a path that is not a link-token path, or any account API response
- **THEN** the response carries `Content-Security-Policy: frame-ancestors 'none'`, account API responses carry `Cache-Control: no-store`, and the shell still permits revalidation

#### Scenario: Submit a state change without antiforgery proof
- **WHEN** an authenticated browser sends an unsafe-method `/app-api/**` request without a valid antiforgery token
- **THEN** the target rejects the request without performing the change

#### Scenario: Reuse an anonymous antiforgery token after sign-in
- **WHEN** a browser sends a state-changing request after sign-in with an antiforgery token obtained while anonymous
- **THEN** the target rejects the request, and the browser application obtains a new token after every sign-in, sign-out, or principal switch

#### Scenario: Call an application API anonymously
- **WHEN** an anonymous browser calls an authenticated `/app-api/**` endpoint
- **THEN** the target returns `401` Problem Details instead of redirecting to sign-in

#### Scenario: Submit after another tab switched the user
- **WHEN** a settings form loaded for one user is submitted after another tab signed the browser in as a different user
- **THEN** the target applies nothing to either account, returns the principal-changed problem without a retried request, and the browser application leaves the form and announces the switch

#### Scenario: Supply a protocol or disguised return path
- **WHEN** a return path names `/openid/authorize` with a query, any other `/openid/` or `/oauth/` path except `/openid/authorize/continue`, a dot segment, or a token route in another case or with a trailing slash
- **THEN** the target and the browser application refuse it and use the local default path

#### Scenario: Confirm another user's email-change link
- **WHEN** a signed-in user submits an email-change link issued to a different user
- **THEN** the target returns the same generic invalid-link response as for an unknown link, consumes nothing, and changes neither account

#### Scenario: Supply an external return path
- **WHEN** a sign-in or authorization continuation names an absolute, scheme-relative, or backslash return path
- **THEN** the target ignores it and returns to a local default path

### Requirement: Target External Identity Issuer Binding
The target application SHALL run upstream OpenID Connect sign-in and linking for each runtime-configured provider with authorization code, PKCE, state, nonce, query response mode, and a correlation value consumed once. Sign-in and link MUST start only through POST requests carrying the antiforgery token, and a link start MUST also pass the ten-minute recency check. It SHALL record the ID token's validated issuer claim as the identity issuer, and that claim MUST equal the provider's discovery issuer. A link completion MUST be bound to the internal user who started it. Upstream tokens MUST NOT become target credentials. No provider SHALL be configured by default, and the target's own issuer MUST NOT be configurable as an upstream provider. An authority without HTTPS MUST be refused unless its host is loopback. An external-identity approval page MUST show the provider label and warn that approving lets that external account sign in as the user.

#### Scenario: Complete external sign-in with a validated issuer
- **WHEN** a configured provider returns a callback whose state, nonce, signature, audience, and issuer validate
- **THEN** the target reconciles the identity by that validated issuer and the nonempty subject under the baseline reconciliation rules

#### Scenario: Reject a mismatched or replayed callback
- **WHEN** a callback has a missing or reused correlation value, a wrong nonce, an issuer that differs from discovery, a wrong audience, or no subject
- **THEN** the target establishes no session or link and returns to a fixed first-party page with an error: settings when the callback is known to belong to a link, otherwise sign-in

#### Scenario: Start external sign-in or linking without a protected POST
- **WHEN** a browser starts external sign-in or linking with a GET request, without a valid antiforgery token, or, for linking, without a recent authenticated session
- **THEN** the target does not redirect to the provider and creates no external ceremony state

#### Scenario: Complete a link after the session changed
- **WHEN** a link callback completes while the browser session belongs to a different internal user from the one who started the link
- **THEN** the target rejects the link without attaching the identity to either user

#### Scenario: Keep email from merging identities during anonymous sign-in
- **WHEN** an anonymous sign-in callback for an unknown issuer and subject presents a verified email already owned by an internal user, including one linked at a different issuer
- **THEN** the target creates no link or session and starts the email-owner approval flow

#### Scenario: Review an external-identity approval
- **WHEN** an email owner opens a valid external-identity approval link
- **THEN** the page names the provider and warns that approving lets that external account sign in to this account before the owner submits

#### Scenario: Preview an external-identity approval
- **WHEN** the approval page previews a valid approval link, and later the owner previews it again or submits it
- **THEN** each preview returns only the provider label and consumes nothing, the submit still succeeds once, and an unknown, expired, consumed, or email-mismatched link gets one uniform preview failure

#### Scenario: Link under authenticated intent regardless of email
- **WHEN** a link callback started by an authenticated user presents an unknown issuer and subject whose email is missing, unverified, or owned by another internal user
- **THEN** the target links the identity to the starting user and never treats the external email as proof of ownership of any account

### Requirement: Target First-Party OpenIddict Provider
The target application SHALL expose an OpenIddict OAuth 2.0 and OpenID Connect provider at its configured issuer on the baseline paths: `/openid/authorize`, `/oauth/authorize`, `/oauth/token`, `/oauth/revoke`, `/oauth/introspect`, GET and POST `/openid/userinfo`, `/openid/jwks`, and `/.well-known/openid-configuration`. Discovery MUST identify `/openid/authorize` as the authorization endpoint and MUST advertise exactly:

- authorization-code and refresh-token grants and query response mode;
- public subjects and RS512 ID-token signing;
- `none`, `client_secret_basic`, and `client_secret_post` token authentication;
- only the `S256` code-challenge method;
- the claims `sub`, `email`, `email_verified`, and `preferred_username`;
- the scopes `openid`, `profile`, `email`, `cards:read`, `cards:write`, `catalog:read`, and `catalog:admin`.

JWKS signing entries MUST expose RSA key type, key identifier, modulus, and exponent without private key material. The provider MUST NOT expose dynamic client registration, and it MUST:

- use the internal user identifier as `sub`;
- report `email_verified` as `true` when the user's email is confirmed and `false` otherwise;
- accept authorization requests only by GET;
- accept only the `login` and `none` prompt values;
- use the configured issuer as an absolute URI in discovery and token `iss`, so an origin-only issuer ends in `/`;
- grant `catalog:admin` only to internal administrators;
- persist authorizations and tokens and reject a revoked or redeemed entry;
- require PKCE for every authorization-code request;
- issue a refresh token to a client permitted the refresh-token grant without requiring an advertised `offline_access` scope, and omit `offline_access` from the token response `scope` and the access-token `scope` claim;
- rotate refresh tokens without extending the 14-day ceiling, fail a redeemed refresh token with no reuse leeway, and revoke the remaining tokens of an authorization whose redeemed refresh token is presented again;
- on each refresh, reload the user, fail if the user no longer exists, and remove `catalog:admin` unless the user is still an internal administrator;
- put no email or profile claim in access tokens and accept only access tokens as bearer tokens;
- refuse to run over plain HTTP unless the issuer host is loopback;
- require client authentication for introspection;
- answer an unauthorized UserInfo request with `401`, an empty body, and a `Bearer` challenge.

Token lifetimes SHALL be 60 seconds for authorization codes, one hour for access and ID tokens, and 14 days for refresh tokens.

The target resumes an authorization that waited for sign-in through `/openid/authorize/continue`. That path MUST clear the continuation when it uses it, MUST resubmit the stored request through the authorization endpoint so that the client, redirect URI, PKCE, and scopes are validated again, and MUST show a local error, without redirecting, when no valid continuation exists. The continuation cookie MUST be `SameSite=Lax`, so the resume still works after an external sign-in returns from an upstream provider, and the most recent authorization request replaces any earlier continuation.

#### Scenario: Read target discovery
- **WHEN** a client requests the target discovery document
- **THEN** it receives issuer-derived endpoint URLs and exactly the advertised grants, response mode, subject type, signing algorithm, authentication methods, `S256` alone, claims, and seven scopes

#### Scenario: Complete a public S256 flow
- **WHEN** a signed-in user authorizes the documentation client with S256 PKCE and the client exchanges the code with the same redirect URI and verifier
- **THEN** the client receives an access token, a refresh token, and an RS512 ID token that verifies through JWKS for issuer, audience, nonce, access-token hash, and expiry, and the response sets `Cache-Control: no-store`

#### Scenario: Reject invalid authorization-code use
- **WHEN** a code is reused, the verifier is missing or wrong, `plain` PKCE is requested, or the redirect URI differs from the registration
- **THEN** the provider rejects the request without issuing tokens

#### Scenario: Resume authorization after target sign-in
- **WHEN** an anonymous browser sends a valid authorization request
- **THEN** the target keeps a sanitized continuation for at most 15 minutes without `prompt` or `max_age` and resumes it after a successful magic-link, password, or external sign-in

#### Scenario: Resume without a continuation
- **WHEN** a browser opens the authorization resume path with no valid continuation
- **THEN** the target shows a local error page and redirects nowhere

#### Scenario: Force or refuse interaction
- **WHEN** an anonymous request uses `prompt=none`, or a signed-in request uses `prompt=login` or an expired `max_age`
- **THEN** the provider returns `login_required` with the original state for the anonymous case, and signs the browser out and resumes after reauthentication for the forced case

#### Scenario: Rotate a refresh token
- **WHEN** a client refreshes with a current refresh token
- **THEN** it receives a different refresh token and a new access token

#### Scenario: Reuse a redeemed refresh token
- **WHEN** a client immediately presents a refresh token that was already redeemed
- **THEN** the request fails and every remaining token of that authorization is revoked

#### Scenario: Reuse a redeemed refresh token after pruning
- **WHEN** a client presents an already-redeemed refresh token after the pruning service has run
- **THEN** the redeemed entry is still stored, the request fails, and every remaining token of that authorization is revoked

#### Scenario: Read client-visible scopes
- **WHEN** the documentation client receives a token response and decodes its access token
- **THEN** neither the response `scope` nor the access-token `scope` claim contains `offline_access`, and the access token contains no email or profile claim

#### Scenario: Refresh after the user changed
- **WHEN** a client refreshes for a user who was deleted, or who lost internal-administrator status after `catalog:admin` was granted
- **THEN** the refresh fails for the deleted user, and the demoted user's new access token excludes `catalog:admin`

#### Scenario: Present an ID token as a bearer token
- **WHEN** a caller presents a valid target ID token as a bearer token
- **THEN** the target rejects it as an invalid token

#### Scenario: Revoke a current refresh token
- **WHEN** a client revokes its current refresh token and later refreshes with it
- **THEN** the refresh fails

#### Scenario: Read email verification for an unconfirmed account
- **WHEN** a user whose email is unconfirmed authorizes a client with the `email` scope and the client reads the ID token or UserInfo
- **THEN** the `email_verified` claim is `false`, and it is `true` for a user whose email is confirmed

#### Scenario: Attempt dynamic client registration on the target
- **WHEN** a caller looks for a dynamic client-registration operation on the target provider
- **THEN** none exists, and discovery advertises no registration endpoint

#### Scenario: Request an administrator scope as a normal user
- **WHEN** a user who is not an internal administrator authorizes a request that includes `catalog:admin`
- **THEN** the granted scopes and the issued access token exclude `catalog:admin`

#### Scenario: Call UserInfo without an authorized token
- **WHEN** a caller sends GET or POST `/openid/userinfo` without a valid access token
- **THEN** the provider returns `401` with an empty body and a `WWW-Authenticate` challenge using the `Bearer` scheme

### Requirement: Target Durable Signing And Data Protection Credentials
The target application SHALL keep its Data Protection key ring under one fixed application name in the target platform database. It SHALL keep its provider signing and encryption credentials in the target identity schema, with private material protected by Data Protection. The migration role MUST provision exactly one active RSA signing key of 3,072 bits with exponent 65,537 and one active symmetric encryption key, and only when none exists. The store MUST enforce at most one active credential per purpose, and concurrent migration runs MUST serialize. The web process MUST NOT generate credentials. Once the platform database is reachable, its target migrations are applied, and migration-role provisioning is complete, startup MUST fail closed, with a secret-free diagnostic, unless each credential decrypts, each RSA key is at least 2,048 bits with corresponding public and private parts, an RS512 self-test passes, and each key identifier resolves to exactly one public JWKS entry that contains no private or symmetric member. Credentials, sessions, and refresh tokens MUST survive web and container restarts.

#### Scenario: Provision credentials once
- **WHEN** the migration role runs twice against a clean target database
- **THEN** the first run creates one signing and one encryption credential and the second run changes neither

#### Scenario: Start with missing or noncompliant credentials
- **WHEN** the web process starts against a reachable, migrated, and provisioned database while a credential is undecryptable, undersized, mismatched, failing its self-test, or ambiguous by key identifier
- **THEN** startup fails without generating, rotating, or logging key material, while a missing credential instead counts as pending provisioning

#### Scenario: Restart the target
- **WHEN** the target web container restarts or the target stack is stopped and started without a reset
- **THEN** the JWKS key identifier, an existing session cookie, and an existing refresh token remain valid

#### Scenario: Provision concurrently
- **WHEN** two migration runs start at the same time against a database without credentials
- **THEN** exactly one active signing and one active encryption credential exist afterward

#### Scenario: Reset the credential rows
- **WHEN** the credential rows are deleted and the migration role runs again
- **THEN** JWKS shows a new key identifier, and refresh and access tokens issued before the reset are rejected

#### Scenario: Reset disposable target state
- **WHEN** the documented target reset recreates the target database
- **THEN** new credentials are provisioned and tokens and sessions issued before the reset are rejected

### Requirement: Target Local Client Re-Registration
The target application SHALL register first-party clients only from a checked-in local client manifest reconciled by the migration role. Reconciliation creates missing clients and updates their non-secret attributes, and it MUST NOT delete an undeclared client. The manifest SHALL declare the API documentation client as a public client with these properties:

- identifier `11111111-1111-1111-1111-111111111111`;
- no secret;
- authorization-code and refresh-token use with required S256 PKCE and response type `code`;
- authorization, token, and revocation endpoint permissions, without introspection permission;
- the sole redirect URI `/api/docs/oauth2-redirect` resolved against the issuer origin;
- all seven scopes;
- implicit first-party consent.

A confidential client MUST take its secret from a named environment variable, and the provider MUST store only a hash of it. When that variable changes, reconciliation MUST replace the stored hash and revoke the client's authorizations and tokens; an unset variable MUST fail reconciliation. The target MUST NOT import any Phoenix client row, secret, key, or token.

#### Scenario: Re-register the documentation client
- **WHEN** the migration role reconciles the manifest on a clean target database
- **THEN** the provider contains exactly the declared documentation client with its stable identifier, redirect URI, PKCE requirement, scopes, and no secret

#### Scenario: Authenticate a confidential client
- **WHEN** a test manifest declares a confidential client whose secret is supplied through its environment variable
- **THEN** the token endpoint accepts that secret through `client_secret_basic` and `client_secret_post`, rejects a wrong secret, and the store contains no plaintext secret

#### Scenario: Rotate a confidential client secret
- **WHEN** the owner changes a confidential client's secret variable and reruns the migration role
- **THEN** the new secret authenticates, the old secret fails, and the client's prior tokens are rejected

#### Scenario: Use an unknown client or redirect
- **WHEN** an authorization request names an unregistered client or an unregistered redirect URI
- **THEN** the target shows a local error and does not redirect to the requested destination

### Requirement: Target Server-Side Authorization Policies
The target application SHALL authorize through named server-side policies: authenticated browser user, internal administrator, premium product capability, and one bearer policy per OAuth scope. Each policy MUST resolve the current persisted user once per request and treat a missing user as unauthenticated. Administrator status and product tier MUST come from that persisted user, never from token claims or browser state. Accounts session authentication MUST NOT authorize `/api/v1/**`, and bearer authentication MUST NOT authorize `/app-api/**` or establish a browser session. The default scheme MUST select the Accounts session scheme for `/app-api/**`, bearer validation for `/api/v1/**`, and a scheme that never authenticates elsewhere. An endpoint that declares neither an Accounts policy nor explicit anonymous access MUST be denied, and the current-user contract MUST refuse to resolve on it. Unknown `/app-api/**` and `/health/**` paths MUST still return their `404` problems for every method. Concurrent access updates MUST NOT together remove the final internal administrator.

#### Scenario: Deny an administrator or premium feature
- **WHEN** a signed-in user without administrator status or the premium tier calls an endpoint protected by the matching policy
- **THEN** the target denies the call even if the browser or token presents a claim asserting the role or tier

#### Scenario: Cross authentication schemes
- **WHEN** a request presents only a valid browser session to a bearer-protected route, or only a valid bearer token to a session-protected route
- **THEN** the target treats the request as unauthenticated for that route

#### Scenario: Add an endpoint without a policy
- **WHEN** an `/api/v1/**` or `/app-api/**` endpoint declares neither an Accounts policy nor explicit anonymous access
- **THEN** the route-table test fails, a request to it is denied, and the current-user contract refuses to resolve there

#### Scenario: Demote two administrators concurrently
- **WHEN** two concurrent access updates each demote one of the last two internal administrators
- **THEN** at most one succeeds and at least one internal administrator remains

### Requirement: Cross-Runtime Identity Artifact Rejection And Forced Reauthentication
The target application SHALL authenticate only artifacts it issued from its own records. It MUST NOT read, map, copy, introspect, or honor Phoenix session or remember-me cookies, `users_tokens` rows, Boruta access tokens, refresh tokens, or authorization codes, Phoenix client secrets, or Phoenix signing keys. Users MUST sign in to the target again, and local clients MUST use their target registrations, after the final cutover.

#### Scenario: Present Phoenix browser artifacts
- **WHEN** a browser sends Phoenix-named session or remember-me cookies, or opens a magic link whose digest exists only in `users_tokens`
- **THEN** the target treats the browser as anonymous and refuses the link

#### Scenario: Present a Phoenix bearer or ID token
- **WHEN** a caller presents an opaque Boruta-format bearer token, or an ID token signed by a key the target did not provision that carries the target issuer and the target's active key identifier
- **THEN** the target rejects it as an invalid token

#### Scenario: Inspect target data access
- **WHEN** the integration suite captures every SQL statement issued by the target during the identity flows
- **THEN** no statement references `users_tokens` or any `oauth_` table, and the target model maps neither

#### Scenario: Inspect web-role privileges
- **WHEN** the migration role finishes granting the web role
- **THEN** its fact check proves the web role holds no privilege on `users_tokens` or any `oauth_` table, or the grants roll back

### Requirement: Target Development Mail Preview
The target application SHALL deliver account mail through a replaceable mail boundary. The only non-test delivery in this capability SHALL be an in-memory preview that is available exclusively in the ASP.NET Core Development environment. Startup MUST fail if the preview is enabled in any other environment. Preview messages MUST be lost on process restart, and only one-way token digests MUST be persisted. The target MUST accept only `Host` values naming the issuer host, `localhost`, or `127.0.0.1`.

#### Scenario: Read a magic link locally
- **WHEN** a Development target sends a sign-in message
- **THEN** the local mail preview shows that message until the process restarts

#### Scenario: Reach the preview through a foreign host name
- **WHEN** a request to `/dev/mailbox` or `/app-api/**` carries a `Host` value naming any other domain, as a DNS-rebinding page would
- **THEN** the target returns `400` without serving the preview or the endpoint

#### Scenario: Enable the preview outside Development
- **WHEN** the mail preview is enabled while the environment is not Development
- **THEN** startup fails with a configuration error before accepting requests

### Requirement: Target Credential Endpoint Abuse Controls
The target application SHALL apply configurable per-client-IP rate limits to access requests, password sign-in, external-identity starts, external-approval previews, and the token endpoint. The per-client-IP limit MUST run before any per-email control. Password sign-in MUST also refuse a client IP and normalized email pair after repeated failed verifications, counting only failures; per email alone it MUST apply only a bounded progressive delay, never a refusal. Access requests MUST cap mail sends per normalized email silently behind the uniform response, and a suppressed send MUST NOT invalidate an earlier unexpired link. These controls MUST treat known and unknown emails alike. The client IP MUST be the connection address; forwarded headers MUST NOT be trusted. A limited request MUST receive `429` Problem Details, or an OAuth error at the token endpoint, without performing the operation; a limited external-identity start, which is a top-level browser form post, MUST instead redirect with `303` to a fixed first-party page whose `reason` names the limit, keeping `Retry-After` and contacting no provider. Identity diagnostics MUST record only fixed event identifiers, outcomes, internal user identifiers, provider slugs, and client identifiers, and MUST NOT record emails, external subjects, tokens, codes, cookies, passwords, hashes, claims, or key material. Provider and token-validation library categories MUST be pinned to levels that cannot emit these values, and personally identifying library output MUST stay disabled.

#### Scenario: Exceed a credential rate limit
- **WHEN** one client exceeds the configured password sign-in or access-request limit
- **THEN** further requests in the window return `429` without verifying a password or sending mail

#### Scenario: Exhaust the owner's quotas from another address
- **WHEN** an attacker exceeds the failed-password and access-request quotas for the owner's email from other addresses
- **THEN** the attacker's address receives `429`, the owner still signs in with an already-sent unexpired link, and the owner still signs in with the correct password from a distinct address after at most the bounded delay

#### Scenario: Share one client address under local port publishing
- **WHEN** every client reaches the target through one shared address and the password limit for the owner's email is exhausted
- **THEN** the owner still signs in with an already-sent unexpired link

#### Scenario: Request more sign-in mail than the cap allows
- **WHEN** access requests for one email exceed the per-email mail cap
- **THEN** each receives the same uniform response, no further mail is sent, and earlier unexpired links still work

#### Scenario: Claim another address through a forwarded header
- **WHEN** a request carries `X-Forwarded-For` naming another address
- **THEN** the target partitions it by the connection address

#### Scenario: Inspect identity diagnostics
- **WHEN** the redaction test runs sign-in, linking, token, and failure flows with every log category at its shipped level
- **THEN** the captured logs contain none of the prohibited identity values

### Requirement: Target Local Administrator Provisioning
The target application SHALL provide a one-shot local command that grants internal-administrator status to an existing confirmed user identified by email. The command MUST NOT create users, change product tier, or emit the email or any credential in its diagnostics.

#### Scenario: Promote an existing user
- **WHEN** the owner runs the promotion command for an existing confirmed user
- **THEN** that user becomes an internal administrator and the command reports success by internal identifier only

#### Scenario: Promote an unknown or unconfirmed user
- **WHEN** the command names an email with no confirmed user
- **THEN** it changes nothing and exits with a failure code
