## Context

Gate 0 found one canonical local OAuth client, no `oauth_tokens` rows, no external first-party consumers, and an RSA-1,024 signing pair persisted in PostgreSQL. Boruta 2.3.5 advertises and signs RS512 for that client, but its client changeset and no-argument regeneration path generate RSA-1,024 keys. Existing seed updates preserve the persisted pair, so a row-only repair would leave fresh databases and repository-owned client creation able to reproduce the defect.

Boruta stores one signing pair per OAuth client. ID tokens use the client private key and a configured `id_token_kid` override when present; JWKS derives its `kid` from the private key and publishes the corresponding public key directly from PostgreSQL. The schema has no retired-key ring, so replacing the pair removes old-ID-token verification immediately. Access codes, access tokens, and refresh tokens are opaque database records and are distinct from browser-session and magic-link tokens.

The repository is a local-only hobby application. There is no hosted runtime, production traffic, external compatibility cohort, managed key service, or multi-instance rollover requirement. Even so, the canonical database is non-disposable and its Gate-0 inventory is snapshot-bound. The apply step must reproduce that inventory and a restore-tested backup immediately before changing signing state.

## Goals / Non-Goals

**Goals:**

- Make every signing credential committed by a repository-owned creation or rotation path RSA-3,072 with exponent 65,537.
- Reject any persisted first-party signing pair that is malformed, mismatched, ambiguous, incompatible with the configured signing algorithm, or below the RSA-2,048 minimum.
- Preserve a compliant pair through seeds and restarts until an explicit rotation.
- Replace the known weak local pair atomically while preserving the client registration and every non-signing identity record.
- Keep JWT `kid` selection and public JWKS publication consistent and secret-free.
- Prove the current S256 authorization-code and RS512 ID-token contract after rotation.

**Non-Goals:**

- Upgrading or forking Boruta, changing the OAuth schema, or implementing a retained-key ring.
- Changing RS512, removing the currently advertised `plain` PKCE method, or redesigning any account ceremony.
- Rotating client secrets, browser sessions, magic-link/email-change tokens, passwords, upstream-provider secrets, or Data Protection material.
- Adding dynamic client registration, .NET/OpenIddict, hosted key management, remote deployment, rolling overlap, or multi-instance coordination.
- Correcting unrelated baseline identity and API gaps.

## Decisions

### 1. Keep Boruta pinned and own the safe write seam

Grimoire SHALL keep Boruta 2.3.5 for this bounded change. A new `Grimoire.Oauth.SigningCredentials` module SHALL own repository-controlled signing-key generation, client creation, validation, audit, and rotation.

Generation SHALL use `JOSE.JWK.generate_key({:rsa, 3072, 65_537})`. Client creation SHALL compose Boruta's `Client.create_changeset/2` with `Client.key_pair_changeset/2` containing both explicit PEM values before the insert commits. Boruta may construct an RSA-1,024 value transiently inside its dependency changeset, but no repository-owned path may persist or publish that value.

Repository source and test fixtures SHALL NOT invoke Boruta's direct admin client creation, any defaulted or partial key-regeneration arity, or the dependency dynamic-registration/client-creation chain. A static architecture test SHALL guard every weak-generation entry point and permit only the explicit-pair changeset pipeline inside the owned safe seam. The unexposed dependency dynamic-registration API remains outside this change; Grimoire continues to expose no dynamic-registration route.

### 2. Validate pairs and derive one effective key identity

Validation SHALL parse the public and private PEM independently, require RSA material, reject a `public_key` value containing any private or symmetric JWK member, derive the canonical public key from the private key, and compare modulus and exponent. It SHALL also perform an in-memory RS512 sign-and-verify self-test so a parseable but nonfunctional private key cannot pass startup audit. Imported or persisted RSA keys MUST be at least 2,048 bits; repository-generated keys MUST be exactly 3,072 bits with exponent 65,537.

For every persisted client, the audit SHALL require a signing algorithm compatible with the stored RSA pair, a derived `kid` that is unique across the current client population, and either a null `id_token_kid` or an override exactly equal to the Boruta-derived value. Missing, malformed, mismatched, weak, duplicate, or unresolvable state SHALL be reported with a fixed error code and no credential data.

