## 1. Plan Approval

- [x] 1.1 Strictly validate the proposal, design, `identity-and-access` delta, task DAG, normal-sync archive mode, and local-only/no-runtime-mutation boundary.
- [x] 1.2 Complete independent security/protocol, data-recovery, Elixir/Ecto/Boruta feasibility, and broad OpenSpec plan reviews; record and incorporate every P0-P2 finding.
- [x] 1.3 Rereview the exact integrated artifacts in every lane until no P0-P2 finding remains, and record reviewer scope, corrections, and closeout in the design.
- [x] 1.4 Mark modernization umbrella Task 3.3 complete and commit the strictly valid apply-ready child plus plan-review evidence before any application or canonical-state mutation.

## 2. Strong Credential Core

- [x] 2.1 Add `Grimoire.Oauth.SigningCredentials` generation and parsing helpers that create RSA-3,072/e=65,537 pairs, reject private/symmetric parameters in public fields, perform an RS512 sign-and-verify self-test, and return only fixed secret-free errors.
- [x] 2.2 Implement pair validation for RSA type, public/private correspondence, public-only canonical form, configured-algorithm compatibility, minimum modulus size, generated-key target size, and effective Boruta `kid` consistency.
- [x] 2.3 Add focused crypto tests covering compliant generation plus weak, malformed, non-RSA, public-field-private, mismatched, parseable-but-nonfunctional-private, incompatible-algorithm, stale-override, and duplicate-`kid` failures without writing key material to test output or fixtures.
- [x] 2.4 Implement the safe client-creation seam by composing Boruta's client and explicit-key changesets in one transaction, including rollback when strong-pair application or insertion fails.
- [x] 2.5 Add an architecture test that rejects every repository or fixture invocation of Boruta direct admin creation, all defaulted/partial regeneration arities, and the dynamic-registration/client-creation chain, permitting only the explicit-pair safe seam.
- [x] 2.6 Commit the reviewed strong-credential core and focused tests as one coherent slice.

## 3. Audit, Initialization, And Startup Enforcement

- [x] 3.1 Implement a query-only in-transaction audit seam that checks every persisted signing pair and unique effective `kid`, permits an empty store, and returns sanitized aggregate findings without opening a transaction or serializing client records/changesets.
- [x] 3.2 Add the standalone no-start audit Mix task using application configuration plus an explicitly started single-connection repository and a read-only transaction around the shared query seam, with machine-readable and human-readable secret-free output.
- [x] 3.3 Replace seed and OAuth fixture client creation with the safe seam; preserve compliant seeded keys during updates and fail ordinary setup on any present noncompliant key.
- [x] 3.4 Add the startup gate immediately after `Grimoire.Repo` and before Oban, PubSub, or the endpoint, with fixed remediation guidance when persisted signing state fails audit.
- [x] 3.5 Test empty-store initialization, seed rerun stability, compliant startup, noncompliant startup refusal, and the absence of Phoenix/Oban/provider startup from the audit task.
- [x] 3.6 Run formatting and the focused credential, seed, fixture, audit, and startup suites; resolve all failures.
- [x] 3.7 Obtain independent security and data-lifecycle review of the core/audit slice, fix every material finding, and rereview until no P0-P2 findings remain.
- [x] 3.8 Commit the reviewed audit, initialization, and startup-enforcement slice.

## 4. Explicit Offline Rotation

- [x] 4.1 Implement a no-start rotation Mix task restricted to the configured documentation client; require a single-connection repository, an absent `Boruta.Cache`, and explicit acknowledgements for stopped writers, fresh isolated restore proof, approved inventory, immediate old-ID-token invalidation, and forward-only serving-state recovery.
- [x] 4.2 Fail if another canonical-database client session exists; inside one transaction acquire a scoped advisory lock, write-conflicting locks over `oauth_clients`, `oauth_tokens`, `oauth_scopes`, and `oauth_clients_scopes`, and the client row lock before rechecking the exact client, seven-scope, zero-`oauth_tokens`, and no-unexpected-client preconditions.
- [x] 4.3 Generate and validate the replacement in memory, update only key-associated fields and timestamp, assert exactly one affected client, rerun the query-only audit seam inside the write transaction, commit without a cache side effect, and exit before the next clean Boruta start.
- [x] 4.4 Prove the rotation preserves client ID, secret, grants, redirect URIs, PKCE, TTLs, scopes, metadata, authentication methods, OAuth/browser tokens, users, and external identities without delete/reinsert behavior.
- [x] 4.5 Add fault-injection and concurrency tests showing generation, validation, persistence, and post-write audit failures roll back and competing rotations yield one stable compliant result under the approved locks.
- [x] 4.6 Test that any unexpected client, OAuth token/code row, scope drift, other database session, active cache, missing owner acknowledgement, missing isolated restore acknowledgement, or already-compliant state refuses mutation with a fixed secret-free outcome.
- [x] 4.7 Capture task output in tests and prove it contains no PEM, JWK parameters, secrets, JWTs, tokens, subjects, derived key fingerprints, connection strings, dump paths, local machine paths, or inspected secret-bearing structs.
- [x] 4.8 Run formatting and all focused rotation/audit suites, obtain independent security and recovery review, fix every material finding, and rereview until no P0-P2 findings remain.
- [x] 4.9 Commit the reviewed offline-rotation implementation and tests.

