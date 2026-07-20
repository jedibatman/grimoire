## Context

Grimoire currently has no normative stack-neutral product specification. Phoenix code, Ecto schema, generated OpenAPI, ExUnit and Playwright tests, deterministic catalog/rules fixtures, and reproducible local runtime observations collectively describe the product, but those sources disagree at several edges. The frozen legacy planning corpus is non-authoritative and mixes implemented facts with stale counts, completed chronology, and unimplemented intent.

Gate 0 selected the Compose PostgreSQL database as the durable local source, proved a fresh PostgreSQL 16 restore without mutating the canonical store, characterized routes and OAuth state, and recorded current browser and API contradictions. This child consumes only sanitized evidence and does not start the application against canonical data. One bounded exception permits direct access to the existing PostgreSQL container for an aggregate-only per-copy invariant query inside an explicit read-only transaction. The task records whether that container was initially running, starts it only when initially stopped, verifies the selected canonical database and read-only transaction, retains only the sanitized count, rolls back, closes the direct database connection, and stops the container only when the task started it. It must fail closed on any lifecycle/query error and must not retain copied rows, credentials, local paths, or secret-bearing dumps.

The eight capability deltas are the parity boundary for later .NET/Vue children. After normal archive sync, they become current normative authority; implementation, generated contracts, and tests become evidence that either conforms or exposes a defect requiring an explicit correction/change.

## Goals / Non-Goals

**Goals:**

- Establish eight reviewed, stack-neutral current-capability specifications.
- Describe observable behavior, authorization, durability, determinism, unsupported boundaries, and public contracts precisely enough for differential migration tests.
- Trace every requirement to repository-relative code, schema, contract, test, fixture, or sanitized Gate-0 evidence.
- Resolve contradictions explicitly without converting stale plans, dynamic local data, implementation accidents, or known security defects into desired behavior.
- Preserve the known public card-update compatibility seam and other verified user-visible behavior while leaving documented acceptance gaps visible.
- Archive normally so all eight capabilities enter `openspec/specs/**` together.

**Non-Goals:**

- Changing Phoenix, PostgreSQL, Docker, dependencies, routes, credentials, tests, generated OpenAPI, or local data.
- Correcting the weak signing key, public OpenAPI drift, brittle browser assertions, or any other known defect in this child.
- Specifying .NET, Vue, EF Core, OpenIddict, Hangfire, or migration architecture.
- Making exact local row counts, catalog snapshots, UI copy, latency measurements, framework/module names, or historical task status normative.
- Claiming complete Magic rules support, browser coverage that was not exercised, or compatibility clients that were not found.
- Reconstructing bespoke plans as OpenSpec history or creating new work from unfinished historical intent.

## Decisions

### 1. Evidence precedence is explicit and conflict-aware

Evidence is evaluated in this order for a claimed current behavior:

1. reproducible black-box behavior on a scratch restore or a deterministic pure fixture;
2. executable tests that assert the same behavior;
3. implementation and schema paths that explain the behavior;
4. generated public contracts for wire syntax;
5. current explanatory documentation;
6. frozen legacy plans as discovery prompts only.

Higher-ranked evidence does not automatically erase a conflict. The evidence index records the contradiction and its disposition. A generated document that omits an implemented route is not treated as proof that the route is absent; a stale test expectation is not treated as desired behavior when current implementation and repeatable runtime behavior agree otherwise. Historical intent enters no requirement unless current implementation evidence independently verifies it.

Alternative considered: copy current plans and generated OpenAPI into specs. Rejected because both contain demonstrated drift and would make provenance less trustworthy than the sources they summarize.

### 2. Normative behavior is separated from defects and ephemera

A behavior enters a capability requirement only when it is stable, externally or cross-subsystem observable, and supported by sufficient current evidence. The child uses these dispositions:

| Disposition | Treatment |
| --- | --- |
| `verified` | encode as a requirement and trace to executable/current evidence |
| `verified-limitation` | encode an explicit unsupported, local-only, ephemeral, or partial-conformance boundary |
| `known-gap` | record in evidence and the owning later-child gate; do not claim current conformance that does not exist |
| `non-normative` | retain only as evidence context, or omit when it is dynamic, historical, local-personal, or implementation-specific |
| `intent-only` | exclude; any future work requires a new OpenSpec proposal |

