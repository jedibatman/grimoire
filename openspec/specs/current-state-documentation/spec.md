# current-state-documentation Specification

## Purpose
TBD - created by archiving change curate-current-state-documentation. Update Purpose after archive.
## Requirements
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

### Requirement: Post-Baseline Normative Conflict Rule
When a current document conflicts with a synced main spec or a generated OpenAPI document, the spec or generated contract SHALL govern and the document SHALL be treated as a defect. A mechanical correction with no requirement or task effect SHALL be fixed as a trivial change; any other correction SHALL go through an OpenSpec change. A current document MUST NOT be used to introduce, widen, or relax a requirement.

#### Scenario: Prose and a synced spec disagree
- **WHEN** a current document describes behavior differently from a synced main spec
- **THEN** the spec governs, and the document is corrected rather than the spec being edited to match the prose

#### Scenario: Prose and a generated contract disagree on wire shape
- **WHEN** a document's request or response description differs from the generated OpenAPI document
- **THEN** the generated document governs the wire syntax and the prose is corrected

### Requirement: Honest Implemented-State And Local-Topology Status
`README.md` and `docs/architecture.md` SHALL describe the applications the repository contains, the web application and the native iPhone app under `src/ios`: each one's runtime, its storage, its local topology or install path, and its implemented scope, in the application's own terms and without describing an earlier implementation. Documents SHALL state the local-only scope: no hosted environment, deployment pipeline, app store distribution, or external users; the iPhone app is installed only from Xcode with the owner's own signing; and CI validates without deploying. Accepted or planned work SHALL NOT be described as implemented; a capability that exists only as an approved or pending OpenSpec change SHALL be described as not implemented. A change that alters implemented behavior, topology, commands, recovery steps, or implemented scope SHALL update the owning current document in the same slice. Current documents SHALL describe host-local download caches as non-authoritative data that is refilled on demand from the provider's current bulk file, never as a bootstrap or recovery input.

#### Scenario: A capability is planned but not implemented
- **WHEN** a capability exists only as an approved or pending OpenSpec change
- **THEN** current documents describe it as not implemented and do not present its intended design as current behavior

#### Scenario: A change alters what the application implements
- **WHEN** an implementing slice changes a runtime surface, a command, the local topology, or the implemented scope
- **THEN** the owning README, architecture, development, or operations section is updated in the same slice

#### Scenario: A current document describes the catalog download cache
- **WHEN** a current document mentions the local Scryfall bulk-download cache
- **THEN** it states that the cache is not authoritative and is refilled on demand from the provider's current bulk file, and it does not present the cache as needed for bootstrap or recovery

#### Scenario: A reader asks what is running locally
- **WHEN** a reader opens `README.md`
- **THEN** it names the application's local origin, database, Compose project, and implemented scope without implying a hosted service

#### Scenario: A reader asks how the iPhone app runs
- **WHEN** a reader opens `README.md` or `docs/architecture.md`
- **THEN** they learn that the iPhone app lives under `src/ios`, is installed from Xcode with the owner's own signing, keeps its data on the phone, and which of its tools are built and which are not

### Requirement: Relevance-Based History
Current documents SHALL contain only information a reader needs to understand, run, or change the current repository. They SHALL NOT contain plan or work ledgers, milestone, slice, or task identifiers, review logs, progress narratives, or dated counts and measurements, except where the date is part of the fact, such as a decision date or a pinned version. History SHALL remain in Git and authentic OpenSpec archives, and the repository SHALL NOT keep a `docs/archive` directory or recreate a retired planning corpus.

#### Scenario: A fact is only true as of a past date
- **WHEN** a candidate fact is a dated count, size, or status that the repository does not regenerate
- **THEN** it is dropped from current documents, and where the fact matters the document points to the file or command that produces the current value

#### Scenario: Someone needs the reasoning behind a past change
- **WHEN** a reader needs history that current documents do not keep
- **THEN** the authority map points them to Git history and the OpenSpec archive rather than to a documentation archive

### Requirement: No Bespoke Planning Authority In Current Documents
Current documents MUST NOT act as roadmaps, future-work ledgers, task checklists, or owner plans. Future intent SHALL live only in bounded OpenSpec changes. A current document MAY list known gaps as present-tense absences, and MAY link to an active OpenSpec change for scope that is in progress, but SHALL NOT commit to dates, order, or scope for unproposed work.

#### Scenario: A document wants to describe future work
- **WHEN** an author wants to record work that has no OpenSpec change
- **THEN** the document states only the current absence, and the intent is proposed as an OpenSpec change instead of being written as a roadmap item

### Requirement: Continuous Documentation Quality Checks
The repository SHALL provide a deterministic, offline `pnpm run check:docs` command with automated tests, run locally and in the CI governance job, that exits nonzero on any violation and reports repository-relative diagnostics. For `README.md`, `AGENTS.md`, and `docs/**/*.md` (the current documents), it SHALL verify that each document's heading anchors are unique, that `docs/README.md` lists every current guide under `docs/` except the decision records exactly once and every path it lists exists, that literal repository paths exist among tracked or nonignored files, that documented `pnpm` scripts exist, that no reference names the retired planning corpus or its manifest, and that decision records have valid metadata, link no repository file outside their allowed targets, and match their index. For the current documents plus main specs and active changes, it SHALL verify that relative links and their Markdown heading anchors resolve. For the current documents plus every Markdown, JSON, and YAML file under `openspec/**`, including archives, it SHALL reject machine-local absolute paths and secret-like material, including credentials embedded in URLs and real defaults hidden in shell default-value expressions. Only explicitly listed local development defaults are allowed. The check MUST NOT use network access or a separate list of exempt paths.

