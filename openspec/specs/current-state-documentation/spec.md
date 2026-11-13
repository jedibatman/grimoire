# current-state-documentation Specification

## Purpose
TBD - created by archiving change curate-current-state-documentation. Update Purpose after archive.
## Requirements
### Requirement: Explicit Documentation Authorities
The repository SHALL publish one documentation authority map in `README.md` that names exactly one owner for each kind of information: synced main specs under `openspec/specs/**` for normative current behavior; bounded changes under `openspec/changes/**` for active scope, design, tasks, and status; the generated OpenAPI documents for wire syntax; `docs/architecture.md` for implemented architecture and current local topology; `docs/development/**` for local development and validation workflows; `docs/operations/**` for health, diagnostics, operator, reset, and recovery procedures; `docs/decisions/**` for accepted costly rationale; `AGENTS.md` for contributor working rules; and Git plus authentic OpenSpec archives for history. A current document SHALL summarize and link a normative requirement rather than restate it as a competing source, and SHALL NOT be the only home of a behavioral requirement.

#### Scenario: A reader needs the rule for a behavior
- **WHEN** a reader looks up how a capability behaves
- **THEN** the authority map and the relevant document summary lead to the owning main spec requirement, and no current document claims to define that behavior independently

#### Scenario: A new kind of documentation is needed
- **WHEN** a change needs to document information that no authority-map row owns
- **THEN** the same change adds the owner to the authority map before adding the document

### Requirement: Post-Baseline Normative Conflict Rule
When a current document conflicts with a synced main spec or a generated OpenAPI document, the spec or generated contract SHALL govern and the document SHALL be treated as a defect. A mechanical correction with no requirement or task effect SHALL be fixed as a trivial change; any other correction SHALL go through an OpenSpec change. A current document MUST NOT be used to introduce, widen, or relax a requirement.

#### Scenario: Prose and a synced spec disagree
- **WHEN** a current document describes behavior differently from a synced main spec
- **THEN** the spec governs, and the document is corrected rather than the spec being edited to match the prose

#### Scenario: Prose and a generated contract disagree on wire shape
- **WHEN** a document's request or response description differs from the generated OpenAPI document
- **THEN** the generated document governs the wire syntax and the prose is corrected

### Requirement: Honest Implemented-State And Local-Topology Status
`README.md` and `docs/architecture.md` SHALL state the status of each stack: which runtime is the current canonical local runtime and data writer, which is frozen reference behavior, and which is a noncanonical target with its implemented scope. Every section that describes runtime behavior, commands, or topology SHALL identify the stack it describes. Documents SHALL state the local-only scope: no hosted environment, deployment pipeline, or external users, and CI validates without deploying. Accepted or planned work SHALL NOT be described as implemented. A change that alters implemented behavior, topology, commands, recovery steps, or stack status SHALL update the owning current document in the same slice. Current documents SHALL describe host-local download caches as non-authoritative data that is refilled on demand from the provider's current bulk file, never as a bootstrap or recovery input.

#### Scenario: A target capability is planned but not implemented
- **WHEN** a capability exists only as an approved or pending OpenSpec change
- **THEN** current documents describe it as not implemented in the target and do not present its intended design as current behavior

#### Scenario: A change alters what a stack implements
- **WHEN** an implementing slice changes a runtime surface, a command, the local topology, or a stack's status
- **THEN** the owning README, architecture, development, or operations section is updated in the same slice

#### Scenario: A current document describes the catalog download cache
- **WHEN** a current document mentions the local Scryfall bulk-download cache
- **THEN** it states that the cache is not authoritative and is refilled on demand from the provider's current bulk file, and it does not present the cache as needed for bootstrap or recovery

#### Scenario: A reader asks what is running locally
- **WHEN** a reader opens `README.md`
- **THEN** a status table names each stack's origin, database, canonical or noncanonical role, and implemented scope without implying a hosted service

### Requirement: Accepted-But-Not-Current Decision Records
Accepted costly rationale SHALL live in numbered decision records under `docs/decisions/`, indexed by `docs/decisions/decision-index.md`. Each record SHALL carry a `Status` of `Accepted` or `Superseded` and a separate `Current state` of `Current`, `Not current`, or `Superseded`, so that acceptance never implies runtime presence. A record whose decision is not yet implemented in the canonical runtime SHALL say what must happen before it becomes current. An accepted decision SHALL be changed only by a new record that supersedes it, with both records linked; editorial and current-state updates MAY edit a record in place. Decision records MUST NOT hold active tasks, status ledgers, or requirements, and among repository files SHALL link only main specs, archived changes, other decision records, and the decision index (in-file heading anchors and external `https:` links are allowed), so archiving a change never breaks a record.