## 5. Provider Conformance And Durability

- [x] 5.1 Strengthen JWKS tests to require unique current `kid` values, RSA modulus at or above 2,048 bits, and absence of all private or symmetric JWK members.
- [x] 5.2 Extend the S256 authorization-code flow to verify an RS512 ID token through exactly one served JWKS key and validate issuer, audience, expiry, nonce, and access-token hash while retaining wrong-verifier rejection and refresh rotation/revocation.
- [x] 5.3 Add adversarial verification for modified payload/signature, `alg=none`, symmetric substitution, unknown `kid`, wrong public key, malformed token, and retired weak key.
- [x] 5.4 Prove explicit rotation removes the weak public key immediately, a fresh setup commits only RSA-3,072, and repeated seed/setup plus two clean application restarts each begin with an empty cache and preserve the strong key identity.
- [x] 5.5 Update `README.md` and `docs/architecture.md` with the current strong-key lifecycle, startup failure mode, no-start audit/rotation commands, isolated backup/recovery boundary, logical key retirement, immediate old-ID-token invalidation, and local-only limitation.
- [x] 5.6 Run the full identity/provider suites and `mix precommit`; obtain independent provider-conformance and broad implementation review, fix every material finding, and rereview until no P0-P2 findings remain.
- [x] 5.7 Commit the reviewed conformance, durability, and current-state documentation slice.

## 6. Canonical Local Apply

- [x] 6.1 Confirm every implementation commit required to perform the canonical rotation precedes every post-baseline identity runtime mutation, stop Phoenix/app-init/schedulers and other database users, and record the exact initial local container state for later restoration; record any later behavior-preserving verification cleanup separately.
- [x] 6.2 Run the secret-free canonical audit and require exactly the stable documentation client, seven expected scopes, one matching RSA-1,024 pair, zero `oauth_tokens`, and no unexpected first-party consumer; stop and revise this change if any value drifted.
- [x] 6.3 Create a fresh mode-`0600` PostgreSQL custom-format dump outside Git, deterministically bootstrap an isolated fresh PostgreSQL 16 container/cluster, restore with `pg_restore --exit-on-error --single-transaction`, and record sanitized equality evidence for schema/migrations, roles, sequences, aggregate counts, client configuration, and secret-bearing record families.
- [x] 6.4 Record the Repository Owner's immediate execution-time acknowledgement of old-ID-token invalidation and forward-only serving-state recovery, then run the explicit offline rotation once and independently confirm exactly one in-place client key update with all non-key state unchanged.
- [x] 6.5 Start the exact new code with an empty Boruta cache, rerun normal setup/seeds, verify RSA-3,072/public-only JWKS/S256-RS512 conformance, and complete two clean restarts with stable key identity and no weak active key.
- [x] 6.6 Create a mode-`0600`, offline, owner-controlled successor backup outside Git; repeat Task 6.3's complete isolated-cluster bootstrap, transactional restore, roles/permissions, schema/migration, sequence, aggregate-count, client-configuration, secret-family fidelity, and strong-key audit proof; then record separate Repository Owner acknowledgement before best-effort deletion of the pre-rotation dump, document that logical retirement is not forensic erasure, delete scratch state, and restore the initial local container running/stopped state.
- [x] 6.7 Commit only sanitized canonical apply evidence; verify the evidence and change diff contain no database dump, PEM, private JWK parameters, token/secret value, fingerprint, sensitive connection string, or machine-local path, and classify any repository-wide placeholder or code-constructed credential-bearing URL separately.

## 7. Verification And Archive Readiness

- [x] 7.1 Re-run focused crypto/audit/rotation/provider tests, the full `mix precommit`, strict child/main OpenSpec validation, governance validation, and repository secret/path scans from clean code commit `bb06caa`.
- [x] 7.2 Obtain independent final security, data-recovery, protocol, and broad evidence review; resolve evidence contradictions and record the Repository Owner's local-only legacy-freeze acceptance for P2 findings that do not justify delaying the .NET replacement.
- [x] 7.3 Verify the one delta requirement and all eleven scenarios against committed implementation and canonical evidence with `openspec-verify-change`; distinguish current-state coverage from explicitly accepted future regression-proof gaps in the frozen legacy issuer.
- [x] 7.4 Record exact verification, review, and legacy-freeze closeout; mark every child task complete and commit the archive-ready active change. The orchestrator then archives normally without `--skip-specs`, strictly validates all remaining changes and generated main specs, runs governance, proves archived-delta/main parity, and commits the archive with modernization umbrella Task 3.4.