The seeded client SHALL leave `id_token_kid` null so token signing and JWKS use the same Boruta derivation. Explicit rotation SHALL normalize a stale override to null only as part of the key-associated update.

### 3. Separate initialization, startup enforcement, and explicit remediation

An empty store SHALL pass startup audit so migrations and first initialization can proceed. Empty-store seeds SHALL create the stable documentation client with an explicit strong pair in the same database transaction. A seed rerun SHALL update non-key registration attributes while preserving a compliant pair and effective `kid`.

Seeds SHALL NOT silently repair present noncompliant signing state. A weak, missing, malformed, mismatched, or ambiguous persisted pair SHALL stop ordinary setup with instructions to run the explicit audit and remediation procedure.

A startup gate SHALL run after `Grimoire.Repo` starts and before Oban, PubSub, or the HTTP endpoint. Any present noncompliant pair SHALL fail application startup, preventing ordinary provider use. The rotation task SHALL start only application configuration, crypto/database dependencies, and a single-connection repository; it SHALL NOT start `Grimoire.Application`, Phoenix, Oban, or the Boruta runtime cache. It SHALL assert that `Boruta.Cache` is absent before rotation.

### 4. Make audit output useful but non-secret

The audit implementation SHALL expose an internal query-only seam that uses its caller's checked-out connection without opening or changing a transaction. The standalone no-start task SHALL wrap that seam in a read-only transaction; rotation SHALL call the same seam inside its existing write transaction after the update. Both forms SHALL report only fixed result codes, aggregate counts, RSA bit-length buckets, expected-client presence, token/code row counts, pair-match booleans, `kid` consistency booleans, and pass/fail status.

It SHALL NOT emit PEM, JWK modulus or exponent, client secrets, JWTs, token/code values, subjects, nonce/state, redirect payloads, private-key-derived fingerprints or digests, connection strings, database dumps, or machine-local paths. Errors SHALL not inspect or serialize Ecto structs or changesets that may contain secret fields.

### 5. Use a conservative offline apply gate

The canonical rotation SHALL proceed only while Phoenix, app-init, schedulers, and all other database users are stopped. Immediately before mutation, the orchestrator SHALL:

1. reproduce a secret-free audit showing exactly the stable documentation client, the seven expected scopes, one valid matching RSA-1,024 pair, zero total `oauth_tokens` rows, and no unexpected client or tracked/configured first-party consumer;
2. create a mode-`0600` PostgreSQL custom-format dump outside Git;
3. restore it with `pg_restore --exit-on-error --single-transaction` into an isolated fresh PostgreSQL 16 container or cluster, using deterministic role and database bootstrap rather than another database in the source cluster; and
4. verify schema/migration state, roles, sequences, aggregate row counts, client configuration, and secret-bearing record families without exposing their contents.

Any inventory drift SHALL block mutation and require a revised compatibility decision. The command SHALL require explicit acknowledgement of the fresh restore proof and expected inventory; acknowledgement does not replace the orchestrator's recorded evidence.

### 6. Rotate in place, under lock, with no old-key overlap

Immediately before rotation, the Repository Owner SHALL acknowledge the immediate old-ID-token invalidation and forward-only serving-state recovery boundary. The task SHALL prove that its pool has exactly one connection and that no other client session is connected to the canonical database. It SHALL then acquire a transaction-scoped advisory lock plus write-conflicting table locks over `oauth_clients`, `oauth_tokens`, `oauth_scopes`, and `oauth_clients_scopes`, row-lock the stable client, and repeat the client/token/scope preconditions inside the transaction. Only then may it generate and validate the replacement in memory and update exactly the stable client's `public_key`, `private_key`, `id_token_kid`, and timestamp. It SHALL preserve the client ID, client secret, grants, redirect URIs, PKCE configuration, TTLs, scopes, metadata, authentication methods, all OAuth/browser tokens, users, and external identities.

