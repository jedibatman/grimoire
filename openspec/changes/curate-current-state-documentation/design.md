## Context

Grimoire is a local-only hobby project in the middle of a rewrite. The Phoenix app on `localhost:4000` is the canonical local runtime and data writer, frozen as reference behavior. The .NET 11/Vue 3 target on `localhost:4100` is a noncanonical bootstrap with its own database: a shell, health endpoints, one read-only catalog slice, and a Development-only principal. Nothing is hosted or deployed, and CI only validates.

The documentation has not kept up with that shape:

- `README.md` (712 lines) mixes product behavior, both stacks' local workflows, operator procedures, the OIDC key-rotation runbook, CI inventory, and future direction. `docs/architecture.md` (462 lines) repeats much of the same content with different wording.
- Both files already contain stale or plan-shaped claims. The README calls the archived `bootstrap-dotnet-platform` "the current slice". Both files record the "June 1, 2026 seed manifest" counts as current, the README keeps a "Planning size reference" of bulk-file sizes, `docs/architecture.md` keeps "explicit post-M002 follow-up", and both link `docs/catalog-source-roadmap.md`.
- The legacy corpus frozen by `openspec-change-governance` holds 7,609 Markdown lines across `docs/planning/**` and `docs/catalog-source-roadmap.md`, plus one unreferenced browser artifact. Its section-level fact/intent disposition is in the umbrella `modernize-grimoire-platform` design ("Legacy Artifact Traceability and Disposition"). All 23 baseline requirements that the disposition names exist in synced main specs; this was checked on 2026-11-13 by matching each requirement title against `openspec/specs/**`.
- The governance checker (`scripts/check_openspec_governance.mjs`) already has two modes. While `openspec/legacy-planning-manifest.sha256` exists, it allows each canonical legacy file only unchanged or deleted, so deleting one early is permitted. When the manifest is absent, it enforces the compiled eight-entry baseline as a permanent denylist: every canonical path and the on-disk `docs/planning` root must be absent, and canonical content must not reappear anywhere among cached or nonignored untracked files. Its tests embed the one small canonical blob they need, so they pass after the corpus is deleted. Its Git enumeration function, `enumerateGitCandidates`, is not exported.
- Nothing outside the corpus, the governance checker and its tests, the governance spec, the umbrella, and OpenSpec archives references the legacy paths except two README/architecture links to the roadmap and one `AGENTS.md` sentence naming the manifest. Nothing in `src/`, `tests/`, `e2e/`, `scripts/target/`, the Dockerfiles, the Compose files, or CI reads them. The Phoenix `Dockerfile` copies the whole build context (`COPY . .`) but nothing in the image uses `docs/`.
- `mix docs` (ExDoc) publishes `README.md` (page id `readme`, also `main`), `AGENTS.md`, and `docs/architecture.md` as extras. ExDoc derives page ids from basenames. It does not rename duplicates: it warns that the file already exists and overwrites the earlier page, so two files named `README.md`, `phoenix.md`, or `target.md` would collide. The CI `static-checks` job runs `mix docs` without warnings-as-errors.
- A hygiene scan over `README.md`, `AGENTS.md`, `docs/**`, and `openspec/**` (archives included) found no machine-local absolute paths, private keys, or known token formats. The only credential values are the documented local Phoenix Compose default `postgres`, in `Password=postgres` and `ecto://postgres:postgres@…`. Archive and umbrella fixtures contain JSON keys such as `tokenCount`, `oauth_tokens`, and `secretBearingRecordFamilyCountCompared` with numeric values; none of these are credentials.
- `establish-dotnet-identity` is being planned in parallel and must update `README.md` and `docs/architecture.md` when target identity lands (AGENTS.md, "Documentation Expectations").

## Goals / Non-Goals

**Goals:**

- One authority map, so each kind of information has exactly one owner.
- Current docs that tell the truth about what each stack implements today and say so per section.
- Accepted-but-not-current decision records for costly rationale that must outlive the umbrella.
- Every verified, still-relevant legacy fact in a current home, and everything else dropped.
- Continuous offline checks that catch broken links, missing paths and commands, machine-local paths, secrets, retired-corpus references, and decision-record drift.
- Delete the corpus and manifest in one isolated commit that also switches governance to permanent zero-exception mode.
- Stable, unique target identity homes for the parallel identity lane.

**Non-Goals:**

- Writing target identity, catalog, or other feature documentation for behavior that does not exist yet.
- Changing any main spec requirement, the governance requirements, or the compiled legacy baseline, or changing the behavior of `check:openspec`. The one-word export in Decision 8 leaves that command's behavior unchanged.
- Changing Phoenix runtime code, target code, Compose, images, or databases. The authorized non-doc edits are the ExDoc `extras` list (Decision 11) and a one-word `export` in the governance checker (Decision 8).
- Fabricating retroactive OpenSpec archives, creating `docs/archive`, or keeping a summary of the corpus.
- Deleting host-local data outside Git beyond the three items in Decision 12, or deleting any of them without per-item proof and the owner's explicit yes.
- Checking external URLs, or adding a third-party scanner binary.

## Decisions

### 1. One authority map, and specs win over prose

`README.md` gains a `## Documentation` section whose table is the authority map. It extends umbrella Decision 11 with two rows the umbrella left implicit: contributor rules and the decision index.

| Information | Owner |
| --- | --- |
| Normative current behavior | `openspec/specs/**` (synced main specs) |
| Active scope, design, tasks, status | `openspec/changes/**` |
| Wire syntax | Phoenix: generated `/api/openapi`; target: `src/backend/Grimoire.Server/openapi/grimoire-target.json` |
| Implemented architecture and current local topology | `docs/architecture.md` |
| Local development and validation | `docs/development/**` |
| Health, diagnostics, operator tasks, reset, recovery | `docs/operations/**` |
| Accepted costly rationale | `docs/decisions/**` (index: `docs/decisions/decision-index.md`) |
| Contributor and agent working rules | `AGENTS.md` |
| History | Git and `openspec/changes/archive/**` |

The post-baseline conflict rule (spec requirement "Post-Baseline Normative Conflict Rule") appears in the README directly under the map and in the `AGENTS.md` OpenSpec section. Current docs summarize a capability in a few sentences and link its main spec; they do not restate scenarios, field lists, or every endpoint. This is the main defense against two sources drifting apart: a summary plus a link has far less to go stale than a copy.

*Alternatives rejected:* a separate `docs/README.md` index (a second entry point for the same map), and keeping detailed behavior prose in the architecture doc (it already duplicates and contradicts the README).

### 2. Document set and layout

```text
README.md                                 status, stacks, quick start, identity summary,
                                          authority map, known gaps
AGENTS.md                                 working rules (governance and documentation sections edited)
docs/architecture.md                      implemented architecture and local topology
                                          (outline pinned in Decision 3)
docs/development/phoenix-development.md   Phoenix reference: Compose and native loops, catalog seed
                                          commands, database bootstrap, quality gates, browser tests
docs/development/target-development.md    target: prerequisites, Compose and native loops, guards,
                                          legacy catalog connection, validation, contract regeneration
docs/operations/phoenix-operations.md     Phoenix reference: admin bootstrap and recovery tasks,
                                          catalog and pricing operations, OIDC signing-key audit and
                                          rotation runbook, collection export, local security boundary
docs/operations/target-operations.md      target: health and catalog states, diagnostics, reset and
                                          rollback, local security boundary
docs/decisions/decision-index.md          decision-record semantics and index
docs/decisions/0001-...0004-...           initial decision records (Decision 4)
```

Every Markdown file in the current documentation set has a basename that is unique across the repository's current docs. ExDoc resolves `.md` links by basename alone, and when two entries share one, the last entry silently wins (Decision 11). That is why the guides carry their kind in the filename and the decision index is not named `README.md`. The checker enforces this rule.

- `README.md` and `docs/architecture.md` keep their paths. `AGENTS.md`, the identity lane, and ExDoc all depend on them.
- Development and operations guides split by stack. When `cut-over-and-retire-phoenix` removes Phoenix, it deletes two files and edits two headings instead of untangling mixed prose. The split also makes the stack of every guide section structural rather than a convention.
- `README.md` stays short. Its outline is fixed: `## Status`, `## Stacks`, `## Quick Start` with `### Phoenix Reference Quick Start` and `### Target Quick Start` (each linking its development guide), `## Identity` with `### Phoenix Reference Identity` and `### Target Identity` (Decision 10), `## Documentation` (authority map), and `## Known Gaps`. The target is 150 lines or fewer; this is a review guideline, not a check.
- The umbrella proposal promises "security" and "API" documentation. This layout meets that promise by folding rather than by separate files: the API overview is `### Phoenix API Surfaces` and `### Target API And OpenAPI Drift Gate` in the architecture doc, with the generated OpenAPI documents as wire authority; the local security boundary is a `## Local Security Boundary` section in each operations guide; and the identity and authorization model is the two identity sections of the architecture doc. A separate security or API file would duplicate those sections.

### 3. Honest status vocabulary and the pinned architecture outline

- `README.md` `## Status` holds one status table, the only place that summarizes program status. Columns: stack, source paths, origin, database, role, implemented scope. Phoenix: "canonical local runtime and data writer; frozen reference". Target: "noncanonical bootstrap: shell, health, one read-only catalog slice, Development-only principal".
- One sentence states the local-only scope: no hosted environment, deployment pipeline, or external users; CI validates and deploys nothing.
- In-progress target scope is a link to the umbrella change and its child table. It does not repeat the current "Deferred Work" list, which is a roadmap in miniature. Because links to `openspec/changes/<name>/` stop resolving when a change is archived, the link check (Decision 8) turns "this pointer is stale" into a CI failure.
- Program-status words such as "now", "first slice", or "initial" are not used for current facts.

`docs/architecture.md` uses exactly this outline. Every heading is unique within the file, so anchors do not depend on order, and the checker rejects duplicate heading slugs in current docs (Decision 8). Level-4 headings are allowed only under the level-3 sections listed, and must also be unique in the file.

```text
# Architecture Overview
## Status And Scope
## Shared
### System Boundaries
### Repository Layout
### Delivery Gates
## Phoenix Reference
### Phoenix Runtime
### Phoenix Data Model
### Phoenix Capabilities
### Phoenix Identity And Access
### Phoenix API Surfaces
### Phoenix Local Topology
## Target
### Target Platform Shape
### Target Persistence And Database Roles
### Target Health And Catalog State
### Target Diagnostics
### Target API And OpenAPI Drift Gate
### Target Bootstrap-Only Routes
### Target SPA Hosting
### Target Identity
### Target Local Topology
```

### 4. Decision records: location, format, semantics, initial set

Location: `docs/decisions/`, as umbrella Decision 11 fixes. Files are `NNNN-kebab-title.md`, numbered append-only. Each record holds:

```markdown
# NNNN. Title

- Status: Accepted | Superseded
- Current state: Current | Not current | Superseded
- Date: YYYY-MM-DD (acceptance date, or, when none was recorded, the date the decision was first committed, marked as such; later current-state changes add a dated line)
- Superseded by: [NNNN](NNNN-....md)   (only when superseded)
- Related: links to main spec requirements and archived OpenSpec changes

## Context
## Decision
## Consequences
## Becomes Current When      (only when Current state is Not current)
```

Semantics. `Status` records whether the decision is accepted. `Current state` records whether the canonical local runtime implements it. Acceptance never claims runtime presence. Reversing a decision needs a new superseding record. Updating the current state, links, or wording is an in-place edit. Records hold rationale only: no tasks, ledgers, or requirements. Among repository files, a record links only main specs, archived changes, other records, and the decision index, never an active change or another repository file (in-file `#anchor` links and external `https:` links are fine), so it does not break when a change archives. It may name a future change in plain text. `docs/decisions/decision-index.md` states these rules and lists every record with both fields.

Initial set (**Open Decision OD-1**, owner accepted the default 2026-11-13):

| Record | Status / Current state | Source of the rationale |
| --- | --- | --- |
| `0001-scryfall-current-catalog-source.md` | Accepted / Current | Roadmap "Current stance", Phase 1, "Implementation principles", the Phase 2 provider-role split as a directional consequence that is explicitly not implemented, and the Phase 3-5 and "Why this roadmap" reassessment trigger: commercialization, Scryfall becoming a business blocker, or legal review; MTGJSON as the leading metadata candidate; Gatherer only with written permission. Links `catalog-management` "Scryfall-Current Normalized Source Boundary" and "Provider Provenance And Image-Independent Product Readiness". |
| `0002-rules-provenance-without-verbatim-text.md` | Accepted / Current | Rules plan "Source Policy": persist provenance, digests, and structure, never redistribute rule bodies; synthetic test fixtures; legal review before storing verbatim text. The dated source URL is dropped as history. Links `mtg-rules-capabilities` "Versioned Rules And Banlist Provenance Without Verbatim Redistribution". |
| `0003-vue-frontend-for-target.md` | Accepted / Not current | Rationale inlined from umbrella Decision 4: the research spike and 3-0 neutral vote, the 2026-07-21 owner acceptance and waived code spike, and the 2026-11-13 keep verdict. Links the `bootstrap-dotnet-platform` archive for evidence and the `vue-frontend-application` main spec; it does not link the active umbrella. "Becomes Current When" names `cut-over-and-retire-phoenix` in plain text. |
| `0004-dotnet-feature-first-modular-monolith.md` | Accepted / Not current | Rationale inlined from umbrella Decision 3, including the 2026-11-13 .NET 11 move and the exception that EF Core and Npgsql stay on 10.x until a stable Npgsql EF Core 11 provider ships. Links the bootstrap archive (toolchain amendment) and the `modern-dotnet-platform` main spec; it does not link the umbrella. "Becomes Current When" names `cut-over-and-retire-phoenix` in plain text. Task 5.4 repoints `AGENTS.md`'s "umbrella register row G12" reference at this record. |

Records 0001 and 0002 are "Current" because Phoenix implements them and the synced specs that bind the target encode them. Target identity choices, such as OpenIddict, belong to `establish-dotnet-identity`. If its design wants a record, it takes the next free number; this change reserves none.

### 5. Relevance-based history (**Open Decision OD-2**, owner accepted the default 2026-11-13)

- Current docs keep no history section. The authority map's "History" row is the only pointer to the past.
- Dated values are kept only when the date is part of the fact, such as a decision date, a pinned toolchain version, or a support end date.
- Seed counts are replaced by a pointer to the committed seed manifest `src/priv/catalog/mtg/default_cards_seed_manifest.json` and the command that regenerates it, `mix catalog.seed.refresh mtg`. Bulk-file sizes, "refreshed" dates, and commit hashes are dropped.
- Plan vocabulary such as milestone and task IDs, "owner plan", "post-M002", and "first slice" is removed. The retired-corpus rule in Decision 8 enforces the mechanical part.

### 6. Fact extraction and verification

The umbrella table already gives every legacy section a requirement owner and disposition, so extraction is spec-first:

1. The behavior already lives in a synced main spec. A current doc gets at most a summary and a link.
2. Facts that current readers still need but no spec holds, such as commands, topology, operator procedures, and environment variables, move to the owning development or operations guide. Before moving, each fact is checked against the code, configuration, test, or script that implements it.
3. A fact that cannot be verified is dropped. It is not kept with a caveat.
4. Durable rationale moves to a decision record (Decision 4).

Each curation slice adds rows to the "Fact Verification Evidence" table at the end of this design: target doc and section, retained fact or fact group, and the verifying source file, test, or spec requirement. Reviewers sample the table against the repository. Facts already known to need adding or correcting:

- `mix collection.export` and `mix grimoire.playtest.coverage` exist under `src/lib/mix/tasks/` but are undocumented. They are documented after their options and output are verified.
- The catalog and pricing cadences (`@weekly` snapshot refresh, `@daily` smart-signal evaluation, `@daily` pricing refresh) are verified against `src/config/config.exs`.
- The local security boundary: Phoenix Compose publishes web, PostgreSQL, and Keycloak ports beyond loopback with default credentials, while target ports bind to `127.0.0.1`. Both are verified against the two Compose files before being stated.

### 7. Legacy corpus disposition

The disposition below is per file and per section. "Spec" means the named requirement already synced in a main spec. "Drop" means Git keeps it and nothing replaces it. Every listed file is removed in the Slice 6 retirement commit.

| Legacy file / sections | Disposition and current home |
| --- | --- |
| `docs/catalog-source-roadmap.md`: Current stance, Phase 1, Implementation principles | Extract: decision record 0001 (Decision, Consequences). Behavior in spec `catalog-management` "Scryfall-Current Normalized Source Boundary". |
| roadmap: Phase 2 | Extract: verified provenance and image independence through spec "Provider Provenance And Image-Independent Product Readiness". The unimplemented provider-role split becomes a 0001 consequence marked not implemented. |
| roadmap: Phases 3-5, Why this roadmap | Extract: decision record 0001 "Reassessment Trigger". No active work. |
| roadmap: links from `README.md` and `docs/architecture.md` | Replace with links to decision record 0001. |
| `full-scryfall-catalog/owner-plan.md`: Summary, Scope, Decision Log entries "use full `default_cards`" and "remove Standard-family inclusion filtering", M1/M1.S1 | Spec `catalog-management` "Full Default-Cards Dataset Selection". The architecture `### Phoenix Capabilities` catalog summary links it. |
| full catalog: Decision Log entry "add `catalog_imports.selection`" and the M1.S1 provenance task | Spec "Selection-Provenance And Commander Catalog Readiness". |
| full catalog: Decision Log entry "keep cadence, broaden smart-signal set deltas", M2/M2.S1 | Spec `analytics-and-operations` "Full-Catalog Refresh Across Every Operator Seam". `docs/operations/phoenix-operations.md` keeps the verified commands, `/admin` controls, and cadences. |
| full catalog: M3/M3.S1 | Spec `catalog-management` "Reproducible Local Catalog Seed". `docs/development/phoenix-development.md` keeps the verified seed and sync commands and the seed-manifest pointer. Counts and sizes are dropped. |
| full catalog: Intent And Confidence Check, Discovery Summary, Assumption Ledger, Open Questions, Approval And Readiness Gates, Checkpoint Policy, Plan Tree, Dependency Map, Validation Matrix, Review Ledger, Work Ledger, Execution Handoff | Drop (process history). |
| `deck-import-bulk-edit/owner-plan.md`: Summary | Spec "Bounded Text Decklist Grammar And Explicit Unsupported Formats" and "Non-Mutating Complete Import Preview" hold the behavior. The approval sentence is dropped. |
| deck import: Format Compatibility Matrix, Scope, M1, text-first/CSV/DEK decisions | Spec `deck-management-and-import` "Bounded Text Decklist Grammar And Explicit Unsupported Formats". The architecture capability summary names accepted inputs and links the spec. |
| deck import: M1 exact/batch resolver | Spec "Exact Local Catalog Resolution Without Fuzzy Guessing". |
| deck import: M2 preview | Spec "Non-Mutating Complete Import Preview". |
| deck import: Apply Mode Deletion Matrix, M2 apply, fingerprint/mode decisions | Spec "Transactional Stale-Safe Bulk Apply Modes". Cross-table concurrency hardening stays with `migrate-decks-and-import` per the umbrella; the docs make no promise. |
| deck import: M3/M3.S1, and the "no public API" bullet in Scope | Spec "Authenticated Paste And File Bulk-Edit Workflow". The architecture keeps the route and `live_session` boundary and the current absence of an import API. |
| deck import: Out of Scope, Open Questions, M4 future work | Drop. `## Known Gaps` states the current absence (no CSV, `.dek`, or URL import) as fact. |
| deck import: process sections (Intent through Execution Handoff, M4 docs/closeout) | Drop. |
| `deck-playtester/owner-plan.md`: Summary | Spec `commander-playtesting` "Four-Seat Same-Rules Readiness-Gated Table" and "Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI" hold the behavior. The scope-correction and approval sentences are dropped. |
| playtester: V1 Scope, Resolved Scope Questions, same-rules/no-approximation decisions, M2 readiness | Spec "Four-Seat Same-Rules Readiness-Gated Table". |
| playtester: `### Public/Interface Changes` | Drop the proposed internal function and module names as plan detail. The "no public API contract" fact goes to `## Known Gaps` and the architecture capability summary, consistent with spec "Authenticated Browser Playtester And Mutation Invalidation". |
| playtester: M1, Rule-Conformance Ledger | Spec `mtg-rules-capabilities` "Safe Current-Legal-Action Application And Deterministic Gameplay Foundation". Ledger statuses are dropped. |
| playtester: M2.S1-M2.S3 | Spec "Deterministic Four-Deck Snapshot Adapter And Readiness Report". |
| playtester: M3.S1-M3.S4, render-safe read-model decision | Spec "Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI". The architecture capability summary keeps the server-authoritative, viewer-scoped boundary. |
| playtester: M4.S1-M4.S4 | Spec "Authenticated Browser Playtester And Mutation Invalidation". The README's manual browser-check paragraph is dropped; tests own that coverage. |
| playtester: Deferred Follow-Up Scope, M6 | Drop. Known Gaps states the absences: no saved sessions, replay browser, public playtest API, or remote players. |
| playtester: process sections (Intent, Discovery, Decision Log entries not listed above, Assumption Ledger, gates, policy, Plan Tree, Dependency Map, M0, M5, Validation Matrix, Review Ledger, Work Ledger, Execution Handoff) | Drop. |
| `mtg-rules-engine/owner-plan.md`: Summary | Drop the approval sentence. The library-first, deterministic, Commander-first facts are held by spec "Pure Snapshot-Bound Deterministic Kernel Contracts". |
| rules engine: Source Policy | Extract: decision record 0002. Behavior in spec "Versioned Rules And Banlist Provenance Without Verbatim Redistribution". The dated URL is dropped. |
| rules engine: Plan Tree M0 | Drop (plan gate). |
| rules engine: Plan Tree M1 | Spec "Versioned Rules And Banlist Provenance Without Verbatim Redistribution". |
| rules engine: Public Interfaces And Data Contracts, Plan Tree M2 and M4-M9 | Spec "Pure Snapshot-Bound Deterministic Kernel Contracts". |
| rules engine: commander storage interface, Plan Tree M3 | Spec `deck-management-and-import` "Commander Construction, Command-Zone Separation, And Banlist Readiness". |
| rules engine: Plan Tree M10 (browser integration) | Spec `commander-playtesting` "Authenticated Browser Playtester And Mutation Invalidation". |
| rules engine: Plan Tree M11 (hardening and closeout) | Drop (process). |
| rules engine: In/Out Of Scope, Validation Matrix, Rule-Conformance Ledger, Assumptions | Spec "Explicit Partial Conformance And Unsupported Behavior". Known Gaps says rules coverage is partial and explicit. Ledger statuses are dropped, and so is the Scryfall assumption, which decision record 0001 already covers. |
| rules engine: Dependency Map, Review Ledger, Work Ledger, Execution Handoff | Drop. |
| `commander-capability-coverage/owner-plan.md`: M1 | Spec "Regeneratable Deterministic Capability Coverage Inventory". `docs/development/phoenix-development.md` documents `mix grimoire.playtest.coverage` with no deck IDs, emails, or counts. |
| commander coverage: M2.S1-M2.S2, reusable-provider decision | Spec "Validated Composable Capability Providers". |
| commander coverage: M4.S0 (inventory-driven wave selection) | Drop. It describes how work was ordered, not behavior; the inventory it used is held by spec "Regeneratable Deterministic Capability Coverage Inventory". |
| commander coverage: completed M3.S0-M3.S4, M4.S1-M4.S2, landed M4.S3 parts, M4.S4.T1-T29 | Spec "Verified Typed Primitives And Authored Provider Coverage". Card-by-card chronology is dropped. |
| commander coverage: pending M3.S5-M3.S7, unfinished M4.S3, M4.S4.T30, M4.S5, M5, M6 | Drop. Intentionally deferred with no active work; no task or spec is created. Known Gaps says the selected Commander decks are not fully supported. |
| commander coverage: Summary, Intent, Discovery, Scope, Decision Log, Assumption Ledger, Open Questions, gates, policy, Plan Tree, Dependency Map, M0, Validation Matrix, Review Ledger, Work Ledger, Execution Handoff | Drop. |
| `commander-capability-coverage/selected-deck-baseline-2026-06-03.md` (all sections) | Drop. Its counts and local deck IDs are stale and non-normative; the coverage generator is in the spec and the development guide. |
| `.artifacts/browser/2026-04-02T14-27-26-618Z-session/t03-browser-timeline.json` | Drop. Unreferenced raw evidence. |
| `openspec/legacy-planning-manifest.sha256` (the temporary allowlist) | Delete in the same commit as the corpus (Decision 9). |

