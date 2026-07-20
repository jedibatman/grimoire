## 1. Program approval and characterization

- [x] 1.1 Record G1 repository-owner approval dated 2026-07-20 and the confirmed local-only hobby scope: no hosted environments, production traffic, deployment pipeline, or known external users/clients; the Compose database and any separately configured local database remain in characterization scope.
- [ ] 1.2 Complete Gate-0 local inventory and black-box/schema/contract characterization: compare every discovered local database; capture one-snapshot anomalies/digests; prove PostgreSQL `pg_dump -Fc` scratch restore plus deterministic role/grant bootstrap; classify caches/build volumes through clean rebuild; checksum/copy/restore file and key stores; and characterize routes, OAuth clients, keys, token contexts, local mail, jobs, generated contracts, browser flows, and equal-resource synthetic performance.
- [x] 1.3 Close only the decisions required by the next child; verify later G4/G7/G10/G11 rows retain an owner, default, evidence trigger, and blocking child, while G8 is closed by the approved single-process local topology.
- [x] 1.4 Verify the completed section-level legacy-artifact and compatibility-surface mappings in `design.md`; every retained behavior or pending intent must already have a requirement/child owner, proof, and removal gate before baseline approval.
- [x] 1.5 Confirm the exact child capability ownership/archive-mode table, dependency graph, aggregate/file ownership, allowed concurrency, and Phoenix-only capability freeze; exceptions require a separately approved OpenSpec change.
- [x] 1.6 Strictly validate and independently review this umbrella before apply, incorporate material findings, rereview to no further material feedback, and commit the approved contract with its task state.

## 2. Establish OpenSpec governance first

- [ ] 2.1 After Task 1.6, create and approve `establish-openspec-governance` as the sole child allowed to proceed while non-mutating Gate-0 characterization remains open, with the pinned CLI/wrapper, active-change and main-spec strict validation, AGENTS authority, bounded-child/review/concurrency/commit rules, a hashed allowlist that freezes the existing non-authoritative legacy corpus while rejecting additions/modifications, and the explicit sync-versus-`--skip-specs` archive convention.
- [ ] 2.2 Verify that `establish-openspec-governance` passed plan and implementation review, synced `openspec-change-governance` through normal `openspec archive`, committed the archive/spec mutations together, rejects additions/renames/modifications to frozen legacy paths while permitting deletion, and makes every noncompliant later child fail repository-local and push/PR CI governance checks without claiming external merge prevention.

## 3. Baseline, signing security, and current documentation

- [ ] 3.1 Create and approve `baseline-grimoire-current-capabilities` from verified code, schema, contracts, tests, and runtime evidence after Tasks 1.2 and 1.4.
- [ ] 3.2 Verify the baseline's eight named enduring capabilities passed review/evidence/strict validation, synced through normal archive, and were committed with the archive mutation.
- [ ] 3.3 Create and approve `rotate-oidc-signing-credentials` with retained local-database/seed/registration key audit, insecure-generator removal, S256 compatibility, conformance, rollback, and local-use-blocking criteria.
- [ ] 3.4 Verify signing remediation was the first post-baseline identity runtime mutation, passed security review, modified `identity-and-access`, synced through normal archive, and proved no seeded, registered, rotated, restarted, or persisted local weak key before BFF/provider-dependent implementation or ordinary provider use; bounded localhost characterization is the only pre-exit exception.
- [ ] 3.5 Create and approve `curate-current-state-documentation` with current-state authority, accepted-but-not-current decisions, coexistence ownership, extracted verified facts, CI quality checks, isolated legacy deletion gates, and the same-commit transition from the frozen exception manifest to permanent zero-exception enforcement.
- [ ] 3.6 Verify documentation curation added and synced `current-state-documentation`, replaced every retained fact/link, atomically removed the legacy corpus and temporary allowlist, proved no inbound-reference or current-runtime regression, passed broad rereview, and committed its normal archive mutation.

## 4. Frontend decision, dual-stack substrate, and BFF session

- [ ] 4.1 Create and approve `validate-vue-platform-spike` with the seven-working-day maximum timebox, representative release-mode local journeys, exact browser/performance budgets, equal-resource evidence, and keep/change/revisit decision rule.
- [ ] 4.2 Verify the spike recorded an owner-approved frontend decision and independent architecture/UI/accessibility review, then archive it with `openspec archive validate-vue-platform-spike --skip-specs` and commit the archive mutation.
- [ ] 4.3 Create and approve `bootstrap-dotnet-platform` after a Vue keep decision, covering .NET 10 boundaries, `/app-assets/**`, Phoenix WebSocket/long-poll/static proxying, composed public OpenAPI, PostgreSQL adoption, an exclusive local migration role/credential, restart-durable Data Protection, local Compose web/worker/migration commands, CI, health, structured diagnostics, an optional OTLP seam, security, and rollback.
- [ ] 4.4 Verify bootstrap added and synced `modern-dotnet-platform`, `vue-frontend-application`, and `delivery-and-operability`; passed greenfield/adoption, expand/contract and Phoenix-on-post-migration proof, exclusive-DDL-role negative tests, proxy, clean-build/image/supply-chain, restart/recovery, local performance, plan, and implementation review; and committed its normal archive mutation.
- [ ] 4.5 Create and approve `establish-bff-session-and-account-management` with separately least-privileged confidential BFF and introspection clients, exact grant/redirect/scope/secret lifecycle, ASP.NET login through the Phoenix issuer, distinct durable cookie/antiforgery and target authentication-epoch behavior, the identity table/operation matrix, non-ceremony settings boundaries, and complete login/provider-continuation coexistence tests.
- [ ] 4.6 Verify the BFF/account child modified and synced `identity-and-access`, left Phoenix owning login/magic/upstream-OIDC/linking/provider/token ceremonies, passed restart-persistence/security/local-rollback review, and committed its normal archive mutation.