The transaction SHALL roll back on generation, validation, persistence, or post-write audit failure. Because the task proved `Boruta.Cache` absent and all application users stopped, it SHALL perform no nontransactional cache side effect. After commit the task SHALL exit, and the next normal Boruta start SHALL begin with an empty cache and load the committed strong pair before provider use. This avoids a window in which JWKS reads the new database key while token issuance uses a cached old key.

Commit immediately retires the weak signing key: post-rotation JWKS SHALL contain the new public key and SHALL NOT retain the old key. That intentionally invalidates verification of any old ID token, which the fresh zero-token and zero-consumer gate makes acceptable for this local change. This is not graceful rollover and MUST NOT be represented as externally safe rotation.

### 7. Preserve protocol behavior and prove the cryptography

Discovery SHALL continue to advertise RS512 and the current `S256` and `plain` PKCE methods. The current public client SHALL continue to complete an S256 authorization-code exchange, reject a wrong verifier, rotate and revoke refresh credentials, and receive an ID token whose `alg` is RS512.

The conformance test SHALL select exactly one served JWKS entry by the token header `kid`, verify the signature while algorithm-pinned to RS512, and validate issuer, audience, expiry, nonce, and access-token hash. JWKS tests SHALL require unique `kid` values, RSA modulus size at or above the floor, and absence of private or symmetric members including `d`, `p`, `q`, `dp`, `dq`, `qi`, `oth`, and `k`.

Adversarial tests SHALL reject a modified payload, modified signature, `alg=none`, symmetric-algorithm substitution, unknown `kid`, wrong public key, malformed token, and the retired key. Protocol tests run against disposable test or restored scratch state, not by creating canonical token rows.

### 8. Preserve restart durability and define recovery

After canonical rotation, normal setup/seeds and two clean application restarts SHALL retain the same effective public key identity and RSA-3,072 strength. A fresh empty-store setup SHALL independently prove strong creation. A mode-`0600`, offline, owner-controlled, custom-format successor backup outside Git SHALL repeat the complete isolated PostgreSQL 16 bootstrap and `pg_restore --exit-on-error --single-transaction` procedure. It SHALL prove roles/permissions, schema/migrations, sequences, aggregate counts, client configuration, secret-bearing record-family fidelity, and the strong-key audit before the pre-rotation copy is eligible for deletion approval.

Before transaction commit, any failure leaves the database unchanged. After commit, Phoenix code may be rolled back while the strong database key remains; current Boruta accepts stronger RSA PEM values. The weak key MUST NOT be restored into a serving database. If full database recovery requires the pre-rotation dump, it SHALL be restored only in isolation, rotated forward again, and verified before provider use.

The pre-rotation dump is temporarily retained secret-bearing recovery material with an explicit owner and deletion deadline. A separate Repository Owner acknowledgement is required before best-effort deletion after successor-backup restore proof. Deletion logically retires the readily recoverable copy under this local threat model but does not claim forensic erasure from PostgreSQL MVCC/WAL pages, Docker storage, filesystem snapshots, or unknown backups. This credential-retirement boundary is distinct from modernization Gate G10, which governs the later Phoenix-to-.NET issuer cutover.

## Plan Review

The initial independent plan review used four lanes: security/protocol, data lifecycle/recovery, Elixir/Ecto/Boruta feasibility, and broad OpenSpec execution. Material findings required a coherent cache boundary, public-only PEM validation, an RS512 private-key self-test, complete weak-entry-point guarding, an internal transaction-aware audit seam, isolated restore proof, write-conflicting table locks plus a single-session gate, logical rather than forensic key-retirement wording, explicit owner acknowledgements, governance-correct plan/archive task ordering, full-fidelity successor recovery proof, and post-archive validation before commit.

| Reviewer lane | Incorporated corrections | Exact-diff closeout |
|---|---|---|
| Security and OIDC protocol | public-only key field, private-key self-test, complete recurrence guard, coherent cache boundary, safe retirement language | no remaining P0-P2 findings |
| Data lifecycle and recovery | isolated transactional restore, single-session/table-lock quiescence, full-fidelity successor proof, separate deletion approval | no remaining P0-P2 findings |
| Elixir, Ecto, and Boruta feasibility | explicit-pair changeset seam, cache-absent no-start task, caller-owned audit transaction, executable lock ordering | no remaining P0-P2 findings |
| Broad OpenSpec execution | pre-apply approval commit, umbrella timing, owner gates, archive-ready child state, post-archive validation and parity | no remaining P0-P2 findings |