#### Scenario: A link or anchor breaks
- **WHEN** a current document links to a missing file or a heading that no longer exists, or a main spec or active change links to a missing repository file
- **THEN** `check:docs` fails and names the source file, line, and unresolved target

#### Scenario: A documented command no longer exists
- **WHEN** a current document tells the reader to run a `pnpm` script that the repository no longer defines
- **THEN** `check:docs` fails and names the missing command

#### Scenario: A guide is missing from the docs index
- **WHEN** a current guide under `docs/` other than a decision record is not listed in `docs/README.md`, is listed twice, or the index lists a path that does not exist
- **THEN** `check:docs` fails and names the guide or the listed path

#### Scenario: A linked OpenSpec change is archived
- **WHEN** a current document links to an active change directory and that change is archived
- **THEN** the link no longer resolves, `check:docs` fails, and the document must be updated to the archive or the synced spec

#### Scenario: A machine-local path or secret is introduced
- **WHEN** a checked file contains a machine-local absolute path, a private-key block, a known token format, a URL with embedded credentials, or a string credential value (including a shell default value) of at least six characters that is not a placeholder or a listed local default
- **THEN** `check:docs` fails without printing the matched secret value

#### Scenario: A credential sits under a camelCase or sectioned key
- **WHEN** a checked file assigns a string of at least six characters that is not a placeholder or a listed local default to a key such as `ClientSecret`, `accessToken`, or `Section__ClientSecret`
- **THEN** `check:docs` reports it as secret-like material

#### Scenario: Link-shaped text sits inside code
- **WHEN** link-shaped text appears in a fenced code block or an inline code span
- **THEN** `check:docs` does not treat it as a link

#### Scenario: Credential-like key names hold non-secret data
- **WHEN** a checked file has a key such as `tokenCount` or `oauth_tokens` with a numeric value, or a key whose final word is not a credential term
- **THEN** `check:docs` does not report it as secret-like material

#### Scenario: A retired planning reference reappears
- **WHEN** a current document references `docs/planning`, the retired roadmap, the retired planning manifest, or plan milestone identifiers
- **THEN** `check:docs` fails

#### Scenario: Decision-record metadata drifts
- **WHEN** a decision record lacks a valid status or current state, a superseded record lacks a successor link, a record links a repository file outside its allowed targets (such as an active change or a guide), or the index and the record files disagree
- **THEN** `check:docs` fails

### Requirement: Decision Records With Current State
Accepted costly rationale SHALL live in numbered decision records under `docs/decisions/`, indexed by `docs/decisions/decision-index.md`. Each record SHALL carry a `Status` of `Accepted` or `Superseded` and a separate `Current state` of `Current`, `Not current`, or `Superseded`, so that acceptance never implies runtime presence. A record whose decision is not yet in effect in the application SHALL read `Current state: Not current` and name the change that makes it current. An accepted decision SHALL be changed only by a new record that supersedes it, with both records linked; editorial and current-state updates MAY edit a record in place. Decision records MUST NOT hold active tasks, status ledgers, or requirements, and among repository files SHALL link only main specs, archived changes, other decision records, and the decision index (in-file heading anchors and external `https:` links are allowed), so archiving a change never breaks a record.

#### Scenario: A decision is accepted before it takes effect
- **WHEN** a decision is accepted while the change that implements it is still active
- **THEN** its record reads `Status: Accepted` and `Current state: Not current`, and names that change as the one that makes it current

#### Scenario: A decision takes effect
- **WHEN** the change that implements an accepted decision lands
- **THEN** the record's `Current state` becomes `Current` through an in-place update, and its decision text is unchanged

#### Scenario: A decision is reversed
- **WHEN** a later change replaces an accepted decision
- **THEN** a new record supersedes it, the old record's status and current state become `Superseded` with a link to its successor, and the index lists both

### Requirement: Third-Party Data Notice And Security Policy
`README.md` SHALL carry a `Data And Trademarks` section stating that the MIT license in `LICENSE` covers Grimoire's own code and documentation only; that the Scryfall data the repository holds (the catalog seed bundle's card, set, and symbol files under `src/catalog-seed/mtg`, the bundled symbology file, the iPhone app's symbol images in `src/ios/Grimoire/Resources/Symbols.xcassets` and their lock `src/ios/Config/symbol-images.lock.json`, and the Scryfall-derived test fixtures) comes from Scryfall and is not covered by the MIT license; that Grimoire is not produced by or endorsed by Scryfall; that Magic: The Gathering names, card text, and symbols belong to Wizards of the Coast; and Wizards of the Coast's Fan Content Policy notice verbatim. `LICENSE` SHALL remain the unmodified MIT license text. The repository SHALL carry a root `SECURITY.md` that names the supported branch and directs vulnerability reports to GitHub's private vulnerability reporting rather than a public issue, and names no personal email address.

#### Scenario: A reader checks what the license covers
- **WHEN** a reader opens `README.md` to learn whether the committed card data is MIT-licensed
- **THEN** the `Data And Trademarks` section says the MIT license covers only Grimoire's own code and documentation, names Scryfall as the source of the seed bundle, the bundled symbology file, the iPhone app's symbol images and their lock, and the Scryfall-derived test fixtures, and carries the Fan Content Policy notice

#### Scenario: A reporter finds a vulnerability
- **WHEN** a reporter opens `SECURITY.md`
- **THEN** it directs them to report privately through the repository's GitHub Security tab, names `main` as the only supported branch, and contains no personal email address
