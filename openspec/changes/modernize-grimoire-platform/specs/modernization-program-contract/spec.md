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

### Requirement: Runtime ownership remains singular and observable
During coexistence, one runtime SHALL own each route/operation, product write boundary, recurring schedule, identity responsibility, and public contract operation, with local route selection, enforcement tests, diagnostics, and the canonical ownership matrix changed atomically.

#### Scenario: A write-capable feature moves
- **WHEN** the child passes characterization, parity, data, security, performance, and rollback gates
- **THEN** the approved whole feature or global operation switches as one ownership boundary and the non-owner runtime cannot write it

### Requirement: Rollback is explicit through the identity point of no return
Application slices SHALL remain Phoenix-readable and locally route-reversible until all feature rollback is formally closed; switching token issuance and browser authentication to .NET SHALL be an owner-approved point of no return after which application rollback uses only a compatible .NET revision. A retained pre-cutover dump is offline data-recovery input, not authority to restore Phoenix application ownership, and any recovered data SHALL pass the target migration plus identity-invalidation boundary before application exposure.

#### Scenario: A post-provider-cutover local build regresses
- **WHEN** OpenIddict and ASP.NET browser sessions are authoritative
- **THEN** rollback uses the previous compatible .NET build and additive schema; Phoenix application ownership is not restored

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
