## MODIFIED Requirements

### Requirement: Password Compatibility Boundary
The system SHALL authenticate an existing user who has a stored password when valid email-and-password credentials are submitted to the password session endpoint. Invalid credentials MUST produce one generic outcome that does not disclose whether the email or password was wrong. A user whose stored password hash is absent MUST NOT authenticate with any password. A valid password replacement MUST contain 12 through 72 characters and no more than 72 bytes, MUST require authentication within the preceding 20 minutes, MUST revoke every existing session for the user, and MUST establish a new session. The application MUST verify stored bcrypt hashes with `$2a$`, `$2b$`, or `$2y$` prefixes, the format of hashes copied in from the earlier database, only when the hash's two-digit cost is from `04` through `14`: `04` is bcrypt's own minimum, and a higher cost than `14` would let a stored value buy unbounded work per sign-in. After a successful verification it MUST replace any bcrypt or outdated hash with the ASP.NET Core password-hasher format in the same transaction. It MUST treat an absent, malformed, or unknown-format hash, a bcrypt hash with a cost outside that range, or an unknown email, as a generic failure after exactly one dummy ASP.NET Core password-hasher verification at the framework iteration count. A password replacement MUST also revoke the user's provider authorizations and OAuth tokens.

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

#### Scenario: Refuse a bcrypt cost outside the verified range
- **WHEN** a sign-in submits a password for a user whose stored bcrypt hash has a cost below `04` or above `14`
- **THEN** the application runs no bcrypt verification, runs exactly one dummy ASP.NET Core password-hasher verification, returns the generic invalid-credentials outcome, and leaves the stored hash unchanged

#### Scenario: Replace a password through the password endpoint
- **WHEN** a user authenticated within the preceding 20 minutes submits a valid new password with a matching confirmation when confirmation is supplied
- **THEN** the system stores the replacement securely, revokes all prior sessions of the user, revokes that user's provider authorizations and OAuth tokens, and signs the user in with the new credential

#### Scenario: Render current browser account controls
- **WHEN** a user opens the unified login or account-settings interface
- **THEN** the system presents no password login, enrollment, or change form

### Requirement: External Identity Reconciliation Without Email Auto-Merge
The system SHALL identify an external identity by the provider issuer and subject pair and MUST keep that pair globally unique. Each internal user MUST have no more than one linked identity for a configured provider. A recognized issuer-and-subject pair, presented through the provider it was stored under, SHALL sign in its existing internal owner and refresh the retained provider claims; email alone MUST NOT silently attach an identity to an existing account. A stored identity SHALL also keep the slug of the provider it was first stored under, and its issuer-and-subject pair MUST be used only through that provider: a sign-in, link, or email approval that presents the pair through a provider with a different slug, even one with the same authority, MUST create no session, user, or link and MUST leave the stored identity unchanged. Renaming a configured provider's slug therefore strands every identity stored under the old slug. Such an identity can no longer sign in, and cannot be linked again through the renamed provider; an outstanding approval naming the old slug is invalid; and account settings still list it, labeled by its stored slug, so its owner can unlink it under the usual last-sign-in-method rule. After that unlink, the same upstream account MAY be linked again through the renamed provider. The application MUST NOT rewrite stored provider slugs on its own.

#### Scenario: Sign in an existing linked identity
- **WHEN** a valid callback has an issuer and subject already linked to an internal user under the callback's provider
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
- **WHEN** the email owner submits a valid approval link and the issuer-and-subject pair is still available under the approval's provider
- **THEN** the system confirms the internal user if necessary, links the identity, consumes the approval link, and signs in the canonical user

#### Scenario: Reject an identity owned elsewhere
- **WHEN** an authenticated link or email approval names an issuer-and-subject pair already linked to another user
- **THEN** the system rejects the attachment without moving or duplicating the identity

#### Scenario: Refuse an identity stored under another provider
- **WHEN** a sign-in callback, a link callback, or an email approval presents an issuer and subject already stored under a different provider slug
- **THEN** the system creates no session, user, or link, leaves the stored identity, its provider, its owner, and its last-used time unchanged, and, for an approval, leaves the approval link unconsumed

#### Scenario: Recover links after a provider slug is renamed
- **WHEN** a configured provider keeps its authority but its slug is renamed, and a user whose identity is stored under the old slug, and whose account is confirmed or has another external identity, signs in another way
- **THEN** sign-in and linking through the renamed slug with that identity are refused, account settings list the identity labeled by its old slug, and once the owner unlinks it, linking the same upstream account through the renamed slug succeeds unless the account already links another identity through the renamed slug

#### Scenario: Unlink an owned identity safely
- **WHEN** an authenticated owner unlinks an identity and the account has a confirmed email or another external identity
- **THEN** the system removes that owned link, while an unconfirmed account with no other sign-in method MUST retain its last identity
