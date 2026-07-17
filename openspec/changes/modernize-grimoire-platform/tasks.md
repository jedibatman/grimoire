## 1. Program approval and characterization

- [ ] 1.1 Obtain G1 repository-owner approval to move from planning into non-mutating live characterization and child apply; record the deployed environments, databases, clients, and users in scope.
- [ ] 1.2 Complete Gate-0 live inventory and black-box/schema/contract characterization, including one-snapshot data anomalies/digests, backups/PITR, routes, OAuth clients, keys, token contexts, mail, jobs, topology, generated contracts, browser flows, and equal-resource performance baselines.
- [ ] 1.3 Close only the decisions required by the next child; verify later G4/G7/G8/G10/G11 rows retain an owner, default, evidence trigger, and blocking child rather than forcing premature approval.
- [ ] 1.4 Verify the completed section-level legacy-artifact and compatibility-surface mappings in `design.md`; every retained behavior or pending intent must already have a requirement/child owner, proof, and removal gate before baseline approval.
- [ ] 1.5 Confirm the exact child capability ownership/archive-mode table, dependency graph, aggregate/file ownership, allowed concurrency, and Phoenix-only capability freeze; exceptions require a separately approved OpenSpec change.
- [ ] 1.6 Strictly validate and independently review this umbrella before apply, incorporate material findings, rereview to no further material feedback, and commit the approved contract with its task state.

## 2. Establish OpenSpec governance first

- [ ] 2.1 Create and approve `establish-openspec-governance` with the pinned CLI/wrapper, active-change and main-spec strict validation, AGENTS authority, bounded-child/review/concurrency/commit rules, a hashed allowlist that freezes the existing non-authoritative legacy corpus while rejecting additions/modifications, and the explicit sync-versus-`--skip-specs` archive convention.
- [ ] 2.2 Verify that `establish-openspec-governance` passed plan and implementation review, synced `openspec-change-governance` through normal `openspec archive`, committed the archive/spec mutations together, rejects additions/renames/modifications to frozen legacy paths while permitting deletion, and blocks every later implementation child from merging without enforcement.

## 3. Baseline, signing security, and current documentation

- [ ] 3.1 Create and approve `baseline-grimoire-current-capabilities` from verified code, schema, contracts, tests, and runtime evidence after Tasks 1.2 and 1.4.
- [ ] 3.2 Verify the baseline's eight named enduring capabilities passed review/evidence/strict validation, synced through normal archive, and were committed with the archive mutation.
- [ ] 3.3 Create and approve `rotate-oidc-signing-credentials` with live/seed/registration key audit, insecure-generator removal, threat-based overlap, S256 compatibility, conformance, rollback, and release-blocking criteria.
- [ ] 3.4 Verify signing remediation passed security review, modified `identity-and-access`, synced through normal archive, and proved no seeded, registered, rotated, restarted, or live weak key before the next provider-dependent release.
- [ ] 3.5 Create and approve `curate-current-state-documentation` with current-state authority, accepted-not-deployed decisions, coexistence ownership, extracted verified facts, CI quality checks, isolated legacy deletion gates, and the same-commit transition from the frozen exception manifest to permanent zero-exception enforcement.
- [ ] 3.6 Verify documentation curation added and synced `current-state-documentation`, replaced every retained fact/link, atomically removed the legacy corpus and temporary allowlist, proved no inbound-reference or current-runtime regression, passed broad rereview, and committed its normal archive mutation.

## 4. Frontend decision, dual-stack substrate, and BFF session

- [ ] 4.1 Create and approve `validate-vue-platform-spike` with the seven-working-day timebox, representative production-shape journeys, exact browser/performance budgets, equal-resource evidence, and keep/change/revisit decision rule.
- [ ] 4.2 Verify the spike recorded an owner-approved frontend decision and independent architecture/UI/accessibility review, then archive it with `openspec archive validate-vue-platform-spike --skip-specs` and commit the archive mutation.
- [ ] 4.3 Create and approve `bootstrap-dotnet-platform` after a Vue keep decision, covering .NET 10 boundaries, `/app-assets/**`, Phoenix WebSocket/long-poll/static proxying, composed public OpenAPI, PostgreSQL adoption, Data Protection, delivery roles, CI, observability/alerts/runbooks, security, and rollback.
- [ ] 4.4 Verify bootstrap added and synced `modern-dotnet-platform`, `vue-frontend-application`, and `delivery-and-operability`; passed greenfield/adoption, proxy, image/supply-chain, recovery, performance, plan, and implementation review; and committed its normal archive mutation.
- [ ] 4.5 Create and approve `establish-bff-session-and-account-management` with ASP.NET confidential-client login through the Phoenix issuer, distinct durable cookie/antiforgery behavior, the identity table/operation matrix, non-ceremony settings boundaries, and complete login/provider-continuation coexistence tests.
- [ ] 4.6 Verify the BFF/account child modified and synced `identity-and-access`, left Phoenix owning login/magic/upstream-OIDC/linking/provider/token ceremonies, passed restart/replica/security/rollback review, and committed its normal archive mutation.