## 5. Feature children while Phoenix remains issuer

- [ ] 5.1 Close the local G9 recovery gate, then create and approve `migrate-catalog-read-api`; verify complete catalog BFF/UI and `/api/v1` read ownership, composed-contract switch, parity/diagnostics/local-rollback review, normal sync, and archive commit.
- [ ] 5.2 Create and approve `migrate-catalog-ingestion-operations`, including its scheduler-selection entry task; verify import/pricing/signal/admin/job ownership, atomic intent/dispatch, retry/reconciliation diagnostics, failure-injection and developer-recovery proof, normal sync, and archive commit.
- [ ] 5.3 Create and approve `migrate-collection`; verify per-copy/grouped BFF/UI/API ownership, consistent-snapshot reconciliation, authorization/IDOR/rollback review, normal sync, and archive commit.
- [ ] 5.4 Create and approve `migrate-analytics`; verify valuation/freshness/snapshot/entitlement/realtime/recovery ownership, rollback/diagnostics/recovery review, normal sync, and archive commit.
- [ ] 5.5 Create and approve `migrate-decks-and-import`; verify deck/import BFF/UI ownership, stale-safe transactional modes, deterministic fixtures, isolation/rollback review, normal sync, and archive commit; no bearer `/api/v1` deck API is introduced without a separately approved versioned product/API change.
- [ ] 5.6 Create and approve `port-mtg-rules-kernel`; verify golden deterministic semantics, replay/version/hash behavior, viewer redaction, capability coverage, explicit unsupported behavior, performance review, normal sync, and archive commit.
- [ ] 5.7 Create and approve `migrate-commander-playtesting` for the approved single local web process; verify session/concurrency/security/expiry/restart-loss/browser/local-rollback review, normal sync, and archive commit.

## 6. Local identity point of no return

- [ ] 6.1 Verify every feature child and the BFF/account child is archived, every application route and public `/api/v1` operation is target-owned, the composed contract is complete, and Phoenix application rollback is formally closed.
- [ ] 6.2 Create and approve `cut-over-identity-provider` with Phoenix-to-ASP.NET login/magic/upstream-OIDC/linking ceremony transfer, OpenIddict, client/secret/key transition, forced local reauthentication, role-correct protocol conformance, durable local credentials, immediate legacy-token invalidation, and removal of the pre-cutover coexistence adapter.
- [ ] 6.3 Close G10 with explicit owner approval immediately before the local issuer switch; record the point-of-no-return, fresh canonical-database dump/scratch-restore evidence, client/token/key inventory, and forced-reauthentication acceptance in the child.
- [ ] 6.4 Verify Phoenix issuance is stopped; rotate or version the target authentication ticket boundary; negatively test the Phoenix cookie, pre-PONR ASP.NET cookie, access token, refresh token, authorization code, magic link, email-change token, and external-link token with protocol-correct outcomes; prove new login/token success; remove the coexistence adapter; pass authentication/security review; and commit the normal spec sync/archive mutation.

## 7. Phoenix retirement and legacy-secret purge

- [ ] 7.1 Create and approve `cut-over-and-retire-phoenix` only after the identity and current-state-documentation children are archived, with clean-checkout locked-dependency build, exact tested local image, Compose bootstrap/restart/browser/API smoke, local restore rehearsal, final ownership reconciliation, current-topology updates, and thematic runtime/tooling removal.
- [ ] 7.2 Verify retirement left no Phoenix/Ecto/Oban/Boruta runtime ownership or stale stack documentation, passed recovery and broad implementation review, synced its four named capabilities through normal archive, and committed the archive mutation.
- [ ] 7.3 After Phoenix retirement and explicit owner closure of the rollback deadline, close G11 and create/approve `purge-legacy-auth-secrets` with exact tables/columns, local dumps/volumes/ignored key files, target-successor and post-purge backup proof, legacy-snapshot retirement, retained-backup implications, revocation, least-privilege removal, recovery boundary, and verification queries.
- [ ] 7.4 Verify the purge child created and restore-tested a target-state successor backup, retired the secret-bearing pre-PONR snapshot and every other approved legacy copy, purged the current legacy material, created and restore-tested a post-purge backup before deleting obsolete secret-bearing backups, passed security/data/recovery review, modified and synced `identity-and-access` through normal archive, and committed the archive mutation.

## 8. Program closeout

- [ ] 8.1 Confirm every child archive checkpoint, enduring target requirement, compatibility disposition, and legacy removal gate is satisfied without relying on unchecked child tasks or prose-only claims.
- [ ] 8.2 Run strict validation for all main specs and this transient change plus final backend/frontend/database/API/OIDC/local-image/Compose/native/browser/accessibility/performance/security/recovery and repository-relative path/link/secret checks.
- [ ] 8.3 Run independent broad and targeted final review, incorporate every material finding, rereview until no further material feedback remains, and update the bounded review closeout in `design.md`.
- [ ] 8.4 Record final approval and validation, mark this preparation complete, run `openspec archive modernize-grimoire-platform --skip-specs`, and commit the resulting archive move without syncing the transient program delta.