The current RSA-1024 key is a blocking defect and evidence for `rotate-oidc-signing-credentials`, not a baseline requirement. Exact local counts and performance measurements remain in Gate-0 evidence, not capability requirements. The two card-update verbs and their shared partial-merge behavior are verified runtime compatibility and therefore are baseline behavior; generated-document parity remains a known gap owned by the collection migration gate.

Alternative considered: specify only behavior already perfect across code, tests, and generated contracts. Rejected because it would silently delete real compatibility behavior precisely where a migration baseline is most valuable.

### 3. Capability boundaries prevent duplicated ownership

| Capability | Owns | Does not own |
| --- | --- | --- |
| `identity-and-access` | principals, account ceremonies, sessions/tokens, external identity linking, authorization roles/tiers, OAuth/OIDC provider behavior | domain-resource schemas or generic REST representation |
| `catalog-management` | normalized catalog concepts/prints, provenance, search/detail, readiness, deterministic seed/bootstrap | scheduling/retry mechanics for refresh operations |
| `collection-management` | owner-scoped copies/groups, validation, mutations, collection-facing valuation inputs | REST transport/auth envelope or aggregate operational dashboards |
| `analytics-and-operations` | analytics/freshness/entitlements, catalog/pricing operations, durable work/audit/diagnostics | normalized catalog read model or deck/rules semantics |
| `deck-management-and-import` | decks/commanders/zones, exact resolution, preview/apply modes, supported import grammar | playtest session orchestration or general rules execution |
| `mtg-rules-capabilities` | pure deterministic kernel, provenance, actions/replay/projection, providers/coverage, explicit unsupported behavior | authenticated session/browser orchestration |
| `commander-playtesting` | readiness, four-seat snapshots, ephemeral owner-scoped sessions, AI/session coordination, browser journey | underlying rules truth or durable deck editing |
| `public-api` | versioned path/method/schema/security/status contract | duplicating domain invariants already owned by another capability |

When a scenario crosses boundaries, one capability owns the semantic rule and the other owns only its transport or orchestration projection. Evidence may be shared; normative ownership is singular.

### 4. Requirements remain stack-neutral but preserve real wire contracts

Requirement text uses domain language and observable outcomes rather than Phoenix modules, Ecto queries, LiveView assigns, Oban workers, or future target components. Public paths, methods, OAuth parameters, scopes, status codes, import mode names, rules action identifiers, and supported file grammar remain exact where they are part of the user or automation contract.

Implementation-specific mechanisms may appear in the evidence index but not as normative architecture. Semantically relevant current properties—transactional mutation where verified, owner hiding, deterministic ordering, prunable execution history versus durable business audit, server authority, and process-restart loss—remain normative even when the future implementation mechanism changes. Concurrency, precondition, idempotency, or type-safety guarantees enter a spec only at the boundary current evidence actually enforces.

### 5. One non-secret evidence index makes verification reproducible

`fixtures/capability-evidence.json` is the child-owned evidence index. It records:

- schema version, observed Git commit, application source-tree object ID, and verification date;
- each exact capability, requirement title, and scenario title derived from the delta artifacts;
- a disposition and concise rationale for every scenario;
- repository-relative evidence entries with a kind (`code`, `schema`, `test`, `generated-contract`, `fixture`, `runtime-manifest`, or `command`) and stable symbol/test/operation identifiers where useful;
- known contradictions and the later child/gate that owns correction;
- a non-normative inventory for stale browser copy/navigation/data-count claims, dynamic local counts, performance results, and historical intent.

The index contains no row payloads, user identifiers, email addresses, bearer/session/token values, client secrets, private/public key material, ignored configuration values, secret-bearing digests derived from row contents, or machine-local absolute paths. Gate-0's performance manifest may be referenced repository-relatively rather than duplicated. Known gaps are separate non-normative entries with an owning later child/gate and evidence; they are never disguised as synced product requirements.

Line numbers are avoided because they drift without changing behavior. A repository-relative path plus symbol, route, test name, migration name, fixture digest, or command is the stable evidence unit. Every scenario must have at least two independent evidence kinds unless it is itself a generated wire-syntax assertion, a deliberately verified limitation, or another explicitly reviewed single-source boundary; every exception requires a rationale and reviewer approval.

