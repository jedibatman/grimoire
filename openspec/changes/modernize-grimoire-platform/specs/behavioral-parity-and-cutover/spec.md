## ADDED Requirements

### Requirement: Behavior is characterized before replacement
The program SHALL capture stack-neutral contracts and golden fixtures for public API, browser journeys, authorization, catalog search/import, collection grouping/valuation, analytics, deck import, jobs, OAuth/OIDC, and deterministic rules/playtest behavior before each corresponding implementation begins.

#### Scenario: A LiveView-only feature is selected for migration
- **WHEN** no explicit browser API exists for that feature
- **THEN** its current user-visible behavior, security boundary, state ownership, error cases, and E2E acceptance scenarios are frozen before the BFF contract is designed

### Requirement: Migration uses complete vertical slices
Each implementation change SHALL migrate a coherent route and aggregate boundary through domain behavior, persistence, BFF/public contracts, Vue UI, tests, observability, routing, and documentation rather than translating horizontal layers across the whole system.

#### Scenario: A feature crosses to .NET ownership
- **WHEN** its parity and readiness gates pass
- **THEN** reads and writes for that feature route together and Phoenix and .NET never concurrently write the same aggregate

### Requirement: The program has a bounded child-change sequence
The foundation SHALL create and order separate changes for current-capability baselining, signing-key remediation, .NET/Vue bootstrap, identity/public API, catalog/operations, collection/analytics, decks/import, Commander playtesting, and final cutover/retirement.

#### Scenario: Work is independent
- **WHEN** compatibility fixture extraction, rules vectors, delivery substrate, observability, and documentation curation have disjoint write scopes
- **THEN** their child changes or tasks may execute concurrently behind the shared contract and approval gates

### Requirement: Differential parity is the default proof
Phoenix and .NET SHALL run against equivalent fixtures or the same read-only snapshot and SHALL produce equivalent externally observable results before traffic moves, with every approved intentional difference versioned and documented.

#### Scenario: Rules-engine implementation compiles but differs semantically
- **WHEN** a replay, legal-action set, hidden-zone projection, readiness result, or deterministic outcome differs
- **THEN** the slice fails parity unless an explicit requirements change approves and tests the new behavior

### Requirement: Rollout is reversible until an explicit point of no return
The migration SHALL route by complete feature or deterministic cohort, use additive schemas, retain an immutable Phoenix rollback revision, and delay destructive schema cleanup until the soak, restore, and rollback gates close.

#### Scenario: Canary signals regress
- **WHEN** error rate, latency, auth success, data reconciliation, job backlog, readiness, or critical-journey checks exceed their approved limits
- **THEN** the router returns that complete feature or cohort to the last compatible Phoenix revision

### Requirement: Performance and resource parity are measured
Each high-volume or latency-sensitive slice SHALL record Phoenix and .NET baselines at equal resources and SHALL meet approved budgets for catalog search/import, API reads/writes, rules simulation, jobs, and startup before cutover.

#### Scenario: No product-specific budget has been approved
- **WHEN** a slice first runs comparative performance tests
- **THEN** the initial guardrails are read p95 no more than 10% slower, write p95 no more than 15% slower, error rate below 0.5%, and batch/job throughput at least 90% of baseline

### Requirement: Legacy runtime retirement is evidence-gated
Phoenix, LiveView, Mix, Ecto/Oban/Boruta runtime code, legacy columns, and legacy documentation SHALL be removed only after all retained behavior has target ownership, the identity and scheduler cutovers are complete, production has soaked for an approved window, and backup/restore plus routing rollback drills pass.

#### Scenario: The rollback window remains open
- **WHEN** Phoenix may still be needed for application rollback
- **THEN** schema and credentials remain compatible enough for the approved rollback path and destructive cleanup is blocked

