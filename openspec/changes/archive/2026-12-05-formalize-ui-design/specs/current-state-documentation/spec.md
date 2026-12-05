## MODIFIED Requirements

### Requirement: Explicit Documentation Authorities
The repository SHALL publish one documentation authority map in `README.md` that names exactly one owner for each kind of information: synced main specs under `openspec/specs/**` for normative current behavior; bounded changes under `openspec/changes/**` for active scope, design, tasks, and status; the generated OpenAPI documents for wire syntax; `docs/architecture.md` for implemented architecture and current local topology; `docs/development/**` for local development and validation workflows; `docs/operations/**` for health, diagnostics, operator, reset, and recovery procedures; `docs/design/**` for interface design conventions and the documented foundation tokens; `docs/decisions/**` for accepted costly rationale; `AGENTS.md` for contributor working rules; the `Data And Trademarks` section of `README.md` for third-party data sources and trademarks; `SECURITY.md` for vulnerability reporting; and Git plus authentic OpenSpec archives for history. A current document SHALL summarize and link a normative requirement rather than restate it as a competing source, and SHALL NOT be the only home of a behavioral requirement.

#### Scenario: A reader needs the rule for a behavior
- **WHEN** a reader looks up how a capability behaves
- **THEN** the authority map and the relevant document summary lead to the owning main spec requirement, and no current document claims to define that behavior independently

#### Scenario: A new kind of documentation is needed
- **WHEN** a change needs to document information that no authority-map row owns
- **THEN** the same change adds the owner to the authority map before adding the document

#### Scenario: A reader looks for the data and security owners
- **WHEN** a reader looks up where third-party data sources and trademarks, or vulnerability reporting, are documented
- **THEN** the authority map names the `Data And Trademarks` section of `README.md` and `SECURITY.md` respectively
