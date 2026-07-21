## ADDED Requirements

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
