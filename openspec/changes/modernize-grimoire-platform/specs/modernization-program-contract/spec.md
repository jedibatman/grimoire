## ADDED Requirements

### Requirement: Every child has one capability and task authority
The modernization program SHALL assign every enduring capability delta and every implementation task to exactly one bounded child change, SHALL name whether that child archives with normal spec sync or `--skip-specs`, and SHALL keep only entry and verified-archive checkpoints in this umbrella.

#### Scenario: A child is proposed
- **WHEN** its scope, prerequisite, write boundary, capability ownership, and exit evidence are ready
- **THEN** its proposal names the exact main capabilities it adds or modifies and does not duplicate an active or umbrella-owned requirement

### Requirement: Behavior is characterized before replacement
The program SHALL establish stack-neutral current capabilities from code, routes, schemas, tests, generated contracts, and reproducible runtime evidence before using them as parity requirements; legacy plans SHALL be treated only as claims and intent to disposition.

#### Scenario: Evidence and a legacy status disagree
- **WHEN** reproducible current evidence contradicts a bespoke plan assertion
- **THEN** the baseline records the verified behavior and the legacy ledger records whether the assertion is stale, deferred, superseded, or dropped

### Requirement: Target development and canonical ownership remain separated
Until final cutover, Phoenix SHALL remain the canonical local runtime and product-data writer while target feature work SHALL use isolated target/test state or a separate canonical connection configured for read-only transactions. Bootstrap platform and verification metadata MUST remain in the target database. The target MUST NOT depend on a Phoenix HTTP proxy, session or token bridge, composed cross-runtime contract, or per-feature canonical route switch. Final cutover SHALL stop Phoenix before the target becomes the canonical product writer.

#### Scenario: A write-capable target feature is implemented
- **WHEN** its child passes normative behavior, data, security, and local validation gates
- **THEN** it writes only isolated target/test state and does not change canonical route or writer ownership

#### Scenario: The local target becomes canonical
- **WHEN** all required feature and identity children are archived and the final cutover gate passes
- **THEN** Phoenix is stopped before the reviewed target migration and exact target image take canonical route and write ownership

### Requirement: Local recovery is explicit and proportionate
Target development SHALL be recoverable by reverting target commits or resetting disposable target state. Immediately before the single canonical cutover, the program SHALL create and scratch-restore one fresh canonical backup. Until the owner closes the bounded rollback window, that backup and its matching Phoenix revision MAY restore the local pre-cutover state; after legacy-secret purge, recovery SHALL use only a verified target-state successor.

#### Scenario: A target slice regresses before cutover
- **WHEN** Phoenix still owns the canonical local runtime and data
- **THEN** recovery reverts or resets only target state without restoring or rewriting the canonical database

#### Scenario: The canonical cutover fails during its rollback window
- **WHEN** the owner abandons the target before legacy-secret purge
- **THEN** the fresh verified backup and matching Phoenix revision restore the local pre-cutover state without any cross-runtime session or token compatibility claim

### Requirement: Legacy removal is traceability-gated
No bespoke plan, compatibility seam, Phoenix runtime, or sensitive legacy identity material SHALL be removed until its verified current behavior, durable rationale, pending intent, owner, replacement evidence, rollback window, and removal gate have an explicit disposition.

#### Scenario: A legacy artifact contains unfinished intent
- **WHEN** the intent has not been implemented or approved as migration parity
- **THEN** it receives an explicit future-change, deferred, superseded, or dropped disposition and is not silently inherited by the rewrite

### Requirement: Collaboration and commits are reviewable
Every nontrivial child SHALL receive independent plan and implementation/evidence review to no further material feedback, SHALL use concurrent contributors for safe disjoint scopes with explicit ownership, and SHALL commit coherent validated slices with task status in the same commit.

#### Scenario: One independently valid slice finishes before its wave
- **WHEN** its required tests and review pass while later work remains pending
- **THEN** it is committed without waiting for a wave-sized changeset and without creating a later evidence-only checkpoint commit

### Requirement: Transient program deltas do not pollute current capabilities
Only enduring child deltas SHALL sync into main specs; a design-declared spike or transient program contract MAY archive with `--skip-specs`, and the archive command's spec updates and file move SHALL be committed together.

#### Scenario: The modernization program reaches its implemented target state
- **WHEN** every enduring child is synced and archived, all target requirements are verified, and final review has no material feedback
- **THEN** this umbrella is validated and archived with `openspec archive modernize-grimoire-platform --skip-specs`, and the resulting archive mutation is committed as one coherent closeout
