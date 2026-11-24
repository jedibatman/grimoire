## ADDED Requirements

### Requirement: Every child has one capability and task authority
The program SHALL assign every enduring capability delta and every implementation task to exactly one bounded child change, SHALL name whether that child archives with normal spec sync or `--skip-specs`, and SHALL keep only entry and verified-archive checkpoints, program-wide rules, and owner decisions in this umbrella.

#### Scenario: A child is proposed
- **WHEN** its scope, prerequisites, write boundary, capability ownership, and exit evidence are ready
- **THEN** its proposal names the exact main capabilities it adds or modifies and does not duplicate an active or umbrella-owned requirement

### Requirement: Old behavior is a reference, not an oracle
Each child SHALL treat the main specs as the acceptance authority. Where a child needs the behavior of the deleted application, it SHALL read that application's source at its final Git tag, turn the behavior into ordinary tests of the app, fix defects it finds, and record every deliberate difference in its design. A child SHALL NOT add a harness that runs or compares against the deleted application, a golden export of its output, or a byte-for-byte reproduction goal.

#### Scenario: A child finds a defect in the old behavior
- **WHEN** behavior read from the final tag contradicts a main spec or is plainly wrong
- **THEN** the child implements the corrected behavior, tests it, and lists the difference in its design without adding a comparison run

### Requirement: Owner data arrives once and the import tool leaves with the program
Each child that creates tables for data the owner already has SHALL import that data once through its own table group of the one-time import tool, or record the owner's explicit decision to skip the group, before the child archives; no group SHALL be deferred past its owning child's archive. The last import-owning child to archive, once every group is handled and the owner confirms every group, SHALL delete the tool, remove its requirement, and remove or rewrite the tool's remaining references in main specs and the naming guard's configuration and cases.

#### Scenario: The last import group is confirmed
- **WHEN** every table group is imported and verified or skipped by the owner's decision, and the owner confirms the result
- **THEN** the last import-owning child to archive deletes the import tool, removes its requirement, and removes the tool's other references in the same change

### Requirement: Retained owner stores leave only by owner decision
No child or program task SHALL start, stop, write, or delete the data stores the owner keeps from before the app owned its database: the old database container and its volume, the old identity-provider container, the import tool's kept source dumps, the collection export, the local environment file, and the backups made outside Git during the program (a characterization snapshot dump, protected copies of the environment file and the collection export, and the signing rotation's successor backup), whose locations the owner knows. Existing ignored scratch folders that may hold the owner's data SHALL NOT be deleted or overwritten; new output from the import tool's runs and from validation runs MAY be written beside them. Their deletion, and with it the removal of the old sign-in secrets they hold, SHALL happen only on the owner's explicit decision for each item, recorded in this umbrella, and SHALL be read back after it runs.

#### Scenario: The program reaches closeout with the stores still present
- **WHEN** every child has archived and the owner has not approved deleting a retained store
- **THEN** the umbrella records the store as kept by the owner's choice and archives without deleting it

### Requirement: Collaboration and commits are reviewable
Every nontrivial child SHALL receive independent plan and implementation or evidence review to no further material feedback, SHALL use concurrent contributors only for disjoint scopes with explicit ownership, and SHALL commit coherent validated slices with their task status in the same commit.

#### Scenario: One independently valid slice finishes before its wave
- **WHEN** its required tests and review pass while later work remains pending
- **THEN** it is committed without waiting for a wave-sized changeset and without creating a later evidence-only checkpoint commit

### Requirement: Transient program deltas do not pollute current capabilities
Only enduring child deltas SHALL sync into main specs. This program contract SHALL archive with `--skip-specs`, and the archive move SHALL be committed as one reviewed mutation.

#### Scenario: The program is done
- **WHEN** every remaining child is archived with normal sync after its import groups were imported or skipped, the import tool is deleted, the owner's retained-store decision is recorded, and final review has no material feedback
- **THEN** this umbrella is validated and archived with `pnpm exec openspec archive modernize-grimoire-platform --skip-specs`, and the archive move is committed together with the current-document links that pointed at it