#### Scenario: The target frontend decision is recorded before cutover
- **WHEN** the Vue frontend decision is accepted and validated in the target bootstrap while Phoenix LiveView remains the canonical runtime
- **THEN** its record reads `Status: Accepted` and `Current state: Not current`, and names `cut-over-and-retire-phoenix` as the change that makes it current

#### Scenario: A decision is reversed
- **WHEN** a later change replaces an accepted decision
- **THEN** a new record supersedes it, the old record's status and current state become `Superseded` with a link to its successor, and the index lists both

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
The repository SHALL provide a deterministic, offline `pnpm run check:docs` command with automated tests, run locally and in the CI governance job, that exits nonzero on any violation and reports repository-relative diagnostics. For `README.md`, `AGENTS.md`, and `docs/**/*.md` (the current documents), it SHALL verify that each document's heading anchors are unique, that basenames are unique across the current documents and match the published ExDoc extras list exactly, that literal repository paths exist among tracked or nonignored files, that documented `pnpm` scripts and `mix` tasks exist, that no reference names the retired legacy corpus or its manifest, and that decision records have valid metadata, link no repository file outside their allowed targets, and match their index. For the current documents plus main specs and active changes, it SHALL verify that relative links and their Markdown heading anchors resolve. For the current documents plus every Markdown, JSON, and YAML file under `openspec/**`, including archives, it SHALL reject machine-local absolute paths and secret-like material, including credentials embedded in URLs and real defaults hidden in shell default-value expressions. Only explicitly listed local development defaults are allowed. The check MUST NOT use network access or a separate list of exempt paths.

#### Scenario: A link or anchor breaks
- **WHEN** a current document links to a missing file or a heading that no longer exists, or a main spec or active change links to a missing repository file
- **THEN** `check:docs` fails and names the source file, line, and unresolved target

#### Scenario: A documented command no longer exists
- **WHEN** a current document tells the reader to run a `pnpm` script or `mix` task that the repository no longer defines
- **THEN** `check:docs` fails and names the missing command

#### Scenario: A linked OpenSpec change is archived
- **WHEN** a current document links to an active change directory and that change is archived
- **THEN** the link no longer resolves, `check:docs` fails, and the document must be updated to the archive or the synced spec

#### Scenario: A machine-local path or secret is introduced
- **WHEN** a checked file contains a machine-local absolute path, a private-key block, a known token format, a URL with embedded credentials, or a string credential value (including a shell default value) of at least six characters that is not a placeholder or a listed local default
- **THEN** `check:docs` fails without printing the matched secret value

#### Scenario: A credential sits under a camelCase or sectioned key
- **WHEN** a checked file assigns a string of at least six characters that is not a placeholder or a listed local default to a key such as `ClientSecret`, `accessToken`, or `Section__ClientSecret`
- **THEN** `check:docs` reports it as secret-like material

#### Scenario: Two current documents share a basename
- **WHEN** two current documents have the same file basename, or a current document is missing from the published documentation list
- **THEN** `check:docs` fails, because generated documentation resolves links by basename and would otherwise route them to the wrong page

#### Scenario: A link would be misrouted by basename
- **WHEN** a current document links to a Markdown file outside the current documents whose basename matches a current document, such as an archived change's `README.md`
- **THEN** `check:docs` fails, because generated documentation would silently route the link to the current document with that basename

#### Scenario: Link-shaped text sits inside code
- **WHEN** link-shaped text appears in a fenced code block or an inline code span
- **THEN** `check:docs` does not treat it as a link

#### Scenario: Credential-like key names hold non-secret data
- **WHEN** a checked file has a key such as `tokenCount` or `oauth_tokens` with a numeric value, or a key whose final word is not a credential term
- **THEN** `check:docs` does not report it as secret-like material

#### Scenario: A retired planning reference reappears
- **WHEN** a current document references `docs/planning`, the retired roadmap, the legacy manifest, or plan milestone identifiers
- **THEN** `check:docs` fails

#### Scenario: Decision-record metadata drifts
- **WHEN** a decision record lacks a valid status or current state, a superseded record lacks a successor link, a record links a repository file outside its allowed targets (such as an active change or a guide), or the index and the record files disagree
- **THEN** `check:docs` fails