Current-document restructure map:

| Current section | Disposition |
| --- | --- |
| README intro and status table | README `## Status` (Decision 3). The stale "current slice" pointer is replaced by an umbrella link. |
| README Foundation Goals | Drop. Still-true goals go to architecture `## Status And Scope`. |
| README Tech Stack | README `## Stacks`, shortened. |
| README Target Stack Bootstrap: prerequisites, Compose loop, guards, overrides, native loop, Validation, contract regeneration | `docs/development/target-development.md` |
| README Catalog Health States; Reset and Rollback | `docs/operations/target-operations.md` |
| README Connecting a Legacy Catalog | `docs/development/target-development.md` |
| README Development-Only Principal | architecture `### Target Identity`, plus a one-line README `### Target Identity` (Decision 10) |
| README Identity Model; architecture Identity Model, OIDC Shape, Authorization Model | architecture `### Phoenix Identity And Access`, deduplicated, plus a short README `### Phoenix Reference Identity` |
| README Local OIDC Signing-Key Lifecycle; architecture Signing Credential Lifecycle | Procedure to `docs/operations/phoenix-operations.md`. Architecture `### Phoenix Identity And Access` keeps three design properties and links the procedure. |
| README Collection Model, Premium Analytics, Deck Lab, MTG Catalog and Scryfall Sync; architecture Catalog, Collection, Operator Console, and Deck Building and Playtest Shape | architecture `### Phoenix Capabilities`: a summary and spec link per capability, plus route and `live_session` boundaries. Commands go to the development guide, operator controls to the operations guide. Seed counts, bulk sizes, roadmap guardrails, "post-M002", and the manual browser-check paragraph are dropped. |
| README and architecture Catalog Source Strategy | One sentence in `### Phoenix Capabilities` plus a link to decision record 0001 |
| README REST API; architecture API Strategy | architecture `### Phoenix API Surfaces`: route families, auth scheme, envelope conventions, OIDC endpoints, and the generated contract as authority. No exhaustive endpoint list. |
| README Running Phoenix Locally, Keycloak sidecar, Native workflow, Database Bootstrap; architecture Seeded Defaults | `docs/development/phoenix-development.md`. Admin bootstrap and recovery commands go to `docs/operations/phoenix-operations.md`. |
| README Quality Gates | The per-stack development guides |
| README CI; architecture Delivery Gates | architecture `### Delivery Gates`, the single CI inventory |
| README Documentation | README `## Documentation` authority map |
| README Current Product Shape and layout | architecture `### Repository Layout` |
| README Not Implemented in Phoenix; architecture Deferred Work | README `## Known Gaps` (present-tense absences only) and one umbrella link for in-progress target scope |
| architecture intro and Goals | architecture `## Status And Scope` |
| architecture System Boundaries | architecture `### System Boundaries` |
| architecture Phoenix Reference Runtime, Data Model, Development Topology (Phoenix part) | `### Phoenix Runtime`, `### Phoenix Data Model`, `### Phoenix Local Topology`. Commands move to the development guide. |
| architecture Target Platform Shape and its subsections (Feature Modules, Persistence, Database Roles, Health and Catalog State, Structured Diagnostics, OpenAPI and the Drift Gate, Bootstrap-Only Routes, SPA Hosting and Caching); Development Topology (target part) | The matching `### Target …` sections in Decision 3, in the same order. Commands move to the development guide. |

### 8. Continuous documentation checks

`scripts/check_docs.mjs` (with `scripts/check_docs.test.mjs`) is a dependency-free Node 24 ES module in the style of the governance checker. `package.json` gains `check:docs` (`node scripts/check_docs.mjs`) and `test:docs` (`node --test scripts/check_docs.test.mjs`). The existing CI `openspec-governance` job, which already installs pinned pnpm with the frozen lockfile, gains `Test documentation checks` and `Check documentation` steps after the governance steps. Its display name becomes "OpenSpec governance and docs" and its job ID does not change.

*Why not fold this into `check:openspec`:* the governance spec defines that command's scope as toolchain provenance, the legacy freeze, and strict OpenSpec validation. Adding documentation rules there would need a governance MODIFIED delta and would couple two capabilities' failure modes. A sibling command in the same CI job gives the same enforcement with no governance change.

**File universe.** The checker imports `enumerateGitCandidates` and `CANONICAL_LEGACY_ENTRIES` from the governance checker. This change authorizes one edit there: the word `export` in front of `function enumerateGitCandidates`. No logic changes, and the governance tests must pass unchanged. Reusing the function keeps one definition of "repository file" (Git cached plus nonignored untracked, NUL-delimited). The current-doc set C is `README.md`, `AGENTS.md`, and `docs/**/*.md`, minus any path in `CANONICAL_LEGACY_ENTRIES`. That exclusion reuses the compiled baseline rather than a second list, so legacy files are skipped only while they still exist; after Slice 6 it matches nothing. No new exception list is created.

**Path-filtered runs.** `check:docs --paths <prefix>...` runs the full scan but reports, and fails on, only diagnostics whose source file starts with one of the given repository-relative prefixes. Slices 3 and 4 gate on their own directories with this option before the whole tree can pass in Slice 5.

| Rule | Applies to | Fails when |
| --- | --- | --- |
| Links and anchors | C, `openspec/specs/**/*.md`, `openspec/changes/*/**/*.md` (not `archive/`) | A relative link target is not in the file universe, or is not a directory with at least one file in the universe. A `#anchor` or `file.md#anchor` does not match a heading slug in the target file under GitHub slug rules, including duplicate suffixes. `http:`, `https:`, and `mailto:` links are not fetched. Links are extracted only from Markdown prose: fenced code blocks and inline code spans are skipped, so the record template `[NNNN](NNNN-....md)` in Decision 4 is not a link. A relative link from C to a `.md` file outside C fails when its basename equals the basename of a file in C, because ExDoc resolves `.md` links by basename and would silently route it to that page; for example, a link to an archived change's `README.md` would land on `readme.html`. |
| Unique headings | C | Two headings in one file produce the same slug. |
| Unique basenames and ExDoc extras | C, `mix.exs` `docs/0` | Two files in C share a basename. The `extras` list names a missing file, repeats a basename, or omits a file in C. A file in C is not listed. |
| Repository paths | C | A backticked literal that starts with a tracked top-level entry (`src/`, `docs/`, `scripts/`, `openspec/`, `tests/`, `e2e/`, `.github/`, or a tracked root file) is neither a file in the universe nor a prefix of one. Checks run against the Git candidate list, not the disk, so ignored local files never satisfy a reference. Skipped as placeholders: tokens containing `<`, `>`, `*`, `{`, `}`, `$`, `...`, or a `:name` segment, and Elixir-style name/arity tokens whose last segment is all digits, such as `docs/0`. |
| Commands | C, inline and fenced code | `pnpm <name>` or `pnpm run <name>` is neither a root `package.json` script nor a listed pnpm built-in. `pnpm --filter <pkg> run <name>` is not a script of that workspace package. `mix <task>` is not a module under `src/lib/mix/tasks/`, a `mix.exs` alias, or a listed Mix built-in. |
| Retired corpus | C | `docs/planning`, `catalog-source-roadmap`, `legacy-planning-manifest`, `owner-plan`, or a milestone token appears. A milestone token is `M<digits>.S<digits>` or `M00<digit>` not preceded or followed by a letter or digit, so "post-M002" matches. The prose phrase "owner plan" is not matched, so `AGENTS.md` can keep forbidding owner plans. |
| Decision records | `docs/decisions/**` | Filename or heading numbering mismatch; missing or invalid `Status`/`Current state`; `Not current` without "Becomes Current When"; `Superseded` without a resolving successor link; a relative link outside the allow-list, which is main specs (`openspec/specs/**`), archived changes (`openspec/changes/archive/**`), other decision records, and the decision index, so any link to an active change or another repository file fails (in-file `#anchor` links and external `https:` references are allowed; anchors are still checked by the Links rule); or index rows and files disagree. |
| Machine-local paths | C, `openspec/**/*.{md,json,yaml}` (archives included) | A macOS user-home, Linux home, or Windows user-profile absolute path, a macOS per-user temp root, or a `file://` URL whose next character is `/` or a drive letter appears. Generic `~/` paths are allowed. This design describes the patterns rather than quoting them, so it does not trip its own rule. |
| Secret-like material | same as machine-local | See the grammar below. Diagnostics give the file, line, and rule, and mask the value. |

Accepted built-ins. pnpm: `install`, `i`, `add`, `remove`, `update`, `exec`, `dlx`, `run`, `store`, `list`, `why`, `outdated`, `--version`, and `--filter` as a prefix handled by the filter rule. Mix: `compile`, `deps.get`, `deps.compile`, `format`, `test`, `run`, `help`, `docs`, `credo`, `phx.server`, `phx.routes`, `phx.digest`, `ecto.create`, `ecto.migrate`, `ecto.rollback`, `ecto.drop`, `tailwind`, `tailwind.install`, `esbuild`, and `esbuild.install`. `mix.exs` aliases are read from the file, not listed.

Secret grammar:

- **Key/value assignments.** The key is split into words on `_`, `-`, `.`, `:` (so `__` and `::` too), lower-to-upper case boundaries (`accessToken` → `access`, `Token`), and acronym boundaries (`APIKey` → `API`, `Key`). The key matches when its final word, compared case-insensitively as a whole word, is one of `password`, `passwd`, `pwd`, `secret`, `token`, or `apikey`, or when its final two words are `api` and `key`. Matches include `CLIENT_SECRET`, `access_token`, `Password`, `ClientSecret`, `accessToken`, `refreshToken`, `dbPassword`, `apiKey`, `Section__ClientSecret`, and `Target__Identity__ClientSecret`. Non-matches include `tokenCount` (final word `Count`), `oauth_tokens` (`tokens`), and `secretBearingRecordFamilyCountCompared` (`Compared`). The assignment forms are `KEY=value`, connection-string `Key=value;`, YAML `key: value`, and JSON or code `"key": "value"`.
- **Values.** Only string values are checked: a quoted string, or an unquoted token that is not a number, `true`, `false`, or `null`. The value must be at least 6 characters after placeholder handling.
- **Placeholders.** A value is a placeholder when it is wholly `<...>`, `${NAME}` with no default, `$NAME`, `%NAME%`, only `*`, `x`, or `.` characters, or `REDACTED`. For `${NAME:-default}` and `${NAME-default}`, the default is checked as a value when either `NAME` or the enclosing assignment's key matches the key grammar, so a real default is not hidden behind a variable.
- **URL credentials.** `scheme://user:<password>@host` is checked with the password part as the value.
- **Known formats**, always failing: PEM `PRIVATE KEY` headers, GitHub token prefixes, AWS access-key IDs, Slack tokens, OpenAI-style secret keys, and JWTs. A JWT match requires a base64url header and payload that each begin with `eyJ` and have at least 10 characters, then a signature of at least 10 base64url characters, all dot-separated. Dotted names such as `Grimoire.Server.Features` therefore do not match.
- **Allowed local defaults:** exactly `postgres`, the documented Phoenix Compose default. The target Compose `*_local_only` password defaults are deliberately not allowlisted. `docs/development/target-development.md` points at the password variables and `compose.target.yml` instead of quoting the default values.

Implementation clarifications from the Slice 2 review (Task 2.6). These narrow or sharpen the rules above without changing what they protect:

- **Prose versus code in Markdown.** In a Markdown file, an unquoted YAML-form value (`key: value`) counts only inside code: fenced code, an inline code span, an indented code block outside a list, or YAML front matter (a leading `---` counts as front matter only when a YAML `key:` line follows it). Indented code blocks also yield no links, anchors, code spans, or commands. A value that is a `${...}` shell expression counts everywhere. Prose such as the heading "Client Secret: Rotation" or the list item "Password: Accepted" is not a credential. Quoted values, `KEY=value`, URL credentials, shell defaults, and known formats apply everywhere, and JSON and YAML files are checked in full.
- **YAML values.** A YAML-form value may be a whole `${NAME:-default}` expression, and an unquoted value may end at the closing backtick of an inline code span as well as at the end of the line.
- **Command position.** `pnpm` and `mix` are checked only in command position: at the start of a code span or fenced line, or after `$ `, `&&`, `||`, `|`, `;`, or `iex -S`, optionally preceded by environment assignments. Prose inside a fence, such as "Phoenix mix tasks live under …", is not a command. The command run by `docker compose exec|run [flags] <service>` (or `docker-compose`) is also in command position, including flags that take values and an `env VAR=x` prefix. `pnpm --filter=<pkg>` is accepted like `--filter <pkg>`, and any other leading flag fails as an unsupported pnpm flag.
- **Links.** Setext headings are anchors, link text may contain one level of nested brackets, and HTML `<a href>` targets are checked like Markdown links.
- **Machine-local paths.** A user-home path is also flagged when it ends at whitespace, the end of the line, or a closing delimiter, and when it follows a colon as in a `PATH` list. Only a single drive letter before it is excluded, so a Windows profile path is reported once, with its own label.
- **Decision records.** External links must be `https:`. The index is read as a table: Status and Current state are compared by column position (a combined "Status / Current state" cell is split on `/`), and each row is keyed by its first record link only. A record listed in more than one row fails. A missing index is reported against `docs/decisions/decision-index.md`, so `--paths docs/decisions/` shows it.
- **Ordering.** Diagnostics sort by code unit, so output is identical across locales.

Staleness is mechanical (**Open Decision OD-3**). A reference to something the repository no longer has fails: a path, anchor, command, or archived change. Freshness stamps such as "last reviewed" dates are not used, because they rot without telling anyone what changed. The secret scan is an in-repo pattern scanner scoped to documentation and OpenSpec (**Open Decision OD-4**). It adds no downloaded third-party binary, and application source stays covered by code review and the existing target redaction tests.

Tests use temporary directories and cover a positive and a negative case for every rule. Token-shaped fixtures, such as GitHub and AWS prefixes, PEM headers, and JWTs, are assembled at runtime from fragments, so the test source contains no literal that push protection or secret scanners would flag. The named cases are listed in Task 2.3.

### 9. Isolated retirement commit and the zero-exception switch

Slice 6 is one commit that contains only:

- deletion of all eight canonical legacy files (the tracked `docs/planning` tree goes with them);
- deletion of `openspec/legacy-planning-manifest.sha256`, the temporary allowlist;
- the final form of the `AGENTS.md` OpenSpec Governance legacy sentence: "The retired legacy planning corpus is permanently denied by the governance checker; do not recreate, copy, or cite it as authority." Today's wording names the manifest path and would fail the retired-corpus rule, so Slice 5 replaces it first with path-free interim wording that is true while the corpus still exists: "The governance checker freezes the legacy planning corpus as deletion-only, non-authoritative evidence until the `curate-current-state-documentation` change retires it.";
- this change's task checkboxes and evidence rows for the slice.

When the manifest disappears, the unchanged checker enforces zero-exception mode from that commit on. That is the "same-commit switch", and it needs no code change. The zero-exception check looks at the disk for the `docs/planning` root, so an ignored local file such as `.DS_Store` left in that directory makes `check:openspec` fail locally after `git rm`. Task 6.3 checks for this.

The umbrella row for the `.artifacts` file asks for an "isolated cleanup commit". The checker would allow deleting that file in its own earlier commit, because the manifest permits deletion. This plan deletes it in the retirement commit instead so that the whole corpus leaves in one reviewable deletion set. That commit is isolated in the umbrella's sense: it holds deletions and one dependent sentence, and no curated content.

*Why no `openspec-change-governance` delta:* the umbrella handoff gives that capability "permanent zero-exception enforcement after curation", and the synced main spec already requires it (requirement "Exact deletion-only legacy freeze", scenario "Documentation curation removes the manifest"). The spec text that describes manifest-present behavior is conditional and stays accurate after deletion. Rewriting it would churn a normative spec for no behavior change.

### 10. Coordination with `establish-dotnet-identity`

Reserved identity homes, with unique headings so anchors are stable:

| Home | Contents after this change | Owner of later edits |
| --- | --- | --- |
| README `### Phoenix Reference Identity` | Short current Phoenix identity summary | Frozen. Removed by `cut-over-and-retire-phoenix`. |
| README `### Target Identity` | One line: no target sign-in yet; only the Development-only bootstrap principal | `establish-dotnet-identity` |
| architecture `### Phoenix Identity And Access` | Identity model, OIDC roles, authorization model, signing-key design properties | Frozen, as above |
| architecture `### Target Identity` | The current bootstrap-principal facts, carried over in substance | `establish-dotnet-identity` |

Removing the bootstrap principal also makes the identity lane edit these shared spots, which it may change outside its reserved headings:

- the README `## Status` table's Target row ("implemented scope");
- the README `## Known Gaps` line about target sign-in;
- architecture `## Status And Scope`, whose target bullet describes the target's implemented scope;
- architecture `### Target Bootstrap-Only Routes`, which says the routes require the bootstrap principal;
- architecture `### Target Local Topology`, which says Compose runs Development so the principal is available;
- `docs/development/target-development.md` passages that mention the principal or the Development environment;
- the `docs/operations/target-operations.md` `## Local Security Boundary` bullet about the fixed local principal in the Development environment;
- `docs/operations/target-operations.md`, where identity adds a `## Target Identity Credentials` section when it has key, credential, or recovery steps to document. This change does not pre-create that section.

Tracked window and carry-forward (no hard freeze):

The identity lane has a duty to update docs in the same slice as its code, so this plan does not freeze any file. It tracks the moving content and carries every intervening edit forward.

- **The shared branch** is `main` as advanced by the orchestrator. Lanes integrate there; any intermediate integration branch is fast-forwarded into `main` by the orchestrator and is not itself the reference.
- **The window** opens when Slice 4 work starts. It closes when the Slice 5 commit is present on the shared branch. The orchestrator tells the identity lane at both points.
- **Moving content** is every README and architecture section in the restructure map below. That includes the architecture target sections (Target Platform Shape and its subsections, and the target part of Development Topology), which Slice 5 restructures. These sections are tracked the same way as the README sections.
- **Where identity writes during the window.** It keeps editing `README.md`, `docs/architecture.md`, and `AGENTS.md` in their current locations, which meets its same-slice duty. Once a Slice 4 guide file exists on the shared branch, identity may also add its own `## Target Identity …` sections to `docs/development/target-development.md` or `docs/operations/target-operations.md`. It does not otherwise edit text that Slice 4 copied. No identity edit is held back by the orchestrator.
- **Source commits.** When Slice 4 copies a section into a guide, its evidence records the source commit and the section heading. Before the Slice 4 commit, the slice diffs each copied section from its recorded source commit to the current `HEAD` and recopies any change.
- **Carry-forward.** Task 5.1 diffs `README.md`, `docs/architecture.md`, and `AGENTS.md` from the earliest recorded source commit to `HEAD`, and carries every intervening edit into its new home, unchanged in substance. The diff is repeated after every rebase until Slice 5 commits.
- Whichever lane lands second rebases onto the other. Neither lane reverts the other. The rebasing lane re-applies any hunk aimed at a moved section in that section's new home, per the restructure map in Decision 7. Dropping such a hunk counts as reverting the other lane. `AGENTS.md` edits by this change are limited to the OpenSpec Governance and Documentation Expectations sections and the G12 pointer (Task 5.4).
- `AGENTS.md` "Documentation Expectations" keeps "update both `README.md` and `docs/architecture.md`" and adds "and the owning `docs/development/**` or `docs/operations/**` guide when commands or recovery steps change, and add any new guide, with a unique basename, to the `mix.exs` docs extras".