## 5. Feature children while Phoenix remains issuer

- [ ] 5.1 Close G9, then create and approve `migrate-catalog-read-api`; verify complete catalog BFF/UI and `/api/v1` read ownership, composed-contract switch, parity/observability/rollback review, normal sync, and archive commit.
- [ ] 5.2 Create and approve `migrate-catalog-ingestion-operations`, including its scheduler-selection entry task; verify import/pricing/signal/admin/job ownership, atomic intent/dispatch, queue alerts/runbooks, operator/recovery review, normal sync, and archive commit.
- [ ] 5.3 Create and approve `migrate-collection`; verify per-copy/grouped BFF/UI/API ownership, consistent-snapshot reconciliation, authorization/IDOR/rollback review, normal sync, and archive commit.
- [ ] 5.4 Create and approve `migrate-analytics`; verify valuation/freshness/snapshot/entitlement/realtime/recovery ownership, rollback/observability review, normal sync, and archive commit.
- [ ] 5.5 Create and approve `migrate-decks-and-import`; verify deck/import BFF/UI ownership, stale-safe transactional modes, deterministic fixtures, isolation/rollback review, normal sync, and archive commit; no bearer `/api/v1` deck API is introduced without a separately approved versioned product/API change.
- [ ] 5.6 Create and approve `port-mtg-rules-kernel`; verify golden deterministic semantics, replay/version/hash behavior, viewer redaction, capability coverage, explicit unsupported behavior, performance review, normal sync, and archive commit.
- [ ] 5.7 Close G8, then create and approve `migrate-commander-playtesting`; verify topology/session/concurrency/security/expiry/restart/browser/rollback review, normal sync, and archive commit.

## 6. Identity point of no return and bridge drain

- [ ] 6.1 Verify every feature child and the BFF/account child is archived, every application route and public `/api/v1` operation is target-owned, the composed contract is complete, and Phoenix application rollback is formally closed.
- [ ] 6.2 Create and approve `cut-over-identity-provider` with Phoenix-to-ASP.NET login/magic/upstream-OIDC/linking ceremony transfer, OpenIddict, client/secret/key transition, forced reauthentication, role-correct protocol conformance, durable credentials, and the bounded legacy-access-token bridge.
- [ ] 6.3 Close G10 with explicit owner approval immediately before the production issuer switch; record the point-of-no-return evidence and communication plan in the child.
- [ ] 6.4 Keep the identity child open through bridge drain; verify issuance-stop/max-expiry timestamps, cache expiry, zero successful legacy introspections for the approved interval, kill-switch exercise, expected legacy 401s, new-token validation, security review, normal spec sync, and archive commit.

## 7. Phoenix retirement and legacy-secret purge

- [ ] 7.1 Create and approve `cut-over-and-retire-phoenix` only after the identity child is archived, with exact-digest promotion, eligible canary modes, soak/restore drills, final ownership reconciliation, current-topology updates, and thematic runtime/tooling removal.
- [ ] 7.2 Verify retirement left no Phoenix/Ecto/Oban/Boruta runtime ownership or stale stack documentation, passed recovery and broad implementation review, synced its four named capabilities through normal archive, and committed the archive mutation.
- [ ] 7.3 Close G11 and create/approve `purge-legacy-auth-secrets` with exact tables/columns, deadline, backup-expiry implications, revocation, least-privilege removal, recovery boundary, and verification queries.
- [ ] 7.4 Verify purge ran only after the approved rollback window, passed security/data/recovery review, modified and synced `identity-and-access` through normal archive, and committed the archive mutation.

## 8. Program closeout

- [ ] 8.1 Confirm every child archive checkpoint, enduring target requirement, compatibility disposition, and legacy removal gate is satisfied without relying on unchecked child tasks or prose-only claims.
- [ ] 8.2 Run strict validation for all main specs and this transient change plus final backend/frontend/database/API/OIDC/image/browser/accessibility/performance/security/recovery and repository-relative path/link/secret checks.
- [ ] 8.3 Run independent broad and targeted final review, incorporate every material finding, rereview until no further material feedback remains, and update the bounded review closeout in `design.md`.
- [ ] 8.4 Record final approval and validation, mark this preparation complete, run `openspec archive modernize-grimoire-platform --skip-specs`, and commit the resulting archive move without syncing the transient program delta.