## Implementation Review

Implementation used separate core, audit/data-lifecycle, offline-rotation security/recovery, provider-conformance, documentation, and broad cross-slice review lanes. Corrections included current-source weak-entry-point AST guarding, secret-free insert/query logging and telemetry, signed-UserInfo algorithm validation, caller-owned and PID-pinned no-start repository lifecycles, raw scope-association drift detection, final runtime/session rechecks, real advisory/table-lock contention, two fresh full-application durability starts, public-JWKS and adversarial RS512 verification, and disposable-database ownership guards.

Every material correction received an exact-diff rereview. The final specialist and broad reviewers reported no remaining P0-P2 findings, and the corrected identity/provider gate passed 126 tests. The contemporaneous pre-apply `mix precommit` result was initially recorded as successful even though its suggestion-level strict-Credo findings produced a nonzero exit. Task 7.1 reproduced and corrected that evidence error with a behavior-preserving post-apply refactor and a genuinely successful full gate.

During implementation, one mistakenly unscoped local `mix run` invocation reached only the new query-only startup audit against the configured development store. The gate refused startup before evaluating the requested expression, running seeds, starting the endpoint, or reaching a write path. No mutation occurred, and this event is explicitly excluded from canonical-apply evidence.

Strict child validation and repository OpenSpec governance passed after the final integrated rereview. At that checkpoint, the change was apply-ready; application and canonical-state mutation were governed by the then-unchecked Tasks 6.1-6.7.

Canonical pre-rotation Tasks 6.1-6.3 completed with every application-side database user stopped and the database container left in its initial running state. The secret-free source audit reproduced the approved Gate-0 inventory exactly. A fresh bounded inventory of tracked runtime/configuration, automation surfaces, resolved Compose configuration, the current command environment, and local environment-file configuration found only the expected built-in documentation consumer and no configured provider or unexpected first-party consumer; no credential values were emitted. A fresh mode-`0600` custom-format dump was retained outside Git and restored transactionally into a separate PostgreSQL 16 cluster. Logical schema, migrations, roles and permissions, extensions, sequences, all table data, aggregate counts, client configuration, and secret-bearing record families matched. Four historical physical column-position gaps compacted during restore; column names, types, nullability, defaults, constraints, indexes, ownership, and all data remained equal. The same application audit against the restored cluster reproduced the source result exactly. Sanitized machine-readable evidence is recorded in `fixtures/canonical-apply-evidence.json`; no canonical mutation occurred during this proof.

For Task 6.4, the Repository Owner explicitly acknowledged immediate old-ID-token invalidation and forward-only serving-state recovery, then reconfirmed the local-development-only scope. The guarded task repeated its runtime, session, client, scope, and token gates and committed one in-place RSA-3,072 replacement. A post-commit comparison against the pre-rotation restore found all 27 public-table counts and all seven identity-state families equal after excluding only the four approved key-associated fields. A separate reviewer reran the no-start canonical audit and found one compliant client, seven exact scopes, zero tokens, no RSA-1,024 key, and no remaining issue; exact-diff review closed with no P0-P2 findings.

Task 6.5 reran the normal Docker `app-init` setup and seeds, which preserved the rotated public-key identity and passed the strong-state audit. The exact source-mounted application then served one unique, public-only RSA-3,072 JWKS key and advertised RS512 plus both S256 and retained `plain` PKCE. The initial start and two stop/recreate/start cycles each began with no application or Boruta cache process present, created a fresh application process with an empty cache, reached healthy state, and served the identical key. Eleven focused discovery, JWKS, and S256/RS512 authorization-flow tests passed against the disposable test database without creating canonical token rows.

