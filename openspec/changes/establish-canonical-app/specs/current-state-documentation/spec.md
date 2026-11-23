## RENAMED Requirements

- FROM: `### Requirement: Accepted-But-Not-Current Decision Records`
- TO: `### Requirement: Decision Records With Current State`

## MODIFIED Requirements

### Requirement: Honest Implemented-State And Local-Topology Status
`README.md` and `docs/architecture.md` SHALL describe the one application the repository contains: its runtime, its database, its local topology, and its implemented scope, in the application's own terms and without describing an earlier implementation. Documents SHALL state the local-only scope: no hosted environment, deployment pipeline, or external users, and CI validates without deploying. Accepted or planned work SHALL NOT be described as implemented; a capability that exists only as an approved or pending OpenSpec change SHALL be described as not implemented. A change that alters implemented behavior, topology, commands, recovery steps, or implemented scope SHALL update the owning current document in the same slice. Current documents SHALL describe host-local download caches as non-authoritative data that is refilled on demand from the provider's current bulk file, never as a bootstrap or recovery input.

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