Once Slice 5 wires `check:docs` into CI, it also gates the identity lane. Its README, architecture, and guide edits must pass every current-doc rule, and the relative links, machine-local-path, and secret rules apply to its `openspec/changes/establish-dotnet-identity/**` artifacts. The orchestrator tells the identity lane this when Slice 5 lands.

### 11. ExDoc extras (**Open Decision OD-5**, owner allowed the edit 2026-11-13)

This change explicitly authorizes one legacy edit: the `docs/0` function in `mix.exs`. `extras` becomes an explicit list, not a wildcard. A wildcard would pull in the seven legacy Markdown files before Slice 6.

ExDoc derives each page id from the file's basename. It resolves Markdown links to `.md` files by basename alone, and when two entries share a basename the last one wins, without a warning. Custom `filename:` options do not prevent this, because they change the page id but not link resolution. Every listed file therefore has a unique basename (Decision 2), and no `filename:` options are used:

```elixir
extras: [
  "README.md",
  "AGENTS.md",
  "docs/architecture.md",
  "docs/development/phoenix-development.md",
  "docs/development/target-development.md",
  "docs/operations/phoenix-operations.md",
  "docs/operations/target-operations.md",
  "docs/decisions/decision-index.md",
  "docs/decisions/0001-scryfall-current-catalog-source.md",
  "docs/decisions/0002-rules-provenance-without-verbatim-text.md",
  "docs/decisions/0003-vue-frontend-for-target.md",
  "docs/decisions/0004-dotnet-feature-first-modular-monolith.md"
]
```

The root README keeps page id `readme`, so `main: "readme"` is unchanged. The checker's "Unique basenames and ExDoc extras" rule (Decision 8) keeps this list and the current-doc set in sync, so a new guide cannot be left out or collide.

ExDoc also warns about any link whose target is not in `extras`. Current docs deliberately link files that are not ExDoc pages: main specs and OpenSpec change or archive paths, the target OpenAPI JSON, Compose files, scripts, and other repository files. Those warnings are expected and cannot be removed without dropping the authority-map links.

The raw `mix docs` output can't be the gate, because it also carries compile warnings this change can't fix. Some come from dependencies, and one comes from frozen Phoenix code: `src/lib/grimoire_web/user_auth.ex` reports an unused clause of `renew_session/3`. ExDoc also prints each reference warning once per output format, and each warning spans two lines. The gate is therefore defined precisely:

- **Procedure:** run `MIX_ENV=dev mix compile` first, so compile warnings are emitted and finished before documentation starts. Then run `MIX_ENV=dev mix docs` and capture its output.
- **Counted warnings:** only ExDoc `documentation references …` warnings printed after the `Generating docs...` line. Each warning is one record made of its message line and its source-location line. Records are de-duplicated by message plus source file, which collapses the per-format repeats. Compile warnings, and any other warning before `Generating docs...`, are outside the gate.
- **Baseline:** record the counted set at the Slice 5 starting commit, before any Slice 5 edit (Task 5.1), using exactly this definition. If edits have already begun, capture it in a temporary worktree at that commit. The evidence names the commit. The existing missing-roadmap reference is in it.
- **Exception list:** a counted post-change record is accepted only when its target falls into one of these categories:
  1. any path under `openspec/`;
  2. a repository file that is not Markdown, such as `.json`, `.yml`, `.mjs`, `.ex`, or `.exs`;
  3. a repository directory link.
- **Pass condition:** every other counted post-change record is a failure, and the missing-roadmap record must be gone. The evidence records the baseline set, the post-change set, and each accepted record's category.
- **Link targeting:** because wrong targets do not warn, the evidence also inspects the generated HTML. Links to `README.md` from `docs/architecture.md` must point to `readme.html`. Links to each guide must point to that guide's page (`phoenix-development.html`, `target-development.html`, `phoenix-operations.html`, `target-operations.html`). Links to the decision index must point to `decision-index.html`.

No other Phoenix file changes.

### 12. Host-local vestigial data (**Open Decision OD-6**, owner decided 2026-11-13: prune after proof and approval)

Gate-0 left three host-local items for this change to disposition. The owner decided they may be pruned, because the data can be downloaded again on demand or has no consumer. Pruning happens only after per-item proof and an explicit owner yes (Tasks 7.1 and 7.2). The items are:

- **Scryfall bulk cache** (roughly 4 GB): the directory named by `GRIMOIRE_CATALOG_CACHE_DIR`. It defaults to `.cache/grimoire/catalog` under the user's home directory (`src/config/runtime.exs`), and `docker-compose.yml` bind-mounts it at `/catalog-cache`.
- **Retired recognition artifacts** (about 13 GB, ignored by Git): leftovers of the recognition work retired in commit `8f4e243`.
- **Orphan recognition Docker volume**: one empty volume that no Compose file declares.

Why the cache can be regenerated. In `src/lib/grimoire/catalog/scryfall.ex`, `Grimoire.Catalog.Scryfall.fetch_bulk_dataset!/1` reads Scryfall's bulk-data metadata and `ensure_bulk_file!/1` downloads the named bulk file into the cache when it is missing. `mix catalog.sync` (the snapshot refresh job), `mix catalog.seed.refresh mtg`, and the `@daily` pricing refresh (`run_pricing_refresh/4` in `src/lib/grimoire/catalog.ex`, scheduled in `src/config/config.exs`) reach that path. The next daily pricing run therefore downloads one current bulk file again, so part of the freed space is temporary. `mix catalog.bootstrap` loads the committed seed instead (spec `catalog-management` "Reproducible Local Catalog Seed"), and database recovery uses PostgreSQL dumps, so neither needs the cache. The seed manifest's `source_download_uri` records which snapshot built the seed; it is provenance, not an input.

The trade-off, stated in the evidence: only Scryfall's current bulk file can be downloaded again. The past daily snapshots in the cache cannot (umbrella Gate-0), so pruning loses them for good. The owner accepted that loss.

Rules for the pruning step:

- **Proof first.** Each item needs repository evidence of regenerability, or of having no consumer, before it may be deleted. An item that can't be proven is kept and reported to the owner.
- **Approval gate.** The plan does not authorize deletion by itself. The orchestrator shows the owner the exact paths, the volume name, and the sizes, and gets an explicit yes for that list.
- **Exact targets only.** Deletion is limited to these three items. No `docker system prune`, `docker volume prune`, or wildcard deletes. The volume is removed with `docker volume rm` and its exact name, only after confirming no container uses it. Docker Desktop is never stopped, restarted, or quit.
- **No local paths in Git.** Evidence names items by repository-relative path, configuration variable, or Docker name, never by a machine-local absolute path.

Current docs stay neutral. `docs/development/phoenix-development.md` says the cache is not authoritative, is refilled on demand from Scryfall's current bulk file, and is not needed for bootstrap or recovery. Current docs do not mention the recognition artifacts or the volume.

### 13. Write scope, ownership, and sequencing

| Lane | Files | Boundary |
| --- | --- | --- |
| Orchestrator / OpenSpec | `openspec/changes/curate-current-state-documentation/**`; Task 3.5/3.6 checkboxes and one coordination clause on Task 8.4 in `openspec/changes/modernize-grimoire-platform/tasks.md` | Owns task state, evidence tables, staging, every commit, and the approval-gated host-local deletion (Task 7.2) |
| Checker | `scripts/check_docs.mjs`, `scripts/check_docs.test.mjs`, `package.json` (scripts block only), the one-word `export` in `scripts/check_openspec_governance.mjs`, `.github/workflows/ci.yml` (`openspec-governance` job only, in Slice 5) | No other governance-checker or governance-test edits |
| Decision records | `docs/decisions/**` | Rationale only |
| Guides | `docs/development/**`, `docs/operations/**` | Facts verified per Decision 6 |
| Entry docs | `README.md`, `docs/architecture.md`, `AGENTS.md` (OpenSpec Governance and Documentation Expectations sections, the interim legacy sentence, and the G12 pointer), `mix.exs` (`docs/0` only), and `docs/development/**` and `docs/operations/**` for Task 5.1 carry-forward edits only | Links into the decision-record and guide files. Never edits inside identity-owned `## Target Identity …` sections. |
| Retirement | The eight legacy files and the manifest (deletions only), plus the final form of the `AGENTS.md` legacy sentence | Runs alone, after everything above is committed |

Sequencing: Slice 2 (checker) commits first, because Slices 3 and 4 gate on `check:docs --paths`. Slices 3 and 4 have disjoint files and run in parallel after Slice 2. Slice 5 follows both, Slice 6 follows Slice 5, and Slice 7 is last. Host-local pruning (Tasks 7.1 and 7.2) runs in Slice 7 before the integrated evidence and changes no tracked file other than this change's evidence. Contributors do not update checkboxes or commit.

Umbrella Task 8.4 coordination: archiving the umbrella will break the README's link to `openspec/changes/modernize-grimoire-platform/` under the link rule. In the Task 1.4 commit, the orchestrator adds this clause to umbrella Task 8.4: "and update current docs that link this change in the same commit". It is a coordination note, not a scope change.

## Open Decisions

Each item had a recommended default. The Repository Owner decided all six on 2026-11-13: OD-1 to OD-5 take the default, and OD-6 changed from retain to prune after proof and approval. The artifacts reflect those decisions.

| ID | Question | Recommended default | Reason | Owner Decision (2026-11-13) |
| --- | --- | --- | --- | --- |
| OD-1 | Which decision records to create first (Decision 4) | Four: 0001 catalog source, 0002 rules provenance, 0003 Vue (not current), 0004 .NET monolith (not current) | The umbrella requires 0001-0003 explicitly. 0004 keeps the costly backend rationale available after the umbrella archives with `--skip-specs`, and replaces `AGENTS.md`'s pointer to umbrella row G12. The direct-cutover strategy gets no record because it stops mattering at cutover and `AGENTS.md` plus the umbrella already govern it. | Accepted the default. |
| OD-2 | How much history current docs keep (Decision 5) | None beyond the authority-map pointer to Git and the OpenSpec archive; dated facts only when the date is part of the fact | The umbrella requires relevance-based history and forbids `docs/archive`. Dated counts are already the most visible staleness in the README. | Accepted the default. |
| OD-3 | How "staleness" is checked (Decision 8) | Mechanical: missing paths, anchors, commands, and archived-change links fail; no review-date stamps | Deterministic and offline, fails exactly when a referenced thing changes, and adds no maintenance chores. | Accepted the default. |
| OD-4 | Secret-scan tooling and scope (Decision 8) | In-repo pattern scanner with the exact grammar in Decision 8, over docs and `openspec/**`, allowing only the local default `postgres` | No downloaded binary or new dependency. The baseline is clean apart from that one documented value. | Accepted the default. |
| OD-5 | Whether to touch `mix.exs` for ExDoc extras (Decision 11) | Yes: one explicitly authorized explicit-list `extras` edit. Every listed file has a unique basename, there are no `filename:` overrides, the warning gate uses the recorded exception categories, and the generated link targets are verified. | Otherwise `mix docs` warns on every new guide link, and because ExDoc resolves links by basename, duplicate basenames would silently misroute them. The edit has no runtime effect. | Allowed: the `mix.exs` extras edit is authorized. |
| OD-6 | Disposition of host-local caches and artifacts (Decision 12) | Record them as retained and non-authoritative. Pruning the cache is an owner decision that loses possibly irreplaceable snapshots. This change deletes nothing outside Git. | Deleting host data cannot be undone, is outside the repository's validation surface, and needs the owner's hand. | Changed: prune the three items after per-item regenerability proof (Task 7.1) and an explicit owner yes on the exact list (Task 7.2). Unprovable items are kept. The owner accepts losing past Scryfall snapshots (Decision 12). |

Settled by the umbrella or governance, so not open:

- Decision records live in `docs/decisions/`, not `docs/adr/` (umbrella Decision 11).
- `docs/catalog-source-roadmap.md` does not survive. The umbrella says to delete it after sync and decision record, and zero-exception governance forbids its path.
- There is no `docs/archive` (umbrella Decision 11).
- The development and operations homes are `docs/development/**` and `docs/operations/**` (umbrella Decision 11).

## Risks / Trade-offs

- **A dropped fact turns out to matter** → Every section has a disposition row, synced specs already hold the behavior, and Git keeps the full corpus. Restoring a fact means writing it into its current home, never resurrecting a legacy file.
- **Summaries plus links feel thinner than today's prose** → Readers get one trustworthy source instead of two that disagree. The architecture doc keeps boundaries, routes, and data ownership, which specs do not describe.
- **The identity lane edits the same files at the same time** → Unique reserved headings, a listed set of shared spots, a tracked window with source-commit carry-forward, a rebase-second rule, no reverting, and the orchestrator alone commits (Decision 10).
- **The checker produces false positives** → An exact secret grammar, placeholder and name/arity rules, listed built-ins, and tests for each rule. A rule that cannot be made precise is narrowed in review instead of bypassed with an exception list.
- **Archived-change links make the umbrella closeout fail `check:docs`** → Intended. The Task 8.4 coordination clause makes the umbrella archive commit update the README link (Decision 13).
- **Secret-pattern scanning misses novel formats** → The scope is documentation and OpenSpec only. Code review and target redaction tests still cover source.
- **Zero-exception mode blocks a later legitimate file under `docs/planning`** → Intended permanent behavior under the governance spec.
- **Pruning deletes something that is still needed** → Per-item repository proof first, keep anything unproven, exact targets only, the volume removed by exact name after an in-use check, and an explicit owner yes on the exact list. Two losses are permanent and accepted: past Scryfall daily snapshots, which can't be downloaded again, and the recognition artifacts, which have no consumer and can't be regenerated (Decision 12). The approval request states for each item whether it is regenerable or lost for good.

## Migration Plan

1. Plan approval: strict validation, independent plan review to no material feedback, owner answers to the Open Decisions, umbrella Task 3.5 checked with the Task 8.4 coordination clause, and the apply-ready change committed.
2. Checker: the script, tests, package scripts, and the one-word governance export. `check:docs` is not in CI yet.
3. Decision records and guides, in parallel lanes after Slice 2, each gated by `check:docs --paths`, reviewed, and committed separately.
4. Entry docs: README, architecture, AGENTS, and `mix.exs` extras, with the identity tracked window and source-commit carry-forward. `check:docs` passes on the whole tree, and its CI steps land in this slice.
5. Isolated retirement commit: the corpus and manifest are deleted and the final `AGENTS.md` sentence lands. Governance now runs in zero-exception mode.
6. Host-local pruning: per-item regenerability proof, then deletion of only the owner-approved items (Decision 12).
7. Integrated evidence, implementation review, normal archive with sync of `current-state-documentation`, and umbrella Task 3.6.

Rollback before archive is `git revert` of the slice commits in reverse order. Reverting the retirement commit restores the corpus and manifest byte-for-byte, and the checker returns to manifest mode. No database or image changes. Host-local pruning cannot be rolled back: the cache refills on demand with Scryfall's current bulk file only, and the recognition artifacts and volume have no consumer. That is why pruning needs the owner's explicit yes.

## Validation Plan

Every slice runs `pnpm exec openspec validate curate-current-state-documentation --strict` and `pnpm run check:openspec`, plus the slice-specific checks below.

- **Checker slice:**
  - `pnpm run test:docs`
  - `pnpm run test:openspec-governance`, unchanged after the export
  - `pnpm run check:docs` on the current tree, with its violations recorded as the curation worklist
- **Decision-record slice:** `pnpm run check:docs --paths docs/decisions/` reports nothing.
- **Guides slice:**
  - `pnpm run check:docs --paths docs/development/ docs/operations/` reports nothing
  - the Fact Verification Evidence rows are complete
  - `git diff --check`
- **Entry-docs slice:**
  - `pnpm run check:docs` passes on the whole tree
  - `pnpm install --frozen-lockfile --ignore-scripts` leaves the lockfile unchanged
  - `MIX_ENV=dev mix docs` meets the Decision 11 warning and page criteria
  - `mix precommit`
- **Retirement slice:**
  - `pnpm run test:openspec-governance`
  - `pnpm run check:openspec`, now in zero-exception mode
  - `pnpm run check:docs`
  - The inbound-reference scan returns no matches: `git grep -n -I -E` for the eight canonical paths, `docs/planning`, and `legacy-planning-manifest`, excluding `openspec/changes/archive/**`, `openspec/specs/openspec-change-governance/spec.md`, `scripts/check_openspec_governance*.mjs`, `scripts/check_docs*.mjs`, `openspec/changes/modernize-grimoire-platform/**`, and this change.
  - The runtime-reference scan returns no matches: the same grep over `src/`, `tests/`, `e2e/`, `scripts/target/`, `Dockerfile*`, `*compose*.yml`, `.github/`, and `mix.exs`.
  - The on-disk `docs/planning` directory is absent.
  - `mix precommit`
- **Host-local pruning:**
  - Host-Local Pruning Evidence has a proof row per item, with sizes, and names no machine-local absolute path
  - the owner's explicit yes on the exact list is recorded before any deletion
  - read-back after deletion: each approved path is absent and the volume is absent from `docker volume ls`; any unproven or unapproved item is still present
- **Integrated:**
  - all of the above on the final tree
  - strict validation of every active change and main spec
  - the hygiene scans
  - The first GitHub Actions run after the owner pushes, covering every Phoenix and target job, is recorded as the final runtime-regression evidence. This change does not push.

## Plan Review Evidence

| Lane | Material feedback incorporated | Disposition |
| --- | --- | --- |
| Independent plan review, round 1 (OpenSpec semantics, umbrella fidelity, checker design, identity coordination) | No P1 findings; six P2 and eleven P3 findings, all incorporated. P2s: inbound scan now excludes `scripts/check_docs*.mjs`; ExDoc extras are an explicit list with unique filenames; exact secret grammar with URL credentials and `${VAR:-default}` handling; disposition rows added for the playtester and deck-import Summaries, the playtester Public/Interface Changes, commander M4.S0, rules Plan Tree M0/M1/M10/M11 and Summary, and every full-catalog Decision Log entry; pinned unique architecture and README headings, listed shared identity spots, freeze-and-carry-forward window, and `check:docs` gating note; the Scryfall cache is no longer called safe to prune. P3s: `--paths` gating and corrected sequencing; corrected `.artifacts` rationale; Task 8.4 coordination clause, decision records linking only specs and archives, and the G12 pointer; security/API folding stated; governance export authorized; path rule uses the Git list, `file://`, and name/arity skips; runtime-built token fixtures; spec and design aligned on anchors and baseline reuse; interim wording names the change; on-disk `docs/planning` leftover check; implementation-review evidence sections named; Task 6.2 stages instead of committing; seed manifest named; built-ins listed. | Fixed. Rereview confirmed all 17 fixes. |
| Independent plan review, round 2 (rereview of round-1 fixes) | Three new P2s and six P3s, all incorporated. P2s: ExDoc resolves links by basename with last-wins, so guides and the decision index now have unique basenames (`*-development.md`, `*-operations.md`, `decision-index.md`), `filename:` overrides are removed, a checker rule keeps basenames and `extras` in sync, and the `mix docs` gate uses a recorded exception list plus generated-HTML link-target checks; the secret key grammar now splits on `_ - . :` and case and acronym boundaries; the hard freeze is replaced by a tracked window that opens when Slice 4 starts, with per-section source commits and a diff after every rebase. P3s: identity writes in place during the window (plus its own sections in existing target guides); architecture target sections are tracked too; the JWT pattern is anchored on `eyJ` header and payload with minimum lengths; archive links are allowed in decision records; target `*_local_only` defaults are referenced, not quoted; the Non-Goals line says no behavior change to `check:openspec`. | Fixed. Round-3 rereview confirmed all round-2 fixes. |
| Independent plan review, round 3 (rereview of round-2 fixes) | One P2 and eight P3s, plus two nits, all incorporated. P2: the `mix docs` gate runs `MIX_ENV=dev mix compile` first and counts only ExDoc `documentation references …` warnings after `Generating docs...`. Those warnings are treated as two-line records and de-duplicated by message plus source file, and the baseline and post-change sets use the same definition, so dependency warnings and the frozen Phoenix `renew_session/3` warning fall outside the gate. P3s: links from C to an outside `.md` file whose basename matches a file in C now fail; link extraction skips fenced code and inline code; stale task references are corrected (2.3, and 5.4 for the G12 pointer); the proposal now says the manifest reference leaves `AGENTS.md` in Slice 5 and the retirement commit only finalizes the sentence; the ExDoc duplicate behavior is corrected to warn-and-overwrite; the spec's secret clause gains the six-character minimum; the Entry docs lane may edit the guides for carry-forward only, never inside identity-owned sections; the shared branch is `main` as advanced by the orchestrator, the window closes when the Slice 5 commit is present there, and a rebasing lane re-applies hunks aimed at moved sections in their new home. Nits: the proposal lists the unique-heading and basename/extras checks, and the decision-record link rule is narrowed to an allow-list. | Fixed. |
| Independent plan review, round 4 (rereview of round-3 fixes) | No material findings. Four nits: N1 adds the six-character, non-default clause to the camelCase/sectioned-key secret scenario; N2 aligns Task 3.1's link rule with the Decision 8 allow-list (decision index and external `https:` allowed); N3 explicitly allows in-file `#anchor` links in decision records, with Task 2.3 cases; N4 captures the `mix docs` baseline at the Slice 5 starting commit in Task 5.1 instead of before the Task 5.5 edit. | No material findings; nits N1–N4 folded. Plan review closed. |
| Owner decisions (2026-11-13) | OD-1 to OD-5 take the default, with OD-5 allowing the `mix.exs` extras edit. OD-6 changed from retain to prune: Decision 12 rewritten; the OD table, Non-Goals, risks, migration, rollback, and validation updated; Tasks 7.1-7.2 added; the guide wording made neutral; and a spec scenario added for cache wording. | Fixed. Round-5 rereview found no material problems. |
| Independent plan review, round 5 (rereview of the OD-6 revision) | No material findings. Five nits: N1 widens the Task 7.2 in-use check (no running Phoenix process, native or container; no catalog or pricing refresh job executing; no `*.part` file) and tells the owner the daily pricing run re-downloads one current bulk file; N2 names both permanent losses (past Scryfall snapshots and the recognition artifacts) in Risks and in the approval request per item; N3 adds `src/lib` and `src/config` to the Task 7.1 search, lists every cache location, and cites the `@daily` pricing refresh as a second consumer; N4 aligns the spec requirement with the scenario wording; N5 adds the approval-gated deletion to the Orchestrator row in Decision 13. | No material findings; nits N1–N5 folded. Plan review closed. |

