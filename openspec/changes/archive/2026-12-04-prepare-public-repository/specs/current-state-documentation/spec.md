## ADDED Requirements

### Requirement: Third-Party Data Notice And Security Policy
`README.md` SHALL carry a `Data And Trademarks` section stating that the MIT license in `LICENSE` covers Grimoire's own code and documentation only; that the Scryfall data the repository holds (the catalog seed bundle's card, set, and symbol files under `src/catalog-seed/mtg`, the bundled symbology file, and the Scryfall-derived test fixtures) comes from Scryfall and is not covered by the MIT license; that Grimoire is not produced by or endorsed by Scryfall; that Magic: The Gathering names, card text, and symbols belong to Wizards of the Coast; and Wizards of the Coast's Fan Content Policy notice verbatim. `LICENSE` SHALL remain the unmodified MIT license text. The repository SHALL carry a root `SECURITY.md` that names the supported branch and directs vulnerability reports to GitHub's private vulnerability reporting rather than a public issue, and names no personal email address.

#### Scenario: A reader checks what the license covers
- **WHEN** a reader opens `README.md` to learn whether the committed card data is MIT-licensed
- **THEN** the `Data And Trademarks` section says the MIT license covers only Grimoire's own code and documentation, names Scryfall as the source of the seed bundle, the bundled symbology file, and the Scryfall-derived test fixtures, and carries the Fan Content Policy notice

#### Scenario: A reporter finds a vulnerability
- **WHEN** a reporter opens `SECURITY.md`
- **THEN** it directs them to report privately through the repository's GitHub Security tab, names `main` as the only supported branch, and contains no personal email address

## MODIFIED Requirements

### Requirement: Explicit Documentation Authorities
The repository SHALL publish one documentation authority map in `README.md` that names exactly one owner for each kind of information: synced main specs under `openspec/specs/**` for normative current behavior; bounded changes under `openspec/changes/**` for active scope, design, tasks, and status; the generated OpenAPI documents for wire syntax; `docs/architecture.md` for implemented architecture and current local topology; `docs/development/**` for local development and validation workflows; `docs/operations/**` for health, diagnostics, operator, reset, and recovery procedures; `docs/decisions/**` for accepted costly rationale; `AGENTS.md` for contributor working rules; the `Data And Trademarks` section of `README.md` for third-party data sources and trademarks; `SECURITY.md` for vulnerability reporting; and Git plus authentic OpenSpec archives for history. A current document SHALL summarize and link a normative requirement rather than restate it as a competing source, and SHALL NOT be the only home of a behavioral requirement.

#### Scenario: A reader needs the rule for a behavior
- **WHEN** a reader looks up how a capability behaves
- **THEN** the authority map and the relevant document summary lead to the owning main spec requirement, and no current document claims to define that behavior independently

#### Scenario: A new kind of documentation is needed
- **WHEN** a change needs to document information that no authority-map row owns
- **THEN** the same change adds the owner to the authority map before adding the document

#### Scenario: A reader looks for the data and security owners
- **WHEN** a reader looks up where third-party data sources and trademarks, or vulnerability reporting, are documented
- **THEN** the authority map names the `Data And Trademarks` section of `README.md` and `SECURITY.md` respectively