The application immutability proof records the initial and final `HEAD` commit plus `HEAD:src` tree object ID and additionally requires zero staged diffs, zero unstaged diffs, and zero nonignored untracked files under `src/**`. Comparing only `HEAD:src` is insufficient because it cannot observe working-tree changes.

The only new canonical-data observation is executed through direct PostgreSQL tooling, never `mix run`, Phoenix, or another application process that could activate background work or the seven-day pruner. Before access, it records the exact canonical PostgreSQL container's running state; it starts that container only when initially stopped and restores that stopped state only when this task changed it. The fail-closed session confirms the selected database and that the transaction is read-only, runs `BEGIN TRANSACTION READ ONLY`, aggregates `cards` rows whose persisted `quantity IS DISTINCT FROM 1`, retains only that count and the repository-safe command/result description, then rolls back and disconnects. If any state, database, transaction, query, rollback, or disconnect check fails, the observation is invalid and cleanup restores only state changed by this task. All behavior tests use the disposable test database.

Alternative considered: prose-only citations inside each spec. Rejected because they would mix normative behavior with volatile implementation references and make completeness difficult to audit.

### 6. Browser evidence is bounded honestly

The baseline specifies only browser journeys supported by deterministic component/LiveView tests or successful current-browser evidence. Exact home-page copy, exact dataset cardinality, and pack-add redirect location are non-normative because Gate 0 proved the corresponding Playwright assertions stale. High-risk authenticated journeys that lack current real-browser proof are traced to their deterministic server-rendered/controller tests and labeled as lacking independent browser coverage; the later UI migration child must provide real-browser parity evidence before taking ownership.

No failing stale Playwright assertion is edited or blessed by this specs-only child. A requirement is omitted or narrowed when evidence cannot support it.

### 7. Plan and implementation/evidence reviews are separate gates

Planning completes when proposal, design, all eight deltas, and the task DAG strictly validate. Independent plan review uses at least these lanes:

- broad OpenSpec semantics, stack neutrality, and exact capability ownership;
- identity/security and public API compatibility;
- data/recovery plus catalog/collection/operations boundaries;
- rules/deck/playtest determinism and unsupported behavior.

After plan approval, apply work creates and audits the evidence index, runs targeted current tests/contracts plus full repository checks, and reconciles every requirement against evidence. Independent implementation/evidence review repeats the targeted lanes and verifies that no application/runtime mutation or secret-bearing artifact entered the change. Material findings are fixed and rereviewed to no further material feedback.

### 8. Normal archive sync is atomic

This is an enduring capability change. It must archive with normal OpenSpec sync; `--skip-specs` is prohibited. All eight deltas must be complete and reviewed before archive so the main capability set cannot enter a partially authoritative state. The archive move and all eight generated main specs are committed atomically, followed in the same coherent checkpoint by the umbrella Task 3.2 status update when validation confirms the synced state.

## Write Scope And Ownership

| Lane | Exact ownership | Boundary |
| --- | --- | --- |
| Orchestrator | proposal, design, tasks, `fixtures/capability-evidence.json`, umbrella Task 3.1/3.2 checkpoints, staging and commits | integrates evidence, controls shared task status, and performs all commits |
| Identity | `specs/identity-and-access/spec.md` | identity/account/provider behavior only |
| Catalog | `specs/catalog-management/spec.md` | normalized catalog/readiness/seed behavior only |
| Collection | `specs/collection-management/spec.md` | owner-scoped collection behavior only |
| Analytics/operations | `specs/analytics-and-operations/spec.md` | analytics, refresh/pricing work, audit and diagnostics only |
| Deck/import | `specs/deck-management-and-import/spec.md` | deck construction and import behavior only |
| Rules | `specs/mtg-rules-capabilities/spec.md` | pure rules/provenance/provider/coverage behavior only |
| Playtesting | `specs/commander-playtesting/spec.md` | playtest readiness/session/UI orchestration only |
| Public API | `specs/public-api/spec.md` | health and `/api/v1/**` transport contract only |

Capability lanes may work concurrently because their paths are disjoint. Contributors do not edit shared artifacts, application code, task checkboxes, or commits. The orchestrator resolves cross-capability overlap and requests targeted rereview.

## Plan Review Evidence

