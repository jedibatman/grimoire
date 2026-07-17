## ADDED Requirements

### Requirement: Documentation has explicit authorities
The repository SHALL assign one canonical owner to each kind of durable information: main OpenSpec specs for normative behavior, active OpenSpec changes for planned change, generated OpenAPI for the public wire contract, current-state docs for deployed architecture and operations, accepted decision records for costly rationale, and Git/OpenSpec archives for history.

#### Scenario: The same fact could appear in multiple documents
- **WHEN** a contributor documents a behavior, API, architecture boundary, task, or decision
- **THEN** the canonical owner contains the complete fact and other documents link or summarize without creating a second normative copy

### Requirement: Current docs describe what is deployed
README, architecture, development, security, API-navigation, and operations documentation SHALL describe the currently runnable system, including explicit coexistence state while both Phoenix and .NET are active.

#### Scenario: A target slice is designed but not deployed
- **WHEN** an active OpenSpec design describes future .NET or Vue behavior
- **THEN** current-state docs continue to describe Phoenix for that boundary and link to the active change without presenting the target as current

### Requirement: Historical context is curated by continuing relevance
Historical context SHALL be retained in current documentation only when it explains a surviving security, data, API, domain, licensing, provider, or expensive-to-revisit architectural constraint.

#### Scenario: Historical material is only implementation chronology
- **WHEN** content consists of task status, reviewer transcripts, checkpoint hashes, local identifiers, old counts, temporary sequencing, or removed-subsystem plans
- **THEN** it remains available through Git or an authentic OpenSpec archive and is not copied into current docs

### Requirement: Accepted decisions use concise decision records
Durable, accepted, and costly-to-reverse architecture decisions SHALL be captured in decision records that contain context, decision, consequences, alternatives, status, and their originating OpenSpec change but no implementation task ledger.

#### Scenario: A design alternative remains unsettled
- **WHEN** a choice is still under exploration or subject to an implementation spike gate
- **THEN** it remains in the active OpenSpec design and is not published as an accepted decision record

### Requirement: The bespoke documentation corpus is removed safely
The repository SHALL remove `docs/planning/**`, the standalone catalog roadmap, and unreferenced planning artifacts only after retained facts and active intent pass the disposition, traceability, validation, and peer-review gates.

#### Scenario: Deletion prerequisites are not complete
- **WHEN** an artifact still owns an unmapped current requirement, durable decision, or pending work item
- **THEN** deletion is blocked and the missing mapping is resolved without copying the entire artifact into OpenSpec

### Requirement: Documentation quality is continuously verified
CI SHALL index Markdown, validate repository-relative links, reject local-machine paths and secrets, and ensure current docs do not contain active task ledgers or obsolete planning-skill guidance.

#### Scenario: Documentation drifts after a slice lands
- **WHEN** a code or configuration change alters the deployed shape or operating procedure
- **THEN** the owning current-state document and applicable main spec are updated in the same slice before archive

