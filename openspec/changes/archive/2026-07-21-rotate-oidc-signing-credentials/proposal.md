## Why

Sanitized Gate-0 inspection proved that the canonical local PostgreSQL store contains a persisted RSA-1024 OAuth/OIDC signing key while the first-party provider advertises RS512. The same legacy generator can create another undersized key, so replacing only the observed row would leave a recurrence path. This is the program's blocking G3 identity defect: ordinary provider use and provider-dependent migration work cannot proceed until both persisted state and every creation path are strong, restart-durable, and verifiably secret-safe.

The repository is a local-only hobby application with one verified public documentation client and no access-token rows at the characterization checkpoint. That bounded footprint makes immediate local rotation practical, but it does not justify exposing key material, assuming every token/code table is empty later, or skipping backup, rollback, protocol, and restart evidence.

## What Changes

- Add a secret-free signing-credential audit that covers the canonical local database, seeds, client creation/update, and every reachable key-generation path without emitting private JWK members or credential values.
- Remove repository-owned undersized RSA generation so every committed RS512 signing credential is at least 2,048 bits and repository-generated credentials are RSA-3,072 with exponent 65,537.
- Rotate persisted weak signing material under an explicit local backup, token/code inventory, issuance block, immediate weak-key retirement, and recovery procedure; fail closed when signing state is missing, weak, malformed, or ambiguous.
- Preserve one restart-durable signing identity until an intentional rotation, publish only public JWKS members, and prevent idempotent seeds or client maintenance from silently replacing a valid strong key.
- Prove the built-in public client's S256 authorization-code flow, RS512 ID-token verification through JWKS, refresh/revocation behavior, seed idempotency, restart persistence, weak-key rejection, and secret-free diagnostics with focused and full repository tests.
- Keep all work local to the current Phoenix/Boruta provider and PostgreSQL store. This change does not introduce .NET/OpenIddict, redesign account ceremonies, create a hosted secret service, or correct unrelated baseline identity/API gaps.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `identity-and-access`: strengthen the first-party provider's persisted signing-credential lifecycle, public JWKS contract, local recovery boundary, and verified S256/RS512 flow.

## Impact

- Current Phoenix/Boruta provider initialization, seeds, client/key maintenance, and any supporting audit or rotation command.
- OAuth/OIDC-focused tests for discovery, JWKS, authorization-code exchange, token verification/refresh/revocation, persistence, restart, and adversarial key state.
- The canonical local PostgreSQL identity store only after the already-verified custom-format backup/restore boundary is rechecked immediately before mutation.
- Normal OpenSpec sync into `identity-and-access`; the child must archive without `--skip-specs` after independent security and implementation review.
- No remote deployment, production traffic, managed key store, compatibility cohort, or multi-instance rotation protocol is introduced.