The apply-ready plan was reviewed on 2026-07-20 against application commit `33616c06fa31a95d9048921936d345b490b3eb49` and `src` tree `943f95fbbb032fd022ae6022e7bd11f709855e91`. Initial review and targeted rereview were distinct passes. Every material finding below was incorporated, and each lane then closed with no remaining P0/P1/P2 feedback.

| Review lane | Material feedback incorporated | Final disposition |
| --- | --- | --- |
| Broad OpenSpec semantics and ownership | Made scenario-level evidence mapping mandatory; removed duplicate capability ownership, target-framework language, migration/governance instructions, test-framework classifications, fixed-count evidence language, and stale-copy dispositions from enduring requirements. | Closed after exact integrated rereview; no further material feedback. |
| Identity, security, public API, and collection | Bounded UserInfo and retained-claim guarantees; separated third-party provider support from self-issuer filtering; kept entitlement semantics in their owning capability; separated wire contracts from domain invariants; fixed bracket-array syntax, PUT/PATCH compatibility, collection defaults, and malformed-wrapper `400` versus domain-validation `422` behavior. | Closed after exact integrated rereview; no further material feedback. |
| Data, recovery, catalog, collection, and operations | Preserved the canonical PostgreSQL container's initial state; made the aggregate query fail closed with database/read-only checks; separated durable audits from prunable work; corrected source-preparation audit behavior, uniqueness partitions, stale-discard/global-serialization limits, and application-source immutability proof. | Closed after exact integrated rereview; no further material feedback. |
| Deck/import, rules, and playtesting | Aligned every umbrella title; corrected Commander/banlist construction, parser/CSV composition, preview/apply and sequential-concurrency boundaries, readiness-versus-coverage fields, selected-table versus catalog fingerprints, action-log ownership, input enforcement, retained-hash replay, pre-action mutation detection, and browser-choice handling. | Closed after exact integrated rereview; no further material feedback. |

The final planning audit found eight capabilities, 74 unique requirement titles, 339 scenarios, and 23 exact umbrella references with no missing or duplicate titles. Strict child validation, pinned OpenSpec governance validation, and `git diff --check` passed. Initial and final planning provenance retained the same application commit and `src` tree, with zero staged diffs, unstaged diffs, or nonignored untracked files under `src/**`.

## Evidence Index Build Evidence

The evidence index was built on 2026-07-20 from application commit `446de0e94532b02882dd1d4ff75730a7ea201240` and unchanged `src` tree `943f95fbbb032fd022ae6022e7bd11f709855e91`. A derived-title audit compared the index with every requirement and scenario heading in all eight delta specs and found eight exact capability keys, 74 requirements, and 339 scenarios with no missing, duplicate, reordered, or additional titles.

The evidence-index checkpoint defined 31 evidence references. Task 3 added one sanitized command result, so all 32 current evidence-reference definitions are used. Each referenced repository path exists, is repository-relative, and contains no parent traversal. Their locators use exact symbols, test names, routes, migrations, manifest sections, fixture names, or JSON pointers rather than line numbers or semantic-summary anchors. Across the current scenario inventory, 19 reviewed single-source exceptions identify a specific missing independent assertion and 39 verified limitations describe an observable unsupported, partial, ephemeral, local-only, or not-independently-exercised boundary. Task 3 moved bracket-array filtering from a limitation to verified; implementation review removed the parser-composition exception after locating its fixture and made selected-table coverage's sequential fingerprint boundary explicit. The separate disposition inventories contain 37 known gaps with owning later changes and ten non-normative observations. The audit resolved inherited requirement defaults before checking each scenario, required at least two distinct evidence kinds unless the scenario carried one of those explicit exception dispositions, and found no unresolved reference identifiers.

The one permitted canonical-data observation used only the existing Compose PostgreSQL service and direct `psql`; no Phoenix, Mix, or application process was started. The exact database container was initially stopped, was started for the observation, selected `grimoire_dev`, confirmed a read-only transaction, returned an aggregate `cards.quantity IS DISTINCT FROM 1` count of zero, rolled back and disconnected, and was returned to its initially stopped state. The index retains only this sanitized lifecycle and aggregate result.

JSON parsing, evidence-kind, title/reference, path existence, repository-relative path, and secret/personal-data pattern checks passed. The evidence checkpoint also retained the same `HEAD:src` tree with zero staged diffs, unstaged diffs, or nonignored untracked files under `src/**`; strict OpenSpec, pinned governance, whitespace, and final application-source immutability checks are repeated immediately before the checkpoint commit.