### Slice 1 Plan Approval Evidence

| Task | Evidence |
| --- | --- |
| 1.1 | `pnpm exec openspec validate curate-current-state-documentation --strict` reported "Change 'curate-current-state-documentation' is valid". `pnpm exec openspec validate --specs --strict --no-interactive` reported 12 passed, 0 failed. `pnpm run check:openspec` passed. OpenSpec CLI 1.4.1. The archive mode is normal sync (Decision 13 and Task 7.6). No `openspec-change-governance` delta is needed (Decision 9). Each owner decision is marked where the design cites it: OD-1 in Decision 4, OD-2 in Decision 5, OD-3 and OD-4 in Decision 8, OD-5 in Decision 11, OD-6 in Decision 12, and all six in the Open Decisions table. |
| 1.2 | Five independent plan-review rounds are recorded in the table above. Round 1 covered both lanes: (a) OpenSpec semantics and umbrella fidelity, and (b) checker rule precision, documentation authority, and identity coordination. Rounds 2 to 5 reran review over each set of fixes. Rounds 4 and 5 closed with no material findings. |
| 1.3 | The Repository Owner decided OD-1 to OD-6 on 2026-11-13 (Open Decisions table). OD-6 changed from the default. Decision 12, Tasks 7.1-7.2, the proposal, and the spec were revised, and the round-5 rereview of that revision found no material findings. |
| 1.4 | Umbrella Task 3.5 landed checked in commit `b9447c3` with the approved plan. The Decision 13 coordination clause on umbrella Task 8.4 (the only umbrella edit in this step) and the Slice 1 closeout ticks for Tasks 1.1-1.3 land with the Slice 2 commit. The orchestrator ticks Task 1.4 in that commit. |

## Curation Worklist

Recorded by Task 2.5: `pnpm run check:docs` on the Slice 2 working tree (base commit `b9447c3`, plus the Slice 2 checker, tests, package scripts, and governance export). The run failed with 4 violations, as expected before curation. By rule: retired-corpus 4; links 0; headings 0; basenames 0; paths 0; commands 0; decision-records 0; machine-local-paths 0; secrets 0.

| Diagnostic | Owning task |
| --- | --- |
| `AGENTS.md:18` retired-corpus: names the legacy manifest path | Task 5.4 (interim wording from Decision 9) |
| `docs/architecture.md:322` retired-corpus: milestone token in "post-M002" | Task 5.3 (Deferred Work list removed) |
| `docs/architecture.md:364` retired-corpus: links the catalog roadmap | Task 5.3 (roadmap link removed) |
| `README.md:305` retired-corpus: links the catalog roadmap | Task 5.2 (replaced by decision record 0001) |

A first run also flagged this design's own URL-credential example, which used a literal password word. The example now uses the `<password>` placeholder, so it describes the grammar without tripping it. The backtick that closes an inline code span is no longer read as part of an unquoted value, so `Password=postgres` in code spans matches the allowed local default.

## Fact Verification Evidence

Filled in by Slices 3-5 (Decision 6). Columns: target doc and section, retained fact or fact group, verifying source.

### Fact Verification Evidence: Decision Records

Slice 3 (Task 3.4). "Roadmap" and "rules plan Source Policy" are the legacy files named in Decision 7, read at commit `2666483` before retirement. Dates taken from Git are commit dates.