Task 6.6's successor-recovery proof is complete. With the application stopped, a fresh owner-controlled mode-`0600` custom-format backup was retained outside Git and restored with `--exit-on-error --single-transaction` into a new loopback-only PostgreSQL 16 cluster. Source and restore matched across 27 complete table-data sets, two sequence states, 355 logical columns, five secret-bearing identity families, and nine schema/role/permission categories; normalized ordered data-and-sequence SQL also matched exactly after removing only per-dump control tokens and comments. The same four historical physical ordinal gaps compacted without a logical difference. Both source and restore pass the strong-key audit with one RSA-3,072 client, seven scopes, and zero token rows. After the separately required Repository Owner acknowledgement, the pre-rotation dump was unlinked, three exact scratch containers and their two validated anonymous volumes were deleted, and the original database-only healthy container state was restored. The strong successor backup remains owner-only and outside Git. This is best-effort logical retirement, not forensic erasure from PostgreSQL, Docker, filesystem, or unknown copies.

Task 7.1 began and ended on a clean worktree at code commit `bb06caa`. That one post-rotation implementation commit was behavior-preserving, made no canonical-state mutation, received independent runtime-semantics and test-strength review, and was followed by 126 focused tests and an 881-test full precommit with zero Credo findings. Strict child and all nine main-spec validations passed, as did governance for both active changes and all nine main specs. Repository scanning classified nine credential-bearing URL forms across six tracked files as intentional local placeholders or code constructions; no unclassified sensitive URL, private material, high-confidence secret, credential artifact, or machine-local path was found.

## Legacy Freeze Decision

On 2026-07-21, the Repository Owner stopped further Phoenix/Boruta hardening because this local-only issuer has no deployment footprint and is being replaced by .NET/OpenIddict. The already-completed RSA-3,072 canonical rotation, successor recovery copy, startup refusal, safe provisioning seam, and secret-free audit remain in place. New legacy work is limited to local data-loss or P0/P1 blockers; replacement behavior belongs in the .NET migration changes.

Final security, recovery, protocol, and broad-evidence review found no P0/P1 defect. Four P2 risks are explicitly accepted for the frozen legacy code: the optional signed-UserInfo mode JSON-encodes its compact JWT while the canonical client keeps that mode disabled; the static weak-entry-point guard does not recognize every hypothetical `defdelegate` or dynamically assembled `apply/3` form while current tracked source contains no bypass; the offline command could preserve RS256/RS384 source drift while the canonical client was and remains RS512; and live contention regression proof covers one of four tables while production locks all four. These are not carried forward as .NET design decisions.

The OpenSpec verification maps the one delta requirement and all eleven scenarios to the committed implementation, tests, documentation, and canonical evidence. The accepted P2s constrain future safety of the frozen implementation rather than contradicting the current canonical RSA-3,072/RS512 state. This owner decision replaces the earlier requirement to spend additional time fixing every local-only P2 before archive.

After the archive-ready active change is committed with every child task complete, the orchestrator SHALL archive normally without `--skip-specs`, strictly validate every remaining active change and every generated main spec, run repository governance, prove exact archived-delta/main requirement and scenario parity, and commit the archive with modernization umbrella Task 3.4.

## Risks / Trade-offs

- **Old ID tokens stop verifying immediately.** Accepted only because apply is blocked unless the fresh local inventory still shows no OAuth token/code rows and no external consumers.
- **Boruta still contains an internal RSA-1,024 default.** Repository-owned paths are prevented from committing it and an architecture test guards regressions; removing the dependency implementation itself would require a fork with little value before retirement.
- **One key per client cannot provide graceful rollover.** Any hosted or externally consumed provider requires a separate key-ring proposal before routine rotation.
- **Startup enforcement can block local commands that boot the full app.** The audit and rotation tasks intentionally use a no-start, single-connection repository path, and failures provide fixed remediation guidance.
- **Backup and database storage can retain the weak private key.** While retained, the pre-rotation dump was mode-`0600`, outside Git, offline, and time-bounded. It has now been unlinked after successor proof, and only the strong-key successor backup remains. That best-effort deletion is logical retirement, not a forensic-erasure claim.
- **The Gate-0 population may have changed.** Fresh preflight evidence is authoritative; unexpected clients or token rows stop the apply rather than being silently revoked.