Independent evidence review used four lanes, and each material correction received a targeted rereview against the integrated working tree:

| Review lane | Material feedback incorporated | Final disposition |
| --- | --- | --- |
| Broad structure, provenance, and hygiene | Added exact Compose project/service/container/volume plus disconnect/no-application lifecycle results; replaced fuzzy semantic anchors with exact locators; corrected symbol names, arities, and migration functions; removed exception markers from multi-kind evidence. | Closed after targeted rereview; no remaining P0/P1/P2 feedback. |
| Identity, security, and public API | Added dedicated provider/client and browser-theme sources; narrowed unproved wrapper/filter behavior; exposed runtime/OpenAPI PUT drift on operation enumeration; recorded pagination-prefix parsing as an owned gap; corrected provider and generated-contract locators. | Closed after targeted rereview; no remaining P0/P1/P2 feedback. |
| Catalog, collection, analytics, operations, and recovery | Narrowed cached-artifact and missing-set-metadata evidence; completed operator-seam and weekly-schedule references; made the canonical aggregate observation fully reproducible. | Closed after targeted rereview; no remaining P0/P1/P2 feedback. |
| Deck/import, rules, and playtesting | Added deterministic-scenario implementation/tests and the actual catalog resolver; corrected exact-resolution ownership plus deck/rules locator names and arities. | Closed after targeted rereview; no remaining P0/P1/P2 feedback. |

## Current Behavior Verification Evidence

Task-3 verification began at commit `c1027b491de0a1ee0c862696d49b5ecb2e37682f` with application source tree `943f95fbbb032fd022ae6022e7bd11f709855e91`. The exact PostgreSQL container was initially stopped, was started only as the test dependency, and was returned to stopped state after verification. Every application-driven probe used `MIX_ENV=test` and `grimoire_test`; no application process accessed `grimoire_dev`, and all probe-created rows were contained by SQL Sandbox checkout/checkin or an explicit transaction rollback.

Focused suites passed without application changes:

| Suite boundary | Result |
| --- | --- |
| Accounts, sessions, external OIDC, OAuth resource owners, provider endpoints, login, and settings | 185 passed, 0 failed |
| Catalog, collection, analytics, operations, deck/import, MTG rules, playtest, and relevant LiveViews | 538 passed, 0 failed |
| Health, public API, generated API specification, admin import, and JSON error controllers | 37 passed, 0 failed |
| Mobile collection flow | 6 passed, 0 failed |
| Focused total | 766 passed, 0 failed |

Bounded identity probes established the following sanitized outcomes:

- GET `/openid/userinfo` without a token returns `401`, an empty body, and exact `WWW-Authenticate` value `error="invalid_request", error_description="Invalid bearer from Authorization header."`; the challenge has no `Bearer` scheme.
- Confirmed and unconfirmed users both receive `200` UserInfo documents with keys `email`, `email_verified`, and `sub`, and both documents report `email_verified=true`. This is retained as a known assurance defect rather than desired migration behavior.
- Signing and verifying an external-link approval state retains only `email`, `email_verified`, `issuer`, `provider`, and `subject`; it does not retain the complete returned claims map.
- A temporarily configured upstream provider whose issuer equals the first-party issuer is returned by provider discovery, confirming that no self-issuer filter currently exists. The process environment was restored after the probe.

Runtime enumeration found these 12 bounded REST operations: `GET /api/health`; `GET /api/v1/cards`; `POST /api/v1/cards`; `GET /api/v1/cards/{id}`; `PUT /api/v1/cards/{id}`; `PATCH /api/v1/cards/{id}`; `DELETE /api/v1/cards/{id}`; `GET /api/v1/catalog/mtg/cards`; `GET /api/v1/catalog/mtg/cards/{id}`; `GET /api/v1/catalog/mtg/cards/{id}/prints`; `GET /api/v1/catalog/mtg/prints/{id}`; and `POST /api/v1/admin/catalog/mtg/import`. The generated OpenAPI document contains the same set except `PUT /api/v1/cards/{id}`, leaving 12 runtime operations versus 11 generated operations and no generated-only operation.

