## ADDED Requirements

### Requirement: OpenSpec is the active-change authority
The repository SHALL use OpenSpec proposals, capability specs, designs, tasks, main specs, and archives as the sole durable system for change intent and implementation tracking.

#### Scenario: A contributor proposes behavior or architecture work
- **WHEN** work would change product behavior, a public contract, data, architecture, operations, or normative documentation
- **THEN** the contributor creates or updates an OpenSpec change instead of a roadmap, owner plan, work ledger, or checklist under `docs/**`

### Requirement: Current capabilities are baselined from executable evidence
The modernization program SHALL establish stack-neutral current-product capabilities from code, routes, schemas, tests, generated OpenAPI, and verified runtime evidence before treating them as parity requirements.

#### Scenario: A legacy plan disagrees with executable evidence
- **WHEN** a bespoke plan status or assertion conflicts with current code, tests, schema, or a reproducible runtime result
- **THEN** the executable evidence governs and the discrepancy receives an explicit legacy-artifact disposition

### Requirement: Legacy planning receives an auditable disposition
The foundation change SHALL classify every artifact under `docs/planning/**`, the catalog roadmap, related tracked planning artifacts, and vestigial planning-tool entries as retained requirement, retained decision, active work, deferred intent, superseded, dropped, or Git-only history.

#### Scenario: A completed bespoke plan is retired
- **WHEN** its still-valid behavior and durable decisions have been independently verified and mapped to current specs or accepted decisions
- **THEN** the plan is deleted from the current tree without fabricating a retroactive OpenSpec archive

#### Scenario: Pending Commander capability work is encountered
- **WHEN** the active legacy plan contains selected or pending work that has not landed
- **THEN** each item is revalidated as migration parity, a bounded follow-on OpenSpec change, intentionally deferred work, superseded work, or dropped work before the legacy source is removed

### Requirement: Implementation is split into bounded changes
The foundation change SHALL define cross-cutting decisions and the changeover sequence, while application implementation SHALL occur through independently validatable and archivable vertical-slice OpenSpec changes.

#### Scenario: A slice is ready to implement
- **WHEN** one product boundary has stable contracts, ownership, migration gates, tests, and rollback conditions
- **THEN** that slice receives its own OpenSpec change rather than extending the foundation change into a permanent mega-change

### Requirement: OpenSpec validation is enforced explicitly
CI SHALL enumerate every active change, require its artifact graph to be complete before integration, strictly validate each named change and all main specs, and reject reintroduction of the bespoke planning format.

#### Scenario: An empty or incomplete change exists
- **WHEN** an active change has only metadata or is missing an apply-required artifact
- **THEN** CI fails even if a broad OpenSpec validation command reports no items

### Requirement: Task evidence stays concise and co-located
Implementation commits SHALL update the applicable OpenSpec task status in the same change and SHALL rely on tests, CI, PRs, and Git for raw evidence rather than appending commit hashes, worktree snapshots, or chronological review transcripts.

#### Scenario: A task completes
- **WHEN** its implementation and required validation land
- **THEN** its checkbox and concise completion evidence are updated in that implementation commit without a separate checkpoint-hash commit

### Requirement: Completed changes sync and archive
An OpenSpec change SHALL be synced to main specs and archived only after its tasks, verification, current-state documentation updates, and review gates are complete.

#### Scenario: A change is ready for archive
- **WHEN** verification proves the requirements against the landed system and no required work remains
- **THEN** the capability deltas are synced, the change is archived, and current documentation points to main specs rather than archived task history

