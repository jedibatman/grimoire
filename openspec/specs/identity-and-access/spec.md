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
The system SHALL back each authenticated browser session with an opaque persisted user token whose maximum validity is 14 days. It SHALL offer browser-session-only login and an optional 14-day remembered-device cookie, SHALL integrity-protect both the browser-session and remembered-device cookies with a `SameSite=Lax` policy, SHALL issue a replacement token for an active session whose token is at least seven days old, and SHALL preserve the authentication timestamp needed for recent-authentication checks.

#### Scenario: Set browser authentication cookies
- **WHEN** the system sets its browser-session cookie or optional remembered-device cookie
- **THEN** the cookie is integrity-protected and uses a same-site Lax policy

#### Scenario: Authenticate from a valid browser session
- **WHEN** a request presents a valid unexpired session token or remembered-device cookie
- **THEN** the system resolves the canonical user, restores the authenticated scope, and associates live browser connections with that session

#### Scenario: Refresh an aging session
- **WHEN** an otherwise valid active session token is at least seven days old
- **THEN** the system issues a new session token and refreshes the remembered-device cookie when that option is active while the prior token remains valid until its original 14-day expiry or an explicit revocation

#### Scenario: Switch authenticated principals
- **WHEN** a browser signs in as a different internal user from the one already in its session
- **THEN** the system renews and clears the prior browser session before establishing the new principal

#### Scenario: Log out the current browser session
- **WHEN** a signed-in or anonymous browser invokes logout
- **THEN** the system deletes the current session token when present, clears the session and remembered-device cookie, disconnects that session's live connections, preserves the selected locale, and redirects to login without revoking other-device sessions

#### Scenario: Inspect or revoke other sessions
- **WHEN** a user looks for an account surface that enumerates or revokes other-device sessions
- **THEN** the system exposes no such browser capability in the current baseline

### Requirement: Recent Authentication Boundary
The system SHALL record a fresh authentication time after successful sign-in. Entry to account settings MUST require an authenticated session whose authentication time is no more than ten minutes old; an older or absent authentication MUST redirect the user to reauthenticate.

#### Scenario: Enter settings after fresh authentication
- **WHEN** an authenticated user opens account settings within ten minutes of authentication
- **THEN** the system permits the settings view

#### Scenario: Enter settings with a stale session
- **WHEN** an authenticated user opens account settings more than ten minutes after authentication
- **THEN** the system denies the settings view and redirects to the unified reauthentication entry

#### Scenario: Invoke a linked-identity action directly
- **WHEN** an authenticated user invokes a link or unlink route without first remounting the settings view
- **THEN** the route enforces authenticated ownership but does not independently repeat the ten-minute settings-mount check

### Requirement: Password Compatibility Boundary
The system SHALL continue to authenticate an existing user who has a stored password when valid email-and-password credentials are submitted to the compatibility session endpoint. Invalid credentials MUST produce one generic outcome that does not disclose whether the email or password was wrong. A valid password replacement MUST contain 12 through 72 characters and no more than 72 bytes, MUST require authentication within the preceding 20 minutes, MUST revoke every existing token for the user, and MUST establish a new session after disconnecting the revoked sessions.

#### Scenario: Use an existing password credential
- **WHEN** a user with a stored password submits the matching normalized email and password to the compatibility endpoint
- **THEN** the system establishes the same canonical browser principal used by magic-link sign-in

#### Scenario: Submit invalid password credentials
- **WHEN** a submitted email is unknown or its password is wrong
- **THEN** the system returns the same invalid-credentials outcome and does not reveal which value failed

#### Scenario: Replace a password through the compatibility endpoint
- **WHEN** a user authenticated within the preceding 20 minutes submits a valid new password with a matching confirmation when confirmation is supplied
- **THEN** the system stores the replacement securely, revokes and disconnects all prior user tokens, and signs the user in with the new credential

#### Scenario: Render current browser account controls
- **WHEN** a user opens the unified login or account-settings interface
- **THEN** the system presents no password login, enrollment, or change form

### Requirement: Confirmed Email And Locale Settings
The authenticated settings experience SHALL let a recently authenticated user request a confirmed-email change and select either `en-US` or `en-GB` as the persisted locale. An email change MUST remain pending until the user follows a single-use link delivered to the proposed address; that link MUST expire after seven days and MUST remain bound to the account's prior email context.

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
- **THEN** it selects the saved user preference, then the session preference, then the request language, and finally `en-US`, and it seeds a blank user preference at successful login

#### Scenario: Save an unsupported locale
- **WHEN** a user submits a locale other than `en-US` or `en-GB`
- **THEN** the system rejects the preference without changing the saved locale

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
The system SHALL expose a first-party OAuth 2.0 and OpenID Connect provider at its configured issuer with these current endpoints: `/openid/authorize`, `/oauth/authorize`, `/oauth/token`, `/oauth/revoke`, `/oauth/introspect`, GET and POST `/openid/userinfo`, `/openid/jwks`, and `/.well-known/openid-configuration`. The discovery document MUST identify `/openid/authorize` as the authorization endpoint and MUST advertise authorization-code and refresh-token grants, query response mode, public subjects, RS512 ID-token signing, `none`, `client_secret_basic`, and `client_secret_post` token authentication methods, `S256` and `plain` code-challenge methods, and the claims `sub`, `email`, `email_verified`, and `preferred_username`.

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
The system SHALL maintain the built-in API documentation client as a public client with identifier `11111111-1111-1111-1111-111111111111`, no token-endpoint authentication method, PKCE enabled, and the sole seeded redirect URI `{issuer}/api/docs/oauth2-redirect`. Although the current client record contains an autogenerated secret, the public client MUST NOT rely on that value as a caller credential. The registration SHALL declare authorization-code, refresh-token, revocation, and introspection operations and all seven current scopes. Because introspection requires client authentication and this client declares no authentication method, the declared introspection operation MUST NOT be treated as usable compatibility for the current client population. No other local, tracked, hosted, or personal-automation client is part of the verified current compatibility population.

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
The system SHALL audit every persisted first-party OAuth client's signing pair before ordinary provider use. Each present pair MUST be parseable RSA material whose persisted public component contains no private or symmetric parameter, whose public and private components correspond, whose private component passes an RS512 signing self-test, whose configured signing algorithm is compatible, whose modulus is at least 2,048 bits, and whose effective key identifier resolves to exactly one current public JWKS entry. Every repository-generated signing credential MUST be RSA-3,072 with exponent 65,537. Repository-controlled provisioning MUST commit only an explicit compliant pair; ordinary setup MUST preserve compliant signing state and MUST fail closed rather than silently rotating noncompliant state. Explicit local remediation MUST atomically replace the known noncompliant documentation-client pair without changing non-key client or identity state, MUST retire the weak key without overlap, and MUST preserve the replacement across setup and restart. Audit, failure, and verification evidence MUST NOT disclose credential, token, personally identifying, database-connection, dump-location, or private-key-derived values.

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