The catalog endpoint returned both fixture matches for `sets[]=M11&sets[]=DMU`, while `sets=M11&sets=DMU` decoded to the last scalar and returned only the `DMU` match. Direct query decoding likewise produced an array for bracket keys and one last scalar for repeated unbracketed keys. A `page=2junk` request selected page 2, confirming the non-normative prefix-parsing behavior retained as an owned robustness gap rather than a baseline guarantee.

Actual POST, PUT, and PATCH endpoint probes distinguished transport parsing from domain validation: a missing wrapper, a string-valued wrapper, and malformed JSON reached the Plug-level `400` boundary, while a present object with collection-invalid fields returned `422` with an `errors` map. Direct endpoint invocation raised the corresponding Plug exception for the `400` cases, so the exact rendered `400` JSON envelope remains a verified limitation and known contract gap rather than a claimed fixture-backed shape.

The tracked Playwright inventory contains 18 Chromium tests run with one worker: five smoke tests, 12 catalog tests, and one mobile collection test. Gate 0's representative six-test run unambiguously covered all five smoke tests plus the single mobile test: stylesheet delivery, Swagger, theme, and sticky-header behavior passed; exact home copy and pack-add navigation failed as stale assertions. The full 12-test catalog group has no current run-level proof. The non-normative inventory therefore explicitly withholds browser claims for account/session/OAuth/external-OIDC; admin, jobs, analytics, freshness, catalog, and pricing operations; collection CRUD, grouping, valuation, and owner isolation; deck CRUD, commander, and import; playtest readiness, start, actions, choices, secrecy, reload, and invalidation; and the complete catalog-browser group. Ignored historical HTML reports are not evidence.

The full `mix precommit` gate then completed with zero Credo issues and 777 passing ExUnit tests. Expected negative-path logs and the existing Elixir 1.20 `File.stream!/3` deprecation appeared without failures; because this child is behavior-preserving, remediation remains future implementation work.

The Task-3 closeout reran all 76 governance unit tests, the pinned governance check for both active changes and the main governance spec, strict validation for this child, and strict main-spec validation. At that checkpoint, the evidence audit found eight capabilities, 74 requirements, 339 scenarios, 32 used evidence references, 20 reviewed single-source exceptions, 38 verified limitations, 36 known gaps, and ten non-normative observations, with exact spec/index title order and no unresolved references. JSON parsing, repository-relative path and link-pattern checks, secret/personal-data patterns, and `git diff --check` passed. Final provenance remained HEAD `c1027b491de0a1ee0c862696d49b5ecb2e37682f` and `HEAD:src` `943f95fbbb032fd022ae6022e7bd11f709855e91`, with zero staged or unstaged `src/**` diffs, zero nonignored untracked `src/**` files, and the task-started database container stopped.

## Implementation And Evidence Review Closeout

Independent implementation/evidence review used the same four domain lanes as plan review but began from the committed Task-3 packet at `3cef98f`. Material findings were corrected in the child artifacts only, and every affected lane performed a targeted rereview. A final broad integrated rereview checked the combined corrections. All lanes closed with no remaining P0/P1/P2 feedback.

| Review lane | Material feedback incorporated | Final disposition |
| --- | --- | --- |
| Broad completeness, provenance, and hygiene | The initial packet was clean. The integrated rereview reconciled all eight capabilities, title order, dispositions, evidence references, later-child owners, repository-relative paths, source immutability, stopped-container state, and task truthfulness after the specialist corrections. | Closed after integrated rereview; no remaining P0/P1/P2 feedback. |
| Identity, security, and public API | Removed an unverified strict whole-string pagination guarantee. Valid positive integers plus absent/nonpositive behavior remain normative; the observed positive-prefix parsing of other values remains non-normative and owned as a robustness gap. | Closed after targeted rereview; no remaining P0/P1/P2 feedback. |
| Data, recovery, catalog, collection, analytics, and operations | Limited retryable worker/audit finalization to domain paths that actually finalize the audit; retained source-preparation's unfinished-audit boundary; cited all catalog/pricing/signal worker uniqueness declarations; and added exact Accounts/User/tier migration/UserAuth/analytics/recovery-command code and test locators. | Closed after targeted rereview; no remaining P0/P1/P2 feedback. |
| Deck/import, rules, playtesting, and browser evidence | Bounded AI inputs to published options plus the verified viewer-visible-hand fallback; made readiness/startup's independent-load boundary normative; narrowed parser composition to foil/caret versus later bracketed-category behavior and cited its fixture; and recorded selected-table coverage's sequential provenance TOCTOU as a verified limitation with an owning gap. | Closed after two targeted cross-checks and integrated lane rereview; no remaining P0/P1/P2 feedback. |