| Target doc and section | Retained fact or fact group | Verifying source |
| --- | --- | --- |
| `0001` metadata | Date 2026-03-31, labelled as first recorded in the repository with no recorded acceptance date | Git: the roadmap's only commit, `815f5de` (2026-03-31). The roadmap carries no acceptance date. The index defines this fallback. |
| `0001` metadata, Consequences | Requirement names "Scryfall-Current Normalized Source Boundary" and "Provider Provenance And Image-Independent Product Readiness", and their anchors | `openspec/specs/catalog-management/spec.md` headings; anchors resolved by `check:docs` |
| `0001` Context | Personal project; card, print, set, price, and image data needs; still validating market fit; avoid lock-in without paying the migration cost early; Scryfall practical now; MTGJSON the leading paid-product candidate; Gatherer legally risky and permission-gated | `AGENTS.md` line 3 ("personal trading-card collection manager"); spec "Scryfall-Current Normalized Source Boundary" (normalized names, set and release data, prices) and "Provider Provenance And Image-Independent Product Readiness" (image URIs); roadmap introduction and "Why this roadmap" |
| `0001` Decision | Scryfall the only active MTG metadata and image source for bootstrap, sync, and browsing; no Gatherer ingestion; normalized fields over raw payload; no Scryfall-specific concepts in core logic without need | Roadmap "Current stance" and Phase 1; spec "Scryfall-Current Normalized Source Boundary" (sole active source) |
| `0001` Decision | Source-agnostic browser and API behavior; Scryfall commands preserved during a transition; missing images supported; valuation and analytics without images | Roadmap "Implementation principles" |
| `0001` Consequences | One Oracle concept per `oracle_id`, one print per card identifier, one set per normalized set code; normalized consumer fields | Spec "Scryfall-Current Normalized Source Boundary" |
| `0001` Consequences | Stored game, provider, external identifiers, provider URI, and raw payload; images optional; readiness, search, and detail independent of images | Spec "Provider Provenance And Image-Independent Product Readiness" |
| `0001` Consequences | Metadata, valuation, and imagery provider-role split is a direction and not implemented; no multi-provider, MTGJSON, or Gatherer ingestion | Roadmap Phase 2 (direction); both catalog specs' "MUST NOT be represented as" clauses (not implemented) |
| `0001` and `0002` Consequences | Each record is Current because Phoenix implements it and the synced, stack-neutral specs that encode it also bind the target | Decision 4 ("Records 0001 and 0002 are 'Current' because Phoenix implements them and the synced specs that bind the target encode them"); umbrella Goal at line 35 ("verified stack-neutral current capabilities") |
| `0001` Reassessment Trigger | The three triggers; MTGJSON or another commercially acceptable metadata source; valuation as a separate provider concern; separate image strategy with images supplemental; Gatherer only with written permission and licensing, otherwise a research idea | Roadmap Phases 3, 4, and 5 |
| `0002` metadata | Date 2026-06-01 | Rules plan line 15: "Approval to implement was granted in chat on 2026-06-01". |
| `0002` metadata, Consequences | Requirement name "Versioned Rules And Banlist Provenance Without Verbatim Redistribution" and its anchor | `openspec/specs/mtg-rules-capabilities/spec.md` heading; anchor resolved by `check:docs` |
| `0002` Context | Wizards of the Coast publishes the rules and banlists, along with a Fan Content Policy; legal and commercial questions around full text | Rules plan Source Policy (supporting-source list and legal-review bullet) |
| `0002` Decision | Official URL or local ignored file; persist provenance, digests, structural IDs and headings, and parser status, and may persist conformance coverage (coverage is diagnostic: `openspec/specs/mtg-rules-capabilities/spec.md`, "Coverage output SHALL be diagnostic only"), not verbatim text; never commit or publicly display full text; synthetic test fixtures with the two named exceptions; legal and commercial review before durable shared storage of full text | Rules plan Source Policy bullets. "Stubbed HTTP response" restates the plan's Bypass-backed URL response. The dated 2026-04-17 source URL is dropped as history (Decision 4). |
| `0002` Consequences | Rules provenance fields (version, effective date, source kind and location, SHA-256 digest of received source, parser version, completion state, structural counts, ordered hierarchy with per-entry digests); entries keep structure, not bodies; banlist provenance fields and per-entry outcomes | Spec "Versioned Rules And Banlist Provenance Without Verbatim Redistribution" |
| `0003` metadata | Date 2026-07-21 (owner acceptance and code-spike waiver) | Umbrella Decision 4 ("On 2026-07-21 the Repository Owner waived…") and register row G4 (closed 2026-07-21) |
| `0003` metadata, Consequences | Requirement name "Vue 3 Strict-TypeScript Application", its anchor, and the bootstrap archive link | `openspec/specs/vue-frontend-application/spec.md` heading; `openspec/changes/archive/2026-11-13-bootstrap-dotnet-platform/design.md`; links resolved by `check:docs` |
| `0003` Context | 13,375 LiveView lines at the time; backend and typed APIs own hard state; one maintainer | Umbrella Decision 4 table (Vue row, React row "for one maintainer") and common rationale |
| `0003` Decision | Three spikes with identical criteria; candidate stacks; advocate scores 43/50, 42/50, 42/50; per-candidate conclusions | Umbrella Decision 4 table ("Advocate score" column) |
| `0003` Decision | Neutral current-product, delivery, and .NET-architecture voters ranked Vue, React, Angular (3-0); shared reasoning; React fallback; Angular for a larger team | Umbrella Decision 4 paragraph after the table |
| `0003` Decision | The six validation criteria, including the 250 KiB and 150 KiB gzip budgets | Umbrella Decision 4 criteria list |
| `0003` Decision | Keep verdict 2026-11-13; every criterion passed; 43,272 B initial and 11,737 B catalog JavaScript | Umbrella Decision 4 "Keep verdict (2026-11-13)" and register row G4; bootstrap archive design, Integrated Evidence |
| `0003` Consequences | SFCs, Composition API, Vite, Router, and TanStack Query | Spec "Vue 3 Strict-TypeScript Application"; umbrella Decision 4 last paragraph |
| `0003` Consequences | Generated browser types used only through an app-owned adapter, and the requirement anchor | Spec "Generated Browser API Boundary"; anchor resolved by `check:docs` |
| `0003` Consequences | App-owned CSS tokens chosen by the bootstrap; Pinia, form libraries, Tailwind, and headless libraries only on demonstrated need; server and domain validation authoritative | Umbrella Decision 4 last paragraph ("The bootstrap uses … app-owned CSS tokens") |
| `0003` Becomes Current When | Vue is not the current runtime until `cut-over-and-retire-phoenix`; Phoenix LiveView is the current browser UI | Umbrella Decision 4 keep verdict ("Vue remains the target, not the current runtime, until `cut-over-and-retire-phoenix`"); `AGENTS.md` Architecture Rules |
| `0004` metadata | Date 2026-07-20 | Umbrella proposal: owner approval to execute the program's task graph, which includes Decision 3, recorded on 2026-07-20; register row G1 approved 2026-07-20 |
| `0004` metadata, Consequences | Requirement name "Feature-First .NET Modular Monolith", its anchor, and the toolchain-amendment anchor | `openspec/specs/modern-dotnet-platform/spec.md` heading; bootstrap archive design heading "Toolchain Amendment (2026-11-13)"; anchors resolved by `check:docs` |
| `0004` Context | One maintainer; local-only; a right-sized target; no layered ceremony or independently deployed services | Umbrella design line 18 (local-only hobby project), line 36 (Goal: "right-sized .NET 11 and Vue 3 target"), line 50 (Non-Goal: no microservices without later evidence), and line 412 (single-maintainer risk); umbrella Decision 3 (feature-local code over textbook four-layer Clean Architecture, which sources "layered abstractions" and "easy to find and change"; lightweight architecture tests against another feature's internals, which source "keep features from tangling"); spec "Feature-First .NET Modular Monolith" ("SHALL NOT add … independently deployed service") |
| `0004` Decision | Stack (.NET 11, ASP.NET Core 11, EF Core with Npgsql, PostgreSQL 16); feature-local endpoints, services, validators, EF configurations, and tests over Clean Architecture, mediator by default, generic repositories, or a project per feature; architecture tests; contracts or read projections; adapters-only infrastructure; pure game-rules library | Umbrella Decision 3 |
| `0004` Decision | No object mapper | Spec "Feature-First .NET Modular Monolith" ("SHALL NOT add a mediator, generic repository, object mapper"); `AGENTS.md` Target Stack Rules |
| `0004` Decision | One build and image; web, worker, and one-shot migration roles in local Compose; only the migration role holds the DDL credential; future-ready, not deployed | Umbrella Decision 3 first paragraph |
| `0004` Decision | Move from .NET 10 LTS to .NET 11 on 2026-11-13; support through 2028-11-14, the same as .NET 10 LTS; Microsoft support policy link | Umbrella Decision 3 last paragraph; register row G12; bootstrap archive "Toolchain Amendment (2026-11-13)" |
| `0004` Decision, Consequences | EF Core and Npgsql stay on 10.x until a stable Npgsql EF Core 11 provider ships; the only 11 build was a release candidate pinned to an EF Core release candidate; no prerelease packages in persistence; EF Core 10 supported through 2028-11-14; the 11.x move is a separate bounded change; the next LTS move needs its own change | Bootstrap archive "Toolchain Amendment (2026-11-13)"; umbrella Decision 3 and register row G12; `AGENTS.md` Target Stack Rules |
| `0004` Becomes Current When | The target is not canonical until `cut-over-and-retire-phoenix`; Phoenix is the canonical runtime and data writer until then | `AGENTS.md` (Phoenix frozen reference, one final cutover); umbrella Decision 5 |

#### Task 3.5 Review Evidence

This change's Task 3.5 (independent review of the decision records) took two rounds.

- Round 1 found 2 P2s and 7 P3s. All nine were fixed: 0001's date is labelled as a fallback and the index defines it; 0004's Context was sourced and reworded; 0002's date, Fan Content Policy phrase, and coverage wording were corrected; the 0003 score column reads "Advocate score"; 0001 and 0002 say why they are Current; 0003 links the Generated Browser API Boundary requirement and credits CSS tokens to the bootstrap; the index allows extra sections and its column reads "Current State".
- Round 2 found no material findings. Three nits were folded in: the umbrella non-goal citation is line 50, the 0004 Context row also cites umbrella Decision 3, and Decision 4's `Date` template line matches the index fallback wording, with the 0002 Decision row citing the rules spec for diagnostic coverage.

### Fact Verification Evidence: Guides

Slice 4 rows (Tasks 4.1-4.5), checked against the tree at commit `2666483`. Abbreviations: TD is `docs/development/target-development.md`, TO is `docs/operations/target-operations.md`, PD is `docs/development/phoenix-development.md`, and PO is `docs/operations/phoenix-operations.md`. `Server/` stands for `src/backend/Grimoire.Server/`, and `stack.mjs` for `scripts/target/stack.mjs`.

| # | Doc and section | Retained fact or fact group | Verifying source |
| --- | --- | --- | --- |
| G1 | TD intro | One ASP.NET Core process on `localhost:4100` serves the Vue build, `/app-api/`, and `/health/*`; a clean start is ready with catalog `absent` | `Server/Program.cs` (health, feature, fallback, and SPA mapping order); `Server/Properties/launchSettings.json` `applicationUrl`; `compose.target.yml` port; `stack.mjs` `verify` readiness check |
| G2 | TD Prerequisites | Node 24.11 or later, pnpm 10.17.1, SDK 11.0.100 with latest-patch roll-forward, `dotnet tool restore` | `src/frontend/package.json` `engines`; root `package.json` `packageManager`; `global.json`; `.config/dotnet-tools.json` |
| G3 | TD Prerequisites | The Compose loop needs no SDK or Node on the host | `Dockerfile.target` (Node and SDK build stages, runtime image copies only output); `stack.mjs` `verify` "no node … or dotnet SDK in the image" check |
| G4 | TD Compose Loop | Three services, loopback ports `55433` and `4100`, one image from `Dockerfile.target` | `compose.target.yml` |
| G5 | TD Compose Loop table | Behavior of each `pnpm target:*` command, including `--no-build` | root `package.json` scripts; `stack.mjs` `start`, `stop`, `status`, `inspectLegacy`, `reset`, `verify`, `validate`, `parseArguments` |
| G6 | TD Stack Guards | Pinned project, file, and empty env file; `COMPOSE_*` stripped; repository `.env` not read | `stack.mjs` `composeBase`, `childEnvironment`; `scripts/target/compose.env` |
| G7 | TD Stack Guards | Resolved-config checks, no migration credential on `target-web`, password character rule | `stack.mjs` `checkComposeConfig`, `EXPECTED_CONNECTIONS`, `FORBIDDEN_CONNECTIONS`, `checkPasswordEnvironment` |
| G8 | TD Stack Guards | `reset` and `validate` refusals (`COMPOSE_*`, `DOCKER_HOST`, a Docker context or `DOCKER_CONTEXT` other than `default` or `desktop-linux`) and pre-delete volume checks | `stack.mjs` `guardDestructive`, `LOCAL_DOCKER_CONTEXTS` and `checkDockerEndpoint` (lines 196-210), `wipeTargetVolume`, `checkVolumeInspect`, `checkVolumeUsers`, `volumeIdentity` |
| G9 | TD Stack Guards | The Phoenix volume is never deleted or mounted; `start` records it and `verify` compares | `stack.mjs` `isDeniedVolumeName`, `recordPhoenixBaseline`, `verify` Phoenix-volume check |
| G10 | TD Overrides | Port, image, and three password variables; loopback ports | `compose.target.yml`; `stack.mjs` `PASSWORD_VARIABLES`, `targetImage` |
| G11 | TD Overrides | Roles are created only on an empty volume, so a password change needs reset | `scripts/target/postgres-init/10-target-roles.sh` header; `compose.target.yml` init mount |
| G12 | TD Overrides | Launch profiles hard-code the default port and passwords | `Server/Properties/launchSettings.json` |
| G13 | TD Native Loop | Raw `target-db` Compose command, `migrate` and `http` profiles, `pnpm frontend:dev` | `compose.target.yml`; `Server/Properties/launchSettings.json`; root `package.json` |
| G14 | TD Native Loop | `migrate` grants the web role its table privileges | `launchSettings.json` `Target__Platform__WebRole`; `Server/Infrastructure/Persistence/PlatformMigrationRunner.cs` |
| G15 | TD Native Loop | `http` serves `localhost:4100` in Development | `Server/Properties/launchSettings.json` |
| G16 | TD Native Loop | Vite on `127.0.0.1:5173` proxies `/app-api` and `/health` to `localhost:4100` | `src/frontend/package.json` `dev`; `src/frontend/vite.config.ts` |
| G17 | TD Native Loop | Source `wwwroot` holds only a placeholder | `Server/wwwroot/.gitkeep` is its only tracked file; `src/frontend/scripts/release.mjs` stages into the image or `.tmp`; `Dockerfile.target` |
| G18 | TD Native Loop | One verification row, tied to host, port, database, and username | `Server/Features/Catalog/Internal/Persistence/LegacyCatalogInspectionRunner.cs` (singleton row); `Server/Infrastructure/Persistence/LegacyCatalog/LegacyCatalogConnectionProvider.cs` `HashConnectionIdentity` |
| G19 | TD Native Loop | Every build checks OpenAPI drift | `Server/Grimoire.Server.csproj` `GrimoireCheckOpenApiDocument` |
| G20 | TD Connecting A Legacy Catalog | Read-only transactions, write refusal, inspection writes only the target database | `LegacyCatalogConnectionProvider.cs` `RequiredOptions`; `Server/Infrastructure/Persistence/ReadOnlyCommandInterceptor.cs`; `LegacyCatalogShapeProbe.cs` `VerifyReadOnlySessionAsync`; `LegacyCatalogInspectionRunner.cs` |
| G21 | TD Connecting A Legacy Catalog | Start only Phoenix `db`; `web` depends on `app-init`, which runs `mix ecto.setup` | `docker-compose.yml`; `mix.exs` `ecto.setup` alias |
| G22 | TD Connecting A Legacy Catalog | Variable name, `host.docker.internal` mapping, Phoenix default host, port, database, and user; `POSTGRES_*` overrides | `compose.target.yml` `ConnectionStrings__LegacyCatalog` and `extra_hosts`; `docker-compose.yml` `db` |
| G23 | TD Connecting A Legacy Catalog | Host, database, and username are required; caller `Options` are refused | `LegacyCatalogConnectionProvider.cs` |
| G24 | TD Connecting A Legacy Catalog | Inspection needs `target-db`, exits `0` or `2`, and logs the object class without rows or credentials | `stack.mjs` `inspectLegacy`; `Server/Program.cs` exit code; `Server/Infrastructure/Diagnostics/TargetDiagnosticEvents.cs` event `1301` fields |
| G25 | TD Connecting A Legacy Catalog | Native `ConnectionStrings__LegacyCatalog` and `-- inspect-legacy` | `Server/Infrastructure/Persistence/TargetRuntimeMode.cs` (first positional argument); `compose.target.yml` variable name |
| G26 | TD Connecting A Legacy Catalog | Unsetting the variable returns the state to `absent` | `compose.target.yml` empty default; `LegacyCatalogShapeProbe.cs` `legacy_catalog_not_configured` |
| G27 | TD Validation | Step order, refusal while containers exist, ignored variables | `stack.mjs` `validate` steps and `VALIDATE_STRIPPED_VARIABLES` |
| G28 | TD Validation | `frontend:check` contents and gzip budgets | `src/frontend/package.json` `check`; `src/frontend/scripts/check-bundle-budgets.mjs` |
| G29 | TD Validation | `frontend:e2e` is release mode with axe at 390 px and 1440 px on its own database container | `src/frontend/package.json` `e2e:release`; `src/frontend/playwright.config.ts`; `src/frontend/e2e/support/stack.ts`; axe use in `src/frontend/e2e/shell.e2e.ts` |
| G30 | TD Narrower Checks | The narrower scripts and solution exist | root `package.json`; `src/backend/Grimoire.slnx` |
| G31 | TD Contract Regeneration | Contract and schema paths and both regeneration commands | `Server/Grimoire.Server.csproj`; `src/frontend/scripts/contract.mjs`; `src/frontend/package.json` `contract:generate` |
| G32 | TO Health Endpoints | Liveness and readiness semantics, the three reason codes, the body fields | `Server/Http/TargetHealthEndpoints.cs`; `Server/Infrastructure/Persistence/PlatformPersistenceContracts.cs` |
| G33 | TO Health Endpoints | Catalog state never fails readiness; 2-second cap reports `incompatible` | `TargetHealthEndpoints.cs` `CatalogObservationTimeout` |
| G34 | TO Catalog States | Catalog endpoints answer `503` with `catalogState` until `available` | `Server/Features/Catalog/Internal/Bootstrap/CatalogBootstrapEndpoints.cs`; `CatalogProblems.cs` `CatalogStateMember` |
| G35 | TO Catalog States | State conditions, including verification matching | `Server/Features/Catalog/Internal/Persistence/CatalogStateProbe.cs`; `LegacyCatalogShapeProbe.cs` `InspectAsync`; `Server/Features/Catalog/Contracts/CatalogStateContracts.cs` |
| G36 | TO Inspection Outcomes | Record or clear, exit codes, no legacy writes | `LegacyCatalogInspectionRunner.cs`; `Server/Program.cs` |
| G37 | TO Inspection Outcomes | Object classes and reasons | `LegacyCatalogShapeProbe.cs` `InspectAsync`; `CatalogStateContracts.cs` `ProbeFailedReason` |
| G38 | TO Inspection Outcomes | `legacy_catalog_verification_required` with class `verification` | `CatalogStateProbe.cs` `VerificationRequired` |
| G39 | TO Diagnostics | JSON console logs, UTC timestamps, event IDs and names | `Server/Infrastructure/Diagnostics/TargetDiagnosticsExtensions.cs`; `TargetDiagnosticEvents.cs`; `TargetProcessFailureReporter.cs` |
| G40 | TO Diagnostics | Request event fields and outcome values | `TargetDiagnosticEvents.cs` templates; `TargetRequestCompletionMiddleware.cs` |
| G41 | TO Diagnostics | Event `1900` reasons | `TargetProcessFailureReporter.cs` |
| G42 | TO Diagnostics | Silenced categories and log redaction | `TargetDiagnosticsExtensions.cs` filters; spec `delivery-and-operability` "Structured Redacted Local Diagnostics"; `tests/Grimoire.Server.IntegrationTests/Diagnostics/RequestDiagnosticsTests.cs` |
| G43 | TO Diagnostics | Problem Details with `traceId`, fixed type and instance, redacted `500` | `Server/Http/ProblemDetailsExtensions.cs`, `ProblemTypes.cs`, `ProblemDetailsInstances.cs`, `RedactedExceptionHandler.cs`, `TargetOpenApi.cs`; spec `modern-dotnet-platform` "Target-Owned OpenAPI and Failure Contract" |
| G44 | TO Reset And Rollback | Only `reset` and `validate` delete the volume; `stop` keeps it | `stack.mjs` `stop` (no `--volumes`), `wipeTargetVolume` |
| G45 | TO Reset And Rollback | Phoenix volume untouched; no legacy writes; trace-removal names | `stack.mjs` `PHOENIX_VOLUME`, `DEFAULT_IMAGE`; `ReadOnlyCommandInterceptor.cs`; `compose.target.yml` volume name; spec "Local Reset and Recovery Boundaries" |
| G46 | TO Local Security Boundary | Loopback bindings for Compose, native backend, and Vite | `compose.target.yml`; `launchSettings.json`; `src/frontend/package.json` `dev` |
| G47 | TO Local Security Boundary | Local-only default passwords; `.env` not read | `compose.target.yml` header comment; `scripts/target/compose.env` |
| G48 | TO Local Security Boundary | Compose runs Development, where the fixed principal is enabled for anyone reaching port 4100 | `compose.target.yml` `ASPNETCORE_ENVIRONMENT`; `Server/appsettings.Development.json`; `Server/Http/BootstrapPrincipalAuthentication.cs`; `Server/Configuration/TargetOptionsValidator.cs` |
| G49 | TO Local Security Boundary | Read-only session is a default, not a permission | `LegacyCatalogConnectionProvider.cs`; `ReadOnlyCommandInterceptor.cs`; spec "Explicit Legacy and Platform Persistence Ownership" |
| G50 | PD intro | Phoenix source layout under `src/` | tracked tree; `AGENTS.md` Working Rules |
| G51 | PD Compose Loop | `.env.example` copy, `docker compose up --build`, port 4000, `/api/docs` | `.env.example`; `docker-compose.yml` `web`; `src/lib/grimoire_web/router.ex` |
| G52 | PD Compose Loop | Four default services, the `app-init` command, `web` dependency and health check, `db` image and `postgres-data` volume | `docker-compose.yml` |
| G53 | PD Compose Loop | `GRIMOIRE_DATABASE_URL` points at `db`; `POSTGRES_PORT` override | `docker-compose.yml`; `.env.example` |
| G54 | PD Compose Loop | `catalog` profile services | `docker-compose.yml` `catalog-bootstrap`, `catalog-sync` |
| G55 | PD Keycloak Sidecar | Default project, host port 8081, bootstrap admin variables | `docker-compose.yml` `oidc` |
| G56 | PD Keycloak Sidecar | Interop variables; issuer and client ID required; secret, label, and scope optional; `OIDC_PROVIDERS_JSON` merged; first-party provider excluded | `src/config/runtime.exs`; `.env.example` issuer |
| G57 | PD Native Loop | `mix setup` steps | `mix.exs` `setup` alias |
| G58 | PD Native Loop | Dev database defaults and `DATABASE_URL` override | `src/config/dev.exs`; `src/config/runtime.exs` |
| G59 | PD Native Loop | Native bind `127.0.0.1:4000` by default | `src/config/runtime.exs` `parse_ip`, `PORT` |
| G60 | PD Database Bootstrap And Seeded Defaults | `ecto.setup` and `ecto.reset` | `mix.exs` aliases |
| G61 | PD Database Bootstrap And Seeded Defaults | Seed audits signing credentials first; seven scopes; public PKCE client for `/api/docs`; no users | `src/priv/repo/seeds.exs`; `src/config/config.exs` `initial_oauth_scopes` |
| G62 | PD Catalog Commands | `catalog.bootstrap` no-op, reimport, and `--force` | `src/lib/mix/tasks/catalog.bootstrap.ex`; `src/lib/grimoire/catalog.ex` `bootstrap_mtg`, `bootstrap_current?` |
| G63 | PD Catalog Commands | `catalog.sync` enqueues, reports an existing job, `--force`, `--from-file`, `--sets-from-file` | `src/lib/mix/tasks/catalog.sync.ex`; `catalog.ex` `import_should_skip?` |
| G64 | PD Catalog Commands | `catalog.seed.refresh` rewrites four files, downloads unless `--from-file`, always fetches sets and symbology | `src/lib/mix/tasks/catalog.seed.refresh.ex`; `src/lib/grimoire/catalog/seed_builder.ex` |
| G65 | PD Catalog Commands | Committed sets and symbology seeds keep bootstrap and browsing local | `catalog.ex` `sets_seed_path` in `bootstrap_mtg`; `src/lib/grimoire/catalog/symbology.ex` `seed_path` |
| G66 | PD Seed Manifest | Manifest records source, selection, and counts; regenerated by `mix catalog.seed.refresh mtg` | `src/priv/catalog/mtg/default_cards_seed_manifest.json` keys; `seed_builder.ex` `write_seed_files!` |
| G67 | PD Download Cache | Consumers, `GRIMOIRE_CATALOG_CACHE_DIR`, default, shared Compose mount | `src/config/runtime.exs`; `docker-compose.yml`; `src/lib/grimoire/catalog/scryfall.ex` `ensure_bulk_file!`; `seed_builder.ex`; `catalog.ex` `run_pricing_refresh` |
| G68 | PD Download Cache | Not authoritative, refilled on demand from the current bulk file, not needed for bootstrap or recovery | `scryfall.ex` `fetch_bulk_dataset!`, `ensure_bulk_file!`; `catalog.ex` `bootstrap_mtg` uses the committed seed; design Decision 12 |
| G69 | PD Playtest Coverage Report | Two modes, required options, three opponent decks, `--json` | `src/lib/mix/tasks/grimoire.playtest.coverage.ex` |
| G70 | PD Quality Gates | `precommit` and `check` aliases run in the test environment | `mix.exs` `aliases`, `cli` |
| G71 | PD Quality Gates | `mix docs` and the image build | `mix.exs` `docs`; `Dockerfile` |
| G72 | PD Browser Tests | `pnpm test:e2e` flow, dependencies, base URL | root `package.json`; `docker-compose.yml` `e2e`; `Dockerfile.e2e` |
| G73 | PD Browser Tests | Local and headed scripts, default base URL | root `package.json`; `playwright.config.js` |
| G74 | PO Admin Bootstrap And Recovery | No seeded users; promotion needs an existing user | `src/priv/repo/seeds.exs`; `src/lib/mix/tasks/users.promote_admin.ex` |
| G75 | PO Admin Bootstrap And Recovery | Product Access is the normal path; tasks are compatibility and recovery | `src/lib/grimoire_web/live/admin_live/index.ex` Product Access events; task moduledocs |
| G76 | PO Admin Bootstrap And Recovery | `grant_analytics` sets the premium tier; both tasks fail on unknown email | `src/lib/grimoire/accounts.ex` `grant_user_analytics_access`; `src/lib/mix/tasks/users.grant_analytics.ex` |
| G77 | PO Catalog And Pricing Operations | Snapshot and pricing audit rows, linked to Oban jobs (seed-import skips write none; see G104) | `catalog.ex` import and pricing attrs with `oban_job_id`; spec `analytics-and-operations` "Auditable Catalog And Pricing Operations" |
| G78 | PO Scheduled Jobs | Cadences, queues, and workers; run while Phoenix runs | `src/config/config.exs` Oban config; spec "Persistent Work With Prunable Execution History" |
| G79 | PO Scheduled Jobs | Pricing updates prices without the catalog import | `catalog.ex` `refresh_mtg_pricing`; spec "Audit-Backed Catalog And Pricing Freshness" |
| G80 | PO Scheduled Jobs | Seven-day pruning; audit rows stay | `src/config/config.exs` `Oban.Plugins.Pruner`; spec "Persistent Work With Prunable Execution History" |
| G81 | PO Scheduled Jobs | Uniqueness partitions reuse incomplete work | `src/lib/grimoire/operations/workers/*.ex` `unique` options; spec "Persistent Work With Prunable Execution History" |
| G82 | PO Scheduled Jobs | Unchanged dataset records `skipped` | `catalog.ex` `import_should_skip?`, `pricing_refresh_should_skip?` |
| G83 | PO Scheduled Jobs | Pricing button disabled until prints exist | `admin_live/index.ex` `disabled` binding; `catalog.ex` `ensure_catalog_pricing_refresh_ready` |
| G84 | PO Operator Console | Routes, pipeline, `live_session :require_admin_user`, non-admin redirect with flash | `src/lib/grimoire_web/router.ex`; `src/lib/grimoire_web/user_auth.ex` `on_mount(:require_admin_user, …)` |
| G85 | PO Operator Console | Five sections and their controls | `admin_live/index.ex` section ids and `handle_event` names |
| G86 | PO Operator Console | Local import paths must exist on the server | `src/lib/grimoire/operations.ex` `normalize_local_path` |
| G87 | PO Operator Console | Seed tool imports the committed seed | `admin_live/index.ex` `enqueue_catalog_seed_refresh`; `catalog.ex` `import_mtg(:seed, …)` |
| G88 | PO Operator Console | Signals are never evaluated on page load | `admin_live/index.ex` Smart signals copy and `load_catalog_signal_state` |
| G89 | PO Operator Console | Retry and cancel states | `operations.ex` `@retryable_job_states`, `@cancellable_job_states`; `admin_live/index.ex` and `show.ex` controls |
| G90 | PO Operator Console | Job drill-down contents and signal links | `src/lib/grimoire_web/live/admin_live/show.ex`; spec "Internal-Admin Diagnostics And Recovery" |
| G91 | PO Command-Line And API Seams | `catalog.sync`; admin API scope and admin check; no pricing task or API | `src/lib/grimoire_web/controllers/admin/catalog_import_controller.ex` plugs; `router.ex`; `src/lib/mix/tasks/` listing |
| G92 | PO Collection Export | Options, default path, output lines, ignored `tmp/` | `src/lib/mix/tasks/collection.export.ex`; `src/lib/grimoire/collection/export.ex`; `.gitignore` |
| G93 | PO OIDC Signing-Key Audit And Rotation | RSA-3,072 and 65,537 generation, 2,048-bit minimum, JWKS public only, preserve or refuse | `src/lib/grimoire/oauth/signing_credentials.ex`; `signing_credential_audit.ex`; `src/priv/repo/seeds.exs`; spec `identity-and-access` "Strong Restart-Durable First-Party Signing Credentials" |
| G94 | PO Signing-Key Audit | Startup gate after the repository and before Oban, PubSub, and the endpoint | `src/lib/grimoire/application.ex` children order |
| G95 | PO Signing-Key Audit | Commands, `--format json`, what the audit starts | `src/lib/mix/tasks/grimoire.oidc.audit_signing_credentials.ex` moduledoc, `@requirements`, error codes, `parse_format` |
| G96 | PO Signing-Key Audit | An empty store passes | `signing_credential_audit.ex` pass rule; spec scenario "Provision a new documentation client" |
| G97 | PO One-Time Key Rotation | The five acknowledgement flags | `src/lib/mix/tasks/grimoire.oidc.rotate_signing_credentials.ex` `@required_acknowledgements` |
| G98 | PO One-Time Key Rotation | Approved inventory: one client, seven scopes, zero `oauth_tokens` | `src/lib/grimoire/oauth/signing_credential_rotation.ex` `@expected_scope_count`, inventory query, `:oauth_tokens_present` |
| G99 | PO One-Time Key Rotation | Session refusal, runtime and cache refusal, locks, one transaction | `signing_credential_rotation.ex` (`pg_stat_activity`, advisory lock, `LOCK TABLE`, `FOR UPDATE NOWAIT`, runtime guard) |
| G100 | PO One-Time Key Rotation and Rotation Recovery Boundary | Operator procedure (stop writers, backup, isolated restore proof, acknowledgement, successor backup, isolation-only restore) and no-overlap retirement | Procedure carried from the README per Decision 7; its gates match the acknowledgement flags in G97; no-overlap retirement in spec "Strong Restart-Durable First-Party Signing Credentials" |
| G101 | PO Local Security Boundary | Ports published on every interface; default credentials | `docker-compose.yml` `ports` and environment defaults; `.env.example` |
| G102 | PO Local Security Boundary | Compose bind `0.0.0.0`; native default `127.0.0.1` | `docker-compose.yml` `GRIMOIRE_HTTP_IP`; `src/config/runtime.exs` `parse_ip` |
| G103 | PO Local Security Boundary | Unauthenticated dev dashboard and mailbox routes | `router.ex` `dev_routes` scope; `src/config/dev.exs` `dev_routes: true`; `Dockerfile` `MIX_ENV=dev` |
| G104 | PO Catalog And Pricing Operations, Scheduled Jobs, Operator Console | Snapshot and pricing runs record audit rows, including `skipped`; all three `/admin` card-data tools queue the same persisted catalog-refresh job; the seed import is skipped with no audit row when the latest successful import is a full snapshot or matches the committed seed | `catalog.ex` `maybe_sync_snapshot` and `pricing_refresh_should_skip?` (skipped rows); `catalog.ex` `bootstrap_mtg` and `bootstrap_current?` (around lines 403-404 and 1729-1740, `{:ok, :noop}` with no insert); `operations.ex:675` `put_force_default` (seed jobs run without `--force`); `src/lib/grimoire/operations/workers/catalog_refresh_worker.ex` |
| G105 | TD Stack Guards | `grimoire_postgres-data` is the Compose name in a checkout directory named `grimoire` | `docker-compose.yml` declares `postgres-data` with no project `name:`; `stack.mjs` `PHOENIX_VOLUME` |
| G106 | PD Prerequisites | Docker with Compose for the Compose loop and browser tests | `docker-compose.yml`; root `package.json` `test:e2e` (`docker compose --profile e2e run`) |
| G107 | PD Prerequisites | Native loop needs Elixir `~> 1.15` and a local PostgreSQL server | `mix.exs` `elixir: "~> 1.15"`; `src/config/dev.exs` repo on `localhost` |
| G108 | PD Prerequisites | pnpm through corepack, `pnpm install`, and Playwright browsers for host-run browser tests; `test:e2e` installs inside the container | root `package.json` `packageManager`, `@playwright/test` dev dependency, `test:e2e:local`/`test:e2e:headed` run `pnpm exec playwright test`, `test:e2e` runs the Compose `e2e` service; `docker-compose.yml` e2e command runs `pnpm install --frozen-lockfile` |

Facts dropped as unverifiable or out of scope, rather than kept with a caveat:

- "Launch-profile values override shell variables" (README Overrides): .NET tooling behavior that no repository file shows. The guide keeps only that the profiles hard-code the defaults.
- "Reverting its commits" as a rollback step (README Reset and Rollback): bootstrap-change history, not a current procedure.
- Phoenix volume name `grimoire_postgres-data` in the Phoenix guide: `docker-compose.yml` declares `postgres-data` with no project `name:`, so the prefixed name depends on the checkout directory. The guide names the Compose key.
- Quoted local default passwords (README legacy-catalog example, Keycloak sidecar, native `DATABASE_URL`): replaced by pointers to `POSTGRES_PASSWORD`, `KC_BOOTSTRAP_ADMIN_PASSWORD`, `src/config/dev.exs`, and `docker-compose.yml`.
- Target "Development-Only Principal" detail (enabling switch, subject, `401` behavior, OpenAPI tagging): owned by architecture `### Target Identity` (Decision 7), so the guides keep only the one security-boundary sentence.

Source text corrected or completed while copying:

- README Native Loop said a legacy verification is tied to "the connection's host". The identity hash covers host, port, database, and username (`LegacyCatalogConnectionProvider.cs`), which the README's own Connecting section already said.
- README Local OIDC Interoperability Sidecar listed `OIDC_INTEROP_CLIENT_SECRET` as required and said `OIDC_PROVIDERS_JSON` bypasses the interop variables. `src/config/runtime.exs` requires only the issuer and client ID, and merges the two sources.
- README Database Bootstrap did not say that `seeds.exs` audits signing credentials first and refuses on noncompliant state.
- README `## Database Bootstrap` and `## MTG Catalog and Scryfall Sync`, and architecture `## Catalog Shape`, call the third `/admin` card-data tool a "seed refresh", which reads as regenerating the seed. It queues an import of the committed seed (`import_mtg(:seed, …)`), skipped with no audit row when the catalog is already current (G104).
- README MTG Catalog commands omitted `mix catalog.bootstrap mtg --force` and `mix catalog.sync mtg --sets-from-file`, and README Quality Gates omitted `mix precommit`, which `AGENTS.md` names as the Phoenix gate.

#### Task 4.6 Review Evidence

- Round 1 (independent reviewer, about 75 of 103 rows sampled): P2-1 (seed-import audit-row and shared-path wording in `phoenix-operations.md`) and P2-2 (missing Development-Only Principal source record), plus four P3s (Docker context rule, Phoenix volume name qualifier, Phoenix prerequisites, rebase placement). All fixed; rows G104-G108 added; the five flagged README corrections and three dropped facts were confirmed.
- Round 2: no material findings. Two nits folded by the orchestrator: G77 narrowed to snapshot and pricing audit rows, and the Phoenix prerequisites now distinguish host-run browser tests from the containerized `pnpm test:e2e`.

### Slice 4 Source Records

Every guide section copied from `README.md` or `docs/architecture.md` was copied at source commit `2666483`. Before the Slice 4 commit, diff each listed heading from `2666483` to `HEAD` and recopy any change (Decision 10, Task 4.6).

Recopy check after rebasing onto `8f2ad6a`: `git diff --quiet 2666483 8f2ad6a -- README.md docs/architecture.md AGENTS.md` exits `0`, so no source section changed and nothing needed recopying.

| Source file | Source heading at `2666483` | Copied into |
| --- | --- | --- |
| `README.md` | `## Target Stack Bootstrap` (intro paragraph) | TD intro |
| `README.md` | `### Prerequisites` | TD Prerequisites |
| `README.md` | `### Compose Loop` | TD Compose Loop, Stack Guards, Overrides |
| `README.md` | `### Native Loop` | TD Native Loop |
| `README.md` | `### Connecting a Legacy Catalog` | TD Connecting A Legacy Catalog |
| `README.md` | `### Validation` | TD Validation, Contract Regeneration |
| `README.md` | `## Quality Gates` (target paragraph and narrower checks) | TD Narrower Checks |
| `README.md` | `### Catalog Health States` | TO Catalog States, Inspection Outcomes |
| `README.md` | `### Reset and Rollback` | TO Reset And Rollback |
| `docs/architecture.md` | `### Health and Catalog State` | TO Health Endpoints, Catalog States, Inspection Outcomes |
| `docs/architecture.md` | `### Structured Diagnostics` | TO Diagnostics |
| `docs/architecture.md` | `### Database Roles` (legacy reader row) | TO Local Security Boundary |
| `docs/architecture.md` | `### OpenAPI and the Drift Gate` (regeneration commands) | TD Contract Regeneration |
| `docs/architecture.md` | `## Development Topology` (target part) | TD Compose Loop, Native Loop; TO Reset And Rollback; TO Local Security Boundary |
| `README.md` | `### Development-Only Principal` (fixed-principal and port-4100 sentences) | TO Local Security Boundary |
| `README.md` | `## Current Product Shape` (layout highlights) | PD intro |
| `README.md` | `### Docker-First Workflow` | PD Compose Loop |
| `README.md` | `### Local OIDC Interoperability Sidecar` | PD Keycloak Sidecar |
| `README.md` | `### Native Elixir Workflow` | PD Native Loop |
| `README.md` | `## Database Bootstrap` (seed paragraph) | PD Database Bootstrap And Seeded Defaults |
| `docs/architecture.md` | `## Seeded Defaults` | PD Database Bootstrap And Seeded Defaults |
| `README.md` | `## MTG Catalog and Scryfall Sync` (catalog commands, cache, native and Docker bootstrap) | PD Catalog Data, Catalog Commands, Seed Manifest, Download Cache |
| `README.md` | `## Quality Gates` (Phoenix commands and Playwright) | PD Quality Gates, Browser Tests |
| `docs/architecture.md` | `## Development Topology` (Phoenix part) | PD Compose Loop |
| `README.md` | `## Database Bootstrap` (admin commands and `/admin` paragraph) | PO Admin Bootstrap And Recovery, Operator Console, Command-Line And API Seams |
| `README.md` | `## Premium Analytics` (grant task bullet) | PO Admin Bootstrap And Recovery |
| `README.md` | `## MTG Catalog and Scryfall Sync` (cadences, `/admin` tools, pricing paragraphs and caveats) | PO Scheduled Jobs, Operator Console |
| `README.md` | `## REST API` (`/admin` console paragraph) | PO Operator Console |
| `README.md` | `### Local OIDC Signing-Key Lifecycle` | PO OIDC Signing-Key Audit And Rotation and its subsections |
| `docs/architecture.md` | `### Signing Credential Lifecycle` | PO OIDC Signing-Key Audit And Rotation (cross-checked; procedure text comes from the README) |
| `docs/architecture.md` | `## Catalog Shape` (freshness bullets) | PO Catalog And Pricing Operations, Scheduled Jobs |
| `docs/architecture.md` | `## Operator Console Shape` | PO Operator Console |
| `docs/architecture.md` | `## Authorization Model` (`/admin` bullets) | PO Operator Console |

### Fact Verification Evidence: Entry Documents

Slice 5 rows (Tasks 5.2-5.6), checked against the tree at the Slice 5 starting commit `585e22b`. Abbreviations: R is `README.md`, A is `docs/architecture.md`, and AG is `AGENTS.md`; `Server/` stands for `src/backend/Grimoire.Server/`. G-numbered rows are the guide rows above, reused where a fact is the same.

| # | Doc and section | Retained fact or fact group | Verifying source |
| --- | --- | --- | --- |
| E1 | R Status, Phoenix row | Source paths, origin `localhost:4000`, Compose volume `postgres-data`, canonical runtime and data writer, frozen reference, implemented scope | `docker-compose.yml` `web` port and `volumes`; `AGENTS.md` line 3; `src/lib/grimoire_web/router.ex` live routes; G51, G105 |
| E2 | R Status, target row | Source paths, origin `localhost:4100`, PostgreSQL 16, volume `grimoire-target-pgdata`, noncanonical bootstrap scope | `compose.target.yml` (`postgres:16.14-alpine`, volume, ports); `Server/Program.cs`; `Catalog` is the only feature module; E40; G1, G4 |
| E3 | R Status; A Status And Scope | Local-only: no hosted environment, deployment pipeline, or external user; CI deploys nothing | Umbrella design line 18; `.github/workflows/ci.yml` (no deploy step, `permissions: contents: read`); AG Docker and CI |
| E4 | R Status; A System Boundaries | The apps never call each other; no proxy, Phoenix session or token, or `/api/v1` on the target; optional read-only catalog connection; Phoenix owns product routes until cutover | Spec `modern-dotnet-platform` "Direct Target Runtime Boundary"; AG Architecture Rules; G20 |
| E5 | R Status | In-progress target scope is the umbrella change and its child table | `openspec/changes/modernize-grimoire-platform/design.md` Decision 2 table; anchor checked by `check:docs` |
| E6 | R Stacks, Phoenix | Phoenix 1.8, LiveView, Ecto, PostgreSQL, Boruta, Assent, OpenApiSpex, Oban | `mix.exs` `deps` |
| E7 | R Stacks, target | .NET 11 SDK in `global.json`; EF Core and Npgsql 10.x; PostgreSQL 16; Vue, Vite, TypeScript, Vue Router, TanStack Query, `openapi-typescript`, `openapi-fetch`; Vitest, Testing Library, MSW, Playwright, axe | `global.json`; `src/backend/Directory.Packages.props` (EF Core 10.0.10, Npgsql 10.0.3); `compose.target.yml`; `src/frontend/package.json` dependencies; G2 |
| E8 | R Stacks, Shared | One Compose file per stack; GitHub Actions CI | `docker-compose.yml`, `compose.target.yml`; `.github/workflows/ci.yml` |
| E9 | R Phoenix Reference Quick Start | `docker compose up --build`, port 4000, `/api/docs`, `catalog-bootstrap` profile command | G51, G54 |
| E10 | R Target Quick Start | `pnpm install`, `pnpm target:start` builds and starts, ready with catalog `absent`; prerequisites | G1, G2, G5 |
| E11 | R Phoenix Reference Identity; A Phoenix Identity And Access | Magic links and external OIDC on `/users/log-in`; canonical `User`; no email auto-link; verified-email account creation and confirmation-email linking; settings link and unlink; Assent relying party; issuer and subject pairs | Spec `identity-and-access` "Canonical Internal Principal", "Unified Browser Access Entry", "Configured External OIDC Ceremony", "External Identity Reconciliation Without Email Auto-Merge"; `router.ex` (`/auth/:provider`, `/users/settings/identities/:provider`) |
| E12 | A Phoenix Identity And Access | Boruta provider in the same app: authorization code with PKCE (discovery advertises `S256` and `plain`; the verified public-client flow uses `S256`), refresh tokens, the endpoint list, browser session as the authorize ceremony, bearer tokens trusted by `/api/v1`; manual client registration with the seeded docs client | `src/priv/repo/seeds.exs` (`supported_grant_types` includes `authorization_code` and `refresh_token`, `pkce: true`); `src/lib/grimoire_web/controllers/openid/discovery_controller.ex` (`code_challenge_methods_supported: ["S256", "plain"]`); spec "First-Party OAuth And OIDC Surface", "Verified Authorization-Code And Token Lifecycle" (scenario "Rotate and revoke refresh credentials"), "Seeded Documentation Client Compatibility"; `router.ex` `:boruta_browser` scopes; AG Architecture Rules |
| E13 | A Phoenix Identity And Access | Scope list, controller scope checks, admin check for import, session and `live_session` boundaries, per-user ownership, `:analytics` capability, `is_admin` the only role | `src/config/config.exs` `initial_oauth_scopes`; `RequireOauthScopes` plugs in `catalog_controller.ex`, `card_controller.ex`, `admin/catalog_import_controller.ex` (plus `RequireAdminUser`); spec "Internal Roles And Product Tiers", `collection-management` "Owner-Scoped Collection Boundary" |
| E14 | A Phoenix Identity And Access | Signing-key properties: RSA-3,072 generation, 2,048-bit minimum, public-only JWKS, startup audit order, no silent repair, no retained-key ring | G93, G94, G99, G100; spec "Strong Restart-Durable First-Party Signing Credentials" |
| E15 | R Target Identity; A Target Identity | Only the Development-only principal: subject `local-development`, display name "Local Developer", `Target:BootstrapPrincipal:Enabled` in `appsettings.Development.json`, reads no request material, Development-only startup check, `401` when off, OpenAPI `Bootstrap` tag and `x-grimoire-bootstrap: true`; carried unchanged in substance from the README `### Development-Only Principal` section at `585e22b` | `Server/appsettings.json` (`Subject`, `DisplayName`, `Enabled: false`); `Server/appsettings.Development.json` (`Enabled: true`); `Server/Configuration/TargetOptionsValidator.cs`; `Server/Http/BootstrapPrincipalAuthentication.cs`; `Server/openapi/grimoire-target.json` tags; G48 |
| E16 | R Documentation | Authority-map rows and their links | Design Decision 1 table; every link and anchor checked by `check:docs` |
| E17 | R Documentation; AG OpenSpec Governance | Post-baseline conflict rule | This change's spec delta "Post-Baseline Normative Conflict Rule" |
| E18 | R Known Gaps | The target has no product feature beyond the bootstrap catalog slice and no sign-in | `Server/Features/` has one feature module, `Catalog`; spec `modern-dotnet-platform` "Representative Catalog Vertical Slice"; E15 |
| E19 | R Known Gaps | No billing, self-serve plans, checkout, or subscription sync; admins set the tier | Spec "Internal Roles And Product Tiers"; `src/lib/grimoire_web/live/admin_live/index.ex` Product Access; README `## Not Implemented in Phoenix` at `585e22b` |
| E20 | R Known Gaps | Pricing is the daily refresh and freshness only; no pricing API or Mix task | G78, G91; README `## Not Implemented in Phoenix` at `585e22b` |
| E21 | R Known Gaps; A Phoenix Capabilities | Scryfall is the only source; no provider-specific boundaries; Scryfall downloads use `Req` with `User-Agent` and `Accept` headers | Decision record 0001 (provider-role split not implemented); spec `catalog-management` "Scryfall-Current Normalized Source Boundary"; `src/lib/grimoire/catalog/scryfall.ex` request headers |
| E22 | R Known Gaps; A Phoenix Capabilities | Text decklists only; no CSV, `.dek`, or URL import; no import API | Spec "Bounded Text Decklist Grammar And Explicit Unsupported Formats"; `router.ex` (no import route under `/api/v1`); design Decision 7 deck-import rows |
| E23 | R Known Gaps | Playtester has no saved sessions, replay browser, public API, or remote players | Spec `commander-playtesting` "Ephemeral Viewer-Scoped Session With Deterministic Legal-Action AI"; design Decision 7 playtester rows |
| E24 | R Known Gaps | Rules coverage is partial and explicit; unsupported cards are readiness blockers; the coverage decks are not fully supported | Spec `mtg-rules-capabilities` "Explicit Partial Conformance And Unsupported Behavior"; spec "Four-Seat Same-Rules Readiness-Gated Table"; design Decision 7 commander-coverage rows |
| E25 | R Known Gaps | No marketplace integrations, organizations or team authorization, mobile-native clients, or dynamic client registration | README `## Not Implemented in Phoenix` at `585e22b`; spec "First-Party OAuth And OIDC Surface" scenario "Attempt dynamic client registration" |
| E26 | A Status And Scope | Principles: canonical `User` and internal authorization; generic collection domain with MTG first; versioned documented APIs; code, Docker, CI, and docs change together | AG Architecture Rules and Working Rules; spec `collection-management` "Manual Non-MTG Identity" and the `cards.game` field; spec `public-api` "Bounded Public REST Surface" |
| E27 | A Repository Layout | Phoenix, target, and tooling locations, including `e2e/` and `scripts/` checkers | Tracked tree; `playwright.config.js` `testDir: "./e2e"`; `src/frontend/playwright.config.ts`; `scripts/check_docs.mjs`, `scripts/check_openspec_governance.mjs`; AG Working Rules; G50 |
| E28 | A Delivery Gates | Job IDs and checks; triggers; the `openspec-governance` docs steps | `.github/workflows/ci.yml` (`on.push.branches: main`, `pull_request`, every job's steps; Task 5.7 edit) |
| E29 | A Delivery Gates | Gzip budgets 250 KiB and 150 KiB | `src/frontend/scripts/check-bundle-budgets.mjs` (`initial: 256_000`, `catalog: 153_600` bytes) |
| E30 | A Delivery Gates | Release Playwright at 390 px and 1440 px against absent, available, and not-ready catalogs | `src/frontend/playwright.config.ts` viewports; `src/frontend/e2e/*.e2e.ts` `server('absent')`, `server('available')`, `server('not_ready')`; G29 |
| E31 | A Phoenix Runtime | One app for LiveView, REST, magic links, OIDC callbacks, and provider endpoints; Oban in-process; no umbrella; `/users/register` redirects to `/users/log-in` | `router.ex`; `src/lib/grimoire/application.ex` Oban child; `mix.exs` (no `apps_path`); `src/lib/grimoire_web/live/user_live/registration.ex` `push_navigate` |
| E32 | A Phoenix Data Model | Every listed table, the `users` fields (including the still-stored but superseded `analytics_access` column and the virtual field derived from the tier; corrected in Task 7.4), the per-copy `cards` row, rules and banlist tables without verbatim text, Oban and Boruta tables | Ecto `schema` declarations under `src/lib`; `src/lib/grimoire/accounts/user.ex` (`is_admin`, `product_tier` enum, `preferred_locale`, virtual `analytics_access`); `src/lib/grimoire/accounts.ex` (`Map.put(user, :analytics_access, …)`); migration `20260401001000_add_analytics_access_to_users.exs` line 6 adds the stored column, `20260402083500_add_product_tier_to_users.exs` line 12 only reads it for the tier backfill, and no migration drops it; `src/lib/grimoire/mtg/rule_entry.ex` (number, title, digest only); migrations `20260401003000_add_oban_jobs_table.exs` and the `Boruta.Migrations` set; decision record 0002 |
| E33 | A Phoenix Capabilities | Route lists and `live_session` boundaries for catalog, collection, decks, analytics, settings, and admin | `router.ex` `live_session :require_authenticated_user` and `:require_admin_user` blocks with `pipe_through [:browser, :require_authenticated_user]`; G84 |
| E34 | A Phoenix Capabilities, catalog | Full `default_cards` plus `/sets`, seed or snapshot, concept-first search, print-aware filters, print families, local symbology; malformed rows skipped with skipped counts and warning summaries recorded | Spec `catalog-management` (all eight requirements); G62-G66; `src/lib/grimoire/catalog.ex` `skip_import_payload` and the `skipped_count` and `warning_summary` import attributes |
| E35 | A Phoenix Capabilities, collection | Per-copy rows, grouped summaries, print-confirmed MTG add flow, finish- and condition-aware valuation, fresh, stale, or missing pricing | Spec `collection-management` "Per-Copy Persistence And Exact Grouping", "Catalog-Backed MTG Identity", "Finish-Aware And Condition-Aware Valuation"; spec `analytics-and-operations` "Audit-Backed Catalog And Pricing Freshness" (24-hour window) |
| E36 | A Phoenix Capabilities, decks | Owner-scoped decks, Commander and banlist readiness, deck canvas (command-zone slot, five grouping modes, lands ordered after the other named role groups, ahead of Other, per `role_group_specs/0`), preview-first import from the four extensions, local-only resolution, three apply modes | Spec `deck-management-and-import` requirements (lines 96 and 181 for extensions and modes); `src/lib/grimoire_web/live/deck_live/show.ex` (`deck-commander-slot`, `deck_group_mode_options`, `role_group_specs` land order 900) |
| E37 | A Phoenix Capabilities, playtester | Four seats, three owned opponents, deterministic same-rules AI, server-authoritative viewer-scoped state, readiness gate, invalidation on deck change | Spec `commander-playtesting` (all four requirements) |
| E38 | A Phoenix Capabilities, analytics | Premium-tier gate, daily snapshots, backfill on first entitled load, redirect of free users | Spec "Tier-Derived Analytics Entitlement", "Durable Daily Collection Value Snapshots", "Owner-Scoped Snapshot Analytics"; README `## Premium Analytics` at `585e22b` |
| E39 | A Phoenix Capabilities, operator console | Admin `live_session`, non-admin redirect with flash, four sections, drill-down, retry and cancel, cadenced Oban jobs | G78, G84, G85, G89, G90 |
| E40 | A Phoenix Capabilities, account settings | Email change and locale; locale resolution order (saved, session, request language, `en-US`); a blank preference seeded with the resolved locale at sign-in; additive localized fields | Spec "Confirmed Email And Locale Settings" (scenario "Resolve and persist locale"); `src/lib/grimoire_web/user_auth.ex` (`Localization.resolve_locale`, `Accounts.maybe_seed_user_locale`); spec `public-api` "Locale-Aware Additive Presentation Fields" |
| E41 | A Phoenix API Surfaces | Route families and their pipelines, admin import, OIDC endpoints, envelopes, generated contract as wire authority | `router.ex` (`:api`, `:api_access_token`, `:browser`, `:boruta_browser` scopes); controller plugs (E13); spec `public-api` "JSON Envelopes and Error Outcomes", "Administrator Catalog Import Contract"; G91 |
| E42 | A Phoenix Local Topology | Default and profile services (`catalog-bootstrap` is in both the `catalog` and `e2e` profiles), `app-init` command, `postgres-data`, ports on every interface, native loopback bind, shared cache mount, cache not authoritative | G52, G54, G59, G67, G68, G101, G102, G105; `docker-compose.yml` `catalog-bootstrap` `profiles: ["catalog", "e2e"]` |
| E43 | A Target sections | Target Platform Shape, Persistence And Database Roles, Health And Catalog State, Diagnostics, API And OpenAPI Drift Gate, Bootstrap-Only Routes, SPA Hosting, and Local Topology carried in the same order and unchanged in substance from `docs/architecture.md` at `585e22b`; commands moved to the guides. Task 7.4 later cut Health And Catalog State and Diagnostics to summaries that link the operations guide and the spec (Slice 7 evidence) | Spot-checked: `Server/Infrastructure/Persistence/TargetRuntimeMode.cs` (three modes); `Server/Features/Contracts/IFeatureModule.cs`; `Server/Infrastructure/Persistence/PlatformDbContext.cs` and `LegacyCatalog/LegacyCatalogShape.v1.json`; `compose.target.yml` role connections and `Target__Platform__WebRole`; `Server/Infrastructure/Diagnostics/TargetProcessFailureReporter.cs` (`target_migration_connection_missing`); `Server/Features/Catalog/Internal/Persistence/CatalogReader.cs` (`PageSize = 20`); `Server/Features/Catalog/Internal/Bootstrap/CatalogProblems.cs` (problem type); `Server/Http/TargetSpaHosting.cs` (cache headers); `src/frontend/vite.config.ts` (base); `Dockerfile.target` (UID 1654); `compose.target.yml` health check and `depends_on`; G16, G19, G31-G43 |
| E44 | A Target Local Topology | Removing the target leaves nothing in Phoenix data to reverse | G44, G45 |
| E45 | AG OpenSpec Governance | Authority-map pointer and the interim legacy sentence | Design Decisions 1 and 9 (interim wording quoted exactly) |
| E46 | AG Documentation Expectations | Guide and `mix.exs` extras update rule | Design Decision 10 (wording kept in substance) |
| E47 | AG Target Stack Rules | The EF Core and Npgsql 10.x exception is recorded in decision record 0004 | `docs/decisions/0004-dotnet-feature-first-modular-monolith.md` Decision and Consequences; design Decision 4 table |

Facts dropped or moved rather than kept, per Decisions 5 and 7:

- Seed counts from the June 1, 2026 manifest and the Scryfall bulk sizes (README and architecture catalog sections): dated counts. `docs/development/phoenix-development.md` points to the seed manifest and `mix catalog.seed.refresh mtg`.
- README Roadmap guardrails, both Catalog Source Strategy sections, and the roadmap links: replaced by decision record 0001.
- Architecture "post-M002" bullet and the Deferred Work list: plan vocabulary and a roadmap in miniature. The README links the umbrella change and its child table instead.
- README manual browser-check paragraph: dropped per Decision 7; tests own that coverage.
- README exhaustive `/api/v1` endpoint list and catalog query parameters, and the catalog, collection, and analytics UI detail bullets (print families, multi-face, legality table, `TIX` display, the print-confirmed add flow details, currency per locale, `copy_count` alias): each is held by a linked main spec requirement or the generated OpenAPI document, so the architecture keeps a summary and the link.
- Restored after the Task 5.8 review rather than dropped, because each is still true and has no spec home: the virtual `users.analytics_access` field (Phoenix Data Model), import skipping of malformed rows with skipped counts and warning summaries (catalog summary), and the deck-canvas layout (decks summary). The deck canvas's "card actions stay attached to cards" wording is dropped as a UI-presentation detail without a precise source. First-login locale seeding is restored with the spec's session step (account settings summary).
- README Foundation Goals and architecture Goals: the still-true principles moved to `## Status And Scope`. "LiveView-first UI" now appears only as the Phoenix runtime fact; the target UI is Vue.
- The "Scryfall usage guidance" sentence (low request volume, bulk data preferred): kept as the `Req` header fact plus decision record 0001; the guidance wording itself had no verifiable source.

Source text corrected while restructuring:

- README `## Not Implemented in Phoenix` listed "non-auth-code OAuth grants". The seeded client also supports the `refresh_token` grant (`seeds.exs`), and the identity spec covers refresh-token rotation. Known Gaps keeps only the absence of dynamic client registration.
- Architecture "Supports authorization code + PKCE as the initial grant" now says authorization code with PKCE plus refresh tokens. Discovery advertises the `S256` and `plain` challenge methods (`discovery_controller.ex`), and the verified public-client flow uses `S256` (spec "Verified Authorization-Code And Token Lifecycle").
- README status and architecture diagram named the Phoenix volume `grimoire_postgres-data`; they now name the Compose key `postgres-data` (G105).

### Slice 5 Carry-Forward And ExDoc Evidence

**Task 5.1 carry-forward.** At the Slice 5 starting commit `585e22b` (`HEAD` and `main` both at `585e22b`, before any Slice 5 edit), `git diff --quiet 2666483 585e22b -- README.md docs/architecture.md AGENTS.md` exited `0`. The identity lane had not edited these files since the Slice 4 source commit, so there was nothing to carry forward. The diff must be repeated after any rebase until the Slice 5 commit is on `main`; the tracked window closes when it lands, and the orchestrator tells the identity lane then.

**Task 5.1 `mix docs` baseline.** Captured at `585e22b` before any Slice 5 edit, with `mise exec elixir@1.19.5-otp-28 erlang@28.4.2 --`: `MIX_ENV=dev mix compile`, then `MIX_ENV=dev mix docs` with output sent to a scratch directory outside the repository (no `doc/` folder created). Counted per Decision 11 (ExDoc `documentation references …` records after `Generating docs...`, de-duplicated by message plus source file): 10 raw warnings, 4 records.

| Source | Referenced target |
| --- | --- |
| `README.md` | `openspec/changes/` |
| `README.md` | `docs/catalog-source-roadmap.md` (missing roadmap) |
| `docs/architecture.md` | `../openspec/changes/` |
| `docs/architecture.md` | `catalog-source-roadmap.md` (missing roadmap) |

**Task 5.5 post-change set.** Same procedure after the `extras` edit and every Slice 5 document edit: 100 raw warnings, 45 records. Every record targets a path under `openspec/`, so all 45 are accepted under exception category 1; none needs category 2 or 3, and no record falls outside the exception list. Both missing-roadmap records are gone. ExDoc raised no warning for the non-Markdown repository files the docs link, such as the target OpenAPI JSON.

| Source | Records | Referenced targets | Category |
| --- | --- | --- | --- |
| `README.md` | 6 | `openspec/changes/`; `openspec/changes/archive/`; `openspec/changes/modernize-grimoire-platform/`; `openspec/changes/modernize-grimoire-platform/design.md#2-child-contract-dependencies-and-write-ownership`; `openspec/specs/`; `openspec/specs/identity-and-access/spec.md` | 1 |
| `docs/architecture.md` | 24 | `../openspec/changes/archive/2026-11-13-bootstrap-dotnet-platform/`; `../openspec/specs/`; `../openspec/specs/analytics-and-operations/spec.md`; `../openspec/specs/analytics-and-operations/spec.md#requirement-internal-admin-diagnostics-and-recovery`; `../openspec/specs/analytics-and-operations/spec.md#requirement-tier-derived-analytics-entitlement`; `../openspec/specs/catalog-management/spec.md`; `../openspec/specs/catalog-management/spec.md#requirement-full-default-cards-dataset-selection`; `../openspec/specs/catalog-management/spec.md#requirement-reproducible-local-catalog-seed`; `../openspec/specs/collection-management/spec.md`; `../openspec/specs/collection-management/spec.md#requirement-finish-aware-and-condition-aware-valuation`; `../openspec/specs/commander-playtesting/spec.md`; `../openspec/specs/deck-management-and-import/spec.md`; `../openspec/specs/deck-management-and-import/spec.md#requirement-bounded-text-decklist-grammar-and-explicit-unsupported-formats`; `../openspec/specs/delivery-and-operability/spec.md#requirement-repeatable-target-local-topology`; `../openspec/specs/identity-and-access/spec.md`; `../openspec/specs/identity-and-access/spec.md#requirement-confirmed-email-and-locale-settings`; `../openspec/specs/modern-dotnet-platform/spec.md`; `../openspec/specs/modern-dotnet-platform/spec.md#requirement-explicit-legacy-and-platform-persistence-ownership`; `../openspec/specs/modern-dotnet-platform/spec.md#requirement-target-owned-openapi-and-failure-contract`; `../openspec/specs/mtg-rules-capabilities/spec.md`; `../openspec/specs/mtg-rules-capabilities/spec.md#requirement-explicit-partial-conformance-and-unsupported-behavior`; `../openspec/specs/public-api/spec.md`; `../openspec/specs/public-api/spec.md#requirement-locale-aware-additive-presentation-fields`; `../openspec/specs/vue-frontend-application/spec.md` | 1 |
| `docs/decisions/0001-scryfall-current-catalog-source.md` | 2 | `../../openspec/specs/catalog-management/spec.md#requirement-provider-provenance-and-image-independent-product-readiness`; `../../openspec/specs/catalog-management/spec.md#requirement-scryfall-current-normalized-source-boundary` | 1 |
| `docs/decisions/0002-rules-provenance-without-verbatim-text.md` | 1 | `../../openspec/specs/mtg-rules-capabilities/spec.md#requirement-versioned-rules-and-banlist-provenance-without-verbatim-redistribution` | 1 |
| `docs/decisions/0003-vue-frontend-for-target.md` | 3 | `../../openspec/changes/archive/2026-11-13-bootstrap-dotnet-platform/design.md`; `../../openspec/specs/vue-frontend-application/spec.md#requirement-generated-browser-api-boundary`; `../../openspec/specs/vue-frontend-application/spec.md#requirement-vue-3-strict-typescript-application` | 1 |
| `docs/decisions/0004-dotnet-feature-first-modular-monolith.md` | 2 | `../../openspec/changes/archive/2026-11-13-bootstrap-dotnet-platform/design.md#toolchain-amendment-2026-11-13`; `../../openspec/specs/modern-dotnet-platform/spec.md#requirement-feature-first-net-modular-monolith` | 1 |
| `docs/development/phoenix-development.md` | 2 | `../../openspec/specs/catalog-management/spec.md#requirement-reproducible-local-catalog-seed`; `../../openspec/specs/mtg-rules-capabilities/spec.md#requirement-regeneratable-deterministic-capability-coverage-inventory` | 1 |
| `docs/operations/phoenix-operations.md` | 4 | `../../openspec/specs/analytics-and-operations/spec.md#requirement-auditable-catalog-and-pricing-operations`; `../../openspec/specs/analytics-and-operations/spec.md#requirement-conservative-catalog-refresh-signals`; `../../openspec/specs/analytics-and-operations/spec.md#requirement-internal-admin-diagnostics-and-recovery`; `../../openspec/specs/identity-and-access/spec.md#requirement-strong-restart-durable-first-party-signing-credentials` | 1 |
| `docs/operations/target-operations.md` | 1 | `../../openspec/specs/delivery-and-operability/spec.md#requirement-separate-liveness-readiness-and-catalog-compatibility` | 1 |

**Pages and link targets.** The output has exactly one page per listed extra (12 pages, from `readme.html` to `0004-dotnet-feature-first-modular-monolith.html`) plus ExDoc's own `api-reference`, `search`, and `404` pages, and `index.html` redirects to `readme.html`, so `readme` is still the main page. Inspection of the generated HTML content of every extra page:

- `architecture.html` links the README as `readme.html#status`.
- Guide links resolve to `phoenix-development.html`, `target-development.html`, `phoenix-operations.html`, and `target-operations.html`, with anchors such as `target-development.html#contract-regeneration` and `phoenix-operations.html#oidc-signing-key-audit-and-rotation`, from the README, the architecture doc, and the guides themselves.
- Decision-index links resolve to `decision-index.html` (from `readme.html` and `target-operations.html`), and record links to the four `000N-….html` pages.
- `agents.html` links `readme.html#documentation` and `0004-dotnet-feature-first-modular-monolith.html`.
- No link to an extras file lands on a raw `.md` path or a missing page. The only remaining `.md` hrefs are links under `openspec/` and ExDoc's own "Copy Markdown" control for each page.

**Task 5.7 CI.** The `openspec-governance` job keeps its ID, its display name is "OpenSpec governance and docs", and `Test documentation checks` (`pnpm run test:docs`) and `Check documentation` (`pnpm run check:docs`) run after the governance steps. The workflow parses as YAML (Ruby `YAML.load_file`), with all eight job IDs unchanged. The orchestrator tells the identity lane that `check:docs` now gates its README, architecture, guide, and `openspec/changes/establish-dotnet-identity/**` edits (Decision 10).

## Host-Local Pruning Evidence

Filled in by Tasks 7.1 and 7.2 (Decision 12). Columns: item (repository-relative path, configuration variable, or Docker name), size, regenerability or no-consumer proof with cited sources, owner approval date, outcome (deleted, or kept and why).

The orchestrator ran the Task 7.1 proof with read-only commands on 2026-11-13, on a clean tree at `794c651`, and then carried out Task 7.2. Line numbers below were rechecked against the tree at `f1458dc`.

**Ordering departure.** Decision 13 puts the pruning last, in Slice 7. In practice the 7.1 proof ran at `794c651` and the 7.2 deletions happened before the Slice 6 commit (`f1458dc`); the cache deletion's in-use check waited for the Slice 6 `mix precommit` run to exit. This had no effect: nothing in Slice 6 touched the pruned items or anything that reads them.

| Item | Size | Proof | Owner approval | Outcome |
| --- | --- | --- | --- | --- |
| Scryfall bulk cache (`GRIMOIRE_CATALOG_CACHE_DIR`) | 4.0 GB, 9 files (the roughly 4 GB item) | Regenerable for Scryfall's current bulk file only; details below | 2026-11-13 | Deleted |
| Retired recognition artifacts (`tmp/recognition-ml/`, ignored) | 13 GB | No consumer; details below | 2026-11-13 | Deleted; lost for good |
| Orphan recognition volume (`grimoire_recognition-retention`) | 0 B, 0 links | Empty, unattached, named by no Compose file; details below | 2026-11-13 | Removed |

### Task 7.1 Proof: Scryfall Bulk Cache

- **Locations.** There is one cache location, not two:
  - The Compose bind-mount source `${HOME}/.cache/grimoire/catalog`, mounted at `/catalog-cache` (`docker-compose.yml` lines 32, 59, 92, and 119, with `GRIMOIRE_CATALOG_CACHE_DIR: /catalog-cache` at lines 27, 52, 86, and 113).
  - The native default is the same directory: `.cache/grimoire/catalog` under the user's home, used when `GRIMOIRE_CATALOG_CACHE_DIR` is unset (`src/config/runtime.exs` lines 111-113, and the `Grimoire.Catalog.Scryfall.cache_dir/0` fallback in `src/lib/grimoire/catalog/scryfall.ex` lines 110-112).
  - The ignored repository-local `/.catalog-cache/` (`.gitignore` line 43) did not exist (0 B).
- **Regeneration path.** `Grimoire.Catalog.Scryfall.fetch_bulk_dataset!/1` (`scryfall.ex` line 11) reads Scryfall's bulk-data metadata. `ensure_bulk_file!/1` (line 65) reuses the cached file named after the `download_uri` basename, or downloads to a `.part` file and renames it. `ensure_sets_file!/1` (line 94) writes `sets.json` from the live `/sets` endpoint.
- **Consumers that reach it:**
  - `mix catalog.sync` and the `@weekly` `CatalogRefreshWorker` (`src/config/config.exs` lines 55 and 81), through `sync_cards_dataset/1` (`src/lib/grimoire/catalog.ex` line 2368) and `snapshot_source_paths/4` (lines 2826-2827).
  - `mix catalog.seed.refresh mtg`, through `Catalog.refresh_mtg_seed/1` (`catalog.ex` line 440) and `src/lib/grimoire/catalog/seed_builder.ex` lines 21 and 27.
  - The `@daily` pricing refresh (`config.exs` line 53, crontab line 84, `PricingRefreshWorker`), through `Catalog.refresh_mtg_pricing/1` (`catalog.ex` line 370) and `run_pricing_refresh/4` (line 2417), which downloads at line 2427.
  - `src/lib/grimoire/catalog/refresh_signals.ex` line 187 fetches metadata only.
- **Bootstrap does not need it.** `mix catalog.bootstrap` calls `Catalog.bootstrap_mtg/1` (`catalog.ex` line 398), which imports the committed `src/priv/catalog/mtg/` seed files (line 417) and makes no `Scryfall` call. This was confirmed by reading the code, not by running it.
- **No snapshot-file dependence.** The search covered `src/lib`, `src/config`, `src/test`, `tests`, `e2e`, `src/priv/catalog`, both Compose files, the Dockerfiles, `scripts`, `.github`, `README.md`, `AGENTS.md`, `docs`, and `.env.example`. Every hit is one of these:
  - The seed manifest's `source_download_uri` and its test-fixture copy, which are provenance only.
  - The manifest string in a catalog test; the cache test uses a temporary cache directory with a synthetic file.
  - URL strings in tests.
  - The `--from-file` provenance parsing in `seed_builder.ex` line 187.
  - The current docs, which describe the cache as not authoritative.
  - One fixture string in `scripts/check_docs.test.mjs`.
- **Contents at proof time.** Eight dated `default_cards` snapshots, each about 529-540 MB: 2026-03-26, 03-30, 04-01, 04-02, 04-03, 04-04, 06-01 (the committed seed's source), and 06-02 (the newest). There was also `sets.json` (2026-06-02), and no `.part` file.
- **Trade-off.** Only Scryfall's current bulk file can be downloaded again. The past dated snapshots are lost for good, and the owner accepted that loss. The next `@daily` pricing run downloads one current file of about 540 MB again.

### Task 7.1 Proof: Recognition Artifacts And Volume

- **Artifacts.** `tmp/recognition-ml/` is ignored by `.gitignore` (`/tmp/` at line 23 and `tmp/` at line 78), and no file under `tmp` is tracked. It held 13 GB: raw data 10 GB, reports 2.3 GB, manifests 265 MB, small sample directories, and empty annotation, checkpoint, embedding, and export directories. Only that subtree is the item. The rest of `tmp/` is kept, including `tmp/backups/`, which `docs/operations/phoenix-operations.md` and the collection export use.
- **No consumer.** The search for recognition and retention names and for `tmp/` covered source, tests, `e2e`, scripts, Compose files, Dockerfiles, `.github`, `package.json`, `mix.exs`, `README.md`, `AGENTS.md`, the current docs, and the ignore files. Neither of the two hits reads the artifacts:
  - the migration `src/priv/repo/migrations/20260601120000_drop_recognition_retention_tables.exs`, which drops tables;
  - one historical row in the umbrella design.

  The recognition work was retired in commit `8f4e243` ("Pivot from recognition to Commander rules engine", 2026-06-01). That commit removed the recognizer, its planning docs, browser specs, capture scripts, runtime configuration, and CI, Docker, and Compose parts.
- **Volume.** `grimoire_recognition-retention` carries the Compose labels for project `grimoire` and volume `recognition-retention`, and was created 2026-04-03.
  - `docker system df -v` reported 0 links and 0 B.
  - `docker ps -a --filter volume=grimoire_recognition-retention` listed no container.
  - Neither Compose file names it. The top-level volumes are `postgres-data`, `deps`, `build`, `catalog-build`, `catalog-sync-build`, `e2e-node-modules`, and `pnpm-store`.

### Task 7.2 Outcome

- **Approval.** On 2026-11-13 the owner gave an explicit yes, in chat, to all three items. The question listed the exact paths, the volume name, and the sizes, and said which items are regenerable and which are lost for good. The plan's approval was not used as that yes.
- **In-use check, immediately before each deletion.** No Phoenix or BEAM process was running; the cache deletion waited for the Slice 6 `mix precommit` run to exit. No running container bind-mounted the cache, there was no `.part` file in the cache, and no container used the volume.
- **Deletions.** Each was by exact name, with no wildcards, then read back:
  - `tmp/recognition-ml/` was deleted. Read-back: absent, and the rest of `tmp/` is still present.
  - `docker volume rm grimoire_recognition-retention`. Read-back: absent from `docker volume ls`.
  - The Scryfall cache directory, the `GRIMOIRE_CATALOG_CACHE_DIR` native default and Compose bind source, held 4.0 GB at deletion. Read-back: absent.
- **Safety.** No `docker system prune`, `docker volume prune`, or bulk delete was used, and Docker Desktop was not stopped. Every item passed its proof and was approved, so nothing was kept.
- **Space freed.** About 17 GB. About 540 MB of it is temporary, because the next daily pricing run downloads the current bulk file again.

## Implementation Review Evidence

Each slice records its review under a "Slice N Implementation Review Evidence" heading added here when the slice's review closes. Each entry gives the reviewer lane, the material findings and how they were resolved, the rereview outcome, and the exact validation commands and results. This follows the `bootstrap-dotnet-platform` archive. Slice 6 also records the inbound-reference, runtime-reference, and zero-exception results.

### Slice 2 Implementation Review Evidence

**Reviewer lane:** independent checker review (Task 2.6), run by the orchestrator over `scripts/check_docs.mjs`, `scripts/check_docs.test.mjs`, the `package.json` scripts, and the one-word export in `scripts/check_openspec_governance.mjs`.

**Confirmed by the review:** the 4-violation baseline in the Curation Worklist is genuine; every rule catches a violation planted for it; the governance edit is the export only; runs are deterministic and make no network calls; and the Task 2.3 named-case coverage is complete.

**Findings and dispositions (round 1):**

| ID | Finding | Disposition |
| --- | --- | --- |
| P2-1 | A YAML shell default was missed when only the enclosing key matched, because the YAML value class excluded `}`. | Fixed: the YAML (and JSON) value group accepts a whole `${...}` expression. Test: `CLIENT_SECRET: ${IDENTITY_VALUE:-…}` is flagged, and the `postgres` default is not. |
| P2-2 | A YAML-form assignment inside inline code was missed, because the lookahead required the end of the line. | Fixed: an unquoted value may end at a closing backtick. Test added. |
| P2-3 | A missing decision index was filed against `docs/decisions` and so was invisible to `--paths docs/decisions/`. | Fixed: it is filed against `docs/decisions/decision-index.md`. A `--paths` test was added. |
| P3-1 | Index agreement used a set of cells, and any record link could re-key a row. | Fixed: columns come from the header and are compared by position; a combined cell is split on `/`; rows are keyed by their first record link. Tests: a positional mismatch fails, a combined column passes, and a cross-link does not cause a false failure. |
| P3-2 | Decision records allowed `http:`. | Fixed: `https:` only. Test added. |
| P3-3 | Unquoted YAML-form values in Markdown prose produced false positives. | Fixed per the orchestrator's decision, recorded as an implementation clarification in Decision 8. Tests: heading and list prose pass; quoted and `KEY=value` prose still fail; YAML files are still checked in full. |
| P3-4 | `pnpm` and `mix` matched outside command position. | Fixed: command position only. Test: a `text` fence line about mix tasks is not flagged, while prompt, env-prefixed, `&&`, and inline-code commands are. The current docs still yield all 76 command checks. |
| P3-5 | `--filter=pkg` was unsupported and other flags were reported as unknown commands. | Fixed: `--filter=pkg` is supported; other leading flags report "unsupported pnpm flag". Test added. |
| P3-6 | Bare macOS and Linux user-home paths (a home directory followed only by a user name) were missed, and a Windows profile path was double-reported. | Fixed: end-of-line and closing-delimiter forms are flagged, and `:` is in the lookbehind. Test added, with one finding per line and the right label. |
| P3-7 | Setext headings, nested-bracket link text, and HTML `<a href>` were not handled. | Fixed: all three are handled. Tests added. |
| P3-8 | Sorting used `localeCompare`. | Fixed: code-unit comparison. Test added. |
| P3-9 | Missing tests for the Slack and OpenAI-style formats, the Linux, Windows, and temp-root positives, and the P2-1 and P2-3 cases. | Fixed: all added. |
| P3-10 | The Slice 1 evidence overstated what had landed. | Fixed: the Task 1.4 row now says Task 3.5 landed in `b9447c3` and the Task 8.4 clause and the Slice 1 ticks land with the Slice 2 commit. |

**Departures from the plan as first implemented, and the verdict on each.**

| # | Departure | Verdict |
| --- | --- | --- |
| 1 | Extra assignment forms (`"key" => "value"`, `key = "value"`); an unquoted value counts only as the last token; backticks never belong to a value | Stands, refined by P2-1, P2-2, and P3-3 |
| 2 | Index-row agreement read from any cell split on `\|` and `/` | Replaced by positional columns and first-link keying (P3-1) |
| 3 | Decision records also allowed `http:` | Rejected: `https:` only (P3-2) |
| 4 | Extras diagnostics filed against `mix.exs`, so slice-scoped `--paths` gates are not blocked by the Slice 5 extras edit | Judged acceptable by the reviewer; P2-3 applies the same principle to the missing index |
| 5 | Leading pnpm flags other than `--filter`, `-F`, and `--version` fail | Stands, with `--filter=pkg` support and "unsupported pnpm flag" wording (P3-5) |
| 6 | `--paths` with no prefix is an error (exit 2) | Judged acceptable by the reviewer |
| 7 | The machine-local and secret scope also covers `.yml` under `openspec/` | Judged acceptable by the reviewer |
| 8 | This design's URL-credential example uses `<password>` | Judged acceptable by the reviewer |

**Findings and dispositions (round 2).** The round-2 rereview verified all 13 round-1 items fixed and raised:

| ID | Finding | Disposition |
| --- | --- | --- |
| P2-R1 | The round-1 `:` lookbehind (P3-6) stopped `PATH`-style home paths after a colon from being flagged. | Fixed: only a single drive letter (`\b[A-Za-z]:`) is excluded. Test: `PATH` entries for macOS and Linux homes are flagged, and a Windows profile path is still reported once, as Windows. |
| P2-R2 | A bare home path followed by whitespace was missed. | Fixed: whitespace ends a home path. Test: `cd <home> && ls` and `HOME=<home> npm test` are flagged. |
| P3-A | The Markdown prose skip also skipped `${...}` values, and indented code and front matter were treated as prose. | Fixed: `${...}` values count everywhere; indented code blocks outside lists and YAML front matter count as code. Tests: a prose shell default is flagged, front matter and an indented block are flagged, and a nested list item is not. |
| P3-B | Commands run through `docker compose exec\|run` were not in command position. | Fixed: the inner command after `[flags] <service>` is checked. Test: unknown inner commands are flagged, and a known one with `--profile` and `-e` flags passes. |
| P3-C | A record listed twice in the index was not reported. | Fixed: duplicate rows fail. Test added. |

Writing this evidence also exercised the checker: an early draft quoted literal home paths and a prose credential example, `check:docs` flagged them, and the text was reworded.

**Round 3:** No material findings; nits folded. Task 2.6 review closed. The three nits:

| ID | Nit | Disposition |
| --- | --- | --- |
| N1 | A document opening with a `---` horizontal rule was treated as front matter, which could hide violations. | Folded: front matter needs a YAML `key:` line right after the opening `---`. Test: a leading rule hides nothing. |
| N2 | The Docker parser missed flag values such as `-w /app`, an `env VAR=x` prefix, and `docker-compose`. | Folded: any non-flag token may be a run or exec flag value, `env` may precede the inner command, and the hyphenated form is accepted. Tests added. |
| N3 | Indented code blocks were code only for the secrets rule. | Folded: they yield no links, anchors, code spans, or commands. Test added. The current tree has no indented code blocks, so no existing check was lost. |

**Validation after the round-2 fixes:** `pnpm run test:docs` (64 tests, 64 pass); `pnpm run check:docs` (fails with the same 4 retired-corpus worklist violations, as expected); `pnpm run test:openspec-governance` (76 pass); `pnpm run check:openspec` (passed); strict validation of this change and the umbrella (valid); and `git diff --check` (clean).

**Final validation after the round-3 nits:** `pnpm run test:docs` (67 tests, 67 pass); `pnpm run check:docs` (fails with the same 4 retired-corpus worklist violations, as expected before curation); `pnpm run test:openspec-governance` (76 pass); `pnpm run check:openspec` (passed); strict validation of this change and the umbrella (valid); and `git diff --check` (clean).

**Closeout:** Tasks 2.1-2.6 are complete. After the clean rereview they were ticked, and the orchestrator committed Slices 1 and 2 together, with Task 1.4, as `2666483`.

### Slice 3 Implementation Review Evidence

**Reviewer lane:** independent decision-record review (Task 3.5), two rounds. Round 1 found 2 P2s and 7 P3s, all fixed; round 2 found no material findings and three nits, folded. The details are under Task 3.5 Review Evidence in Fact Verification Evidence: Decision Records.

**Validation.** Re-run on 2026-11-13 in a temporary detached checkout of the Slice 3 commit `8f2ad6a`, outside the repository and removed afterwards, using dependencies from a frozen install of the unchanged lockfile:

| Check | Result |
| --- | --- |
| `pnpm run check:docs --paths docs/decisions/` (the slice gate) | "Documentation checks passed." |
| `pnpm run check:docs` (whole tree, for context only) | 9 expected violations: the 4 retired-corpus worklist items Slices 5 and 6 remove, and 5 `basenames` findings filed against `mix.exs` for the new decision files, which the Slice 5 `extras` edit resolves (Slice 2 departure 4) |
| `pnpm run test:docs` | 67 tests, 67 pass, 0 fail |
| `pnpm run test:openspec-governance` | 76 tests, 76 pass, 0 fail |
| `pnpm run check:openspec` | "OpenSpec governance checks passed." (2 changes and 12 specs valid) |
| `pnpm exec openspec validate curate-current-state-documentation --strict` | Valid |
| `git diff --check 2666483 8f2ad6a` | Clean |

### Slice 4 Implementation Review Evidence

**Reviewer lane:** independent guide review (Task 4.6), two rounds, sampling about 75 of the 103 Fact Verification Evidence rows. Round 1 found 2 P2s and 4 P3s, all fixed, with rows G104-G108 added; round 2 found no material findings and two nits, folded. The details are under Task 4.6 Review Evidence in Fact Verification Evidence: Guides, and the source-commit records are in Slice 4 Source Records.

**Validation.** Re-run on 2026-11-13 in a temporary detached checkout of the Slice 4 commit `585e22b`, set up and removed the same way:

| Check | Result |
| --- | --- |
| `pnpm run check:docs --paths docs/development/ docs/operations/` (the slice gate) | "Documentation checks passed." |
| `pnpm run check:docs` (whole tree, for context only) | 13 expected violations: the same 4 retired-corpus items, and 9 `basenames` findings against `mix.exs` for the decision files and the four guides, which the Slice 5 `extras` edit resolves |
| `pnpm run test:docs` | 67 tests, 67 pass, 0 fail |
| `pnpm run test:openspec-governance` | 76 tests, 76 pass, 0 fail |
| `pnpm run check:openspec` | "OpenSpec governance checks passed." (2 changes and 12 specs valid) |
| `pnpm exec openspec validate curate-current-state-documentation --strict` | Valid |
| `git diff --check 8f2ad6a 585e22b` | Clean |

### Slice 5 Implementation Review Evidence

- Round 1 (independent Task 5.8 reviewer): outlines, authority-map rows, restructure-map coverage, the dropped-fact judgments, the OAuth-grant correction, the `AGENTS.md`, CI, and `mix.exs` edits, and status vocabulary held up. Findings: P2-1 Known Gaps lacked stack labels; P2-2 Decision 10's shared-spot list missed the architecture Status And Scope target bullet and the target-operations Local Security Boundary principal bullet. P3s: Phoenix PKCE wording, locale order and four unrecorded drops, authority-map directories, the `e2e` profile's `catalog-bootstrap`. All fixed; the dropped facts were verified and restored rather than recorded.
- Round 2: no material findings. One wording nit (lands ordering in role grouping) folded by the orchestrator. The identity lane was told to retarget its Tasks 3.8 and 7.5 to the new shared spots.
- `mix precommit` with the pinned toolchain (Elixir 1.19.5, OTP 28) and a disposable PostgreSQL on loopback: 881 tests, 0 failures.

**Validation.** The `mix docs` gate is in Slice 5 Carry-Forward And ExDoc Evidence. The rest was re-run on 2026-11-13 in a temporary detached checkout of the Slice 5 commit `794c651`, outside the repository and removed afterwards:

| Check | Result |
| --- | --- |
| `pnpm run check:docs` (whole tree, the slice gate) | "Documentation checks passed." |
| `pnpm run test:docs` | 67 tests, 67 pass, 0 fail |
| `pnpm run test:openspec-governance` | 76 tests, 76 pass, 0 fail |
| `pnpm run check:openspec` | "OpenSpec governance checks passed." (2 changes and 12 specs valid) |
| `pnpm exec openspec validate curate-current-state-documentation --strict` | Valid |
| `pnpm exec openspec validate --specs --strict --no-interactive` | 12 passed, 0 failed |
| `pnpm exec openspec validate --all --strict --no-interactive` | 14 passed, 0 failed |
| `git diff --check 585e22b 794c651` | Clean |
| Frozen lockfile: `git diff --quiet b9447c3 f1458dc -- pnpm-lock.yaml` | Exit 0: the lockfile is unchanged across the whole change (also through `c77f470`). `package.json` gained only the `check:docs` and `test:docs` scripts. |
| Frozen lockfile: `pnpm install --frozen-lockfile --ignore-scripts` in the fresh `794c651` checkout, with no `node_modules` | Exit 0 with pnpm 10.17.1: 515 packages resolved and reused from the store, 0 downloaded. The lockfile's SHA-256 was identical before and after. |

### Slice 6 Implementation Review Evidence

Tasks 6.1-6.4, run in the Slice 6 worktree on top of commit `794c651`. Task 6.5 review closed below.

**Task 6.1 inbound-reference scan, before any deletion.** `git grep -n -I -E` for the `.artifacts` timeline path, `docs/catalog-source-roadmap.md`, `docs/planning` (which covers the six planning paths), and `legacy-planning-manifest`, excluding `openspec/changes/archive/**`, `openspec/specs/openspec-change-governance/spec.md`, `scripts/check_openspec_governance*.mjs`, `scripts/check_docs*.mjs`, `openspec/changes/modernize-grimoire-platform/**`, and this change. Every match was inside a file this slice deletes: cross-references among the five planning owner plans, and the manifest's own eight lines. No current document, script, or configuration file matched. The interim `AGENTS.md` sentence from Slice 5 names no path, so it did not match. Before deleting, `shasum -a 256 -c openspec/legacy-planning-manifest.sha256` reported `OK` for all eight canonical files, so the deletion set is byte-exact.

**Task 6.2 staged retirement.** `git rm` of the eight canonical files and `openspec/legacy-planning-manifest.sha256`, which were the only tracked files under `.artifacts/` and `docs/planning/`, plus the final `AGENTS.md` legacy sentence from Decision 9: "The retired legacy planning corpus is permanently denied by the governance checker; do not recreate, copy, or cite it as authority." The rest of that bullet ("Do not create a bespoke owner plan, …") is unchanged. Nothing else is staged apart from this change's `tasks.md` checkboxes and this evidence.

**Task 6.3 zero-exception proof.**

1. After `git rm`, neither `docs/planning` nor `.artifacts` exists on disk in the worktree. No ignored file kept either alive, so nothing needed removing. The main checkout holds only the tracked legacy files in those directories, with no ignored extras, so the fast-forward leaves no leftover there either.
2. With the manifest absent, `pnpm run test:openspec-governance` gave 76 pass, 0 fail, and `pnpm run check:openspec` passed ("OpenSpec governance checks passed.", strict validation 12 passed, 0 failed). The checker takes its zero-exception branch whenever the manifest is missing.
3. Probe in a temporary copy outside the repository: the staged tree was exported with `git checkout-index`, put in a throwaway Git repository with the worktree's `node_modules` linked in, and checked with `pnpm run check:openspec`. Without `docs/planning` it passed (exit 0). With an empty `docs/planning` directory it failed (exit 1): "zero-exception mode requires the docs/planning root itself to be absent". The probe copy was deleted afterwards.

**Task 6.4 validation on the staged tree.**

| Check | Result |
| --- | --- |
| Inbound-reference scan (Task 6.1 patterns and exclusions, `git grep --cached`) | No matches (exit 1) |
| Runtime-reference scan (same patterns over `src`, `tests`, `e2e`, `scripts/target`, `Dockerfile*`, `*compose*.yml`, `.github`, `mix.exs`, `git grep --cached`) | No matches (exit 1) |
| `pnpm run check:docs` | "Documentation checks passed." |
| `pnpm run test:docs` | 67 pass, 0 fail |
| `pnpm run test:openspec-governance` | 76 pass, 0 fail |
| `pnpm run check:openspec` | Passed, in zero-exception mode |
| `pnpm exec openspec validate curate-current-state-documentation --strict` | Valid |
| `pnpm exec openspec validate --specs --strict --no-interactive` | 12 passed, 0 failed |
| `mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- mix precommit` | Exit 0: formatting unchanged, compile with warnings as errors clean, Credo "found no issues", 881 tests, 0 failures. It ran against a disposable `postgres:16-alpine` container, `grimoire-precommit-pg-s6`, published on `127.0.0.1:5432` and removed afterwards. No other container, Compose project, or volume was touched. |
| `git diff --cached --check` | Clean |

**Task 6.5 independent review (Slice 6 staged-diff lane, 2026-11-13).** A fresh reviewer checked the exact staged diff against Decision 9, the Validation Plan, and Tasks 6.1-6.5:
- Scope is exactly the nine deletions, the one `AGENTS.md` sentence, and this change's evidence and checkboxes.
- The deleted paths and blobs match the base manifest's paths and SHA-256 values byte for byte.
- The `AGENTS.md` sentence matches Decision 9 verbatim.
- The staged tree has no remaining path or basename reference outside the allowed history, governance, and checker locations.
- In a temporary export, `check:openspec` passed in zero-exception mode. It failed for an empty `docs/planning` and for a copied roadmap, and passed again with the manifest restored.
- The evidence claims hold.

Verdict: no material findings. The two nits (evidence heading order inherited from earlier slices, and the prefix pattern covering the six planning paths) need no change.

### Slice 7 Final-Tree Validation Evidence

Task 7.3 first ran on `f1458dc` plus this slice's evidence and checkbox edits: every check passed, with `mix docs` at 45 records and `--all` at 14 items. Task 7.4 round 1 then found four material problems and several nits. The tree was rebased onto `c77f470`, which adds the active `establish-dotnet-identity` change, the fixes below were made, and Task 7.3 was run again on that tree. Task 7.4 stays open until the rereview.

**Task 7.4 round 1 fixes.**

| ID | Finding | Fix |
| --- | --- | --- |
| M1 | `docs/architecture.md` said `analytics_access` is not stored. Migration `20260401001000_add_analytics_access_to_users.exs` line 6 adds the column, and no migration drops it. | The Phoenix Data Model now says the column is still stored but superseded, and the `User` schema maps a virtual field derived from the tier. Row E32 cites the migrations. |
| M2 | Target health, catalog state, and diagnostics were written out in full in both the architecture doc and the operations guide, and the read-only-session sentence appeared in both. | `### Target Health And Catalog State` and `### Target Diagnostics` are now short summaries that link `docs/operations/target-operations.md` and the spec. The read-only-session sentence lives only in the guide's Local Security Boundary, which the architecture roles table links. Spec links were added where the docs restate a requirement: Separate Liveness, Readiness, and Catalog Compatibility and Structured Redacted Local Diagnostics (architecture), Structured Redacted Local Diagnostics and Local Reset and Recovery Boundaries (target operations), and Compact Target Validation Gate (target development). The identity-owned grant-step paragraph, the Diagnostics event-table rows, and the `1900` reason bullet were left as they were. |
| M3 | Slices 3 and 4 had no implementation-review evidence, Slice 5's record lacked its validation results, and there was no frozen-lockfile proof. | Added Slice 3 and Slice 4 Implementation Review Evidence and completed Slice 5's, with results re-run in temporary checkouts of `8f2ad6a`, `585e22b`, and `794c651`. The frozen-lockfile proof is in Slice 5's table. |
| M4 | The Slice 7 table predated the rebase. | Re-run below on the rebased tree. |
| Nits | 0003 planning wording; a link-free reference to the unopened `migrate-catalog-read-api` child; an untrue offline-browsing claim; evidence order, heading levels, and a repeated closeout sentence; the unrecorded pruning order | 0003 no longer says a target slice "carried" the validation. Architecture links the umbrella child table for `migrate-catalog-read-api`. `phoenix-development.md` says bootstrap and seed loading need no network, while browsing loads card images and mana-symbol SVGs from Scryfall. Implementation Review Evidence now runs Slice 2 to Slice 7, all at the same heading level, and the repeated sentence is gone. The pruning ordering departure is recorded in Host-Local Pruning Evidence. |

**Restructure-map departure.** Decision 7's restructure map carried the architecture Health and Catalog State and Structured Diagnostics subsections into the matching `### Target …` sections unchanged (row E43). The M2 trim departs from that map. The governing requirement, Explicit Documentation Authorities in this change's spec, makes `docs/operations/**` the owner of health and diagnostics and says a current document summarizes and links a requirement instead of restating it. Where the spec and the design's map disagree, the spec governs.

**Task 7.3 re-run on the rebased tree** (`c77f470` plus the uncommitted Slice 7 and Task 7.4 edits), 2026-11-13:

| Check | Result |
| --- | --- |
| `pnpm run test:docs` | 67 tests, 67 pass, 0 fail |
| `pnpm run check:docs` | "Documentation checks passed." (whole tree, zero violations) |
| `pnpm run test:openspec-governance` | 76 tests, 76 pass, 0 fail |
| `pnpm run check:openspec` | "OpenSpec governance checks passed." (zero-exception mode, manifest absent; 3 changes and 12 specs valid) |
| Strict validation of the active changes | `curate-current-state-documentation`, `modernize-grimoire-platform`, and `establish-dotnet-identity` all valid |
| Strict validation of the main specs | `pnpm exec openspec validate --specs --strict --no-interactive`: 12 passed, 0 failed |
| Strict validation of everything | `pnpm exec openspec validate --all --strict --no-interactive`: 15 passed, 0 failed |
| `MIX_ENV=dev mix compile`, then `MIX_ENV=dev mix docs` (pinned `mise exec elixir@1.19.5-otp-28 erlang@28.4.2 --`, output outside the repository) | Both exit 0. Decision 11 gate: 112 raw warnings, 51 records after de-duplication. The 6 records beyond the earlier 45 are the new spec and umbrella-design links: 3 in `docs/architecture.md`, 2 in `docs/operations/target-operations.md`, and 1 in `docs/development/target-development.md`. All 51 target paths under `openspec/` (exception category 1); 0 records outside the exception list; 0 missing-roadmap records. All 12 extras pages are generated, `index.html` redirects to `readme.html`, the new `target-operations.html#health-endpoints`, `#diagnostics`, and `#local-security-boundary` links land on existing anchors, and no extras link resolves to a missing page or a raw `.md` file apart from links under `openspec/` and ExDoc's own "Copy Markdown" controls. No `doc/` folder was created in the worktree. |
| `mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- mix precommit` | Exit 0: formatting unchanged, compile with warnings as errors clean, Credo "found no issues", 881 tests, 0 failures. It ran against a disposable `postgres:16-alpine` container, `grimoire-precommit-pg-s7b`, on `127.0.0.1:5432`, removed afterwards; no other container, Compose project, or volume was touched. |
| `git diff --check` | Clean |
| Hygiene: machine-local paths (`git grep`, untracked files included, over `README.md`, `AGENTS.md`, `docs`, `openspec`, archives included, for macOS and Linux home roots, Windows profile paths, per-user and session temp roots, and absolute `file:` URLs) | No matches |
| Hygiene: known secret formats (PEM private-key headers, GitHub, AWS, Slack, and OpenAI-style token prefixes, JWTs), same scope | No matches |
| Hygiene: credential-style assignments and URL credentials, same scope | Hits are only the documented local `postgres` default, `<password>` placeholders, and Decision 8's prose grammar examples ("Secret: Rotation", "Password: Accepted"). None is a credential. |

### Integrated Implementation Review Evidence

- **Reviewer lane:** independent broad implementation and evidence review (Task 7.4), 2026-11-13.
- **Round 1:** four material findings (M1 `analytics_access` wording, M2 duplicated target health and diagnostics content without spec links, M3 missing slice evidence records, M4 stale final-tree evidence) and nits, all fixed as recorded above.
- **Round 2:** verified every round-1 fix and found one regression. The M2 trim had dropped the fact that the Problem Details writer falls back to `application/problem+json` even for an `Accept: text/html` request (`src/backend/Grimoire.Server/Http/TargetProblemResults.cs`). The orchestrator restored it in the target-operations Problem Details bullet, together with the nit naming SHA-256 as the connection identity hash (`LegacyCatalogConnectionProvider.cs`), and removed a double blank line. The reviewer had already stated that restoring that sentence leaves no further material findings.
- **Verdict:** no further material findings.

### Integrated Evidence And Accepted Limitations

- **Integrated result:** Slices 1-7 landed as signed commits `b9447c3`, `2666483`, `8f2ad6a`, `585e22b`, `794c651`, `f1458dc`, and this archive-ready commit. Every slice passed its own gate and independent review. The final tree passes the Task 7.3 checks as refreshed above, and the broad review closed with no further material findings.
- **Host-local pruning:** all three proven items were deleted with the owner's explicit approval on 2026-11-13, freeing about 17 GB, as recorded under Host-Local Pruning Evidence. Past Scryfall daily snapshots and the recognition artifacts are lost for good, which the owner accepted. The next daily pricing run downloads one current bulk file of about 540 MB again.
- **Accepted limitation, CI:** the new `check:docs` and `test:docs` CI steps have run only locally. The first GitHub Actions run happens after the owner pushes; nothing here pushes.
- **Accepted limitation, shared target passages:** the architecture `### Target Persistence And Database Roles` grant-step text and the target-operations `## Diagnostics` event-table rows still describe the bootstrap web-role skip and event `1203`. They are true for today's code. `establish-dotnet-identity` Task 2.4 rewrites them in the same commit that changes that behavior.