## OpenSpec Verification Closeout

The formal verification workflow projected all deltas through OpenSpec and independently reconciled them to the evidence index. OpenSpec reported all planning artifacts complete; the projected change contains 74 requirements and 339 scenarios, exactly matching eight indexed capabilities with no missing, duplicate, reordered, or additional titles. The final evidence graph contains 32 defined-and-used references, 19 reviewed single-source exceptions, 39 verified limitations, 37 known gaps assigned to nine valid later-child owners, and ten non-normative observations. Every verified single-kind scenario has an explicit reviewed exception; every referenced identifier resolves; and every repository path exists without traversal or machine-local syntax.

Strict child and strict main-spec validation passed. The pinned governance validator passed both active changes plus the main governance spec, and all 76 governance unit tests passed. JSON parsing, evidence inheritance/disposition rules, owner mapping, repository-relative path/link patterns, secret/personal-data patterns, and `git diff --check` passed. The previously completed behavior gate remains zero Credo findings and 777 passing ExUnit tests.

Verification began from Task-3 commit `3cef98f` and retained application source tree `943f95fbbb032fd022ae6022e7bd11f709855e91`. The final pre-archive working tree changes only this child: no staged or unstaged `src/**` diff and no nonignored untracked `src/**` file exists. All application probes used `grimoire_test` with rollback/checkin; the only canonical-data observation remains the earlier aggregate-only read-only transaction; no credential or secret value was retained; and the task-started PostgreSQL container is stopped. The verification verdict is PASS with no remaining correctness or design-coherence issue, and the child is ready for normal archive sync without `--skip-specs`.

## Risks / Trade-offs

- **A current implementation accident becomes permanent behavior** → require stable observable value, multiple evidence kinds, explicit reviewer scrutiny, and known-gap/non-normative dispositions.
- **A desired migration improvement is mistaken for current behavior** → exclude target-stack language and future intent; later changes modify the synced capability explicitly.
- **Known defects make the baseline look nonconformant immediately** → specify verified behavior, record contract/security/test gaps separately, and assign correction to the existing blocking child/gate.
- **Eight specs duplicate or contradict each other** → use singular capability ownership, cross-capability integration review, and strict title/evidence reconciliation.
- **Dynamic local data leaks into normative specs or Git** → prohibit row payloads and personal/secret values; retain only sanitized shapes and repository-relative evidence.
- **Stale browser tests create false UI requirements** → mark exact copy/navigation/cardinality assertions non-normative and require deterministic evidence for every retained journey.
- **Rules coverage is overstated** → require explicit partial-conformance and unsupported outcomes; generated coverage inventories are evidence, not universal-support claims.
- **The child becomes too large to audit** → commit apply-ready planning separately, then evidence/spec corrections, then normal archive sync as coherent reviewed boundaries.

## Migration Plan

1. Complete proposal, design, eight capability deltas, and tasks from repository evidence only.
2. Strictly validate and run the four plan-review lanes; fix and rereview to no material feedback.
3. Commit the approved, apply-ready child and update umbrella Task 3.1 in the same coherent planning checkpoint.
4. Build `fixtures/capability-evidence.json`, reconcile every exact requirement and scenario title plus every contradiction, and run targeted domain, API, auth, rules, server-rendered browser, generated-contract, and browser-evidence checks without changing current behavior.
5. Run governance, strict child/main validation, `mix precommit`, JSON/path/secret hygiene, and the commit/tree plus staged/unstaged/untracked application-source immutability checks.
6. Complete independent implementation/evidence review, fix and rereview to closure, and commit completed child tasks plus evidence.
7. Verify with the OpenSpec workflow, archive normally, validate all active changes/main specs, update umbrella Task 3.2, and commit the archive move plus eight synced main specs atomically.

Before archive, rollback is deletion of this un-synced child. After archive, corrections or behavior changes require a new OpenSpec change; main specs are not edited casually.

## Open Questions

None at proposal time. Any evidence uncertainty discovered by a capability lane must be resolved, narrowed to what is verifiable, or recorded as non-normative/known-gap before plan approval; it cannot be deferred as an ambiguous requirement.
